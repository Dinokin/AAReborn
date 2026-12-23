#include "campus_hair.h"
#include "physics/fixed_step.h"
#include "transform_simd.h"
#include "scene/3d/node_3d.h"
#include <algorithm>
#include <vector>

namespace
{
    constexpr auto history_length = 10;
    constexpr uint32_t sample_age_ms = 30;
    constexpr float gravity = -0.98f;
    constexpr auto minimum_root_travel = 0.5f;
    constexpr auto fast_root_travel = 1.f;
    constexpr auto slow_root_transfer = 0.2f;
    constexpr auto fast_root_transfer = 0.5f;
    constexpr auto maximum_displacement = 0.5f;
    constexpr float maximum_displacement_squared = maximum_displacement * maximum_displacement;
    constexpr auto short_frame_ms = 16.f;
    constexpr auto frame_damping_slope = 0.011904762f;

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
        Transform3D previous_local, local;

        Vector3 history(uint32_t milliseconds)
        {
            latest = (latest + history_length - 1) % history_length;
            samples[latest] = position;
            durations[latest] = milliseconds;
            uint32_t age = 0;
            int younger = latest;

            for (auto index = 1; index < history_length; ++index)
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
        Transform3D last_parent;
        Vector3 last_direction;
        int32_t millisecond_phase;
        double phase;
    };

    struct chain_input
    {
        Node3D* root;
        Transform3D parent;
        Vector3 direction;
    };

    struct hair
    {
        bone* bones;
        chain* chains;
        int32_t count, first, last, include_ends;
        uint64_t avatar;

        bone* chain_bones(int index) const
        {
            return bones + chains[index].offset;
        }
    };

    static_assert(sizeof(bone) == 384 && sizeof(chain) == 88 && sizeof(hair) == 40);

    // DEVIATION: world-space KYS inherited the alternating travel of fixed-tick
    // navigation at non-divisor refresh rates. Keep the history in avatar space.
    Transform3D avatar_space(const hair& input)
    {
        auto* avatar = ObjectDB::get_instance<Node3D>(ObjectID(input.avatar));

        return avatar->get_global_transform().affine_inverse();
    }

    Vector3 gravity_direction(const chain& strand, const Basis& basis)
    {
        auto* guide = strand.direction ? ObjectDB::get_instance<Node3D>(ObjectID(strand.direction)) : nullptr;

        return guide ? basis.xform(guide->get_global_basis().get_column(1)).normalized() : Vector3(0, 1, 0);
    }

