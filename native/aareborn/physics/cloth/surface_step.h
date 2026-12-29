#pragma once

#include "collision_planes.h"
#include "dihedral.h"
#include <queue>

namespace
{
    namespace cloth_solver
    {
        static_assert(JPH_VERSION_MAJOR == 5 && JPH_VERSION_MINOR == 6 && JPH_VERSION_PATCH == 0, "Review soft-body update order and rerun bending parity tests for this Jolt version");

        using motion = JPH::SoftBodyMotionProperties;

        struct dependency
        {
            unsigned next[corners];
            unsigned waiting = 0;
            unsigned depth = 1;
        };

        struct ready_constraint
        {
            unsigned depth;
            unsigned index;

            bool operator<(const ready_constraint& other) const
            {
                return depth != other.depth ? depth < other.depth : index > other.index;
            }
        };

        using indices = std::array<unsigned, width>;

        struct planner
        {
            std::vector<unsigned> following;
            std::vector<dependency> dependencies;
            std::priority_queue<ready_constraint> ready;
            std::vector<indices> batches;

            template <unsigned count_vertices = corners>
            void append(const JPH::SoftBodySharedSettings& settings, unsigned begin, unsigned end)
            {
                if (begin == end)
                    return;

                // Every particle retains its own chain of readers/writers, including pinned roots.
                following.assign(settings.mVertices.size(), end);
                dependencies.assign(end - begin, {});
                for (unsigned index = end; index-- > begin;)
                {
                    auto& constraint = dependencies[index - begin];
                    const unsigned* vertices = count_vertices == corners ? settings.mDihedralBendConstraints[index].mVertex : settings.mEdgeConstraints[index].mVertex;
                    for (unsigned corner = 0; corner < count_vertices; ++corner)
                    {
                        unsigned next = following[vertices[corner]];
                        if (next == index)
                            next = end;
                        following[vertices[corner]] = index;
                        constraint.next[corner] = next;
                        if (next == end)
                            continue;

                        auto& successor = dependencies[next - begin];
                        ++successor.waiting;
                        constraint.depth = std::max(constraint.depth, successor.depth + 1);
                    }
                }

                for (unsigned index = begin; index < end; ++index)
                {
                    const auto& constraint = dependencies[index - begin];
                    if (!constraint.waiting)
                        ready.push({constraint.depth, index});
                }

                while (!ready.empty())
                {
                    auto& batch = batches.emplace_back();
                    unsigned count = std::min(width, static_cast<unsigned>(ready.size()));
                    for (unsigned lane_index = 0; lane_index < count; ++lane_index)
                    {
                        batch[lane_index] = ready.top().index;
                        ready.pop();
                    }

                    // Repeated lanes write identical results. Release successors only after packing.
                    std::fill(batch.begin() + count, batch.end(), batch[count - 1]);
                    for (unsigned lane_index = 0; lane_index < count; ++lane_index)
                    {
                        for (unsigned corner = 0; corner < count_vertices; ++corner)
                        {
                            auto next = dependencies[batch[lane_index] - begin].next[corner];
                            if (next == end)
                                continue;

                            auto& successor = dependencies[next - begin];
                            if (!--successor.waiting)
                                ready.push({successor.depth, next});
                        }
                    }
                }
            }
        };

        struct alignas(32) edge_packet
        {
            unsigned vertex[2][width];
            float mass[2][width], rest[width], compliance[width];
        };

        void solve_edges(particle* vertices, const edge_packet* __restrict batches, unsigned count, float inverse_step_squared)
        {
            constexpr auto minimum_denominator = 1e-12f;
            for (unsigned index = 0; index < count; ++index)
            {
                const auto& batch = batches[index];
                auto a = gather(vertices, batch.vertex[0]);
                auto b = gather(vertices, batch.vertex[1]);
                auto delta = subtract(b.xyz, a.xyz);
                auto length = square_root(dot(delta, delta));
                auto first = load_values(batch.mass[0]);
                auto second = load_values(batch.mass[1]);
                auto softness = product_of(load_values(batch.compliance), splat(inverse_step_squared));
                auto denominator = product_of(length, sum(sum(first, second), softness));
                auto skip = less(denominator, splat(minimum_denominator));
                auto shift = divide(scale(difference(length, load_values(batch.rest)), delta), select(skip, splat(1), denominator));
                correction {difference(zero_lane(), first), skip}.apply(vertices, batch.vertex[0], a, shift);
                correction {second, skip}.apply(vertices, batch.vertex[1], b, shift);
            }
        }

