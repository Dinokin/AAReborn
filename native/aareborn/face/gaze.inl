enum class Algorithm : int
{
    unchanged = 0,
    rest = 1,
    bounded = 2,
    damped = 3,
    projected = 4,
    averted = 5,
    region = 6,
    immediate_region = 7
};

struct Parameters
{
    Algorithm algorithm;
    float yaw_negative, yaw_positive, pitch_negative, pitch_positive;
    uint32_t duration, delay;
    float gain, tolerance;
    uint32_t enter_duration, enter_delay, return_duration, return_delay;

    Parameters mirrored() const
    {
        Parameters left = *this;
        left.yaw_negative = -yaw_positive;
        left.yaw_positive = -yaw_negative;

        return left;
    }

    bool uses_region() const
    {
        return algorithm == Algorithm::region || algorithm == Algorithm::immediate_region;
    }
};

struct Clock
{
    double fraction;
    uint32_t duration, delay, elapsed, delay_elapsed;
    int active, away, region, initialized;

    void reset(uint32_t length, uint32_t wait)
    {
        duration = length;
        delay = wait;
        elapsed = 0;
        delay_elapsed = 0;
        active = length || wait;
    }

    // 0x5CF1E0 discards delay overshoot and samples the ratio before advancing.
    float blend(uint32_t dt)
    {
        if (delay_elapsed < delay)
        {
            delay_elapsed += dt;
            return 0;
        }

        float ratio = duration == 0 ? 1 : elapsed / static_cast<float>(duration);
        elapsed += dt;
        active = ratio < 1;

        return active ? (2 - ratio) * ratio : 1;
    }
};

struct Controller
{
    Transform3D current, previous, cached, damped;
    int side;
};

struct GazeInput
{
    double delta;
    Parameters selected, previous;
    Vector3 target;
    float convergence, openness;
    int changed;
};

float angle_between(const Vector3& first, const Vector3& last)
{
    float product = first.length() * last.length();
    return product == 0 ? 0 : std::acos(std::clamp(first.dot(last) / product, -1.f, 1.f));
}

struct Axis
{
    Vector3 direction;
    float angle;

    explicit Axis(const Vector3& target, float cap = -1) : direction(forward.cross(target).normalized()), angle(angle_between(target, forward))
    {
        if (cap > 0 && angle > cap)
            angle = cap;
    }

    Basis rotation() const
    {
        return direction == Vector3() ? Basis() : Basis(direction, angle);
    }
};

Vector3 lengths(const Basis& basis)
{
    return Vector3(basis.get_column(0).length(), basis.get_column(1).length(), basis.get_column(2).length());
}

void correct_openness(Transform3D& pose, const Parameters& parameters, float openness)
{
    Vector3 facing = pose.basis.get_column(2);
    float length = facing.length();
    float yaw = 0;
    float pitch = 0;

    if (length != 0)
    {
        yaw = std::atan2(facing.x / length, facing.z / length);
        pitch = -std::asin(std::clamp(facing.y / length, -1.f, 1.f));
    }

    float normalized = openness * (1.f / maximum_openness);
    float low = parameters.pitch_negative;
    float high = parameters.pitch_positive;
    float lower = std::max(low, std::min(high, high - (high - low) * normalized * normalized));
    pitch = std::max(lower, std::min(std::max(low, high), pitch));
    Basis rotation = Basis(up, yaw) * Basis(Vector3(1, 0, 0), pitch);
    pose.basis = rotation.scaled_local(lengths(pose.basis));
}

struct Region
{
    bool inside;
    int sign;
};

struct Target
{
    Transform3D parent;
    Vector3 position;
    float convergence;