    int32_t initialize(const hair& input)
    {
        auto space = avatar_space(input);
        for (auto chain_index = 0; chain_index < input.count; ++chain_index)
        {
            auto* bones = input.chain_bones(chain_index);

            for (auto index = 0; index < input.chains[chain_index].count; ++index)
            {
                auto& current = bones[index];
                auto* frame = ObjectDB::get_instance<Node3D>(ObjectID(current.frame));
                if (!frame)
                    return 0;

                if (frame->get_transform() != current.rest)
                    frame->set_transform(current.rest);

                if (!index)
                {
                    auto* parent = frame->get_parent_node_3d();
                    if (!parent)
                        return 0;

                    auto& strand = input.chains[chain_index];
                    strand.last_parent = aa::compose(space, parent->get_global_transform());
                    strand.last_direction = gravity_direction(strand, space.basis);
                    strand.phase = 0;
                    strand.millisecond_phase = 0;
                }

                current.previous_local = current.rest;
                current.local = current.rest;
                current.position = space.xform(frame->get_global_position());
                current.previous_position = current.position;
                current.displacement = Vector3();
                current.latest = 0;
                std::fill_n(current.durations, history_length, 0);
                std::fill_n(current.samples, history_length, current.position);

                if (index > 0)
                    bones[index - 1].rest_length = bones[index - 1].position.distance_to(current.position);
            }
        }

        // 5B82A0 stores two rest distances per ordinal in the ring.
        for (auto chain_index = 0; chain_index < input.count; ++chain_index)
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

    Transform3D constrain(const Transform3D& parent, bone& current, bone& next, bool root)
    {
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

        if (root)
        {
            local.origin = current.rest.origin;
            reference.origin = parent.xform(local.origin);
        }

        current.previous_local = current.local;
        current.local = local;
        // 5B92E0 feeds the constrained frame into the next simulated position.
        next.position = reference.xform(next.rest.origin);

        return reference;
    }

    // Short KYS chains and packet tails still have three independent axes.
    #if defined(__aarch64__) || defined(_M_ARM64)
    using axes = float32x4_t;
    #else
    using axes = __m128;
    #endif

    _FORCE_INLINE_ axes pack_axes(const Vector3& vector)
    {
        #if defined(__aarch64__) || defined(_M_ARM64)
        return vsetq_lane_f32(vector.z, vcombine_f32(vld1_f32(&vector.x), vdup_n_f32(0)), 2);
        #else
        auto xy = _mm_castsi128_ps(_mm_loadl_epi64(reinterpret_cast<const __m128i*>(&vector.x)));

        return _mm_insert_ps(xy, _mm_load_ss(&vector.z), 0x20);
        #endif
    }

    _FORCE_INLINE_ Vector3 unpack_axes(axes packed)
    {
        Vector3 vector;
        std::memcpy(&vector, &packed, sizeof(vector));

        return vector;
    }

    _FORCE_INLINE_ void integrate_tail(bone& current, axes direction, uint32_t milliseconds)
    {
        float acceleration = current.gravity_scale * milliseconds * gravity;
        auto position = pack_axes(current.position);
        auto displacement = pack_axes(current.displacement);
        #if defined(__aarch64__) || defined(_M_ARM64)
        current.position = unpack_axes(vaddq_f32(vaddq_f32(position, vmulq_n_f32(direction, acceleration)), displacement));
        #else
        current.position = unpack_axes(_mm_add_ps(_mm_add_ps(position, _mm_mul_ps(direction, _mm_set1_ps(acceleration))), displacement));
        #endif
    }

    _FORCE_INLINE_ void damp_tail(bone& current, uint32_t milliseconds)
    {
        auto past = pack_axes(current.history(milliseconds));
        float damping = current.short_frame_damping + (current.long_frame_damping - current.short_frame_damping) * (milliseconds - short_frame_ms) * frame_damping_slope;
        #if defined(__aarch64__) || defined(_M_ARM64)
        current.displacement = unpack_axes(vmulq_n_f32(vsubq_f32(pack_axes(current.position), past), damping));
        #else
        current.displacement = unpack_axes(_mm_mul_ps(_mm_sub_ps(pack_axes(current.position), past), _mm_set1_ps(damping)));
        #endif
        if (current.displacement.length_squared() > maximum_displacement_squared)
            current.displacement = current.displacement.limit_length(maximum_displacement);

        current.previous_position = current.position;
    }

    void integrate(bone* bones, int count, Vector3 direction, uint32_t milliseconds)
    {
        using namespace simd;
        for (auto index = 0; index < count; index += width)
        {
            column strength, position[3], displacement[3];
            for (unsigned i = 0; i < width; ++i)
            {
                const auto& current = bones[index + i];
                strength.values[i] = current.gravity_scale;
                for (auto axis = 0; axis < 3; ++axis)
                {
                    position[axis].values[i] = current.position[axis];
                    displacement[axis].values[i] = current.displacement[axis];
                }
            }

            lane acceleration = product_of(product_of(strength.read(), splat(static_cast<float>(milliseconds))), splat(gravity));
            for (auto axis = 0; axis < 3; ++axis)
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
        for (auto index = 0; index < count; index += width)
        {
            column slow, fast, travel[3];
            for (unsigned i = 0; i < width; ++i)
            {
                auto& current = bones[index + i];
                Vector3 delta = current.position - current.history(milliseconds);
                slow.values[i] = current.long_frame_damping;
                fast.values[i] = current.short_frame_damping;
                current.previous_position = current.position;
                for (auto axis = 0; axis < 3; ++axis)
                    travel[axis].values[i] = delta[axis];
            }

            lane change = product_of(difference(slow.read(), fast.read()), splat(milliseconds - short_frame_ms));
            lane damping = sum(fast.read(), product_of(change, splat(frame_damping_slope)));
            lane delta[3];
            lane squared = zero_lane();
            for (auto axis = 0; axis < 3; ++axis)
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

            for (auto axis = 0; axis < 3; ++axis)
                travel[axis].write(delta[axis]);

            for (unsigned i = 0; i < width; ++i)
                bones[index + i].displacement = Vector3(travel[0].values[i], travel[1].values[i], travel[2].values[i]);
        }
    }

    void step(const hair& input, uint32_t milliseconds, float weight, const chain_input* samples)
    {
        for (auto chain_index = 0; chain_index < input.count; ++chain_index)
        {
            const auto& strand = input.chains[chain_index];
            auto* bones = input.chain_bones(chain_index);
            const auto& sample = samples[chain_index];
            auto anchor = weight == 1 ? sample.parent : strand.last_parent.interpolate_with(sample.parent, weight);
            Vector3 direction = strand.last_direction.lerp(sample.direction, weight).normalized();

            // DEVIATION: 5B89B0 advances CRT random state for zero force; campus hair omits those unused draws. Reason: zero-force impulses have no effect.
            const int packed = strand.count - strand.count % static_cast<int>(simd::width);
            // Root position comes from the scene. Keep its lane only in an otherwise full packet.
            const int first = packed != strand.count;
            if (packed > 0)
                integrate(bones + first, packed, direction, milliseconds);

            auto gravity_axes = pack_axes(direction);
            for (int index = packed + first; index < strand.count; ++index)
                integrate_tail(bones[index], gravity_axes, milliseconds);

            Vector3 root_position = anchor.xform(bones[0].rest.origin);
            Vector3 travel = root_position - bones[0].previous_position;
            float distance = travel.length();

            if (distance >= minimum_root_travel)
            {
                Vector3 inherited = travel * (distance >= fast_root_travel ? fast_root_transfer : slow_root_transfer);

                for (auto index = 1; index < strand.count; ++index)
                    bones[index].position += inherited;
            }

            bones[0].position = root_position;
            auto* next_chain = input.chain_bones((chain_index + 1) % input.count);
            auto* previous_chain = input.chain_bones((chain_index + input.count - 1) % input.count);

            for (auto index = 0; index < strand.count; ++index)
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
            for (auto index = 0; index + 1 < strand.count; ++index)
                anchor = constrain(anchor, bones[index], bones[index + 1], index == 0);

            if (packed > 0)
                damp(bones, packed, milliseconds);

            for (int index = packed; index < strand.count; ++index)
                damp_tail(bones[index], milliseconds);
        }
    }

    bool present(const hair& input, uint32_t elapsed, const Transform3D& space)
    {
        constexpr auto milliseconds_per_second = 1000;
        // Catch-up ticks share a single snapshot of the animated roots and gravity guides.
        thread_local std::vector<chain_input> samples;
        if (samples.size() < static_cast<size_t>(input.count))
            samples.resize(input.count);

        for (auto i = 0; i < input.count; ++i)
        {
            auto& sample = samples[i];
            sample.root = ObjectDB::get_instance<Node3D>(ObjectID(input.chain_bones(i)->frame));
            if (!sample.root)
                return false;

            sample.parent = aa::compose(space, sample.root->get_parent_node_3d()->get_global_transform());
            sample.direction = gravity_direction(input.chains[i], space.basis);
        }

        auto& clock = input.chains[0];
        // DEVIATION: per-frame KYS damping depended on display refresh. Keep
        // the original millisecond history and interpolate only the published joints.
        aa::fixed_step ticks;
        ticks.phase = clock.phase;
        ticks.advance(static_cast<double>(elapsed) / milliseconds_per_second);
        clock.phase = ticks.phase;
        for (auto tick = 0; tick < ticks.count; ++tick)
        {
            // KYS history and damping are defined in whole milliseconds.
            constexpr auto rate = static_cast<int>(aa::fixed_step::rate);
            clock.millisecond_phase += milliseconds_per_second;
            step(input, clock.millisecond_phase / rate, ticks.sample(tick), samples.data());
            clock.millisecond_phase %= rate;
        }

        for (auto i = 0; i < input.count; ++i)
        {
            auto& strand = input.chains[i];
            auto* bones = input.chain_bones(i);
            strand.last_direction = samples[i].direction;
            strand.last_parent = samples[i].parent;
            for (auto index = 0; index + 1 < strand.count; ++index)
            {
                auto& current = bones[index];
                auto* frame = index ? ObjectDB::get_instance<Node3D>(ObjectID(current.frame)) : samples[i].root;
                if (!frame)
                    return false;

                frame->set_transform(ticks.phase ? current.previous_local.interpolate_with(current.local, ticks.blend()) : current.previous_local);
            }
        }

        return true;
    }

    struct hair_api
    {
        decltype(&initialize) bind = initialize;
    };
}

const void* aa::campus_hair_api()
{
    static constexpr hair_api functions;
    return &functions;
}

bool aa::step_campus_hair(const void* bindings, int count, uint32_t milliseconds)
{
    const auto* strands = static_cast<const hair*>(bindings);
    auto space = avatar_space(strands[0]);
    for (auto i = 0; i < count; ++i)
    {
        if (!present(strands[i], milliseconds, space))
            return false;
    }

    return true;
}
