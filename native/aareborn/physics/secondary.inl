#pragma once

namespace tty
{
    constexpr size_t chest_chains = 4;
    constexpr size_t glute_samples = 5;

    enum class operation : int32_t
    {
        fit = 0,
        schedule = 1,
        mask = 2,
        chest_animation = 3
    };

    enum class pose_mode : uint8_t
    {
        spring = 0,
        anchor = 1,
        rest = 2
    };

    enum class response : uint8_t
    {
        combined = 0,
        rotation = 1,
        translation = 2
    };

    struct parameters
    {
        Vector3 upper, lower, upper_angles, lower_angles, angles, translation, scale;
        float gain, motion_limit_squared, unused_23, gravity, drag, unused_26, unused_27;
        float stiffness, unused_29, radial_damping, mass;
        float positive_depth, negative_depth, negative_side, positive_side;
    };

    struct chain
    {
        Transform3D anchor, output;
        parameters spring;
        int32_t bone, parent, source, reference, has_anchor, has_output, mirrored, animated_root, side;
        pose_mode mode;
        response axes;
        uint8_t suppress_positive;
        float translation, upward, rotation, correction, tip_depth;
        int32_t limb_start, limb_end, contact_tip;
    };

    struct endpoint
    {
        float values[sizeof(parameters) / sizeof(float)];
        float translation, upward, rotation, correction;
        int correct, suppress;
    };

    static_assert(sizeof(endpoint) == 168);

    void blend_chain(chain& result, const endpoint& first, const endpoint& last, float weight)
    {
        constexpr unsigned count = sizeof(parameters) / sizeof(float);
        float blended[count];
        for (unsigned i = 0; i < count; ++i)
            blended[i] = first.values[i] + (last.values[i] - first.values[i]) * weight;

        std::memcpy(&result.spring, blended, sizeof(blended));
        result.translation = first.translation + (last.translation - first.translation) * weight;
        result.upward = first.upward + (last.upward - first.upward) * weight;
        result.rotation = first.rotation + (last.rotation - first.rotation) * weight;
        result.correction = first.correct ? first.correction + (last.correction - first.correction) * weight : 0;
        result.suppress_positive = uint8_t(first.suppress);
    }

    struct chest_binding;
    struct schedule;

    struct binding
    {
        const chain* chains;
        int32_t count, mask;
        parameters animated;
        const chest_binding* animation;
        schedule* playback;
    };

    struct schedule
    {
        uint64_t owner, driver;
        int32_t priority, enabled;
    };

    static_assert(sizeof(parameters) == 144 && offsetof(parameters, mass) == 124);
    static_assert(sizeof(chain) == 312 && offsetof(chain, translation) == 280);
    static_assert(sizeof(binding) == 176 && sizeof(schedule) == 24);

    struct sample
    {
        double time;
        Vector3 origin;
    };

    struct spring_state
    {
        Vector3 displacement, velocity, contact_direction;
        float clearance = 0;
        float pressure = 0;
        double time = 0;
        std::vector<sample> history;

        void reset()
        {
            displacement = {};
            velocity = {};
            contact_direction = {};
            pressure = 0;
            history.clear();
            time = 0;
        }

        Vector3 delay(Vector3 origin, bool glute)
        {
            constexpr auto delay_seconds = .035;
            double target = time - delay_seconds;
            size_t expired = glute && history.size() == glute_samples ? 1 : 0;
            if (!glute)
                while (expired + 1 < history.size() && history[expired + 1].time <= target)
                    ++expired;

            if (expired)
                history.erase(history.begin(), history.begin() + expired);
            history.push_back({time, origin});

            if (history.size() == 1 || ((!glute || history.size() < glute_samples) && target <= history.front().time))
                return history.front().origin;

            size_t next = history.size() - 1;
            while (next > 1 && history[next - 1].time >= target)
                --next;

            const auto& older = history[next - 1];
            const auto& newer = history[next];
            return older.origin.lerp(newer.origin, static_cast<float>((target - older.time) / (newer.time - older.time)));
        }

        struct contact_frame
        {
            const Basis& anchor;
            const Basis& world;
        };