    Transform3D aim(const Parameters& parameters, const Transform3D& local, bool wrap, bool projected = false) const
    {
        constexpr float maximum_distance = 50;
        constexpr auto minimum_axis_squared = 0.001f;
        Transform3D world(parent.basis, parent.xform(local.origin));
        Vector3 relative = world.affine_inverse().xform(position);
        float scale = 1;

        if (!projected)
        {
            float distance = relative.length();

            if (distance != 0)
                relative.x += convergence / std::max(distance, 1.f);

            scale = .5f + .5f * std::min(distance, maximum_distance) * (1.f / maximum_distance);
        }

        Axis yaw(Vector3(projected ? -relative.x : relative.x, 0, relative.z));
        bool positive = projected ? relative.x < 0 : yaw.direction.y > 0;
        float bound = (positive ? parameters.yaw_positive : -parameters.yaw_negative) * scale;
        float angle = yaw.angle;

        const bool limited = (projected ? bound > 0 : bound >= 0) && angle >= bound;
        if (limited)
            angle = wrap && angle > static_cast<float>(Math::PI) - bound ? static_cast<float>(Math::PI) - angle : bound;

        Basis pitch;
        Basis turn;
        const bool turning = yaw.direction.length_squared() > minimum_axis_squared;
        const bool needs_pitch = parameters.pitch_negative != 0 || parameters.pitch_positive != 0;
        const bool reuse_yaw = needs_pitch && !projected && turning && !limited;
        if (needs_pitch)
        {
            turn = projected ? Axis(Vector3(relative.x, 0, relative.z)).rotation() : yaw.rotation();
            world.basis *= turn;
            Vector3 adjusted = world.affine_inverse().xform(position);
            bool upper = projected ? adjusted.y >= 0 : adjusted.y < 0;
            pitch = Axis(Vector3(0, projected ? -adjusted.y : adjusted.y, adjusted.z), upper ? parameters.pitch_positive : -parameters.pitch_negative).rotation();
        }

        if (!reuse_yaw)
            turn = turning ? Basis(yaw.direction, angle) : Basis::from_scale(lengths(local.basis));

        return Transform3D(turn * pitch, local.origin);
    }

    Region check(Parameters parameters, const Transform3D& source, bool unbounded, float distance = 0) const
    {
        // 0x5CEFB0 selects uncapped yaw independently of rear wrapping.
        parameters.yaw_negative = unbounded ? 1 : -parameters.yaw_negative;

        if (unbounded)
            parameters.yaw_positive = -1;

        Vector3 bounded = aim(parameters, source, false).basis.get_column(2);
        Vector3 facing = source.basis.get_column(2);
        bounded.y = 0;
        facing.y = 0;
        float tolerance = parameters.tolerance / (distance == 0 ? 1.f : distance);
        float determinant = bounded.x * facing.z - bounded.z * facing.x;

        return {angle_between(bounded, facing) <= tolerance, (determinant > 0) - (determinant < 0)};
    }
};

// The eyes share a clock and a region decision, but retain separate damped poses.
template <int Count>
struct Gaze
{
    static constexpr bool eyes = Count == 2;
    Clock& clock;
    Controller* controllers;
    const GazeInput& input;
    Transform3D* local;
    Target targets[Count];
    uint32_t dt;
    float distance = 0;

    Parameters parameters(int index, const Parameters& source) const
    {
        return index == 0 ? source : source.mirrored();
    }

    bool inside(const Parameters& source) const
    {
        for (auto index = 0; index < Count; ++index)
        {
            if (targets[index].check(parameters(index, source), Transform3D(Basis(), local[index].origin), true).inside)
                return true;
        }

        return false;
    }

    void begin(uint32_t duration, uint32_t delay)
    {
        for (auto index = 0; index < Count; ++index)
        {
            Controller& state = controllers[index];
            state.previous = state.current;
            state.damped = state.current;
        }

        clock.reset(duration, delay);
    }

    void select()
    {
        begin(input.selected.algorithm == Algorithm::damped ? 0 : input.previous.duration, input.previous.delay);
        clock.away = false;
        clock.region = inside(input.previous);

        if (input.selected.algorithm != Algorithm::averted)
            return;

        for (auto index = 0; index < Count; ++index)
        {
            Parameters old = parameters(index, input.previous);
            float yaw = controllers[index].side ? old.yaw_negative : old.yaw_positive;
            Transform3D candidate(Basis(up, yaw), local[index].origin);

            if (targets[index].check(old, candidate, false, distance).inside)
            {
                for (auto side = 0; side < Count; ++side)
                    controllers[side].side = !controllers[side].side;

                break;
            }
        }
    }

