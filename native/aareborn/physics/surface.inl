#include <Jolt/Jolt.h>
#include <Jolt/Core/TempAllocator.h>
#include <Jolt/Physics/PhysicsSystem.h>
#include <Jolt/Physics/Body/BodyCreationSettings.h>
#include <Jolt/Geometry/ClosestPoint.h>
#include <meshoptimizer.h>
#include <vector>
#include <Jolt/Physics/SoftBody/SoftBodyCreationSettings.h>
#include <Jolt/Physics/SoftBody/SoftBodyMotionProperties.h>
#include <Jolt/Physics/Collision/Shape/TaperedCapsuleShape.h>
#include <array>
#include <cmath>
#include <bitset>
#include "surface_step.h"


using namespace JPH;
using surface_settings = SoftBodySharedSettings;

namespace
{
    constexpr ObjectLayer garment_layer = 0;
    constexpr auto density = 0.32f;
    constexpr double max_step = 1.0 / 240;
    constexpr auto stretch_compliance = 0.000003f;
    constexpr auto shear_compliance = 0.00004f;
    constexpr auto bend_compliance = 12.0f;

    Vec3 interpolate(Vec3Arg start, Vec3Arg end, float fraction) { return start + (end - start) * fraction; }

    struct surface_particle
    {
        Float3 rest;
        float freedom;
    };

    struct capsule
    {
        Float3 start;
        Float3 end;
        float start_radius;
        float end_radius;
    };

    struct surface_pose
    {
        Float3 translation;
        Float4 rotation;
        capsule contacts[collider_count];
        Float3 stage_point {}, stage_normal {};
    };

    struct surface_pattern
    {
        const surface_particle* particles;
        const uint32* indices;
        int count;
        int index_count;
    };

    template <uint Buckets>
    struct layers final : BroadPhaseLayerInterface, ObjectVsBroadPhaseLayerFilter, ObjectLayerPairFilter
    {
        uint GetNumBroadPhaseLayers() const override { return Buckets; }

        BroadPhaseLayer GetBroadPhaseLayer(ObjectLayer layer) const override { return BroadPhaseLayer(static_cast<uint8>(layer % Buckets)); }

        #if defined(JPH_EXTERNAL_PROFILE) || defined(JPH_PROFILE_ENABLED)
        const char* GetBroadPhaseLayerName(BroadPhaseLayer) const override { return Buckets == 1 ? "Garment" : "Secondary"; }
        #endif

        bool ShouldCollide(ObjectLayer layer, BroadPhaseLayer bucket) const override { return GetBroadPhaseLayer(layer) == bucket; }

        bool ShouldCollide(ObjectLayer cloth, ObjectLayer collider) const override { return cloth == collider; }
    };

    // CustomUpdate queries the entire broad phase. Keep each surface and its scratch
    // storage independent so any campus worker can advance it without shared writes.
    struct surface_world
    {
        PhysicsSystem physics;
        TempAllocatorImpl scratch {4096};

        surface_world()
        {
            static layers<1> layers;
            physics.Init(collider_count, 1, 64, 64, layers, layers, layers);
        }
    };