        // DEVIATION: TTY had no limb contact. Filter compression along the initial normal to avoid tangential impulses.
        void contact(const chain& c, AACharacterRig& rig, contact_frame frame, float dt)
        {
            constexpr float thigh_ratio = .21f;
            constexpr float arm_ratio = .16f;
            constexpr float tip_radius = .25f;
            constexpr float resting_gap = .07f;
            constexpr float half_pressure = .12f;
            constexpr float response_rate = 24;
            constexpr float glute_travel = .24f;
            constexpr float chest_travel = .045f;
            Vector3 start = rig.get_bone_global_pose(c.limb_start).origin;
            Vector3 segment = rig.get_bone_global_pose(c.limb_end).origin - start;
            Vector3 tip = rig.get_bone_global_pose(c.contact_tip).origin;
            float length_squared = segment.length_squared();
            float fraction = length_squared > 0 ? std::clamp(segment.dot(tip - start) / length_squared, 0.f, 1.f) : 0;
            Vector3 offset = start + segment * fraction - tip;
            float gap = offset.length() - std::sqrt(length_squared) * (c.side ? thigh_ratio : arm_ratio) - tip_radius;
            if (contact_direction.is_zero_approx())
            {
                if (Math::is_zero_approx(frame.anchor.determinant()))
                    return;

                contact_direction = frame.anchor.inverse().xform(frame.world.xform(offset)).normalized();
                clearance = std::max(0.f, resting_gap - gap);
            }

            if (gap + clearance >= 0 && Math::is_zero_approx(pressure))
            {
                pressure = 0;
                return;
            }

            float compression = std::max(0.f, -gap - clearance);
            float target = (c.side ? glute_travel : chest_travel) * compression / (compression + half_pressure);
            pressure += (target - pressure) * (1 - std::exp(-dt * response_rate));
        }

        void solve(const parameters& p, float dt, float mass, Vector3 acceleration)
        {
            // Compensate Jolt's implicit damping to preserve the TTY step at normal frame rates.
            constexpr float stability_margin = .95f;
            float gain = 1;
            float drag = p.drag;
            float resistance = (drag + p.stiffness * dt) * dt;
            if (resistance < stability_margin * mass)
            {
                gain = 1 / (1 - resistance / mass);
                acceleration += velocity * (p.stiffness * dt / mass);
            }
            else if (drag * dt < stability_margin * mass)
            {
                gain = 1 / (1 - drag * dt / mass);
                drag = std::max(0.f, drag - p.stiffness * dt);
            }

            velocity += acceleration * (dt * gain);
            // Independent translational axes need only Jolt's spring constraint, without a physics world per joint.
            for (int axis = 0; axis < 3; ++axis)
            {
                if (p.lower[axis] == p.upper[axis])
                {
                    velocity[axis] = 0;
                    displacement[axis] = p.lower[axis];
                    continue;
                }

                if (p.stiffness > 0)
                {
                    JPH::SpringPart spring;
                    float effective_mass;
                    spring.CalculateSpringPropertiesWithStiffnessAndDamping(dt, 1 / mass, 0, displacement[axis], p.stiffness * gain, drag * gain, effective_mass);
                    velocity[axis] -= (velocity[axis] + spring.GetBias(0)) * (effective_mass / mass);
                }

                float position = displacement[axis] + velocity[axis] * dt;
                displacement[axis] = std::clamp(position, p.lower[axis], p.upper[axis]);
                if (position != displacement[axis])
                    velocity[axis] = 0;
            }
        }

        void advance(const Transform3D& anchor, const parameters& p, double seconds, bool glute)
        {
            constexpr auto particle_mass_scale = .5f;
            float mass = p.mass * particle_mass_scale;
            if (mass <= 0 || !anchor.is_finite() || Math::is_zero_approx(anchor.basis.determinant()))
                return;

            time += seconds;
            auto dt = static_cast<float>(seconds);
            Vector3 motion = delay(anchor.origin, glute) - anchor.origin;
            Vector3 force = Vector3(0, p.gravity, 0) + motion.limit_length(std::sqrt(std::max(0.f, p.motion_limit_squared))) * (p.gain / mass);
            Vector3 acceleration = anchor.basis.inverse().xform(force);
            acceleration -= contact_direction * (pressure * p.stiffness / mass);
            if (!displacement.is_zero_approx())
            {
                Vector3 radial = displacement.normalized();
                acceleration -= radial * (velocity.dot(radial) * p.radial_damping / mass);
            }

            solve(p, dt, mass, acceleration);
        }

