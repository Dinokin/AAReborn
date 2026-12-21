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
#include <optional>
#include <cmath>
#include "surface_step.h"


using namespace JPH;
using surface_settings = SoftBodySharedSettings;

namespace
{
    constexpr ObjectLayer garment_layer = 0;
    constexpr auto density = 0.32f;
    constexpr double max_step = 1.0 / 240;
    constexpr auto stretch_compliance = .072000004f;
    constexpr auto shear_compliance = .044f;
    constexpr auto bend_compliance = 480.f;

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
            constexpr uint minimum_rigid_cache = 4;
            physics.Init(collider_count, 1, minimum_rigid_cache, minimum_rigid_cache, layers, layers, layers);
        }
    };

    float dress_blend(const surface_pattern& pattern)
    {
        if (pattern.waist_only)
            return 0;

        constexpr float short_depth = .34f;
        constexpr float long_depth = .66f;
        float depth = 0;
        for (int i = 0; i < pattern.count; ++i)
            depth = std::max(depth, -pattern.particles[i].rest.y);

        return std::clamp((depth - short_depth) / (long_depth - short_depth), 0.f, 1.f);
    }

    JPH::Ref<surface_settings> build_surface(const surface_pattern& pattern, float blend)
    {
        JPH::Ref<surface_settings> surface = new surface_settings();
        surface->mVertices.reserve(pattern.count);
        surface->mSkinnedConstraints.reserve(pattern.count);
        surface->mFaces.reserve(pattern.index_count / 3);
        surface->mInvBindMatrices.emplace_back(0, Mat44::sIdentity());
        for (auto i = 0; i < pattern.count; ++i)
        {
            const surface_particle& particle = pattern.particles[i];
            surface->mVertices.emplace_back(particle.rest, Float3(0, 0, 0), 0);
            // Cloth can fold back through twice its distance from the pinned seam.
            float travel = 2 * particle.freedom;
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

        // The short, folded panels have no free skirt chains and otherwise behave like a rigid shell.
        constexpr auto folded_stretch = .012f;
        constexpr auto folded_shear = .04f;
        constexpr auto folded_bend = 600.f;
        surface_settings::VertexAttributes fabric(stretch_compliance, shear_compliance, bend_compliance);
        if (pattern.waist_only)
            fabric = surface_settings::VertexAttributes(folded_stretch, folded_shear, folded_bend);
        else if (blend > 0)
        {
            constexpr float stiffness_blend = .12f;
            constexpr float stiff_stretch = .000003f;
            constexpr float stiff_shear = .00004f;
            constexpr float stiff_bend = 12.f;
            float exponent = blend * stiffness_blend;
            fabric = surface_settings::VertexAttributes(stretch_compliance * std::pow(stiff_stretch / stretch_compliance, exponent), shear_compliance * std::pow(stiff_shear / shear_compliance, exponent), bend_compliance * std::pow(stiff_bend / bend_compliance, exponent));
        }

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
        float sign;
        Vec3 weights, offset, normal, tangent;
    };

    static_assert(sizeof(mapping) == 80 && offsetof(mapping, weights) == 16);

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

    void stage_contact(JPH::Array<bending::particle>& vertices, Vec3Arg point, Vec3Arg normal)
    {
        unsigned count = unsigned(vertices.size());
        using namespace bending;
        directions origin {splat(point.GetX()), splat(point.GetY()), splat(point.GetZ())};
        directions axis {splat(normal.GetX()), splat(normal.GetY()), splat(normal.GetZ())};
        unsigned i = 0;
        for (; i + width <= count; i += width)
        {
            unsigned indices[width];
            for (unsigned slot = 0; slot < width; ++slot)
                indices[slot] = i + slot;

            directions positions = gather(vertices.data(), indices).xyz;
            lane depth = dot(subtract(origin, positions), axis);
            if (all_lanes(less_equal(depth, zero_lane())))
                continue;

            alignas(32) float depths[width];
            store_values(depths, depth);
            for (unsigned slot = 0; slot < width; ++slot)
            {
                auto& vertex = vertices[i + slot];
                if (depths[slot] <= 0 || !vertex.mInvMass)
                    continue;

                vertex.mPosition += normal * depths[slot];
                vertex.mVelocity -= normal * std::min(0.0f, vertex.mVelocity.Dot(normal));
            }
        }

        for (; i < count; ++i)
        {
            auto& vertex = vertices[i];
            float depth = (point - vertex.mPosition).Dot(normal);
            if (depth <= 0 || !vertex.mInvMass)
                continue;

            vertex.mPosition += normal * depth;
            vertex.mVelocity -= normal * std::min(0.0f, vertex.mVelocity.Dot(normal));
        }
    }

    struct garment_simulation
    {
        std::vector<surface_draw> draws;
        static constexpr auto fabric_damping = 8.f;
        static constexpr auto recovery_damping = 18.f;
        static constexpr auto recovery_seconds = .6f;
        static constexpr auto wind_fade_seconds = .15f;
        Vec3 last_wind_acceleration = Vec3::sZero();
        float calm_seconds = recovery_seconds;
        Vec3 lower = Vec3::sZero();
        Vec3 upper = Vec3::sZero();
        std::optional<surface_world> world;
        bending::surface_step solver;
        Body* body;
        std::array<BodyID, collider_count> contacts;
        surface_pose previous;
        int render_count;
        bool initial = true;
        bool folded;
        float radial_stiffness;
        std::vector<Float3> radial_directions;
        static constexpr auto fabric_radius = .008f;

        garment_simulation(const surface_pattern& pattern, const surface_pose& pose) : previous(pose), render_count(pattern.count), folded(pattern.waist_only)
        {
            constexpr float dress_stiffness = 140.f;
            float blend = dress_blend(pattern);
            radial_stiffness = dress_stiffness * blend;
            if (blend > 0)
            {
                radial_directions.resize(pattern.count);
                for (int i = 0; i < pattern.count; ++i)
                {
                    const auto& rest = pattern.particles[i].rest;
                    Vec3(rest.x, 0, rest.z).NormalizedOr(Vec3::sZero()).StoreFloat3(&radial_directions[i]);
                }
            }

            create_bodies(build_surface(pattern, blend), pose);
            prepare(solver, *static_cast<SoftBodyMotionProperties*>(body->GetMotionProperties()));
        }

        const surface_settings& topology() const
        {
            return *static_cast<const SoftBodyMotionProperties*>(body->GetMotionProperties())->GetSettings();
        }

        void recreate(const surface_pose& pose)
        {
            JPH::RefConst<surface_settings> settings = &topology();
            destroy_bodies();
            create_bodies(settings, pose);
            previous = pose;
            initial = true;
            last_wind_acceleration = Vec3::sZero();
            calm_seconds = recovery_seconds;
        }

        void create_bodies(const surface_settings* surface, const surface_pose& pose)
        {
            auto& bodies = world.emplace().physics.GetBodyInterfaceNoLock();
            SoftBodyCreationSettings settings(surface, RVec3::sZero(), Quat::sIdentity(), garment_layer);
            settings.mUpdatePosition = false;
            settings.mAllowSleeping = false;
            settings.mNumIterations = 3;
            settings.mLinearDamping = fabric_damping;
            settings.mMaxLinearVelocity = 18.0f;
            settings.mFriction = 0.15f;
            settings.mVertexRadius = fabric_radius;

            body = bodies.CreateSoftBodyWithoutID(settings);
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
            destroy_bodies();
        }

        void destroy_bodies()
        {
            auto& bodies = world->physics.GetBodyInterfaceNoLock();
            for (auto i = 0; i < collider_count; ++i)
            {
                BodyID id = contacts[i];
                bodies.RemoveBody(id);
                bodies.DestroyBody(id);
            }
            bodies.DestroyBodyWithoutID(body);
        }

        void limit_stretch(SoftBodyMotionProperties& motion)
        {
            // Jolt resolves collisions last. Opposing thigh contacts can pull neighboring vertices apart.
            constexpr auto max_stretch = 1.12f;
            constexpr auto passes = 3;
            auto& vertices = motion.GetVertices();
            for (auto pass = 0; pass < passes; ++pass)
            {
                auto changed = false;
                auto limit_edge = [&](uint first, uint second, float limit)
                {
                    auto& a = vertices[first];
                    auto& b = vertices[second];
                    auto delta = b.mPosition - a.mPosition;
                    float distance_squared = delta.LengthSq();
                    float weight = a.mInvMass + b.mInvMass;
                    if (distance_squared <= limit * limit || !weight)
                        return;

                    auto correction = delta * ((1 - limit / std::sqrt(distance_squared)) / weight);
                    a.mPosition += correction * a.mInvMass;
                    b.mPosition -= correction * b.mInvMass;
                    changed = true;
                };

                if (solver.edges.empty())
                {
                    for (const auto& edge : motion.GetSettings()->mEdgeConstraints)
                        limit_edge(edge.mVertex[0], edge.mVertex[1], edge.mRestLength * max_stretch);
                }
                else
                {
                    using namespace bending;
                    for (const auto& batch : solver.edges)
                    {
                        auto a = gather(vertices.data(), batch.vertex[0]);
                        auto b = gather(vertices.data(), batch.vertex[1]);
                        auto delta = subtract(b.xyz, a.xyz);
                        auto limits = product_of(load_values(batch.rest), splat(max_stretch));
                        auto stretched = greater(dot(delta, delta), product_of(limits, limits));
                        if (!any_lane(stretched))
                            continue;

                        alignas(32) float mask[width];
                        store_values(mask, select(stretched, splat(1), zero_lane()));
                        for (unsigned i = 0; i < width; ++i)
                        {
                            // A shared vertex inside a packet can only be a repeated padding lane.
                            if (i && batch.vertex[0][i] == batch.vertex[0][i - 1])
                                break;

                            if (mask[i] != 0)
                                limit_edge(batch.vertex[0][i], batch.vertex[1][i], batch.rest[i] * max_stretch);
                        }
                    }
                }

                if (!changed)
                    break;
            }
        }

        void place_contact(int i, Vec3Arg start, Vec3Arg end)
        {
            Quat rotation = Quat::sFromTo(Vec3::sAxisY(), (end - start).NormalizedOr(Vec3::sAxisY()));
            world->physics.GetBodyInterfaceNoLock().SetPositionAndRotationWhenChanged(contacts[i], (start + end) * 0.5f, rotation, EActivation::DontActivate);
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
                solver.advance(motion, static_cast<float>(max_step), *body, world->physics);
                limit_stretch(motion);
            }
            for (auto& vertex : motion.GetVertices())
                vertex.mVelocity = Vec3::sZero();
        }

        void advance(const surface_pose& pose, double delta, Float3* output)
        {
            auto& physics = world->physics;
            constexpr auto gravity = 9.81f;
            constexpr auto fabric_response = .55f;
            Vec3 acceleration = Vec3(pose.wind) * (fabric_response * gravity);
            if (!acceleration.IsNearZero())
            {
                last_wind_acceleration = acceleration;
                calm_seconds = 0;
            }
            else if (initial) { calm_seconds = recovery_seconds; }
            else if (calm_seconds < recovery_seconds)
            {
                calm_seconds += static_cast<float>(delta);
                if (calm_seconds < wind_fade_seconds)
                {
                    float t = calm_seconds / wind_fade_seconds;
                    acceleration = last_wind_acceleration * (1 - t * t * (3 - 2 * t));
                }
            }

            physics.SetGravity(Vec3(0, -gravity, 0) + acceleration);
            auto& motion = *static_cast<SoftBodyMotionProperties*>(body->GetMotionProperties());
            motion.SetLinearDamping(calm_seconds > 0 && calm_seconds < recovery_seconds ? recovery_damping : fabric_damping);
            Mat44 target = Mat44::sRotationTranslation(Quat(pose.rotation), Vec3(pose.translation));
            constexpr auto fabric_response_time = .032f;
            float blend = initial ? 1.f : 1.f - std::exp(-static_cast<float>(delta) / fabric_response_time);
            if (initial)
            {
                motion.SkinVertices(Mat44::sIdentity(), &target, 1, true, world->scratch);
                drape(motion, pose);
                initial = false;
            }

            // Finish contact evaluation at the animated pose, including at non-divisor frame rates.
            auto steps = static_cast<int>(std::ceil(static_cast<float>(delta / max_step)));
            float duration = steps > 0 ? static_cast<float>(delta / steps) : 0;
            const auto target_rotation = target.GetQuaternion();
            const auto* radial = radial_stiffness > 0 ? radial_directions.data() : nullptr;
            const float impulse = duration * radial_stiffness;
            const Vec3 stage_normal(pose.stage_normal);
            const bool has_stage = !stage_normal.IsNearZero();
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
                Quat rotation = Quat(previous.rotation).SLERP(target_rotation, fraction);
                Mat44 anchor = Mat44::sRotationTranslation(rotation, interpolate(Vec3(previous.translation), target.GetTranslation(), fraction));
                bending::anchor_vertices(motion, anchor, radial, impulse);

                solver.advance(motion, duration, *body, physics);
                if (has_stage)
                    stage_contact(motion.GetVertices(), Vec3(pose.stage_point), stage_normal);
            }
            if (delta > 0)
                previous = pose;

            if (steps)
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
                        position = interpolate(Vec3(output[i]), position, blend);
                }
                position.StoreFloat3(output + i);
                minimum = Vec3::sMin(minimum, position);
                maximum = Vec3::sMax(maximum, position);
            }
            lower = minimum;
            upper = maximum;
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