    bool avert() const
    {
        auto nearest = 0;

        if constexpr (eyes)
            if (targets[1].position.distance_squared_to(targets[1].parent.origin) < targets[0].position.distance_squared_to(targets[0].parent.origin))
                nearest = 1;

        const Controller& state = controllers[nearest];
        const Target& target = targets[nearest];
        float range = eyes ? distance : target.parent.xform(state.cached.origin).distance_to(target.position);
        Region region = target.check(parameters(nearest, input.selected), state.cached, eyes, range);

        return region.inside && (!eyes || region.sign == (state.side ? -1 : 1));
    }

    void evaluate(bool mutate)
    {
        const Parameters& selected = input.selected;
        Algorithm algorithm = selected.algorithm;
        auto wrap = true;
        Basis shared_pitch;

        if (selected.uses_region())
        {
            bool active = clock.region;

            if (mutate && inside(selected) != active)
            {
                clock.region = !active;
                uint32_t enter = algorithm == Algorithm::immediate_region ? 0 : selected.enter_duration;
                begin(active ? selected.return_duration : enter, active ? selected.return_delay : selected.enter_delay);
            }

            if (active)
            {
                algorithm = algorithm == Algorithm::immediate_region ? Algorithm::damped : Algorithm::bounded;
                wrap = false;
            }
            else
            {
                algorithm = eyes ? Algorithm::rest : Algorithm::unchanged;
            }
        }
        else if (algorithm == Algorithm::averted)
        {
            if (!clock.away)
            {
                if (mutate && avert())
                {
                    clock.away = true;
                    begin(selected.enter_duration, selected.enter_delay);
                }

                for (auto index = 0; index < Count; ++index)
                    local[index] = controllers[index].cached;

                return;
            }

            if constexpr (eyes)
            {
                Vector3 relative = targets[0].parent.affine_inverse().xform(targets[0].position) - local[0].origin;
                shared_pitch = Axis(Vector3(0, -relative.y, relative.z), relative.y >= 0 ? selected.pitch_positive : -selected.pitch_negative).rotation();
            }
            else
            {
                algorithm = Algorithm::projected;
            }
        }

        for (auto index = 0; index < Count; ++index)
        {
            Transform3D& pose = local[index];
            Controller& state = controllers[index];
            Parameters limits = parameters(index, selected);
            switch (algorithm)
            {
                case Algorithm::unchanged:
                    break;
                case Algorithm::rest:
                    pose.basis = Basis();
                    break;
                case Algorithm::projected:
                    pose = targets[index].aim(limits, pose, true, true);
                    break;
                case Algorithm::bounded:
                    pose = targets[index].aim(limits, pose, wrap);
                    break;
                case Algorithm::damped:
                {
                    constexpr auto gain_scale = .005f;
                    Transform3D bounded = targets[index].aim(limits, pose, wrap);
                    float weight = mutate ? std::min(1.f, dt * limits.gain * gain_scale) : 0;
                    pose = state.damped.interpolate_with(bounded, weight);

                    if (mutate)
                    {
                        state.damped = pose;
                        state.cached = bounded;
                    }

                    break;
                }
                case Algorithm::averted:
                    pose.basis = Basis(up, state.side ? limits.yaw_negative : limits.yaw_positive) * shared_pitch;
                    break;
                case Algorithm::region:
                case Algorithm::immediate_region: CRASH_NOW();
            }
        }
    }

    void sample(bool mutate)
    {
        evaluate(mutate);

        if constexpr (eyes)
            for (auto index = 0; index < Count; ++index)
                correct_openness(local[index], parameters(index, input.selected), input.openness);
    }