        struct panel_motion
        {
            const JPH::Float3* directions = nullptr;
            bool carry = false;
            float impulse = 0;
            JPH::Vec3 shift = JPH::Vec3::sZero();
            JPH::Quat twist = JPH::Quat::sIdentity();
        };

        void anchor_vertices(motion&, JPH::Mat44Arg, const panel_motion&);

        struct surface_step
        {
            std::vector<packet> packets;
            // Jolt partitions disjoint islands before one final group of crossing constraints.
            unsigned parallel_bends = 0;
            unsigned parallel_edges = 0;
            plane_targets targets;
            std::vector<edge_packet> edges;

            friend void prepare(surface_step&, const motion&);
            friend void solve_constraints(const surface_step&, motion&, JPH::SoftBodyUpdateContext&, const JPH::PhysicsSettings&);

            // Only the batched path writes a fresh plane for every free vertex before Jolt resets the contact indices.
            bool advance(motion& body, float duration, JPH::Body& owner, JPH::PhysicsSystem& world) const
            {
                // Each worker has exclusive access to its sheet and kinematic colliders.
                JPH::SoftBodyUpdateContext context;
                body.InitializeUpdateContext(duration, owner, world, context);
                collect_contacts(body, context, world);
                const auto& settings = world.GetPhysicsSettings();
                if (packets.empty())
                {
                    // Use Jolt's stock solver for sheets without bend packets.
                    while (body.ParallelUpdate(context, settings) == motion::EStatus::DidWork)
                        continue;

                    return false;
                }

                bool has_contact_planes = generate_planes(targets, body, context);
                if (!has_contact_planes)
                {
                    using state = JPH::SoftBodyUpdateContext::EState;
                    while (context.mState.load(std::memory_order_relaxed) != state::ApplyConstraints)
                        body.ParallelUpdate(context, settings);
                }

                solve_constraints(*this, body, context, settings);

                return has_contact_planes;
            }
        };

        // Explicit instantiation permits naming private members here. Keep this adapter
        // confined to our translation unit so Jolt's definitions and ABI stay intact.
        template <auto Groups, auto Skin, auto Edges, auto LongRange, auto Collisions, auto Integrate, auto Finalize, auto States, auto Valid>
        struct jolt_adapter
        {
            // build_surface creates one identity bind and one unit-weight constraint per vertex.
            // The initial hard skin still initializes normals and velocities through Jolt.
            friend void anchor_vertices(motion& body, JPH::Mat44Arg anchor, const panel_motion& panel)
            {
                auto& states = body.*States;
                auto origin = anchor.GetTranslation() - panel.shift;
                auto upright = panel.directions ? JPH::Quat::sFromTo(anchor.GetAxisY(), JPH::Vec3::sAxisY()) * anchor.GetQuaternion() : JPH::Quat::sIdentity();
                const auto& rest = body.GetSettings()->mVertices;
                auto& vertices = body.GetVertices();
                for (size_t index = 0; index < rest.size(); ++index)
                {
                    auto& state = states[index];
                    state.mPreviousPosition = state.mPosition;
                    auto local = JPH::Vec3::sLoadFloat3Unsafe(rest[index].mPosition);
                    state.mPosition = anchor * local;

                    if (!panel.carry || !vertices[index].mInvMass)
                        continue;

                    auto& vertex = vertices[index];
                    vertex.mPosition = anchor.GetTranslation() + panel.twist * (vertex.mPosition - origin);
                    if (!panel.directions)
                        continue;

                    // Keep the rest radius around the gravity axis as the hips tilt.
                    JPH::Vec3 direction(panel.directions[index]);
                    auto radial = upright * direction;
                    float inward = local.Dot(direction) - (vertex.mPosition - anchor.GetTranslation()).Dot(radial);
                    if (inward > 0)
                        vertex.mVelocity += radial * (panel.impulse * inward);
                }
                body.*Valid = true;
            }

