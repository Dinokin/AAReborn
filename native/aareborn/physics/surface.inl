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
        Float3 stage_point {}, stage_normal {}, wind {};
    };

    struct surface_pattern
    {
        const surface_particle* particles;
        const uint32* indices;
        int count;
        int index_count;
        bool waist_only = false;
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
        TempAllocatorImpl scratch {sizeof(Mat44)};

        surface_world()
        {
            static layers<1> layers;
            physics.Init(collider_count, 1, 64, 64, layers, layers, layers);
        }
    };

    enum class material_type
    {
        cloth,
        hair
    };

    using surface_material = material_type;

    JPH::Ref<surface_settings> build_surface(const surface_pattern& pattern, material_type material)
    {
        JPH::Ref<surface_settings> surface = new surface_settings();
        surface->mInvBindMatrices.emplace_back(0, Mat44::sIdentity());
        for (auto i = 0; i < pattern.count; ++i)
        {
            const surface_particle& particle = pattern.particles[i];
            surface->mVertices.emplace_back(particle.rest, Float3(0, 0, 0), 0);
            // Cloth can fold back through twice its distance from the pinned seam.
            float travel = material == material_type::cloth ? 2 * particle.freedom : particle.freedom;
            surface->mSkinnedConstraints.emplace_back(i, travel, FLT_MAX, 0);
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

        constexpr auto lock_bending = 150000.f;
        constexpr auto lock_shear = .012f;
        // The short, folded panels have no free skirt chains and otherwise behave like a rigid shell.
        constexpr auto folded_stretch = .012f;
        constexpr auto folded_shear = .04f;
        constexpr auto folded_bend = 600.f;
        surface_settings::VertexAttributes fabric(stretch_compliance, shear_compliance, bend_compliance);
        if (material == material_type::hair)
            fabric = surface_settings::VertexAttributes(stretch_compliance, lock_shear, lock_bending);
        else if (pattern.waist_only)
            fabric = surface_settings::VertexAttributes(folded_stretch, folded_shear, folded_bend);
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
        if (material == material_type::hair)
            // A zero-rest-length spring to a massless, skinned copy models shape memory.
            for (auto i = 0; i < pattern.count; ++i)
            {
                const surface_particle& particle = pattern.particles[i];
                if (particle.freedom == 0)
                    continue;

                auto anchor = static_cast<uint>(surface->mVertices.size());
                surface->mVertices.emplace_back(particle.rest, Float3(0, 0, 0), 0);
                surface->mSkinnedConstraints.emplace_back(anchor, 0, FLT_MAX, 0);
                surface->mSkinnedConstraints.back().mWeights[0] = surface_settings::SkinWeight(0, 1);
                constexpr auto minimum_sag = 0.001f;
                constexpr auto sag_fraction = 1.f;
                constexpr auto gravity = 9.81f;
                float compliance = (minimum_sag + particle.freedom * sag_fraction) * surface->mVertices[i].mInvMass / gravity;
                surface->mEdgeConstraints.emplace_back(i, anchor, compliance);
                surface->mEdgeConstraints.back().mRestLength = 0;
            }
        surface->Optimize();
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

    constexpr auto contacts_per_leg = 5;
    constexpr auto thigh_start = .24f;
    constexpr auto thigh_end = .82f;

    struct garment_simulation
    {
        std::vector<surface_draw> draws;
        std::vector<Float3> filtered_cloth;
        Vec3 lower = Vec3::sZero();
        Vec3 upper = Vec3::sZero();
        surface_world world;
        bending::surface_step solver;
        Body* body;
        std::array<BodyID, collider_count> contacts;
        surface_pose previous;
        int render_count;
        bool initial = true;
        bool is_hair = false;
        bool folded;
        static constexpr auto fabric_radius = .008f;

        garment_simulation(const surface_pattern& pattern, const surface_pose& pose, material_type material = material_type::cloth) : previous(pose), render_count(pattern.count), folded(pattern.waist_only)
        {
            auto& bodies = world.physics.GetBodyInterface();
            SoftBodyCreationSettings settings(build_surface(pattern, material), RVec3::sZero(), Quat::sIdentity(), garment_layer);
            settings.mUpdatePosition = false;
            settings.mAllowSleeping = false;
            settings.mNumIterations = 3;
            settings.mLinearDamping = 11.0f;
            settings.mMaxLinearVelocity = 18.0f;
            settings.mFriction = 0.15f;
            settings.mVertexRadius = fabric_radius;
            if (material == material_type::hair)
            {
                is_hair = true;
                settings.mLinearDamping = 7.f;
                settings.mFriction = 0.08f;
                settings.mVertexRadius = 0.003f;
            }
            else { filtered_cloth.resize(render_count); }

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
            for (auto i = 0; i < collider_count; ++i)
            {
                BodyID id = contacts[i];
                bodies.RemoveBody(id);
                bodies.DestroyBody(id);
            }
            bodies.DestroyBodyWithoutID(body);
        }

        void damp_hair(SoftBodyMotionProperties& motion, Vec3Arg head_velocity, float duration) const
        {
            constexpr auto particles_per_section = 2;
            constexpr auto scalp_influence = .15f;
            constexpr auto transverse_drag = 24.f;
            constexpr auto root_damping = 16.f;
            auto& points = motion.GetVertices();

            // Pinned sections separate ribbons. Exclude the skinned spring anchors after render_count.
            int end = particles_per_section;
            while (end < render_count)
            {
                if (points[end].mInvMass == 0)
                {
                    ++end;
                    continue;
                }

                int first = end;
                Vec3 sum = Vec3::sZero();
                while (end < render_count && points[end].mInvMass > 0)
                {
                    sum += points[end].mVelocity;
                    ++end;
                }

                float inverse_count = 1.f / (end - first);
                Vec3 mean = sum * inverse_count;
                Vec3 flow = mean + (head_velocity - mean) * scalp_influence;
                for (int i = first; i < end; ++i)
                {
                    auto& point = points[i];
                    Vec3 relative = point.mVelocity - flow;
                    // Resist fast sideways ripples from arm contact without opposing length recovery.
                    Vec3 axis = point.mPosition - points[i - particles_per_section].mPosition;
                    relative -= axis * (axis.Dot(relative) / std::max(1e-10f, axis.LengthSq()));
                    // The original hair joints damp angular motion most strongly near the root.
                    float root_weight = (end - i + (i - first) % particles_per_section) * inverse_count;
                    float resistance = duration * (transverse_drag * relative.Length() + root_damping * root_weight * root_weight);
                    point.mVelocity -= relative * (resistance / (1 + resistance));
                }
            }
        }

        static void limit_stretch(SoftBodyMotionProperties& motion)
        {
            // Jolt resolves collisions last. Opposing thigh contacts can pull neighboring vertices apart.
            constexpr auto max_stretch = 1.12f;
            constexpr auto passes = 3;
            auto& vertices = motion.GetVertices();
            for (auto pass = 0; pass < passes; ++pass)
            {
                auto changed = false;
                for (const auto& edge : motion.GetSettings()->mEdgeConstraints)
                {
                    auto& a = vertices[edge.mVertex[0]];
                    auto& b = vertices[edge.mVertex[1]];
                    auto delta = b.mPosition - a.mPosition;
                    float limit = edge.mRestLength * max_stretch;
                    float distance_squared = delta.LengthSq();
                    float weight = a.mInvMass + b.mInvMass;
                    if (distance_squared <= limit * limit || !weight)
                        continue;

                    auto correction = delta * ((1 - limit / std::sqrt(distance_squared)) / weight);
                    a.mPosition += correction * a.mInvMass;
                    b.mPosition -= correction * b.mInvMass;
                    changed = true;
                }

                if (!changed)
                    break;
            }
        }

        void place_contact(int i, Vec3Arg start, Vec3Arg end)
        {
            Quat rotation = Quat::sFromTo(Vec3::sAxisY(), (end - start).NormalizedOr(Vec3::sAxisY()));
            world.physics.GetBodyInterface().SetPositionAndRotationWhenChanged(contacts[i], (start + end) * 0.5f, rotation, EActivation::DontActivate);
        }

        void drape(SoftBodyMotionProperties& motion, const surface_pose& pose)
        {
            // Sweep raised legs out from inside the skirt so contact starts on the correct side.
            Vec3 down = Quat(pose.rotation) * -Vec3::sAxisY();
            Quat rotations[2];
            Vec3 hips[2];
            constexpr auto minimum_bend = .5f;
            constexpr auto angular_step = .07f;
            float bend = 0;
            for (auto leg = 0; leg < 2; ++leg)
            {
                const auto& thigh = pose.contacts[leg * contacts_per_leg];
                Vec3 axis = Vec3(thigh.end) - Vec3(thigh.start);
                hips[leg] = Vec3(thigh.start) - axis * (thigh_start / (thigh_end - thigh_start));
                rotations[leg] = Quat::sFromTo(axis.NormalizedOr(down), down);
                bend = std::max(bend, 2.f * std::acos(std::min(1.f, std::abs(rotations[leg].GetW()))));
            }
            if (bend < minimum_bend)
                return;

            const auto& pelvis = pose.contacts[collider_count - 1];
            place_contact(collider_count - 1, Vec3(pelvis.start), Vec3(pelvis.end));
            auto steps = static_cast<int>(std::ceil(bend / angular_step));
            for (auto step = 1; step <= steps; ++step)
            {
                for (auto leg = 0; leg < 2; ++leg)
                {
                    Quat turn = rotations[leg].SLERP(Quat::sIdentity(), static_cast<float>(step) / steps);
                    Vec3 hip = hips[leg];
                    for (int i = leg * contacts_per_leg; i < (leg + 1) * contacts_per_leg; ++i)
                    {
                        const auto& shape = pose.contacts[i];
                        place_contact(i, hip + turn * (Vec3(shape.start) - hip), hip + turn * (Vec3(shape.end) - hip));
                    }
                }
                solver.advance(motion, static_cast<float>(max_step), *body, world.physics);
                limit_stretch(motion);
            }
            for (auto& vertex : motion.GetVertices())
                vertex.mVelocity = Vec3::sZero();
        }

        void advance(const surface_pose& pose, double delta, Float3* output)
        {
            auto& physics = world.physics;
            constexpr auto gravity = 9.81f;
            constexpr auto fabric_response = .55f;
            constexpr auto hair_horizontal_response = 2.8f;
            constexpr auto hair_vertical_response = 2.f;
            Vec3 response = is_hair ? Vec3(hair_horizontal_response, hair_vertical_response, hair_horizontal_response) : Vec3::sReplicate(fabric_response);
            Vec3 acceleration = Vec3(pose.wind) * (response * gravity);
            physics.SetGravity(Vec3(0, -gravity, 0) + acceleration);
            auto& motion = *static_cast<SoftBodyMotionProperties*>(body->GetMotionProperties());
            Mat44 target = Mat44::sRotationTranslation(Quat(pose.rotation), Vec3(pose.translation));
            constexpr auto hair_response_time = .06f;
            constexpr auto fabric_response_time = .032f;
            float blend = initial ? 1.f : 1.f - std::exp(-static_cast<float>(delta) / (is_hair ? hair_response_time : fabric_response_time));
            if (initial)
            {
                motion.SkinVertices(Mat44::sIdentity(), &target, 1, true, world.scratch);
                if (!is_hair)
                    drape(motion, pose);
                initial = false;
            }

            // Finish contact evaluation at the animated pose, including at non-divisor frame rates.
            auto steps = static_cast<int>(std::ceil(static_cast<float>(delta / max_step)));
            float duration = steps > 0 ? static_cast<float>(delta / steps) : 0;
            Vec3 head_velocity = is_hair && steps > 0 ? (target.GetTranslation() - Vec3(previous.translation)) / static_cast<float>(delta) : Vec3::sZero();
            for (auto step = 1; step <= steps; ++step)
            {
                float fraction = static_cast<float>(step) / steps;
                for (auto i = 0; i < collider_count; ++i)
                {
                    const capsule& from = previous.contacts[i];
                    const capsule& to = pose.contacts[i];
                    Vec3 start = interpolate(Vec3(from.start), Vec3(to.start), fraction);
                    Vec3 end = interpolate(Vec3(from.end), Vec3(to.end), fraction);

                    place_contact(i, start, end);
                }
                Quat rotation = Quat(previous.rotation).SLERP(target.GetQuaternion(), fraction);
                Mat44 anchor = Mat44::sRotationTranslation(rotation, interpolate(Vec3(previous.translation), target.GetTranslation(), fraction));
                anchor_vertices(solver, motion, anchor);
                if (is_hair)
                    damp_hair(motion, head_velocity, duration);

                solver.advance(motion, duration, *body, physics);
                Vec3 normal(pose.stage_normal);
                if (!normal.IsNearZero())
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
            if (delta > 0)
                previous = pose;

            if (!is_hair && steps)
                limit_stretch(motion);

            Mat44 inverse = target.InversedRotationTranslation();
            // Settle loose raised pleats toward the curved back of the pelvis without pulling on the front panel.
            constexpr auto fold_relaxation = .9f;
            float settle = folded ? std::max(0.f, -target.GetAxisZ().GetY()) * fold_relaxation : 0;
            Vec3 pelvis_start, pelvis_axis, projection;
            float hem_scale = 0;
            float radius = 0;
            if (settle > 0)
            {
                const auto& pelvis = pose.contacts[collider_count - 1];
                pelvis_start = inverse * Vec3(pelvis.start);
                pelvis_axis = inverse * Vec3(pelvis.end) - pelvis_start;
                projection = pelvis_axis / std::max(1e-10f, pelvis_axis.LengthSq());
                radius = pelvis.start_radius + fabric_radius;
                constexpr float full_weight_depth = 2.f / 3.f;
                hem_scale = 1.f / (full_weight_depth * std::min(-radius, pelvis_start.GetY()));
            }

            const auto& vertices = motion.GetVertices();
            auto minimum = Vec3::sReplicate(FLT_MAX);
            auto maximum = Vec3::sReplicate(-FLT_MAX);
            for (auto i = 0; i < render_count; ++i)
            {
                Vec3 position = inverse * vertices[i].mPosition;
                // Smooth contact reversals in waist space without delaying the animated waistband.
                if (vertices[i].mInvMass)
                {
                    if (!is_hair)
                    {
                        if (settle > 0 && position.GetZ() < pelvis_start.GetZ())
                        {
                            Vec3 relative = position - pelvis_start;
                            float along = std::clamp(relative.Dot(projection), 0.f, 1.f);
                            Vec3 radial = relative - pelvis_axis * along;
                            float distance = radial.Length();
                            if (distance > radius)
                            {
                                float hem = std::clamp(position.GetY() * hem_scale, 0.f, 1.f);
                                float facing = std::max(0.f, -radial.GetZ() / distance);
                                position.SetZ(position.GetZ() + settle * hem * facing * (distance - radius));
                            }
                        }

                        if (blend < 1)
                            position = interpolate(Vec3(filtered_cloth[i]), position, blend);
                        position.StoreFloat3(filtered_cloth.data() + i);
                    }
                    if (blend < 1)
                        position = interpolate(Vec3(output[i]), position, blend);
                }
                position.StoreFloat3(output + i);
                if (!is_hair)
                {
                    minimum = Vec3::sMin(minimum, position);
                    maximum = Vec3::sMax(maximum, position);
                }
            }
            lower = minimum;
            upper = maximum;
        }
    };
}

static inline void aa_hair_reset(garment_simulation* hair, const surface_pose* pose)
{
    hair->previous = *pose;
    hair->initial = true;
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

struct triangle_bounds
{
    struct box
    {
        Vec3 lower, upper;
    };

    std::vector<box> faces;

    explicit triangle_bounds(const surface_pattern& pattern)
    {
        // Keep the original nearest-face and seam tie order, including roundoff at shared edges.
        constexpr float margin = 1e-5f;
        faces.reserve(pattern.index_count / 3);
        for (int i = 0; i < pattern.index_count; i += 3)
        {
            const auto* face = pattern.indices + i;
            Vec3 a(pattern.particles[face[0]].rest);
            Vec3 b(pattern.particles[face[1]].rest);
            Vec3 c(pattern.particles[face[2]].rest);
            faces.push_back({Vec3::sMin(Vec3::sMin(a, b), c) - Vec3::sReplicate(margin),
                             Vec3::sMax(Vec3::sMax(a, b), c) + Vec3::sReplicate(margin)});
        }
    }
};

static inline int aa_cloth_bind(garment_simulation* garment, const surface_pattern* pattern, const draw_stream* stream, const triangle_bounds& bounds)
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
                const auto& box = bounds.faces[j / 3];
                Vec3 nearest = Vec3::sMax(box.lower, Vec3::sMin(point, box.upper));
                if ((nearest - point).LengthSq() > closest)
                    continue;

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

#include "secondary.inl"