struct triangle_bounds
{
    struct box
    {
        Vec3 lower, upper;

        float distance_squared(Vec3Arg point) const
        {
            Vec3 nearest = Vec3::sMax(lower, Vec3::sMin(point, upper));
            return (nearest - point).LengthSq();
        }
    };

    struct range
    {
        box bounds;
        int end, next;
    };

    static constexpr int leaf_size = 16;
    std::vector<box> faces;
    std::vector<range> ranges;

    // Preorder keeps the original face order. A rejected range jumps past both children.
    box build(int first, int end)
    {
        int index = static_cast<int>(ranges.size());
        ranges.emplace_back();
        box bounds;
        if (end - first <= leaf_size)
        {
            bounds = faces[first];
            for (int i = first + 1; i < end; ++i)
            {
                bounds.lower = Vec3::sMin(bounds.lower, faces[i].lower);
                bounds.upper = Vec3::sMax(bounds.upper, faces[i].upper);
            }
        }
        else
        {
            int middle = first + (end - first) / 2;
            box left = build(first, middle);
            box right = build(middle, end);
            bounds = {Vec3::sMin(left.lower, right.lower), Vec3::sMax(left.upper, right.upper)};
        }

        ranges[index] = {bounds, end, static_cast<int>(ranges.size())};

        return bounds;
    }