        float angle(const parameters& p, Vector3::Axis axis, Vector3::Axis rotation_axis) const
        {
            bool negative = displacement[axis] < 0;
            float limit = negative ? p.lower[axis] : p.upper[axis];
            return limit == 0 ? 0 : displacement[axis] / limit * (negative ? p.lower_angles[rotation_axis] : p.upper_angles[rotation_axis]);
        }

        void evaluate(const chain& c, const parameters& p, const Transform3D& anchor, Transform3D& pose) const
        {
            Vector3 scale = p.scale;
            if (c.axes != response::rotation)
            {
                Vector3 offset = displacement * c.translation;
                if (displacement.y > 0)
                    offset.y = displacement.y * c.upward;

                pose.origin = anchor.xform(offset);
                bool positive = offset.z > 0;
                float limit = positive ? p.upper.z : p.lower.z;
                float ratio = limit == 0 ? 0 : offset.z / limit;
                float xy = Math::lerp(1.f, positive ? p.positive_side : p.negative_side, ratio);
                float z = Math::lerp(1.f, positive ? p.positive_depth : p.negative_depth, ratio);
                scale *= Vector3(xy, xy, z);
            }

            if (c.axes != response::translation)
            {
                float pitch = -angle(p, Vector3::AXIS_Y, Vector3::AXIS_X) * c.rotation;
                float yaw = angle(p, Vector3::AXIS_X, Vector3::AXIS_Y) * c.rotation;
                pose.basis *= Basis(Vector3(0, 1, 0), yaw) * Basis(Vector3(1, 0, 0), pitch);
            }

            pose.basis = pose.basis.scaled_local(scale);
        }
    };

    struct chest_track
    {
        int32_t target, lower, upper;
    };

    struct chest_binding
    {
        int32_t sides;
        float weight;
        std::array<std::array<chest_track, chest_chains>, 2> tracks;
        int32_t glutes;
    };

    static_assert(sizeof(chest_binding) == 108);

    struct state
    {
        std::vector<chain> chains;
        std::vector<spring_state> springs;
        parameters animated {};
        chest_binding chest {};
        int mask = 0;
        double fraction = 0;

        void reset()
        {
            fraction = 0;
            for (auto& spring : springs)
                spring.reset();
        }

        bool fit(const binding& input, const AACharacterRig& rig)
        {
            constexpr auto max_chains = 12;
            if (input.count < 0 || input.count > max_chains || (input.count && !input.chains))
                return false;

            int count = rig.get_bone_count();
            for (auto i = 0; i < input.count; ++i)
            {
                const auto& c = input.chains[i];
                if (c.bone < 0 || c.bone >= count || c.parent >= count || c.reference >= count)
                    return false;
                if (c.contact_tip >= 0 && (c.contact_tip >= count || c.limb_start < 0 || c.limb_start >= count || c.limb_end < 0 || c.limb_end >= count))
                    return false;
                if (c.source < 0 || c.source > i || i - c.source >= static_cast<int>(chest_chains) || (c.source != i && c.source != input.chains[i - 1].source))
                    return false;
            }

            chains.clear();
            if (input.count)
                chains.assign(input.chains, input.chains + input.count);

            springs.resize(chains.size());
            animated = input.animated;
            mask = input.mask;
            chest.sides = 0;
            reset();
            for (size_t index = 0; index < chains.size(); ++index)
            {
                auto& c = chains[index];
                if (c.source == static_cast<int>(index))
                    springs[index].history.reserve(glute_samples);

                if (c.side)
                    continue;

                const auto& p = chains[c.source].spring;
                Vector3 translation = p.translation;
                Vector3 angles = p.angles;
                if (c.mirrored)
                {
                    translation.x = -translation.x;
                    angles.y = -angles.y;
                }

                c.anchor.origin += translation;
                c.output.origin += translation;
                if (c.mode == pose_mode::spring)
                    c.output.basis *= Basis::from_euler(angles);
            }

            return true;
        }
    };
}