    JPH::Ref<surface_settings> build_surface(const surface_pattern& pattern)
    {
        JPH::Ref<surface_settings> surface = new surface_settings();
        surface->mInvBindMatrices.emplace_back(0, Mat44::sIdentity());
        for (auto i = 0; i < pattern.count; ++i)
        {
            const surface_particle& particle = pattern.particles[i];
            surface->mVertices.emplace_back(particle.rest, Float3(0, 0, 0), 0);
            surface->mSkinnedConstraints.emplace_back(i, particle.freedom, FLT_MAX, 0);
            surface->mSkinnedConstraints.back().mWeights[0] = surface_settings::SkinWeight(0, 1);
        }

        for (auto i = 0; i < pattern.index_count; i += 3)
        {
            const uint32* face = pattern.indices + i;
            surface->AddFace(surface_settings::Face(face[0], face[1], face[2]));
            Vec3 a(pattern.particles[face[0]].rest);
            Vec3 b(pattern.particles[face[1]].rest);
            Vec3 c(pattern.particles[face[2]].rest);
            float mass = (b - a).Cross(c - a).Length() * (density / 6);
            for (auto corner = 0; corner < 3; ++corner)
                surface->mVertices[face[corner]].mInvMass += mass;
        }

        for (auto i = 0; i < pattern.count; ++i)
        {
            float& mass = surface->mVertices[i].mInvMass;
            mass = pattern.particles[i].freedom > 0 && mass > 0 ? 1 / mass : 0;
        }

        surface_settings::VertexAttributes fabric(stretch_compliance, shear_compliance, bend_compliance);
        surface->CreateConstraints(&fabric, 1, surface_settings::EBendType::Dihedral);
        // A sliver has a much larger angular gradient than a broad fold.
        constexpr auto reference_altitude = 0.025f;
        for (auto& bend : surface->mDihedralBendConstraints)
        {
            const uint* ids = bend.mVertex;
            Vec3 a(pattern.particles[ids[0]].rest);
            Vec3 axis = (Vec3(pattern.particles[ids[1]].rest) - a).Normalized();
            float first = axis.Cross(Vec3(pattern.particles[ids[2]].rest) - a).LengthSq();
            float second = axis.Cross(Vec3(pattern.particles[ids[3]].rest) - a).LengthSq();
            float ratio = Square(reference_altitude) / std::max(1e-9f, std::min(first, second));
            bend.mCompliance *= std::max(1.0f, ratio * ratio);
        }
        surface->Optimize();
        surface->CalculateSkinnedConstraintNormals();
        return surface;
    }

    struct mesh_vertex
    {
        Float3 point;
        float influence;
        Float3 normal;
        Float4 tangent;
    };

    struct mapping
    {
        uint a, b, c;
        Vec3 weights, offset, normal, tangent;
        float sign;
    };

    struct surface_draw
    {
        std::vector<mapping> vertices;
        float units;
        int stride;
    };

    Mat44 frame(Vec3Arg edge, Vec3Arg other)
    {
        Vec3 x = edge.NormalizedOr(Vec3::sAxisX());
        Vec3 z = x.Cross(other).NormalizedOr(x.GetNormalizedPerpendicular());
        return Mat44(Vec4(x, 0), Vec4(z.Cross(x), 0), Vec4(z, 0), Vec4(0, 0, 0, 1));
    }

    uint pack(Vec3Arg direction, float sign = 0)
    {
        Vec3 unit = direction / std::max(direction.Abs().Dot(Vec3::sReplicate(1)), 1e-12f);
        float x = unit.GetX();
        float y = unit.GetY();
        if (unit.GetZ() < 0)
        {
            x = std::copysign(1 - std::abs(unit.GetY()), x);
            y = std::copysign(1 - std::abs(unit.GetX()), y);
        }
        x = 0.5f + x * 0.5f;
        y = 0.5f + y * 0.5f;
        if (sign != 0)
            y = 0.5f + std::copysign(0.5f * std::max(y, 1.0f / 32767), sign);

        return static_cast<uint>(x * 65535) | (static_cast<uint>(y * 65535) << 16);
    }

    struct garment_simulation
    {
        std::vector<surface_draw> draws;
        surface_world world;
        bending::surface_step solver;
        Body* body;
        std::array<BodyID, collider_count> contacts;
        surface_pose previous;
        int render_count;
        bool initial = true;