    explicit triangle_bounds(const surface_pattern& pattern)
    {
        // Keep the original nearest-face and seam tie order, including roundoff at shared edges.
        constexpr auto margin = 1e-5f;
        faces.reserve(pattern.index_count / 3);
        for (auto i = 0; i < pattern.index_count; i += 3)
        {
            const auto* face = pattern.indices + i;
            Vec3 a(pattern.particles[face[0]].rest);
            Vec3 b(pattern.particles[face[1]].rest);
            Vec3 c(pattern.particles[face[2]].rest);
            faces.push_back({Vec3::sMin(Vec3::sMin(a, b), c) - Vec3::sReplicate(margin), Vec3::sMax(Vec3::sMax(a, b), c) + Vec3::sReplicate(margin)});
        }

        if (faces.size() > leaf_size)
        {
            ranges.reserve(4 * faces.size() / leaf_size);
            build(0, static_cast<int>(faces.size()));
        }
    }
};

static inline int aa_cloth_bind(garment_simulation* garment, const surface_pattern* pattern, const draw_stream* stream, const triangle_bounds& bounds)
{
    surface_draw& draw = garment->draws.emplace_back();
    draw.stride = stream->stride;
    draw.units = stream->units;
    draw.vertices.reserve(stream->count);
    const int face_count = pattern->index_count / 3;
    const int initial_end = bounds.ranges.empty() ? face_count : 0;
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
            int cursor = 0;
            int end = initial_end;
            for (int j = 0; j < face_count;)
            {
                if (j == end)
                {
                    const auto& range = bounds.ranges[cursor++];
                    if (range.bounds.distance_squared(point) > closest)
                    {
                        cursor = range.next;
                        end = range.end;
                        j = end;
                        continue;
                    }

                    if (cursor != range.next)
                        continue;

                    end = range.end;
                }

                int face_index = j++;
                if (bounds.faces[face_index].distance_squared(point) > closest)
                    continue;

                const uint* face = pattern->indices + face_index * 3;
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
                binding.a = face[0];
                binding.b = face[1];
                binding.c = face[2];
                binding.weights = Vec3(u, v, w);
                binding.offset = -residual;
                if (distance < 1e-12f)
                    break;
            }
            if (binding.a != UINT32_MAX)
            {
                Vec3 origin(pattern->particles[binding.a].rest);
                Mat44 inverse = frame(Vec3(pattern->particles[binding.b].rest) - origin, Vec3(pattern->particles[binding.c].rest) - origin).Transposed3x3();
                binding.offset = inverse * binding.offset;
                binding.normal = inverse * binding.normal;
                binding.tangent = inverse * binding.tangent;
            }
        }

        // An unmapped vertex has two unused face indices for its fixed packed directions.
        if (binding.a == UINT32_MAX)
        {
            binding.weights = Vec3(vertex.influence, 0, 0);
            if (draw.stride > 0)
                binding.b = pack(binding.normal);
            if (draw.stride == 8)
                binding.c = pack(binding.tangent, binding.sign);
        }
        draw.vertices.push_back(binding);
    }

    return static_cast<int>(garment->draws.size() - 1);
}

