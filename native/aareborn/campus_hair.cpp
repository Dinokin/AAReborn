#include "campus_hair.h"
#include "transform_simd.h"
#include "scene/3d/node_3d.h"
#include <algorithm>

namespace
{
    constexpr int history_length = 10;
    constexpr uint32_t sample_age_ms = 30;
    constexpr float gravity = -0.98f;
    constexpr float minimum_root_travel = 0.5f;
    constexpr float fast_root_travel = 1.f;
    constexpr float slow_root_transfer = 0.2f;
    constexpr float fast_root_transfer = 0.5f;
    constexpr float maximum_displacement = 0.5f;
    constexpr float maximum_displacement_squared = maximum_displacement * maximum_displacement;
    constexpr float short_frame_ms = 16.f;
    constexpr float frame_damping_slope = 0.011904762f;

    struct bone
    {
        uint64_t frame;
        Transform3D rest;
        float gravity_scale, long_frame_damping, short_frame_damping, angle_limit;
        Vector3 position, previous_position, displacement;
        float rest_length, next_chain_distance, previous_chain_distance;
        int32_t latest;
        Vector3 samples[history_length];
        uint32_t durations[history_length];

        Vector3 history(uint32_t milliseconds)
        {
            latest = (latest + history_length - 1) % history_length;
            samples[latest] = position;
            durations[latest] = milliseconds;
            uint32_t age = 0;
            int younger = latest;

            for (int index = 1; index < history_length; ++index)
            {
                int older = (latest + index) % history_length;
                uint32_t older_age = age + durations[younger];

                if (older_age >= sample_age_ms)
                {
                    float weight = static_cast<float>(sample_age_ms - age) / durations[younger];

                    return samples[younger].lerp(samples[older], weight);
                }

                age = older_age;
                younger = older;
            }

            return samples[younger];
        }

        void correct(bone& neighbor, float rest_distance) const
        {
            Vector3 offset = neighbor.position - position;
            float distance = offset.length();

            if (distance > 0)
                neighbor.position += offset * ((rest_distance - distance) * 0.5f / distance);
        }
    };

    struct chain
    {
        uint64_t direction;
        int32_t offset, count;
    };

    struct hair
    {
        bone* bones;
        const chain* chains;
        int32_t count, first, last, include_ends;

        bone* chain_bones(int index) const
        {
            return bones + chains[index].offset;
        }
    };

    static_assert(sizeof(bone) == 288 && sizeof(chain) == 16 && sizeof(hair) == 32);

    int32_t initialize(const hair& input)
    {
        for (int chain_index = 0; chain_index < input.count; ++chain_index)
        {
            auto* bones = input.chain_bones(chain_index);

            for (int index = 0; index < input.chains[chain_index].count; ++index)
            {
                auto& current = bones[index];
                auto* frame = ObjectDB::get_instance<Node3D>(ObjectID(current.frame));
                if (!frame)
                    return 0;

                current.position = frame->get_global_position();
                current.previous_position = current.position;
                std::fill_n(current.samples, history_length, current.position);

                if (index > 0)
                    bones[index - 1].rest_length = bones[index - 1].position.distance_to(current.position);
            }
        }

        // 5B82A0 stores two rest distances per ordinal in the ring.
        for (int chain_index = 0; chain_index < input.count; ++chain_index)
        {
            auto* current = input.chain_bones(chain_index);
            auto* next = input.chain_bones((chain_index + 1) % input.count);

            for (int index = input.first; index <= input.last; ++index)
            {
                float distance = current[index].position.distance_to(next[index].position);
                current[index].next_chain_distance = distance;
                next[index].previous_chain_distance = distance;
            }
        }

        return 1;
    }