        garment_simulation(const surface_pattern& pattern, const surface_pose& pose) : previous(pose), render_count(pattern.count)
        {
            auto& bodies = world.physics.GetBodyInterface();
            SoftBodyCreationSettings settings(build_surface(pattern), RVec3::sZero(), Quat::sIdentity(), garment_layer);
            settings.mUpdatePosition = false;
            settings.mAllowSleeping = false;
            settings.mNumIterations = 3;
            settings.mLinearDamping = 11.0f;
            settings.mMaxLinearVelocity = 18.0f;
            settings.mFriction = 0.15f;
            settings.mVertexRadius = 0.008f;
            body = bodies.CreateSoftBodyWithoutID(settings);
            prepare(solver, *static_cast<SoftBodyMotionProperties*>(body->GetMotionProperties()));
            for (auto i = 0; i < collider_count; ++i)
            {
                const capsule& contact = pose.contacts[i];
                float half_height = std::max(0.00001f, (Vec3(contact.end) - Vec3(contact.start)).Length() * 0.5f);
                TaperedCapsuleShapeSettings shape(half_height, contact.end_radius, contact.start_radius);
                BodyCreationSettings capsule(shape.Create().Get(), RVec3::sZero(), Quat::sIdentity(), EMotionType::Kinematic, garment_layer);
                contacts[i] = bodies.CreateAndAddBody(capsule, EActivation::DontActivate);
            }
        }

        ~garment_simulation()
        {
            auto& bodies = world.physics.GetBodyInterface();
            for (BodyID id : contacts)
            {
                bodies.RemoveBody(id);
                bodies.DestroyBody(id);
            }
            bodies.DestroyBodyWithoutID(body);
        }

        void advance(const surface_pose& pose, double delta, Float3* output)
        {
            auto& physics = world.physics;
            auto& bodies = physics.GetBodyInterface();
            auto& motion = *static_cast<SoftBodyMotionProperties*>(body->GetMotionProperties());
            Mat44 target = Mat44::sRotationTranslation(Quat(pose.rotation), Vec3(pose.translation));
            if (initial)
            {
                motion.SkinVertices(Mat44::sIdentity(), &target, 1, true, world.scratch);
                initial = false;
            }

            // Finish contact evaluation at the animated pose, including at non-divisor frame rates.
            auto steps = static_cast<int>(std::ceil(static_cast<float>(delta / max_step)));
            float duration = steps > 0 ? static_cast<float>(delta / steps) : 0;
            for (auto step = 1; step <= steps; ++step)
            {
                float fraction = static_cast<float>(step) / steps;
                for (auto i = 0; i < collider_count; ++i)
                {
                    const capsule& from = previous.contacts[i];
                    const capsule& to = pose.contacts[i];
                    Vec3 start = interpolate(Vec3(from.start), Vec3(to.start), fraction);
                    Vec3 end = interpolate(Vec3(from.end), Vec3(to.end), fraction);

                    Quat rotation = Quat::sFromTo(Vec3::sAxisY(), (end - start).NormalizedOr(Vec3::sAxisY()));
                    bodies.SetPositionAndRotationWhenChanged(contacts[i], (start + end) * 0.5f, rotation, EActivation::DontActivate);
                }
                Quat rotation = Quat(previous.rotation).SLERP(target.GetQuaternion(), fraction);
                Mat44 anchor = Mat44::sRotationTranslation(rotation, interpolate(Vec3(previous.translation), target.GetTranslation(), fraction));
                motion.SkinVertices(Mat44::sIdentity(), &anchor, 1, false, world.scratch);
                solver.advance(motion, duration, *body, physics);
                Vec3 normal(pose.stage_normal);
                if (!normal.IsNearZero())
                {
                    for (auto& vertex : motion.GetVertices())
                    {
                        if (!vertex.mInvMass)
                            continue;

                        float depth = (Vec3(pose.stage_point) - vertex.mPosition).Dot(normal);
                        if (depth <= 0)
                            continue;

                        vertex.mPosition += normal * depth;
                        vertex.mVelocity -= normal * std::min(0.0f, vertex.mVelocity.Dot(normal));
                    }
                }
            }
            if (delta > 0)
                previous = pose;

            Mat44 inverse = target.InversedRotationTranslation();
            const auto& vertices = motion.GetVertices();
            for (auto i = 0; i < render_count; ++i)
                (inverse * vertices[i].mPosition).StoreFloat3(output++);
        }
    };
}