    void update(const Transform3D* parents)
    {
        constexpr auto eye_separation = .25f;
        Vector3 scale;
        if constexpr (!eyes)
        {
            local[0] = aa::compose(parents[0].affine_inverse(), local[0]);
            scale = lengths(local[0].basis);
        }

        Vector3 origins[Count];
        Vector3 offset;
        if constexpr (eyes)
            offset = parents[1].basis.xform(Vector3(eye_separation, 0, 0));

        for (auto index = 0; index < Count; ++index)
        {
            targets[index] = {parents[index], index ? input.target + offset : input.target - offset, index ? input.convergence : -input.convergence};
            origins[index] = local[index].origin;

            if (!clock.initialized)
            {
                Controller& state = controllers[index];
                state.current = local[index];
                state.previous = local[index];
                state.cached = local[index];
                state.damped = local[index];
            }
        }

        clock.initialized = true;
        if constexpr (eyes)
            distance = parents[0].xform(origins[0]).lerp(parents[1].xform(origins[1]), .5f).distance_to(targets[0].position);
        else if (input.changed)
            distance = parents[0].xform(origins[0]).distance_to(input.target);

        if (input.changed)
            select();

        bool transition = clock.active;
        sample(!transition);

        if (transition)
        {
            float weight = clock.blend(dt);

            for (auto index = 0; index < Count; ++index)
            {
                controllers[index].cached = local[index];
                local[index] = controllers[index].previous.interpolate_with(local[index], weight);
            }

            // The neck transition shares its active byte with the aversion flag.
            if (!eyes && input.selected.algorithm == Algorithm::averted)
                clock.away = clock.active;

            if (input.selected.uses_region() && inside(input.selected) != (clock.region != 0))
            {
                for (auto index = 0; index < Count; ++index)
                    controllers[index].current = local[index];

                sample(true);
            }
        }

        for (auto index = 0; index < Count; ++index)
        {
            if constexpr (eyes)
                local[index].origin = origins[index];

            controllers[index].current = local[index];
        }

        if constexpr (!eyes)
        {
            if (input.selected.algorithm != Algorithm::unchanged || clock.active)
            {
                Basis& basis = local[0].basis;

                for (auto axis = 0; axis < 3; ++axis)
                    basis.set_column(axis, basis.get_column(axis).normalized() * scale[axis]);
            }

            local[0].origin = origins[0];
        }
    }
};

template <int Count>
void gaze(Clock* clock, Controller* controllers, const GazeInput* input, Transform3D* poses)
{
    Gaze<Count> tracking {*clock, controllers, *input, poses, {}, advance(input->delta, clock->fraction)};
    tracking.update(poses + Count);
}

void target(Transform3D* anchor, const Transform3D* base, const Transform3D* offset, const Vector3* center)
{
    anchor->origin = anchor->xform(*center);
    *anchor = aa::compose(aa::compose(*anchor, *base), *offset);
}

struct EyeBinding
{
    int observation, iris;
};

struct Eyes
{
    EyeBinding right, left;
};

struct EyeRig
{
    uint64_t rig, model;
    Eyes joints;
    int center, camera;
    const Transform3D *base, *offset;
};

static_assert(sizeof(Eyes) == 16 && sizeof(EyeRig) == 56);

void apply_eye(AACharacterRig& rig, const EyeBinding& eye, const Transform3D* sampled, const Basis& rotation)
{
    if (eye.observation < 0)
        return;

    auto pose = sampled ? *sampled : rig.rest(eye.observation);
    if (!sampled)
        pose.basis = rotation * pose.basis;

    rig.set_bone_pose(eye.observation, pose);
    if (eye.iris >= 0)
        rig.set_bone_pose(eye.iris, Transform3D(pose.basis, rig.rest(eye.iris).origin));
}

struct EyePreview
{
    EyeBinding eye;
    aa::pose_components observation, iris;
};

static_assert(sizeof(EyePreview) == 88);

void pose_eyes(AACharacterRig& rig, const Eyes& eyes, const aa::EyeAngles& angles)
{
    const auto rotations = aa::EyeRotations::from_degrees(angles);
    apply_eye(rig, eyes.right, nullptr, rotations.right);
    apply_eye(rig, eyes.left, nullptr, rotations.left);
}