            friend void prepare(surface_step& step, const motion& body)
            {
                const auto& settings = *body.GetSettings();
                if (body.GetUpdatePosition() || settings.mDihedralBendConstraints.empty() || !settings.mVolumeConstraints.empty() || !settings.mRodStretchShearConstraints.empty() || !settings.mRodBendTwistConstraints.empty())
                    return;

                step.targets.bind(body.GetVertices());
                const auto& ranges = settings.*Groups;
                planner plan;
                auto max_constraints = std::max(settings.mDihedralBendConstraints.size(), settings.mEdgeConstraints.size());
                plan.dependencies.reserve(max_constraints);
                plan.batches.reserve((max_constraints + width - 1) / width);
                unsigned begin = 0;
                unsigned edge_start = 0;
                if (ranges.size() > 1)
                {
                    const auto& independent = ranges[ranges.size() - 2];
                    begin = independent.mDihedralBendEndIndex;
                    edge_start = independent.mEdgeEndIndex;
                    plan.append(settings, 0, begin);
                    step.parallel_bends = static_cast<unsigned>(plan.batches.size());
                }
                plan.append(settings, begin, ranges.back().mDihedralBendEndIndex);
                step.packets.resize(plan.batches.size());
                for (size_t index = 0; index < step.packets.size(); ++index)
                {
                    auto& batch = step.packets[index];
                    for (unsigned slot = 0; slot < width; ++slot)
                    {
                        const auto& bend = settings.mDihedralBendConstraints[plan.batches[index][slot]];
                        batch.angle[slot] = bend.mInitialAngle;
                        batch.compliance[slot] = bend.mCompliance;
                        for (unsigned corner = 0; corner < corners; ++corner)
                        {
                            unsigned vertex = bend.mVertex[corner];
                            batch.vertex[corner][slot] = vertex;
                            batch.inverse_mass[corner][slot] = body.GetVertices()[vertex].mInvMass;
                        }
                    }
                }

                plan.batches.clear();
                plan.append<2>(settings, 0, edge_start);
                step.parallel_edges = static_cast<unsigned>(plan.batches.size());
                plan.append<2>(settings, edge_start, ranges.back().mEdgeEndIndex);
                step.edges.resize(plan.batches.size());
                for (size_t index = 0; index < step.edges.size(); ++index)
                {
                    auto& batch = step.edges[index];
                    for (unsigned slot = 0; slot < width; ++slot)
                    {
                        const auto& edge = settings.mEdgeConstraints[plan.batches[index][slot]];
                        batch.rest[slot] = edge.mRestLength;
                        batch.compliance[slot] = edge.mCompliance;
                        for (unsigned corner = 0; corner < 2; ++corner)
                        {
                            unsigned vertex = edge.mVertex[corner];
                            batch.vertex[corner][slot] = vertex;
                            batch.mass[corner][slot] = body.GetVertices()[vertex].mInvMass;
                        }
                    }
                }
            }

            friend void solve_constraints(const surface_step& step, motion& body, JPH::SoftBodyUpdateContext& context, const JPH::PhysicsSettings& settings)
            {
                const auto& ranges = body.GetSettings()->*Groups;
                float inverse_step_squared = 1.0f / JPH::Square(context.mSubStepDeltaTime);
                for (unsigned iteration = 0; iteration < body.GetNumIterations(); ++iteration)
                {
                    if (iteration)
                        (body.*Integrate)(context);

                    unsigned first_packet = 0;
                    unsigned first_edge = 0;
                    unsigned first_skin = 0;
                    unsigned first_long_range = 0;
                    for (size_t group = ranges.size() > 1 ? ranges.size() - 2 : 0; group < ranges.size(); ++group)
                    {
                        const auto& range = ranges[group];
                        bool last = group + 1 == ranges.size();
                        unsigned end_packet = last ? static_cast<unsigned>(step.packets.size()) : step.parallel_bends;
                        unsigned end_edge = last ? static_cast<unsigned>(step.edges.size()) : step.parallel_edges;
                        if (first_packet != end_packet)
                            solve(body.GetVertices().data(), step.packets.data() + first_packet, end_packet - first_packet, inverse_step_squared);
                        (body.*Skin)(context, first_skin, range.mSkinnedEndIndex);
                        if (first_edge != end_edge)
                            solve_edges(body.GetVertices().data(), step.edges.data() + first_edge, end_edge - first_edge, inverse_step_squared);
                        (body.*LongRange)(first_long_range, range.mLRAEndIndex);
                        first_packet = end_packet;
                        first_edge = end_edge;
                        first_skin = range.mSkinnedEndIndex;
                        first_long_range = range.mLRAEndIndex;
                    }

                    (body.*Collisions)(context);
                    context.mNextIteration.store(iteration + 2, std::memory_order_relaxed);
                }

                (body.*Finalize)(context, settings);
            }
        };

        template struct jolt_adapter<&JPH::SoftBodySharedSettings::mUpdateGroups, &motion::ApplySkinConstraints, &motion::ApplyEdgeConstraints, &motion::ApplyLRAConstraints, &motion::ApplyCollisionConstraintsAndUpdateVelocities, &motion::StartNextIteration, &motion::UpdateSoftBodyState, &motion::mSkinState, &motion::mSkinStatePreviousPositionValid>;
    }
}
