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
    constexpr auto seated_travel = .04f;
    constexpr auto free_travel = 2.f;
    constexpr auto stride_stiffness = .9f;

    Vec3 interpolate(Vec3Arg start, Vec3Arg end, float fraction)
    {
        return start + (end - start) * fraction;
    }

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

    struct stage_face
    {
        Vec3 a, b, c, normal;

        bool covers(Vec3Arg point, float margin) const
        {
            uint feature;
            Vec3 closest = ClosestPoint::GetClosestPointOnTriangle(a - point, b - point, c - point, feature);

            return closest.LengthSq() <= Square(margin);
        }
    };

    struct stage_capsule
    {
        Vec3 start, axis, projection;
        float radius;
    };

    struct surface_pose
    {
        Float3 translation;
        Float4 rotation;
        capsule contacts[collider_count];
        Float3 wind {};
        const stage_face* stage = nullptr;
        size_t stage_count = 0;
        const std::vector<stage_capsule>* capsules = nullptr;

        surface_pose between(const surface_pose& from, float weight) const
        {
            // Stage storage belongs to the current submission only.
            surface_pose pose = *this;
            interpolate(Vec3(from.translation), Vec3(translation), weight).StoreFloat3(&pose.translation);
            Quat(from.rotation).SLERP(Quat(rotation), weight).StoreFloat4(&pose.rotation);
            for (auto i = 0; i < collider_count; ++i)
            {
                interpolate(Vec3(from.contacts[i].start), Vec3(contacts[i].start), weight).StoreFloat3(&pose.contacts[i].start);
                interpolate(Vec3(from.contacts[i].end), Vec3(contacts[i].end), weight).StoreFloat3(&pose.contacts[i].end);
            }

            return pose;
        }
    };

    enum class surface_drape : int32_t
    {
        normal = 0,
        seated = 3,
        pivot = 4,
        hanging = 5,
        stride = 6
    };

    struct surface_pattern
    {
        const surface_particle* particles;
        const uint32* indices;
        int count;
        int index_count;
        bool waist_only = false;
        surface_drape drape = surface_drape::normal;
        surface_settings* prepared = nullptr;
    };

    template <uint Buckets>
    struct layers final : BroadPhaseLayerInterface, ObjectVsBroadPhaseLayerFilter, ObjectLayerPairFilter
    {
        uint GetNumBroadPhaseLayers() const override
        {
            return Buckets;
        }

        BroadPhaseLayer GetBroadPhaseLayer(ObjectLayer layer) const override
        {
            return BroadPhaseLayer(static_cast<uint8>(layer % Buckets));
        }

        #if defined(JPH_EXTERNAL_PROFILE) || defined(JPH_PROFILE_ENABLED)
        const char* GetBroadPhaseLayerName(BroadPhaseLayer) const override
        {
            return Buckets == 1 ? "Garment" : "Secondary";
        }
        #endif

        bool ShouldCollide(ObjectLayer layer, BroadPhaseLayer bucket) const override
        {
            return GetBroadPhaseLayer(layer) == bucket;
        }

        bool ShouldCollide(ObjectLayer cloth, ObjectLayer collider) const override
        {
            return cloth == collider;
        }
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

    float panel_depth(const surface_pattern& pattern)
    {
        if (pattern.waist_only)
            return 0;

        float depth = 0;
        for (auto i = 0; i < pattern.count; ++i)
            depth = std::max(depth, -pattern.particles[i].rest.y);

        return depth;
    }

    JPH::Ref<surface_settings> build_surface(const surface_pattern& pattern, bool preview_seat)
    {
        JPH::Ref<surface_settings> surface = new surface_settings();
        surface->mVertices.reserve(pattern.count);
        surface->mSkinnedConstraints.reserve(pattern.count);
        surface->mFaces.reserve(pattern.index_count / 3);
        surface->mInvBindMatrices.emplace_back(0, Mat44::sIdentity());
        // Use the folded pose as the travel reference while seated. Free cloth can fold back through twice its seam distance.
        float travel_scale = preview_seat ? seated_travel : free_travel;
        for (auto i = 0; i < pattern.count; ++i)
        {
            const surface_particle& particle = pattern.particles[i];
            surface->mVertices.emplace_back(particle.rest, Float3(0, 0, 0), 0);
            float travel = travel_scale * particle.freedom;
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

        return surface;
    }

    surface_settings::VertexAttributes material(bool folded, float blend)
    {
        // The short, folded panels have no free skirt chains and otherwise behave like a rigid shell.
        constexpr auto folded_stretch = .012f;
        constexpr auto folded_shear = .04f;
        constexpr auto folded_bend = 600.f;
        surface_settings::VertexAttributes fabric(stretch_compliance, shear_compliance, bend_compliance);
        if (folded)
        {
            fabric = surface_settings::VertexAttributes(folded_stretch, folded_shear, folded_bend);
        }
        else if (blend > 0)
        {
            // DEVIATION: original long panels stretched and buckled on sharp turns. Resist bending more than stretching.
            constexpr auto stiffness_blend = .33f;
            constexpr auto bend_blend = .85f;
            constexpr auto stiff_stretch = .000003f;
            constexpr auto stiff_shear = .00004f;
            constexpr auto stiff_bend = 12.f;
            float exponent = blend * stiffness_blend;
            fabric = surface_settings::VertexAttributes(stretch_compliance * std::pow(stiff_stretch / stretch_compliance, exponent), shear_compliance * std::pow(stiff_shear / shear_compliance, exponent), bend_compliance * std::pow(stiff_bend / bend_compliance, blend * bend_blend));
        }

        return fabric;
    }

    float bend_scale(Vec3Arg start, Vec3Arg end, Vec3Arg left, Vec3Arg right)
    {
        // A sliver has a much larger angular gradient than a broad fold.
        constexpr auto reference_altitude = 0.025f;
        Vec3 axis = (end - start).Normalized();
        float first = axis.Cross(left - start).LengthSq();
        float second = axis.Cross(right - start).LengthSq();
        float ratio = Square(reference_altitude) / std::max(1e-9f, std::min(first, second));

        return std::max(1.0f, ratio * ratio);
    }

    void constrain_surface(surface_settings& surface, const surface_pattern& pattern, float blend)
    {
        auto fabric = material(pattern.waist_only, blend);
        surface.CreateConstraints(&fabric, 1, surface_settings::EBendType::Dihedral);
        const auto* rest = pattern.particles;
        for (auto& bend : surface.mDihedralBendConstraints)
        {
            const uint* ids = bend.mVertex;
            bend.mCompliance *= bend_scale(Vec3(rest[ids[0]].rest), Vec3(rest[ids[1]].rest), Vec3(rest[ids[2]].rest), Vec3(rest[ids[3]].rest));
        }

        surface.Optimize();
    }

    float panel_blend(float depth)
    {
        constexpr auto short_depth = .34f;
        constexpr auto long_depth = .66f;

        return std::clamp((depth - short_depth) / (long_depth - short_depth), 0.f, 1.f);
    }

    JPH::Ref<surface_settings> free_surface(const surface_pattern& pattern, float blend)
    {
        auto settings = build_surface(pattern, false);
        // A high knee can trap a soft pleat between the thighs. Keep the short panel's collisions and stiffen only its constraints.
        const bool stride = pattern.drape == surface_drape::stride && !pattern.waist_only && blend == 0;
        constrain_surface(*settings, pattern, stride ? stride_stiffness : blend);

        return settings;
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

    #include "fabric_contacts.inl"

    struct seat_contact
    {
        struct grip
        {
            uint index;
            Vec3 anchor;
        };

        Vec3 center, forward, across, hip, thigh;
        float half_width, half_depth;
        std::vector<grip> grips;

        explicit seat_contact(const surface_pose& pose)
        {
            const auto& left = pose.contacts[0];
            const auto& right = pose.contacts[contacts_per_leg];
            Vec3 thighs = (Vec3(left.start) + Vec3(right.start)) * .5f;
            thigh = ((Vec3(left.end) + Vec3(right.end)) * .5f - thighs) / (thigh_end - thigh_start);
            hip = thighs - thigh * thigh_start;
            float length = thigh.Length();
            across = Vec3::sAxisY().Cross(thigh).NormalizedOr(Vec3::sAxisX());
            forward = across.Cross(Vec3::sAxisY());
            constexpr auto seat_drop = .27f;
            constexpr auto depth_ratio = .65f;
            constexpr auto side_margin = .34f;
            const auto& pelvis = pose.contacts[collider_count - 1];
            constexpr auto cloth_clearance = .005f;
            float pelvis_floor = std::min(pelvis.start.y - pelvis.start_radius, pelvis.end.y - pelvis.end_radius);
            float thigh_floor = std::min(left.start.y - left.start_radius, right.start.y - right.start_radius);
            center = hip;
            center.SetY(std::min(hip.GetY() - seat_drop * length, std::min(pelvis_floor, thigh_floor) - cloth_clearance));
            half_width = std::abs((Vec3(left.start) - Vec3(right.start)).Dot(across)) * .5f + length * side_margin;
            half_depth = length * depth_ratio;
        }

        static constexpr auto min_up = .8f;
        static constexpr auto tolerance = .055f;

        void place_above(JPH::Array<bending::particle>& vertices, const surface_pose& pose) const
        {
            // A direct cut into a seated pose has no preceding motion to determine the
            // contact side. Start the lap above the top, even for thin double-sided seats.
            constexpr auto edge_margin = .018f;
            for (size_t i = 0; i < pose.stage_count; ++i)
            {
                const auto& face = pose.stage[i];
                if (std::abs(face.normal.GetY()) < min_up || std::abs((face.a - center).Dot(face.normal)) > tolerance)
                    continue;

                for (auto& vertex : vertices)
                {
                    Vec3 point = vertex.mPosition;
                    if (!vertex.mInvMass || point.GetY() > center.GetY() + tolerance)
                        continue;

                    float offset = (face.a - point).Dot(face.normal) / face.normal.GetY();
                    if (offset < -fabric_contacts::thickness)
                        continue;

                    point += Vec3::sAxisY() * offset;
                    if (face.covers(point, edge_margin))
                        vertex.mPosition = point + Vec3::sAxisY() * fabric_contacts::thickness;
                }
            }
        }

        bool on_stage(const surface_pose& pose)
        {
            // A pose may start already sitting. Seed the two panels on the correct sides
            // of the legs only when a real surface is under the pelvis.
            constexpr auto max_slope = .45f;
            if (std::abs(thigh.GetY()) > max_slope * thigh.Length())
                return false;

            float closest = tolerance;
            float height = center.GetY();
            for (size_t i = 0; i < pose.stage_count; ++i)
            {
                const auto& face = pose.stage[i];
                if (std::abs(face.normal.GetY()) < min_up)
                    continue;

                float offset = (face.a - center).Dot(face.normal) / face.normal.GetY();
                if (std::abs(offset) >= closest)
                    continue;

                Vec3 point = center + Vec3::sAxisY() * offset;
                if (!face.covers(point, 1e-4f))
                    continue;

                closest = std::abs(offset);
                height = point.GetY();
            }

            if (closest >= tolerance)
                return false;

            center.SetY(height + fabric_contacts::thickness);
            // Find the end of the actual seat under the thighs before turning the hem down.
            constexpr auto samples = 24;
            float step = thigh.Length() / samples;
            for (auto i = 1; i <= samples; ++i)
            {
                Vec3 probe = center + forward * (i * step);
                auto supported = false;
                for (size_t j = 0; j < pose.stage_count; ++j)
                {
                    const auto& face = pose.stage[j];
                    if (std::abs(face.normal.GetY()) < min_up)
                        continue;

                    float offset = (face.a - probe).Dot(face.normal) / face.normal.GetY();
                    if (std::abs(offset) < tolerance && face.covers(probe + Vec3::sAxisY() * offset, 1e-4f))
                    {
                        supported = true;
                        break;
                    }
                }

                if (!supported)
                {
                    half_depth = (i + 2) * step;
                    break;
                }
            }

            return true;
        }

        static float rounded_fold(float offset, float radius)
        {
            if (std::abs(offset) >= radius)
                return std::max(0.f, offset);

            return Square(offset + radius) / (4.f * radius);
        }

        void drape(surface_settings& settings, const surface_pose& pose) const
        {
            Mat44 anchor = Mat44::sRotationTranslation(Quat(pose.rotation), Vec3(pose.translation));
            Mat44 inverse = anchor.InversedRotationTranslation();
            auto& vertices = settings.mVertices;
            constexpr auto waist_limit = .08f;
            constexpr auto transition = .25f;
            constexpr auto knee_clearance = .23f;
            constexpr auto lap_clearance = .30f;
            constexpr auto rear_reach = .34f;
            constexpr auto taper_start = .45f;
            constexpr auto taper = .32f;
            constexpr auto side_drop_start = .72f;
            constexpr auto side_drop = .175f;
            constexpr auto waist_offset = .06f;
            constexpr auto center_slope = .05f;
            constexpr auto skirt_ease = 1.35f;
            constexpr auto waist_radius = .27f;
            constexpr auto flare = .29f;
            constexpr auto pleat_depth = .65f;
            constexpr auto seat_loft = .045f;
            float fitted_radius = (pose.contacts[0].start_radius + pose.contacts[contacts_per_leg].start_radius) * (.5f * skirt_ease);
            float length = thigh.Length();
            float knee_rounding = .34f * length;
            float hip_rounding = .28f * length;
            float rim_rounding = .14f * length;
            float contact_transition = .12f * length;
            float rear_depth = rear_reach * length;
            float seat_height = center.GetY() - hip.GetY();
            float inverse_length = 1.f / length;

            constexpr auto shin = 2;
            const auto& left = pose.contacts[shin];
            const auto& right = pose.contacts[contacts_per_leg + shin];
            Vec3 shins = (Vec3(left.end) - Vec3(left.start)) + (Vec3(right.end) - Vec3(right.start));
            float slope = std::max(0.f, forward.Dot(shins.NormalizedOr(-Vec3::sAxisY())));

            // Start the two panels on opposite sides of the thighs before gravity takes over.
            for (auto& vertex : vertices)
            {
                if (!vertex.mInvMass)
                    continue;

                Vec3 local(vertex.mPosition);
                float distance = -local.GetY();

                // Map the angular position around the skirt separately from the depth of each pleat.
                Vec3 radial(local.GetX(), 0, local.GetZ() + length * waist_offset + distance * center_slope);
                float radius = std::max(1e-6f, radial.Length());
                float around = radial.GetZ() / radius;
                float front = .5f * (around + 1.f);
                front = front * front * (3.f - 2.f * front);

                float drop = rounded_fold(distance - length, knee_rounding);
                float along = (distance - drop) * inverse_length;
                float lift = (lap_clearance + (knee_clearance - lap_clearance) * along) * length;
                float reach = knee_clearance * (.5f + .5f * along) * length + slope * drop;
                Vec3 lap = hip + thigh * along + forward * reach + Vec3::sAxisY() * (lift - drop);

                float height = rear_depth - distance;
                float under = rounded_fold(seat_height - height, hip_rounding) - rounded_fold(seat_height - height - rear_depth - half_depth, rim_rounding);
                Vec3 back = hip + forward * (under - rear_depth) + Vec3::sAxisY() * (height + under);

                float skirt_depth = std::max(0.f, distance * inverse_length - taper_start);
                float side = 1.f - around * around;
                side *= side;
                float relief = radius - (waist_radius * length + flare * distance);
                float compressed = radius - fitted_radius * (1.f + distance * inverse_length);
                float width = local.GetX() * (1.f - (1.f - front) * relief / radius) / (1.f + taper * skirt_depth);
                lap += (Vec3::sAxisY() * (1.f - along) + forward * along) * (relief * pleat_depth);
                float support = std::clamp(std::min(under, rear_depth + half_depth - under) / contact_transition, 0.f, 1.f);
                back -= forward * ((under < rear_depth ? relief : compressed) * (1.f - support)) + Vec3::sAxisY() * ((compressed - seat_loft * length) * support);

                float fall = side * std::max(0.f, distance - side_drop_start * length) * side_drop;
                Vec3 wrapped = interpolate(back, lap, front) + across * width - Vec3::sAxisY() * fall;
                float weight = std::clamp((distance * inverse_length - waist_limit) / transition, 0.f, 1.f);
                interpolate(local, inverse * wrapped, weight).StoreFloat3(&vertex.mPosition);
            }
        }

        static bool presses(Vec3Arg point, const capsule& shape)
        {
            constexpr auto compression = .034f;
            Vec3 axis = Vec3(shape.end) - Vec3(shape.start);
            Vec3 delta = point - Vec3(shape.start);
            float along = std::clamp(delta.Dot(axis) / std::max(1e-9f, axis.LengthSq()), 0.f, 1.f);
            float radius = shape.start_radius + along * (shape.end_radius - shape.start_radius);
            return (delta - axis * along).LengthSq() <= Square(radius + compression);
        }

        static bool loaded(Vec3Arg point, const surface_pose& pose)
        {
            return presses(point, pose.contacts[collider_count - 1]) || presses(point, pose.contacts[0]) || presses(point, pose.contacts[contacts_per_leg]);
        }

        bool supports(Vec3Arg point) const
        {
            Vec3 relative = point - center;
            return std::abs(relative.Dot(across)) < half_width && std::abs(relative.Dot(forward)) < half_depth;
        }

        void engage(const JPH::Array<bending::particle>& vertices, const surface_pose& pose)
        {
            // Capture static friction at contact, before the leg colliders push the underside out.
            constexpr auto contact_band = .035f;
            grips.clear();
            for (uint i = 0; i < vertices.size(); ++i)
            {
                const auto& vertex = vertices[i];
                Vec3 point = vertex.mPosition;
                if (!vertex.mInvMass || std::abs(point.GetY() - center.GetY()) > contact_band || !supports(point))
                    continue;

                point.SetY(center.GetY());
                if (loaded(point, pose))
                    grips.push_back({i, point});
            }
        }

        void resolve(JPH::Array<bending::particle>& vertices) const
        {
            for (auto& vertex : vertices)
            {
                if (!vertex.mInvMass || vertex.mPosition.GetY() >= center.GetY())
                    continue;

                Vec3 relative = vertex.mPosition - center;
                float x = relative.Dot(across);
                float z = relative.Dot(forward);
                float side = half_width - std::abs(x);
                float edge = half_depth - std::abs(z);
                if (side <= 0 || edge <= 0)
                    continue;

                // Fabric already over a rim slides down the side instead of snapping back onto the top.
                float depth = -relative.GetY();
                Vec3 normal = Vec3::sAxisY();
                if (side < depth && side < edge)
                {
                    normal = x < 0 ? -across : across;
                    depth = side;
                }
                else if (edge < depth)
                {
                    normal = z < 0 ? -forward : forward;
                    depth = edge;
                }

                fabric_contacts::resolve_surface(vertex, normal, depth);
            }

            for (const auto& grip : grips)
            {
                auto& vertex = vertices[grip.index];
                vertex.mPosition = grip.anchor;
                vertex.mVelocity = Vec3::sZero();
            }
        }
    };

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
        Vec3 previous_lower = Vec3::sZero();
        Vec3 previous_upper = Vec3::sZero();
        std::optional<surface_world> world;
        bending::surface_step solver;
        Body* body;
        std::array<BodyID, collider_count> contacts;
        surface_pose previous;
        int render_count;
        bool initial = true;
        bool folded;
        bool pivoting;
        surface_drape fit;
        std::optional<seat_contact> seat;
        fabric_contacts fabric;
        JPH::Ref<surface_settings> staged;
        float radial_stiffness;
        std::vector<Float3> radial_directions;
        std::vector<int> hem_vertices;
        static constexpr auto fabric_radius = .008f;
        // DEVIATION: original particle clearance also applied to long panels. Allow for edges spanning a bent knee between samples.
        static constexpr auto contact_band = 2 * fabric_radius;

        garment_simulation(const surface_pattern& pattern, const surface_pose& pose) : previous(pose), render_count(pattern.count), folded(pattern.waist_only), fabric(pattern)
        {
            configure(pattern, pose);
        }

        void configure(const surface_pattern& pattern, const surface_pose& pose)
        {
            fit = pattern.drape;
            constexpr auto dress_stiffness = 42.f;
            auto supported = false;
            if (pose.stage_count || fit == surface_drape::seated)
            {
                seat.emplace(pose);
                supported = seat->on_stage(pose);
                if (!supported && fit != surface_drape::seated)
                    seat.reset();
            }

            const float depth = seat && !supported ? 0.f : panel_depth(pattern);
            const float blend = panel_blend(depth);
            radial_stiffness = dress_stiffness * blend;
            pivoting = fit == surface_drape::pivot && !pattern.waist_only && !seat && blend == 0;
            if (fit != surface_drape::normal && !seat && !folded && blend == 0)
            {
                constexpr auto hem_start = .8f;
                const float cutoff = -depth * hem_start;
                for (auto i = 0; i < pattern.count; ++i)
                {
                    if (pattern.particles[i].freedom > 0 && fabric.rest[i].GetY() < cutoff)
                        hem_vertices.push_back(i);
                }
            }

            if (blend > 0)
            {
                radial_directions.resize(pattern.count);
                for (auto i = 0; i < pattern.count; ++i)
                {
                    const auto& rest = pattern.particles[i].rest;
                    Vec3(rest.x, 0, rest.z).NormalizedOr(Vec3::sZero()).StoreFloat3(&radial_directions[i]);
                }
            }

            JPH::Ref<surface_settings> settings;
            if (seat)
            {
                // Stage contact changes the rest pose before constraints are generated.
                settings = build_surface(pattern, fit == surface_drape::seated && !supported);
                seat->drape(*settings, pose);
                constrain_surface(*settings, pattern, supported ? 0.f : blend);
                if (supported)
                {
                    staged = settings;
                    seat.reset();
                }
            }
            else if (pattern.prepared)
            {
                settings = pattern.prepared;
            }
            else
            {
                settings = free_surface(pattern, blend);
            }

            create_bodies(settings, pose);
            prepare(solver, *static_cast<SoftBodyMotionProperties*>(body->GetMotionProperties()));
        }

        const surface_settings& topology() const
        {
            return *static_cast<const SoftBodyMotionProperties*>(body->GetMotionProperties())->GetSettings();
        }

        void set_stride(bool running)
        {
            // Keep the moving particles and change only the material in the active solver packets.
            using namespace simd;
            static const auto stride = material(false, stride_stiffness);
            static const auto normal = material(false, 0);
            const auto& next = running ? stride : normal;
            const auto& prior = running ? normal : stride;
            for (auto& edge : solver.edges)
            {
                lane stretch = equal(load_values(edge.compliance), splat(prior.mCompliance));
                store_values(edge.compliance, select(stretch, splat(next.mCompliance), splat(next.mShearCompliance)));
            }

            const auto& rest = fabric.rest;
            for (auto& bend : solver.packets)
            {
                for (unsigned i = 0; i < width; ++i)
                    bend.compliance[i] = next.mBendCompliance * bend_scale(rest[bend.vertex[0][i]], rest[bend.vertex[1][i]], rest[bend.vertex[2][i]], rest[bend.vertex[3][i]]);
            }
        }

        void redrape(surface_drape next, const surface_pose& pose)
        {
            if (!seat && !staged && next != surface_drape::seated)
            {
                const bool short_panel = !folded && radial_stiffness == 0;
                const bool stride_changed = short_panel && (fit == surface_drape::stride) != (next == surface_drape::stride);
                if (!stride_changed || !solver.packets.empty())
                {
                    if (stride_changed)
                        set_stride(next == surface_drape::stride);

                    pivoting = short_panel && next == surface_drape::pivot;
                    fit = next;

                    return;
                }
            }

            // Recover the reduced pattern from the bound sheet. The renderer and contact tree keep the same indices.
            const auto& mesh = topology();
            std::vector<surface_particle> particles(render_count);
            const float travel = seat ? seated_travel : free_travel;
            for (const auto& skin : mesh.mSkinnedConstraints)
            {
                auto& particle = particles[skin.mVertex];
                fabric.rest[skin.mVertex].StoreFloat3(&particle.rest);
                particle.freedom = skin.mMaxDistance / travel;
            }

            std::vector<uint32> indices;
            indices.reserve(mesh.mFaces.size() * 3);
            for (const auto& face : mesh.mFaces)
                indices.insert(indices.end(), face.mVertex, face.mVertex + 3);

            restart(pose);
            seat.reset();
            staged = nullptr;
            solver = {};
            hem_vertices.clear();
            configure({particles.data(), indices.data(), render_count, static_cast<int>(indices.size()), folded, next}, pose);
        }

        void restart(const surface_pose& pose)
        {
            destroy_bodies();
            previous = pose;
            initial = true;
            last_wind_acceleration = Vec3::sZero();
            calm_seconds = recovery_seconds;
        }

        void recreate(const surface_pose& pose)
        {
            RefConst<surface_settings> settings = &topology();
            restart(pose);
            create_bodies(settings, pose);
            if (seat)
                seat.emplace(pose);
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
            settings.mVertexRadius = radial_stiffness > 0 && !staged ? contact_band : fabric_radius;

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

        void drape_floor(SoftBodyMotionProperties& motion, const surface_pose& pose)
        {
            // DEVIATION: a low starting pose can put the hem below the floor before the first collision query.
            constexpr auto level_normal = .999f;
            const Vec3 waist(pose.translation);
            const float ankle = std::min(pose.contacts[contacts_per_leg - 1].start.y, pose.contacts[2 * contacts_per_leg - 1].start.y);
            for (size_t i = 0; i < pose.stage_count; ++i)
            {
                const auto& face = pose.stage[i];
                if (std::abs(face.normal.GetY()) < level_normal || face.a.GetY() > ankle || face.a.GetY() >= waist.GetY())
                    continue;

                for (auto& vertex : motion.GetVertices())
                {
                    Vec3 point = vertex.mPosition;
                    float rise = (face.a - point).Dot(face.normal) / face.normal.GetY() + fabric_contacts::thickness;
                    if (!vertex.mInvMass || rise <= 0)
                        continue;

                    Vec3 axis = point - waist;
                    axis.SetY(0);
                    Vec3 spread = point + Vec3::sAxisY() * rise + axis.NormalizedOr(Vec3::sZero()) * rise;
                    if (face.covers(spread, fabric_contacts::thickness * 2))
                        vertex.mPosition = spread;
                }
            }
        }

        void drape(SoftBodyMotionProperties& motion, const surface_pose& pose)
        {
            // DEVIATION: the original sweep rotated the whole leg around the hip. Start both segments inside long dresses so a bent knee cannot trap the panel.
            constexpr auto shin_start = 2;
            constexpr auto shin_end = 3;
            const bool long_panel = radial_stiffness > 0;
            Vec3 down = Quat(pose.rotation) * -Vec3::sAxisY();
            if (long_panel)
            {
                // DEVIATION: rotating the hem with the pelvis left dresses raised even at rest. Hang the lower panel vertically.
                constexpr auto hip_depth = .28f;
                Quat level = Quat::sFromTo(down, -Vec3::sAxisY());
                Vec3 hip(pose.translation);
                for (auto& vertex : motion.GetVertices())
                {
                    if (!vertex.mInvMass)
                        continue;

                    Vec3 offset = vertex.mPosition - hip;
                    float depth = offset.Dot(down);
                    vertex.mPosition = interpolate(vertex.mPosition, hip + level * offset, std::clamp(depth / hip_depth, 0.f, 1.f));
                }
                down = -Vec3::sAxisY();
            }

            Quat thighs[2], shins[2];
            Vec3 hips[2];
            constexpr auto minimum_bend = .5f;
            constexpr auto minimum_panel_bend = .22f;
            constexpr auto thigh_step = .07f;
            constexpr auto full_leg_step = .018f;
            float bend = 0;
            for (auto leg = 0; leg < 2; ++leg)
            {
                const auto* shapes = pose.contacts + leg * contacts_per_leg;
                const auto& thigh = shapes[0];
                Vec3 axis = Vec3(thigh.end) - Vec3(thigh.start);
                hips[leg] = Vec3(thigh.start) - axis * (thigh_start / (thigh_end - thigh_start));
                thighs[leg] = Quat::sFromTo(axis.NormalizedOr(down), down);
                float cosine = std::abs(thighs[leg].GetW());
                if (long_panel)
                {
                    Vec3 shin = Vec3(shapes[shin_end].end) - Vec3(shapes[shin_start].start);
                    shins[leg] = Quat::sFromTo(shin.NormalizedOr(down), down);
                    cosine = std::min(cosine, std::abs(shins[leg].GetW()));
                }

                bend = std::max(bend, 2.f * std::acos(std::min(1.f, cosine)));
            }
            if (bend < (long_panel ? minimum_panel_bend : minimum_bend))
                return;

            const auto& pelvis = pose.contacts[collider_count - 1];
            place_contact(collider_count - 1, Vec3(pelvis.start), Vec3(pelvis.end));
            constexpr auto sweep_interval = 4;
            auto steps = static_cast<int>(std::ceil(bend / (long_panel ? full_leg_step : thigh_step)));
            for (auto step = 1; step <= steps; ++step)
            {
                float fraction = static_cast<float>(step) / steps;
                for (auto leg = 0; leg < 2; ++leg)
                {
                    Quat turn = thighs[leg].SLERP(Quat::sIdentity(), fraction);
                    int first = leg * contacts_per_leg;
                    Vec3 pivot = hips[leg];
                    Vec3 origin = hips[leg];
                    for (auto i = 0; i < contacts_per_leg; ++i)
                    {
                        const auto& shape = pose.contacts[first + i];
                        if (long_panel && i == shin_start)
                        {
                            Vec3 knee(shape.start);
                            origin = pivot + turn * (knee - pivot);
                            pivot = knee;
                            turn = shins[leg].SLERP(Quat::sIdentity(), fraction);
                        }

                        place_contact(first + i, origin + turn * (Vec3(shape.start) - pivot), origin + turn * (Vec3(shape.end) - pivot));
                    }
                }

                if (long_panel && (step - 1) % sweep_interval == 0)
                    fabric.prepare(motion.GetVertices(), topology(), pose);

                solver.advance(motion, max_step, *body, world->physics);
                limit_stretch(motion);
                if (long_panel)
                    fabric.solve(motion.GetVertices(), pose);
            }
            for (auto& vertex : motion.GetVertices())
                vertex.mVelocity = Vec3::sZero();
        }

        void release_folds(const surface_pose& pose, SoftBodyMotionProperties& motion)
        {
            constexpr auto upright = .7f;
            constexpr auto cut_cosine = .7f;
            auto cut = false;
            for (auto leg = 0; leg < 2; ++leg)
            {
                const auto& thigh = pose.contacts[leg * contacts_per_leg];
                Vec3 axis = Vec3(thigh.start) - Vec3(thigh.end);
                if (axis.GetY() < upright * axis.Length())
                    return;

                const auto& last = previous.contacts[leg * contacts_per_leg];
                Vec3 before = Vec3(last.start) - Vec3(last.end);
                if (before.Dot(axis) < cut_cosine * before.Length() * axis.Length())
                    cut = true;
            }

            // Each sheet owns its settings. Restore the material lengths when the actor
            // stands up. Only an abrupt pose cut requires re-seeding the particles.
            for (auto i = 0; i < render_count; ++i)
                fabric.rest[i].StoreFloat3(&staged->mVertices[i].mPosition);
            staged->CalculateEdgeLengths();
            staged->CalculateBendConstraintConstants();
            staged = nullptr;
            if (radial_stiffness > 0)
                motion.SetVertexRadius(contact_band);

            solver = {};
            prepare(solver, motion);
            if (cut)
            {
                previous = pose;
                initial = true;
            }
        }

        int contact_steps(const surface_pose& pose, double delta) const
        {
            if (delta <= 0)
                return 0;

            // DEVIATION: fixed substeps let fast limbs cross the contact band. Bound extra work during abrupt pose changes.
            constexpr auto maximum_multiplier = 3;
            const auto steps = static_cast<int>(std::ceil(static_cast<float>(delta / max_step)));
            float travel_squared = 0;
            for (auto i = 0; i < collider_count; ++i)
            {
                const auto& from = previous.contacts[i];
                const auto& to = pose.contacts[i];
                travel_squared = std::max(travel_squared, (Vec3(to.start) - Vec3(from.start)).LengthSq());
                travel_squared = std::max(travel_squared, (Vec3(to.end) - Vec3(from.end)).LengthSq());
            }

            if (travel_squared <= Square(steps * contact_band))
                return steps;

            return static_cast<int>(std::ceil(std::min(std::sqrt(travel_squared) / contact_band, static_cast<float>(steps * maximum_multiplier))));
        }

        void advance(const surface_pose& pose, double delta, Float3* output, const Float3* history)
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
            else if (initial)
            {
                calm_seconds = recovery_seconds;
            }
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
            if (staged)
                release_folds(pose, motion);

            constexpr auto panel_damping = 15.f;
            fabric.long_panel = radial_stiffness > 0 && !staged;
            const float damping = fabric.long_panel ? panel_damping : fabric_damping;
            motion.SetLinearDamping(calm_seconds > 0 && calm_seconds < recovery_seconds ? recovery_damping : damping);
            Mat44 target = Mat44::sRotationTranslation(Quat(pose.rotation), Vec3(pose.translation));
            constexpr auto fabric_response_time = .032f;
            float retention = initial ? 0.f : std::exp(-static_cast<float>(delta) / fabric_response_time);
            if (initial)
            {
                motion.SkinVertices(Mat44::sIdentity(), &target, 1, true, world->scratch);
                if (seat || staged)
                {
                    if (seat)
                    {
                        seat->engage(motion.GetVertices(), pose);
                        seat->resolve(motion.GetVertices());
                    }
                    if (staged)
                        seat_contact(pose).place_above(motion.GetVertices(), pose);

                    fabric.prepare(motion.GetVertices(), topology(), pose);
                    for (auto i = 0; i < collider_count; ++i)
                        place_contact(i, Vec3(pose.contacts[i].start), Vec3(pose.contacts[i].end));

                    constexpr auto settle_steps = 16;
                    for (auto step = 0; step < settle_steps; ++step)
                    {
                        constexpr auto refresh_interval = 4;
                        if (step && step % refresh_interval == 0)
                            fabric.prepare(motion.GetVertices(), topology(), pose);

                        solver.advance(motion, max_step, *body, physics);
                        limit_stretch(motion);
                        fabric.solve(motion.GetVertices(), pose);
                        if (seat)
                            seat->resolve(motion.GetVertices());
                    }

                    for (auto& vertex : motion.GetVertices())
                        vertex.mVelocity = Vec3::sZero();
                }
                else
                {
                    drape(motion, pose);
                    drape_floor(motion, pose);
                }
                initial = false;
            }

            if (seat)
            {
                seat->engage(motion.GetVertices(), pose);
                seat->resolve(motion.GetVertices());
            }

            int steps = contact_steps(pose, delta);
            float duration = steps > 0 ? static_cast<float>(delta / steps) : 0;
            const auto target_rotation = target.GetQuaternion();
            bending::panel_motion panel;
            if ((fabric.long_panel || pivoting) && steps)
            {
                // DEVIATION: the waistband dragged through the hem on rapid pivots. Share horizontal motion and yaw, leaving pitch and roll free.
                constexpr auto translation_share = .7f;
                // Short pleats need to follow the vertical lunge and turn or the thigh can trap the hem above the hip.
                constexpr auto dress_yaw = .55f;
                constexpr auto pivot_yaw = .88f;
                panel.carry = true;
                panel.directions = fabric.long_panel ? radial_directions.data() : nullptr;
                panel.impulse = duration * radial_stiffness;
                panel.shift = (target.GetTranslation() - Vec3(previous.translation)) * (translation_share / steps);
                if (fabric.long_panel)
                    panel.shift.SetY(0);

                Quat turn = target_rotation * Quat(previous.rotation).Conjugated();
                float yaw = 2.f * std::atan2(turn.GetY() * (turn.GetW() < 0 ? -1.f : 1.f), std::abs(turn.GetW()));
                panel.twist = Quat::sRotation(Vec3::sAxisY(), yaw * (pivoting ? pivot_yaw : dress_yaw) / steps);
            }

            fabric.prepare(motion.GetVertices(), topology(), pose);
            const bool pull_hem = fit == surface_drape::hanging && !hem_vertices.empty() && calm_seconds >= recovery_seconds;
            constexpr auto contact_interval = 3;
            auto has_contact_planes = false;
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

                if (panel.directions && step > 1 && (step - 1) % contact_interval == 0)
                {
                    // Refit only when a moving fold can outrun the contact search.
                    const float speed_limit_squared = Square(fabric_contacts::search / (duration * contact_interval));
                    for (const auto& vertex : motion.GetVertices())
                    {
                        if (vertex.mVelocity.LengthSq() > speed_limit_squared)
                        {
                            fabric.prepare(motion.GetVertices(), topology(), pose);
                            break;
                        }
                    }
                }

                bending::anchor_vertices(motion, anchor, panel);

                if (pull_hem)
                {
                    // DEVIATION: the original tilted the hem with the pelvis. Pull only raised pleats toward their hanging depth before contacts.
                    constexpr auto slack = .008f;
                    constexpr auto stiffness = 1200.f;
                    constexpr float max_pull = 4.f * gravity;
                    const float waist = anchor.GetTranslation().GetY() + slack;
                    auto& vertices = motion.GetVertices();
                    for (int i : hem_vertices)
                    {
                        auto& vertex = vertices[i];
                        const float lift = vertex.mPosition.GetY() - waist - fabric.rest[i].GetY();
                        if (lift > 0)
                            vertex.mVelocity -= Vec3::sAxisY() * (duration * std::min(max_pull, stiffness * lift));
                    }
                }

                has_contact_planes = solver.advance(motion, duration, *body, physics);
                fabric.solve(motion.GetVertices(), pose);
                if (seat)
                    seat->resolve(motion.GetVertices());
            }
            if (delta > 0)
                previous = pose;

            if (steps)
                limit_stretch(motion);

            fabric.solve(motion.GetVertices(), pose);
            if (seat)
                seat->resolve(motion.GetVertices());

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

            auto& vertices = motion.GetVertices();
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

                    Vec3 lag = retention > 0 ? (Vec3(history[i]) - position) * retention : Vec3::sZero();
                    // DEVIATION: original smoothing ignored limb contacts; now cap lag in all directions. Reason: tangential lag can stretch an edge through a moving leg.
                    if (has_contact_planes)
                    {
                        const auto& plane = vertices[i].mCollisionPlane;
                        float clearance = plane.SignedDistance(vertices[i].mPosition) - contact_band;

                        if (fabric.long_panel && clearance < 0)
                        {
                            // DEVIATION: stretch limiting could push cloth back through a knee. Keep the contact correction in the simulation as well as the draw pose.
                            Vec3 correction = plane.GetNormal() * -clearance;
                            vertices[i].mPosition += correction;
                            lag = inverse.Multiply3x3(correction);
                        }
                        else if (clearance <= 0)
                        {
                            lag = Vec3::sZero();
                        }
                        else if (lag.LengthSq() > clearance * clearance)
                        {
                            lag *= clearance / lag.Length();
                        }
                    }

                    position += lag;
                }
                position.StoreFloat3(output + i);
                minimum = Vec3::sMin(minimum, position);
                maximum = Vec3::sMax(maximum, position);
            }

            previous_lower = lower;
            previous_upper = upper;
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

    static constexpr auto leaf_size = 16;
    std::vector<box> faces;
    std::vector<range> ranges;

    // Preorder keeps the original face order. A rejected range jumps past both children.
    box build(int first, int end)
    {
        auto index = static_cast<int>(ranges.size());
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

static inline void aa_cloth_bind(std::vector<surface_draw>& draws, const surface_pattern* pattern, const draw_stream* stream, const triangle_bounds& bounds)
{
    surface_draw& draw = draws.emplace_back();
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
            auto cursor = 0;
            int end = initial_end;
            for (auto j = 0; j < face_count;)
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