static inline void aa_cloth_deform(garment_simulation* garment, int index, const Float3* positions, Float3* output)
{
    const surface_draw& draw = garment->draws[index];
    auto* directions = reinterpret_cast<uint*>(output + draw.vertices.size());
    const mapping* previous = nullptr;
    Mat44 rotation;
    for (const mapping& binding : draw.vertices)
    {
        if (binding.a == UINT32_MAX)
        {
            binding.offset.StoreFloat3(output++);
            if (draw.stride > 0)
                *directions++ = binding.b;
            if (draw.stride == 8)
                *directions++ = binding.c;
            continue;
        }

        Vec3 a(positions[binding.a]);
        Vec3 b(positions[binding.b]);
        Vec3 c(positions[binding.c]);
        if (!previous || previous->a != binding.a || previous->b != binding.b || previous->c != binding.c)
        {
            rotation = frame(b - a, c - a);
            previous = &binding;
        }

        auto point = (a * binding.weights.GetX() + b * binding.weights.GetY() + c * binding.weights.GetZ() + rotation * binding.offset) / draw.units;
        point.StoreFloat3(output++);
        if (draw.stride > 0)
            *directions++ = pack(rotation * binding.normal);
        if (draw.stride == 8)
            *directions++ = pack(rotation * binding.tangent, binding.sign);
    }
}
