#pragma once

#include "collision_planes.h"
#include <queue>

namespace
{
    namespace bending
    {
        static_assert(JPH_VERSION_MAJOR == 5 && JPH_VERSION_MINOR == 6 && JPH_VERSION_PATCH == 0, "Review soft-body update order and rerun bending parity tests for this Jolt version");

        using motion = JPH::SoftBodyMotionProperties;

        struct dependency
        {
            unsigned next[corners];
            unsigned waiting = 0;
            unsigned depth = 1;
        };

        struct ready_bend
        {
            unsigned depth;
            unsigned index;

            bool operator<(const ready_bend& other) const
            {
                return depth != other.depth ? depth < other.depth : index > other.index;
            }
        };

        using indices = std::array<unsigned, width>;

        struct planner
        {
            std::vector<unsigned> following;
            std::vector<dependency> dependencies;
            std::priority_queue<ready_bend> ready;
            std::vector<indices> batches;

            void append(const JPH::SoftBodySharedSettings& settings, unsigned begin, unsigned end)
            {
                if (begin == end)
                    return;

                // Every particle retains its own chain of readers/writers, including pinned roots.
                following.assign(settings.mVertices.size(), end);
                dependencies.assign(end - begin, {});
                for (unsigned index = end; index-- > begin;)
                {
                    auto& bend = dependencies[index - begin];
                    const auto& vertices = settings.mDihedralBendConstraints[index].mVertex;
                    for (unsigned corner = 0; corner < corners; ++corner)
                    {
                        unsigned next = following[vertices[corner]];
                        following[vertices[corner]] = index;
                        bend.next[corner] = next;
                        if (next == end)
                            continue;

                        auto& successor = dependencies[next - begin];
                        ++successor.waiting;
                        bend.depth = std::max(bend.depth, successor.depth + 1);
                    }
                }

                for (unsigned index = begin; index < end; ++index)
                {
                    const auto& bend = dependencies[index - begin];
                    if (!bend.waiting)
                        ready.push({bend.depth, index});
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
                        for (unsigned next : dependencies[batch[lane_index] - begin].next)
                        {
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

        struct surface_step
        {
            std::vector<packet> packets;
            std::vector<unsigned> ends;
            plane_targets targets;

            friend void prepare(surface_step&, const motion&);
            friend void solve_constraints(const surface_step&, motion&, JPH::SoftBodyUpdateContext&, const JPH::PhysicsSettings&);

            void advance(motion& body, float duration, JPH::Body& owner, JPH::PhysicsSystem& world) const
            {
                if (packets.empty())
                {
                    body.CustomUpdate(duration, owner, world);
                    return;
                }

                // Each worker has exclusive access to its sheet and kinematic colliders.
                JPH::SoftBodyUpdateContext context;
                body.InitializeUpdateContext(duration, owner, world, context);
                body.DetermineCollidingShapes(context, world, world.GetBodyLockInterface());
                const auto& settings = world.GetPhysicsSettings();
                if (!generate_planes(targets, body, context))
                {
                    using state = JPH::SoftBodyUpdateContext::EState;
                    while (context.mState.load(std::memory_order_relaxed) != state::ApplyConstraints)
                        body.ParallelUpdate(context, settings);
                }

                solve_constraints(*this, body, context, settings);
                body.UpdateRigidBodyVelocities(context, world.GetBodyInterface());
            }
        };

        // Explicit instantiation permits naming private members here. Keep this adapter
        // confined to our translation unit so Jolt's definitions and ABI stay intact.
        template<auto Groups, auto Skin, auto Edges, auto LongRange, auto Collisions, auto Integrate, auto Finalize>
        struct jolt_adapter
        {
            friend void prepare(surface_step& step, const motion& body)
            {
                const auto& settings = *body.GetSettings();
                if (body.GetUpdatePosition() || settings.mDihedralBendConstraints.empty() || !settings.mVolumeConstraints.empty() ||
                    !settings.mRodStretchShearConstraints.empty() || !settings.mRodBendTwistConstraints.empty())
                    return;

                step.targets.bind(body.GetVertices());
                const auto& ranges = settings.*Groups;
                planner plan;
                step.ends.reserve(ranges.size());
                unsigned begin = 0;
                for (const auto& range : ranges)
                {
                    plan.append(settings, begin, range.mDihedralBendEndIndex);
                    begin = range.mDihedralBendEndIndex;
                    step.ends.push_back(static_cast<unsigned>(plan.batches.size()));
                }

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
                    unsigned first_skin = 0;
                    unsigned first_edge = 0;
                    unsigned first_long_range = 0;
                    for (unsigned group = 0; group < ranges.size(); ++group)
                    {
                        const auto& range = ranges[group];
                        if (first_packet != step.ends[group])
                            solve(body.GetVertices().data(), step.packets.data() + first_packet, step.ends[group] - first_packet, inverse_step_squared);
                        (body.*Skin)(context, first_skin, range.mSkinnedEndIndex);
                        (body.*Edges)(context, first_edge, range.mEdgeEndIndex);
                        (body.*LongRange)(first_long_range, range.mLRAEndIndex);
                        first_packet = step.ends[group];
                        first_skin = range.mSkinnedEndIndex;
                        first_edge = range.mEdgeEndIndex;
                        first_long_range = range.mLRAEndIndex;
                    }

                    (body.*Collisions)(context);
                    context.mNextIteration.store(iteration + 2, std::memory_order_relaxed);
                }

                (body.*Finalize)(context, settings);
            }
        };

        template struct jolt_adapter<&JPH::SoftBodySharedSettings::mUpdateGroups, &motion::ApplySkinConstraints, &motion::ApplyEdgeConstraints,
                                     &motion::ApplyLRAConstraints, &motion::ApplyCollisionConstraintsAndUpdateVelocities, &motion::StartNextIteration, &motion::UpdateSoftBodyState>;
    }
}