    bool write_frame(Node3D& frame, const bone& current, bone& next, const Node3D* previous)
    {
        auto* parent_node = Object::cast_to<Node3D>(frame.get_parent());
        if (!parent_node)
            return false;

        Transform3D parent = parent_node->get_global_transform();
        Transform3D reference = aa::compose(parent, current.rest);
        Vector3 direction = reference.basis.xform(next.rest.origin).normalized();
        Vector3 target = (next.position - current.position).normalized();
        Vector3 axis = direction.cross(target);

        if (!axis.is_zero_approx())
        {
            float angle = Math::acos(std::clamp(direction.dot(target), -1.f, 1.f));

            if (current.angle_limit > 0)
                angle = std::min(angle, current.angle_limit);

            reference.basis = Basis(axis.normalized(), angle) * reference.basis;
        }

        reference.origin = current.position;
        Transform3D local = aa::compose(parent.affine_inverse(), reference);

        if (!previous)
            local.origin = current.rest.origin;

        // A direct parent write has already propagated to this subtree.
        if (previous != parent_node || frame.get_transform() != local || frame.is_set_as_top_level() || frame.is_local_transform_notification_enabled() || frame.is_physics_interpolated_and_enabled())
            frame.set_transform(local);

        // 5B92E0 feeds the constrained frame into the next simulated position.
        next.position = frame.get_global_transform().xform(next.rest.origin);

        return true;
    }

    void integrate(bone* bones, int count, Vector3 direction, uint32_t milliseconds)
    {
        using namespace simd;
        for (int index = 0; index < count; index += width)
        {
            column strength, position[3], displacement[3];
            for (unsigned i = 0; i < width; ++i)
            {
                const auto& current = bones[index + i];
                strength.values[i] = current.gravity_scale;
                for (int axis = 0; axis < 3; ++axis)
                {
                    position[axis].values[i] = current.position[axis];
                    displacement[axis].values[i] = current.displacement[axis];
                }
            }

            lane acceleration = product_of(product_of(strength.read(), splat(float(milliseconds))), splat(gravity));
            for (int axis = 0; axis < 3; ++axis)
            {
                auto delta = product_of(splat(direction[axis]), acceleration);
                position[axis].write(sum(sum(position[axis].read(), delta), displacement[axis].read()));
            }

            for (unsigned i = 0; i < width; ++i)
                bones[index + i].position = Vector3(position[0].values[i], position[1].values[i], position[2].values[i]);
        }
    }

    void damp(bone* bones, int count, uint32_t milliseconds)
    {
        using namespace simd;
        for (int index = 0; index < count; index += width)
        {
            column slow, fast, travel[3];
            for (unsigned i = 0; i < width; ++i)
            {
                auto& current = bones[index + i];
                Vector3 delta = current.position - current.history(milliseconds);
                slow.values[i] = current.long_frame_damping;
                fast.values[i] = current.short_frame_damping;
                current.previous_position = current.position;
                for (int axis = 0; axis < 3; ++axis)
                    travel[axis].values[i] = delta[axis];
            }

            lane change = product_of(difference(slow.read(), fast.read()), splat(milliseconds - short_frame_ms));
            lane damping = sum(fast.read(), product_of(change, splat(frame_damping_slope)));
            lane delta[3];
            lane squared = zero_lane();
            for (int axis = 0; axis < 3; ++axis)
            {
                delta[axis] = product_of(travel[axis].read(), damping);
                squared = sum(squared, product_of(delta[axis], delta[axis]));
            }

            if (!all_lanes(less_equal(squared, splat(maximum_displacement_squared))))
            {
                lane length = square_root(squared);
                lane limit = splat(maximum_displacement);
                lane exceeded = greater(length, limit);
                lane divisor = select(exceeded, length, splat(1));
                for (auto& component : delta)
                    component = select(exceeded, product_of(quotient(component, divisor), limit), component);
            }

            for (int axis = 0; axis < 3; ++axis)
                travel[axis].write(delta[axis]);

            for (unsigned i = 0; i < width; ++i)
                bones[index + i].displacement = Vector3(travel[0].values[i], travel[1].values[i], travel[2].values[i]);
        }
    }