struct EyeTarget
{
    Vector3 point;
    Vector2 limits;
    aa::EyeAngles manual;
};

static_assert(sizeof(EyeTarget) == 36);

void aim_eyes(uint64_t id, const Eyes& eyes, const EyeTarget& target)
{
    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
    auto* spatial = rig ? ObjectDB::get_instance<Node3D>(rig->spatial) : nullptr;
    if (!spatial)
        return;

    const auto& world = spatial->get_global_transform();
    const auto target_in_parent = [&](int parent) -> std::optional<Vector3>
    {
        const auto frame = parent < 0 ? world : aa::compose(world, rig->get_bone_global_pose(parent));
        if (frame.basis.determinant() == 0)
            return std::nullopt;

        return frame.affine_inverse().xform(target.point);
    };
    const auto aim = [&](int observation, const std::optional<Vector3>& point, const Vector2& manual)
    {
        if (!point)
            return manual;

        const Vector3 local = *point - rig->rest(observation).origin;
        if (local.is_zero_approx())
            return manual;

        // AA2 observation joints look along local +Z.
        const float yaw = Math::atan2(local.x, local.z);
        const float pitch = Math::atan2(local.y, Math::sqrt(local.x * local.x + local.z * local.z));
        return Vector2(Math::rad_to_deg(yaw), Math::rad_to_deg(pitch)).clamp(-target.limits, target.limits);
    };

    const int left = rig->get_bone_parent(eyes.left.observation);
    const int right = rig->get_bone_parent(eyes.right.observation);
    const auto point = target_in_parent(left);
    pose_eyes(*rig, eyes, {aim(eyes.left.observation, point, target.manual.left), aim(eyes.right.observation, left == right ? point : target_in_parent(right), target.manual.right)});
}

void apply_eyes(uint64_t id, const Eyes& eyes, const aa::EyeAngles* angles, EyePreview* preview)
{
    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
    if (!rig)
        return;

    if (preview)
    {
        if (!angles)
        {
            if (preview->eye.observation >= 0)
                rig->set_components(preview->eye.observation, preview->observation);
            if (preview->eye.iris >= 0)
                rig->set_components(preview->eye.iris, preview->iris);

            return;
        }

        preview->eye = eyes.left.observation >= 0 ? eyes.left : eyes.right;
        if (preview->eye.observation < 0)
            preview->eye.iris = -1;

        if (preview->eye.observation >= 0)
            preview->observation = capture_pose(*rig, preview->eye.observation);
        if (preview->eye.iris >= 0)
            preview->iris = capture_pose(*rig, preview->eye.iris);
    }

    pose_eyes(*rig, eyes, *angles);
}

using aa::CameraView;
using aa::camera_target;

int track_eyes(Clock* clock, Controller* controllers, GazeInput* input, const EyeRig& binding)
{
    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(binding.rig));
    CameraView view;
    if (!rig || !camera_target(binding.model, &view))
        return 0;

    if (binding.camera && !binding.base)
        input->target = view.local();

    auto parent_pose = [rig](int index)
    {
        int parent = rig->get_bone_parent(index);

        return parent < 0 ? Transform3D() : rig->get_bone_global_pose(parent);
    };

    if (binding.base)
    {
        Transform3D anchor;
        Vector3 center;
        if (binding.center >= 0)
        {
            anchor = parent_pose(binding.center);
            center = rig->rest(binding.center).origin;
        }

        target(&anchor, binding.base, binding.offset, &center);
        input->target = anchor.origin;
    }

    const auto& eyes = binding.joints;
    int right = eyes.right.observation;
    int left = eyes.left.observation;
    Transform3D poses[] = {rig->rest(right), rig->rest(left), parent_pose(right), parent_pose(left)};
    gaze<2>(clock, controllers, input, poses);
    apply_eye(*rig, eyes.right, poses, Basis());
    apply_eye(*rig, eyes.left, poses + 1, Basis());

    return 1;
}