static inline int aa_cloth_simplify(const surface_pattern* pattern, uint* output, const unsigned char* locks)
{
    constexpr auto error = 0.007f;
    constexpr auto reduction = 6;
    return static_cast<int>(meshopt_simplifyWithAttributes(output, pattern->indices, pattern->index_count, &pattern->particles->rest.x, pattern->count, sizeof(surface_particle), nullptr, 0, nullptr, 0, locks, pattern->index_count / reduction, error, meshopt_SimplifyErrorAbsolute | meshopt_SimplifyRegularize, nullptr));
}

struct draw_stream
{
    const mesh_vertex* vertices;
    int count;
    int stride;
    float units;
    int surface = 0;
    uint64_t mesh = 0;
};

static inline int aa_cloth_bind(garment_simulation* garment, const surface_pattern* pattern, const draw_stream* stream)
{
    surface_draw& draw = garment->draws.emplace_back();
    draw.stride = stream->stride;
    draw.units = stream->units;
    draw.vertices.reserve(stream->count);
    for (auto i = 0; i < stream->count; ++i)
    {
        const mesh_vertex& vertex = stream->vertices[i];
        mapping binding {};
        binding.a = UINT32_MAX;
        binding.normal = Vec3(vertex.normal);
        binding.tangent = Vec3(vertex.tangent.x, vertex.tangent.y, vertex.tangent.z);
        binding.sign = vertex.tangent.w;
        binding.offset = Vec3(vertex.point);
        if (vertex.influence > 0)
        {
            auto closest = FLT_MAX;
            Vec3 point(vertex.point);
            binding.offset = point / stream->units;
            for (auto j = 0; j < pattern->index_count; j += 3)
            {
                const uint* face = pattern->indices + j;
                Vec3 a(pattern->particles[face[0]].rest);
                Vec3 b(pattern->particles[face[1]].rest);
                Vec3 c(pattern->particles[face[2]].rest);
                uint feature;
                Vec3 residual = ClosestPoint::GetClosestPointOnTriangle(a - point, b - point, c - point, feature);
                float distance = residual.LengthSq();
                if (distance >= closest)
                    continue;

                float u, v, w;
                if (!ClosestPoint::GetBaryCentricCoordinates(a - point - residual, b - point - residual, c - point - residual, u, v, w))
                    continue;

                closest = distance;
                Mat44 inverse = frame(b - a, c - a).Transposed3x3();
                binding = {face[0], face[1], face[2], Vec3(u, v, w), inverse * -residual, inverse * Vec3(vertex.normal), inverse * Vec3(vertex.tangent.x, vertex.tangent.y, vertex.tangent.z), vertex.tangent.w};
                if (distance < 1e-12f)
                    break;
            }
        }
        draw.vertices.push_back(binding);
    }

    return static_cast<int>(garment->draws.size() - 1);
}

static inline void aa_cloth_deform(garment_simulation* garment, int index, const Float3* positions, Float3* output)
{
    const surface_draw& draw = garment->draws[index];
    auto* directions = reinterpret_cast<uint*>(output + draw.vertices.size());
    for (const mapping& binding : draw.vertices)
    {
        Vec3 point = binding.offset;
        Vec3 normal = binding.normal;
        Vec3 tangent = binding.tangent;
        if (binding.a != UINT32_MAX)
        {
            Vec3 a(positions[binding.a]);
            Vec3 b(positions[binding.b]);
            Vec3 c(positions[binding.c]);
            Mat44 rotation = frame(b - a, c - a);
            point = (a * binding.weights.GetX() + b * binding.weights.GetY() + c * binding.weights.GetZ() + rotation * point) / draw.units;
            normal = rotation * normal;
            tangent = rotation * tangent;
        }

        point.StoreFloat3(output++);
        if (draw.stride > 0)
            *directions++ = pack(normal);
        if (draw.stride == 8)
            *directions++ = pack(tangent, binding.sign);
    }
}