    int32_t step(const hair& input, uint32_t milliseconds)
    {
        for (int chain_index = 0; chain_index < input.count; ++chain_index)
        {
            const auto& strand = input.chains[chain_index];
            auto* bones = input.chain_bones(chain_index);
            auto* guide = strand.direction ? ObjectDB::get_instance<Node3D>(ObjectID(strand.direction)) : nullptr;
            Vector3 direction = guide ? guide->get_global_basis().get_column(1).normalized() : Vector3(0, 1, 0);

            // DEVIATION: 5B89B0 advances CRT random state for zero force; campus hair omits those unused draws. Reason: zero-force impulses have no effect.
            const int packed = strand.count - strand.count % int(simd::width);
            // Root position comes from the scene. Keep its lane only in an otherwise full packet.
            const int first = packed != strand.count;
            if (packed > 0)
                integrate(bones + first, packed, direction, milliseconds);

            for (int index = packed + first; index < strand.count; ++index)
            {
                auto& current = bones[index];
                current.position += direction * (current.gravity_scale * milliseconds * gravity);
                current.position += current.displacement;
            }

            auto* root = ObjectDB::get_instance<Node3D>(ObjectID(bones[0].frame));
            if (!root)
                return 0;

            Vector3 root_position = root->get_global_position();
            Vector3 travel = root_position - bones[0].previous_position;
            float distance = travel.length();

            if (distance >= minimum_root_travel)
            {
                Vector3 inherited = travel * (distance >= fast_root_travel ? fast_root_transfer : slow_root_transfer);

                for (int index = 1; index < strand.count; ++index)
                    bones[index].position += inherited;
            }

            bones[0].position = root_position;
            auto* next_chain = input.chain_bones((chain_index + 1) % input.count);
            auto* previous_chain = input.chain_bones((chain_index + input.count - 1) % input.count);

            for (int index = 0; index < strand.count; ++index)
            {
                auto& current = bones[index];

                if (index + 1 < strand.count)
                {
                    auto& next = bones[index + 1];
                    Vector3 span = next.position - current.position;
                    float length = span.length();

                    if (length > current.rest_length)
                        next.position = current.position + span * (current.rest_length / length);
                }

                if (index < input.first || index > input.last)
                    continue;

                // 5B8F90 moves neighbors in this order, even after their frames have been written.
                if (input.include_ends || index + 1 < strand.count)
                    current.correct(next_chain[index], current.next_chain_distance);

                if (input.include_ends || index > 0)
                    current.correct(previous_chain[index], current.previous_chain_distance);
            }

            // 5B89B0 leaves the terminal frame's authored attachment intact.
            Node3D* previous = nullptr;
            for (int index = 0; index + 1 < strand.count; ++index)
            {
                auto* frame = index == 0 ? root : ObjectDB::get_instance<Node3D>(ObjectID(bones[index].frame));
                if (!frame || !write_frame(*frame, bones[index], bones[index + 1], previous))
                    return 0;

                previous = frame;
            }

            if (packed > 0)
                damp(bones, packed, milliseconds);

            for (int index = packed; index < strand.count; ++index)
            {
                auto& current = bones[index];
                Vector3 past = current.history(milliseconds);
                float damping = current.short_frame_damping + (current.long_frame_damping - current.short_frame_damping) * (milliseconds - short_frame_ms) * frame_damping_slope;
                current.displacement = (current.position - past) * damping;
                if (current.displacement.length_squared() > maximum_displacement_squared)
                    current.displacement = current.displacement.limit_length(maximum_displacement);
                current.previous_position = current.position;
            }
        }

        return 1;
    }

    struct hair_api
    {
        decltype(&initialize) bind = initialize;
    };
}

const void* aa::campus_hair_api()
{
    static const hair_api functions;
    return &functions;
}

bool aa::step_campus_hair(const void* bindings, int count, uint32_t milliseconds)
{
    const auto* strands = static_cast<const hair*>(bindings);
    for (int i = 0; i < count; ++i)
        if (!step(strands[i], milliseconds))
            return false;

    return true;
}
