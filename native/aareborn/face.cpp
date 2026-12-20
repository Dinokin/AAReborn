#include "face.h"
#include "runtime_random.h"
#include "scene/3d/mesh_instance_3d.h"
#include "scene/resources/mesh.h"
#include "scene/resources/3d/skin.h"
#include "scene/resources/material.h"
#include "rig.h"
#include "transform_simd.h"
#include "core/math/transform_3d.h"
#include "core/math/vector2.h"
#include <algorithm>
#include <cmath>

namespace
{
    constexpr float maximum_openness = 9;
    constexpr float openness_cap = 8.99899959564209f;
    constexpr double milliseconds_per_second = 1000;
    const Vector3 up(0, 1, 0);
    const Vector3 forward(0, 0, 1);

    uint32_t advance(double seconds, double& fraction)
    {
        if (!std::isfinite(seconds) || seconds <= 0)
            return 0;

        double elapsed = seconds * milliseconds_per_second + fraction;
        uint32_t milliseconds = uint32_t(std::min(elapsed, double(UINT32_MAX)));
        fraction = elapsed >= UINT32_MAX ? 0 : elapsed - milliseconds;

        return milliseconds;
    }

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

            float ratio = duration == 0 ? 1 : elapsed / float(duration);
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
        Basis rotation;

        explicit Axis(const Vector3& target, float cap = -1) :
            direction(forward.cross(target).normalized()),
            angle(angle_between(target, forward))
        {
            if (cap > 0 && angle > cap)
                angle = cap;

            if (direction != Vector3())
                rotation = Basis(direction, angle);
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
            constexpr float minimum_axis_squared = 0.001f;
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

            if ((projected ? bound > 0 : bound >= 0) && angle >= bound)
                angle = wrap && angle > float(Math::PI) - bound ? float(Math::PI) - angle : bound;

            Basis pitch;
            if (parameters.pitch_negative != 0 || parameters.pitch_positive != 0)
            {
                world.basis *= projected ? Axis(Vector3(relative.x, 0, relative.z)).rotation : yaw.rotation;
                Vector3 adjusted = world.affine_inverse().xform(position);
                bool upper = projected ? adjusted.y >= 0 : adjusted.y < 0;
                pitch = Axis(Vector3(0, projected ? -adjusted.y : adjusted.y, adjusted.z), upper ? parameters.pitch_positive : -parameters.pitch_negative).rotation;
            }

            Basis turn = yaw.direction.length_squared() > minimum_axis_squared ? Basis(yaw.direction, angle) : Basis::from_scale(lengths(local.basis));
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

            return { angle_between(bounded, facing) <= tolerance, (determinant > 0) - (determinant < 0) };
        }
    };

    // The eyes share a clock and a region decision, but retain separate damped poses.
    template<int Count>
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
            for (int index = 0; index < Count; ++index)
                if (targets[index].check(parameters(index, source), Transform3D(Basis(), local[index].origin), true).inside)
                    return true;

            return false;
        }

        void begin(uint32_t duration, uint32_t delay)
        {
            for (int index = 0; index < Count; ++index)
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

            for (int index = 0; index < Count; ++index)
            {
                Parameters old = parameters(index, input.previous);
                float yaw = controllers[index].side ? old.yaw_negative : old.yaw_positive;
                Transform3D candidate(Basis(up, yaw), local[index].origin);

                if (targets[index].check(old, candidate, false, distance).inside)
                {
                    for (int side = 0; side < Count; ++side)
                        controllers[side].side = !controllers[side].side;

                    break;
                }
            }
        }

        bool avert() const
        {
            int nearest = 0;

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
            bool wrap = true;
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

                    for (int index = 0; index < Count; ++index)
                        local[index] = controllers[index].cached;

                    return;
                }

                if constexpr (eyes)
                {
                    Vector3 relative = targets[0].parent.affine_inverse().xform(targets[0].position) - local[0].origin;
                    shared_pitch = Axis(Vector3(0, -relative.y, relative.z), relative.y >= 0 ? selected.pitch_positive : -selected.pitch_negative).rotation;
                }
                else
                {
                    algorithm = Algorithm::projected;
                }
            }

            for (int index = 0; index < Count; ++index)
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
                        constexpr float gain_scale = .005f;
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
                    case Algorithm::immediate_region:
                        CRASH_NOW();
                }
            }
        }

        void sample(bool mutate)
        {
            evaluate(mutate);

            if constexpr (eyes)
                for (int index = 0; index < Count; ++index)
                    correct_openness(local[index], parameters(index, input.selected), input.openness);
        }

        void update(const Transform3D* parents)
        {
            constexpr float eye_separation = .25f;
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

            for (int index = 0; index < Count; ++index)
            {
                targets[index] = { parents[index], index ? input.target + offset : input.target - offset, index ? input.convergence : -input.convergence };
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

                for (int index = 0; index < Count; ++index)
                {
                    controllers[index].cached = local[index];
                    local[index] = controllers[index].previous.interpolate_with(local[index], weight);
                }

                // The neck transition shares its active byte with the aversion flag.
                if (!eyes && input.selected.algorithm == Algorithm::averted)
                    clock.away = clock.active;

                if (input.selected.uses_region() && inside(input.selected) != (clock.region != 0))
                {
                    for (int index = 0; index < Count; ++index)
                        controllers[index].current = local[index];

                    sample(true);
                }
            }

            for (int index = 0; index < Count; ++index)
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

                    for (int axis = 0; axis < 3; ++axis)
                        basis.set_column(axis, basis.get_column(axis).normalized() * scale[axis]);
                }

                local[0].origin = origins[0];
            }
        }
    };

    template<int Count>
    void gaze(Clock* clock, Controller* controllers, const GazeInput* input, Transform3D* poses)
    {
        Gaze<Count> tracking{ *clock, controllers, *input, poses, {}, advance(input->delta, clock->fraction) };
        tracking.update(poses + Count);
    }

    enum class Phase : int
    {
        opening = -1,
        waiting = 0,
        closing = 1
    };

    struct Blink
    {
        double clock;
        int due, duration, repeat;
        Phase phase;
    };

    int blink_duration()
    {
        constexpr int duration_divisor = 0x28f;
        constexpr int minimum_duration = 150;
        return aa::runtime_random::draw() / duration_divisor + minimum_duration;
    }

    void close_eyes(Blink* state, int now)
    {
        constexpr int repeat_divisor = 0x2aaa;
        state->duration = blink_duration();
        state->due = int(uint32_t(now) + state->duration);
        state->repeat = aa::runtime_random::draw() / repeat_divisor + 1;
        state->phase = Phase::closing;
    }

    float blink(Blink* state, double delta)
    {
        constexpr int scale = 30;
        constexpr int wait_multiplier = 200;
        state->clock += std::max(0., delta) * milliseconds_per_second;
        int now = int(std::min(state->clock, double(INT32_MAX)));
        int remaining = int(uint32_t(state->due) - now);
        float fraction = std::max(remaining, 0) / float(state->duration);
        float openness = maximum_openness;
        switch (state->phase)
        {
            case Phase::waiting:
                if (now > state->due)
                    close_eyes(state, now);

                break;
            case Phase::opening:
                openness *= 1 - fraction;
                if (now > state->due)
                {
                    float bucket = (aa::runtime_random::draw() / (aa::runtime_random::maximum / scale)) / float(scale);
                    state->due = int(uint32_t(now) + int((2 - bucket) * bucket * scale) * wait_multiplier);
                    state->phase = Phase::waiting;
                }

                break;
            case Phase::closing:
                openness *= fraction;
                if (now > state->due && --state->repeat < 1)
                {
                    state->duration = blink_duration();
                    state->due = int(uint32_t(now) + state->duration);
                    state->phase = Phase::opening;
                }

                break;
        }

        return std::clamp(openness, 0.f, maximum_openness);
    }

    float preview_blink(float* clock, float delta)
    {
        constexpr float closing = .08f;
        constexpr float opening = .14f;
        constexpr float duration = .22f;
        constexpr float minimum_pause = 1.5f;
        constexpr float pause_range = 3;
        *clock += delta;
        float closure = *clock < closing ? *clock / closing : (duration - *clock) / opening;

        if (*clock >= duration)
            *clock = -(minimum_pause + pause_range * aa::runtime_random::fraction());

        return std::clamp(closure, 0.f, 1.f);
    }

    struct Mouth
    {
        double fraction;
        uint32_t elapsed, interval;
        float previous, target;
    };

    struct Width
    {
        float maximum, minimum, openness;
    };

    uint32_t interval()
    {
        constexpr int interval_range = 101;
        constexpr int minimum_interval = 100;
        return aa::runtime_random::draw() % interval_range + minimum_interval;
    }

    float mouth(Mouth* state, double delta, const Width* limits)
    {
        constexpr uint32_t transition = 50;
        constexpr float minimum_openness = 2;
        constexpr double coordinate_scale = 10;
        constexpr float unit = .1f;
        state->elapsed += std::min(advance(delta, state->fraction), uint32_t(INT32_MAX));

        if (state->elapsed >= state->interval)
        {
            // 0x511490 discards overshoot and schedules at most one new width.
            state->elapsed = 0;
            state->interval = interval();
            state->previous = state->target;
            state->target = 1;
            double low = std::trunc(limits->minimum * coordinate_scale);
            double high = std::trunc(limits->maximum * coordinate_scale);

            if (low >= INT32_MIN && high <= INT32_MAX && high >= low && high - low < INT32_MAX)
                state->target = (aa::runtime_random::draw() % (int(high - low) + 1) + int(low)) * unit;
        }

        float progress = std::min(state->elapsed, transition) * (1.f / transition);
        return limits->openness >= minimum_openness ? (state->target - state->previous) * progress + state->previous : 1;
    }

    struct Shimmer
    {
        double fraction;
        uint32_t clock;
        int phase;
    };

    float shimmer(Shimmer* state, double delta)
    {
        constexpr uint32_t duration = 50;
        constexpr float amplitude = .009f;
        state->clock = std::min(duration, state->clock + advance(delta, state->fraction));
        float progress = state->clock * (1.f / duration);
        float start = state->phase ? amplitude : -amplitude;

        if (state->clock == duration)
        {
            state->clock = 0;
            state->phase = !state->phase;
        }

        return start + (-start - start) * (3 - 2 * progress) * progress * progress;
    }

    float seek_shimmer(double seconds)
    {
        constexpr int stroke = 50;
        const int elapsed = int(std::fmod(seconds, .1) * 1000) + stroke / 2;
        Shimmer state{ 0, uint32_t(elapsed % stroke), elapsed / stroke % 2 };

        return shimmer(&state, 0);
    }

    struct Transition
    {
        double begin, end;
        int previous, current, active;
    };

    void select_expression(Transition* state, int expression, double now)
    {
        constexpr double duration = 150;
        if (expression == state->current)
            return;

        state->previous = state->current;
        state->current = expression;
        state->begin = now;
        state->end = now + duration;
        state->active = true;
    }

    float progress(Transition* state, double now)
    {
        if (!state->active || now >= state->end)
        {
            state->active = false;
            return 1;
        }

        double elapsed = now - state->begin;
        double duration = state->end - state->begin;
        return duration == 0 || elapsed == 0 ? 0 : float(elapsed / duration);
    }

    struct ExpressionState
    {
        Transition eyes, mouth, brow;
        double milliseconds;
        float eye_weight, mouth_weight, brow_weight, mouth_sample;
    };

    static_assert(sizeof(ExpressionState) == 120);

    void select_channels_at_time(ExpressionState& state, int eyes, int mouth, int brow)
    {
        select_expression(&state.eyes, eyes, state.milliseconds);
        select_expression(&state.mouth, mouth, state.milliseconds);
        select_expression(&state.brow, brow, state.milliseconds);
    }

    struct MouthTiming
    {
        float start, frame, cycle;
    };

    void advance_expression(ExpressionState& state, double seconds, const MouthTiming& timing)
    {
        constexpr double milliseconds_per_second = 1000;
        state.milliseconds += std::max(0.0, seconds) * milliseconds_per_second;
        state.eye_weight = progress(&state.eyes, state.milliseconds);
        state.mouth_weight = progress(&state.mouth, state.milliseconds);
        state.brow_weight = progress(&state.brow, state.milliseconds);
        state.mouth_sample = timing.cycle > 0 ? timing.start + std::fmod(timing.frame, timing.cycle) : timing.start;
    }

    float coordinate(float openness, float maximum, float minimum)
    {
        float range = std::min(maximum, openness_cap) - minimum;
        float finite = std::isfinite(openness) ? openness : 0;
        return minimum + range * std::clamp(finite, 0.f, maximum_openness) * (1.f / maximum_openness);
    }

    struct BrowKey
    {
        int frame;
        Vector3 position;
    };

    struct Brow
    {
        uint64_t rig;
        int bone;
        float openness, maximum;
        int expression;
    };

    float brow_time(int expression, float openness, float maximum)
    {
        constexpr int first_fixed = 4;
        constexpr int last_fixed = 7;
        return expression >= first_fixed && expression <= last_fixed ? std::min(maximum, openness_cap) : coordinate(openness, maximum, 0);
    }

    Vector3 brow_position(const BrowKey* keys, int count, const Brow* request)
    {
        const float time = brow_time(request->expression, request->openness, request->maximum);
        int index = 0;

        while (index < count && time > keys[index].frame)
            ++index;

        if (index == 0 || index == count)
            return keys[std::min(index, count - 1)].position;

        const BrowKey& first = keys[index - 1];
        const BrowKey& last = keys[index];

        return first.position.lerp(last.position, (time - first.frame) / (last.frame - first.frame));
    }

    void brow(const BrowKey* keys, int count, const Brow& request)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(request.rig));
        if (!rig || unsigned(request.bone) >= unsigned(rig->get_bone_count()))
            return;

        auto pose = rig->rest(request.bone);
        if (count)
            pose.origin = brow_position(keys, count, &request);

        rig->set_bone_pose(request.bone, pose);
    }

    constexpr int samples = 10;

    struct Blend
    {
        int lower;
        float fraction;

        void write(float* weights, float amount) const
        {
            weights[lower] = amount * (1 - fraction);
            weights[lower + 1] = amount * fraction;
        }

        void write_transition(float* weights, float progress) const
        {
            float blend = std::clamp(progress, 0.f, 1.f);
            write(weights, 1 - blend);
            write(weights + samples, blend);
        }
    };

    Blend sample(float openness, const float* times)
    {
        int lower = 0;

        while (lower < samples - 2 && openness > times[lower + 1])
            ++lower;

        float range = times[lower + 1] - times[lower];
        return { lower, range > 0 ? (openness - times[lower]) / range : 0 };
    }

    struct Morph
    {
        float eyes, mouth, eye_blend, mouth_blend, brow_blend, right_eye;
    };

    void morph(const Morph* request, const float* eye_times, const float* mouth_times, float* weights)
    {
        Blend eyes = sample(std::clamp(request->eyes, 0.f, maximum_openness), eye_times);
        Blend lips = sample(std::clamp(request->mouth, mouth_times[0], mouth_times[samples - 1]), mouth_times);
        std::fill_n(weights, samples * 8, 0.f);
        eyes.write_transition(weights, request->eye_blend);
        lips.write_transition(weights + samples * 2, request->mouth_blend);
        eyes.write_transition(weights + samples * 4, request->brow_blend);
        eyes.write(weights + samples * 6, 1);
        lips.write(weights + samples * 7, 1);
    }

    void photo(const Vector3* openness, const float* eye_times, const float* mouth_times, float* weights)
    {
        std::fill_n(weights, samples * 3, 0.f);
        sample(openness->x, eye_times).write(weights, 1);
        sample(openness->y, eye_times).write(weights + samples, 1);
        sample(std::min(openness->z, maximum_openness), mouth_times).write(weights + samples * 2, 1);

        // Photo mode exaggerates the closed-to-open displacement beyond the authored track.
        if (openness->z > maximum_openness)
        {
            float amount = openness->z / maximum_openness;
            weights[samples * 2] = 1 - amount;
            weights[samples * 3 - 1] = amount;
        }
    }

    enum class SamplingMode : int { unset = 0, playback = 1, photo = 2 };

    struct WeightState
    {
        Morph last;
        SamplingMode mode;
    };

    struct WeightRequest
    {
        Morph openness;
        SamplingMode mode;
        const float *eyes, *mouth;
    };

    static_assert(sizeof(WeightState) == 28 && sizeof(WeightRequest) == 48);

    int update_weights(WeightState& state, const WeightRequest& request, float* weights)
    {
        const auto& pose = request.openness;
        const auto& last = state.last;
        if (state.mode == request.mode && pose.eyes == last.eyes && pose.mouth == last.mouth && pose.eye_blend == last.eye_blend && pose.mouth_blend == last.mouth_blend && pose.brow_blend == last.brow_blend && pose.right_eye == last.right_eye)
            return 0;

        switch (request.mode)
        {
            case SamplingMode::unset:
                return 0;
            case SamplingMode::photo:
            {
                const Vector3 openness(pose.eyes, pose.right_eye, pose.mouth);
                photo(&openness, request.eyes, request.mouth, weights);
                break;
            }
            case SamplingMode::playback:
                morph(&pose, request.eyes, request.mouth, weights);
                break;
        }

        state = { pose, request.mode };
        return 1;
    }

    struct Key
    {
        int first, last;
        float fraction;
    };

    void accumulate(const Key* keys, const float* channel, float* weights)
    {
        for (int index = 0; index < samples * 2; ++index)
        {
            float weight = channel[index];

            if (weight == 0 || keys[index].first < 0)
                continue;

            const Key& key = keys[index];
            weights[key.first] += (1 - key.fraction) * weight;
            weights[key.last] += key.fraction * weight;
        }
    }

    struct MouthExpression
    {
        float maximum, minimum, start;
        int index, timed;
    };

    struct MouthInput
    {
        float openness, weight, drop;
        int keyed;
    };

    struct Tongue
    {
        Basis rotation_axes, translation_axes;
        Vector3 forward_travel, downward_travel, extension_travel;
        Transform3D base, motion;
        float extension, width;
        int has_motion;
        MouthExpression expression;
        MouthInput mouth;
    };

    static_assert(sizeof(Tongue) == 252 && sizeof(MouthExpression) == 20 && sizeof(MouthInput) == 16);

    struct PhotoMouth
    {
        float openness, extension;
    };

    void photo_mouth(float mouth, float extension, const float* sample, PhotoMouth& result)
    {
        result = { sample ? *sample : std::min(mouth, maximum_openness), extension / maximum_openness };
    }

    void bind_tongue(Tongue* tongue, const Basis* parent, const Basis* head, const Vector3* ends)
    {
        Basis orientation = head->orthonormalized();
        Basis inverse = parent->inverse();
        tongue->rotation_axes = parent->orthonormalized().transposed() * orientation;
        tongue->translation_axes = inverse * orientation;
        float length = ends[0].distance_to(ends[1]);
        Basis axes = inverse * *head;
        tongue->forward_travel = axes.get_column(2) * length;
        tongue->downward_travel = -axes.get_column(1) * length;
        constexpr float extension_drop = .30f;
        tongue->extension_travel = tongue->forward_travel + tongue->downward_travel * extension_drop;
    }

    float tongue_frame(Tongue& tongue, const MouthInput& input, const MouthExpression* selection)
    {
        auto& expression = tongue.expression;
        auto& mouth = tongue.mouth;
        if (selection)
        {
            bool same_start = expression.timed == selection->timed && (!selection->timed || expression.start == selection->start);
            mouth = { same_start ? mouth.openness : selection->start, 0, 0, 0 };
            expression = *selection;
        }
        else
        {
            mouth = input;
        }

        if (mouth.keyed)
            return coordinate(mouth.openness, maximum_openness, 0);

        return expression.timed ? mouth.openness : expression.index * samples + coordinate(mouth.openness, expression.maximum, expression.minimum);
    }

    void tongue_pose(Tongue* tongue, Transform3D* local, const MouthInput* vowel)
    {
        if (vowel)
        {
            constexpr float maximum_drop = .45f;
            constexpr float depth_clearance = .1f;
            tongue->base = *local;
            tongue->base.origin += tongue->downward_travel * (maximum_drop * vowel->drop) - tongue->forward_travel * (depth_clearance * vowel->weight);
        }

        *local = tongue->base;
        // DEVIATION: the native XA seats the tongue inside the mouth. Photo mode can extend it along the head's forward axis.
        local->origin += tongue->extension_travel * tongue->extension;

        if (tongue->has_motion)
        {
            local->origin += tongue->translation_axes.xform(tongue->motion.origin);
            local->basis = tongue->rotation_axes * tongue->motion.basis * tongue->rotation_axes.transposed() * local->basis;
        }

        local->basis = local->basis.scaled_local(Vector3(tongue->width, 1, 1));
    }

    void tongue_width(Tongue& tongue, uint64_t handle, int bone, float width)
    {
        tongue.width = width;
        if (bone < 0)
            return;

        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(handle));
        ERR_FAIL_NULL(rig);
        Transform3D pose;
        tongue_pose(&tongue, &pose, nullptr);
        rig->set_bone_pose(bone, pose);
    }

    struct TongueJoint
    {
        int32_t track, root;
        Transform3D rest;
    };

    struct TongueBatch
    {
        uint64_t rig;
        const TongueJoint* joints;
        const Transform3D* samples;
        Transform3D head;
        int32_t count, width_bone;
    };

    static_assert(sizeof(TongueJoint) == 56 && sizeof(TongueBatch) == 80);

    void apply_tongue(Tongue* tongue, const TongueBatch* batch)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(batch->rig));
        ERR_FAIL_NULL(rig);
        ERR_FAIL_COND(batch->count > rig->get_bone_count());

        for (int bone = 0; bone < batch->count; ++bone)
        {
            const TongueJoint& joint = batch->joints[bone];
            Transform3D local = joint.track < 0 ? joint.rest : batch->samples[joint.track];

            if (bone == batch->width_bone)
                tongue_pose(tongue, &local, &tongue->mouth);
            else if (joint.root)
                local = aa::compose(batch->head, local);

            rig->set_bone_pose(bone, local);
        }
    }

    void target(Transform3D* anchor, const Transform3D* base, const Transform3D* offset, const Vector3* center)
    {
        anchor->origin = anchor->xform(*center);
        *anchor = aa::compose(aa::compose(*anchor, *base), *offset);
    }

    struct PaletteBinding
    {
        uint64_t instance, geometry;
    };

    struct Channels
    {
        bool left, right, mouth, brows;
    };

    static_assert(sizeof(PaletteBinding) == 16 && sizeof(Channels) == 4);

    void mask_photo(float* weights, const Channels& channels)
    {
        auto* brows = weights + samples * 3;
        if (channels.brows)
            std::copy_n(weights, samples * 2, brows);
        else
            std::fill_n(brows, samples * 2, 0.f);

        if (!channels.left)
            std::fill_n(weights, samples, 0.f);

        if (!channels.right)
            std::fill_n(weights + samples, samples, 0.f);

        if (!channels.mouth)
            std::fill_n(weights + samples * 2, samples, 0.f);
    }

    void set_weight(MeshInstance3D& mesh, int slot, float weight)
    {
        if (mesh.get_blend_shape_value(slot) != weight)
            mesh.set_blend_shape_value(slot, weight);
    }

    void set_weights(uint64_t handle, int offset, const float* weights, int count)
    {
        auto* mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(handle));
        if (!mesh)
            return;

        count = std::min(count, mesh->get_blend_shape_count() - offset);
        for (int i = 0; i < count; ++i)
            set_weight(*mesh, offset + i, weights[i]);
    }

    void apply_palette(const PaletteBinding* bindings, int count, const float* weights, int length)
    {
        for (int i = 0; i < count; ++i)
        {
            const auto& binding = bindings[i];
            auto* instance = ObjectDB::get_instance<MeshInstance3D>(ObjectID(binding.instance));
            if (!instance)
                continue;

            const auto geometry = instance->get_mesh();
            if (geometry.is_null() || geometry->get_instance_id() != ObjectID(binding.geometry))
                continue;

            const Vector<int> sources = geometry->get_meta(SNAME("_aa_palette"));
            const int slots = std::min(int(sources.size()), instance->get_blend_shape_count());
            for (int slot = 0; slot < slots; ++slot)
            {
                const int source = sources[slot];
                set_weight(*instance, slot, source < length ? weights[source] : 0.f);
            }
        }
    }

    void copy_shapes(MeshInstance3D& source, MeshInstance3D& destination)
    {
        const int count = std::min(source.get_blend_shape_count(), destination.get_blend_shape_count());
        for (int i = 0; i < count; ++i)
            set_weight(destination, i, source.get_blend_shape_value(i));
    }

    void copy_weights(uint64_t source, uint64_t destination)
    {
        auto* from = ObjectDB::get_instance<MeshInstance3D>(ObjectID(source));
        auto* to = ObjectDB::get_instance<MeshInstance3D>(ObjectID(destination));
        if (from && to)
            copy_shapes(*from, *to);
    }

    struct shadow_pair
    {
        uint64_t source, caster;
    };

    void sync_casters(const shadow_pair* pairs, int count)
    {
        for (int i = 0; i < count; ++i)
        {
            auto* source = ObjectDB::get_instance<MeshInstance3D>(ObjectID(pairs[i].source));
            auto* caster = ObjectDB::get_instance<MeshInstance3D>(ObjectID(pairs[i].caster));
            if (!source || !caster)
                continue;

            const Ref<Mesh> mesh = source->get_mesh();
            if (caster->get_mesh() != mesh)
                caster->set_mesh(mesh);

            copy_shapes(*source, *caster);
        }
    }


    enum class draw_group : int { early, stencil, camera };

    struct draw_key
    {
        draw_group group;
        int priority;
        float distance;
    };

    struct draw_command
    {
        uint64_t instance, mesh, skin, caster;
        int first, count;
        float depth;
        int shapes;
    };

    struct draw_surface
    {
        uint64_t color, outline, material;
    };

    struct draw_transform
    {
        uint64_t instance;
        int parent, visible;
        Transform3D world;
    };

    static_assert(sizeof(draw_transform) == 64);

    void update_transforms(draw_transform* branches, int count)
    {
        for (int i = 1; i < count; ++i)
        {
            auto& branch = branches[i];
            const auto& parent = branches[branch.parent];
            branch.visible = parent.visible;
            if (!branch.visible)
                continue;

            if (!branch.instance)
            {
                branch.world = parent.world;
                continue;
            }

            auto* node = ObjectDB::get_instance<Node3D>(ObjectID(branch.instance));
            branch.visible = node && node->is_visible();
            if (branch.visible)
                branch.world = aa::compose(parent.world, node->get_transform());
        }
    }

    struct draw_bounds
    {
        uint64_t rig;
        int bone, key;
        Transform3D world;
        Vector3 minimum, maximum;
    };

    struct draw_batch
    {
        const draw_command* commands;
        const draw_surface* surfaces;
        draw_key* keys;
        int* order;
        const draw_bounds* bounds;
        int count, bounds_count;
        Vector3 eye;
    };

    static_assert(sizeof(draw_bounds) == 88 && sizeof(draw_batch) == 64);

    struct draw_cursor
    {
        int frame, offset;
    };

    void sort_draws(const draw_batch& batch)
    {
        auto precedes = [&](int left, int right)
        {
            const auto& a = batch.keys[left];
            const auto& b = batch.keys[right];
            if (a.group != b.group)
                return a.group < b.group;

            if (a.group != draw_group::camera)
                return left < right;

            if (a.priority != b.priority)
                return a.priority > b.priority;

            if (a.distance != b.distance)
            {
                if (std::isnan(a.distance))
                    return std::isnan(b.distance) && left > right;

                return std::isnan(b.distance) || a.distance > b.distance;
            }

            return left > right;
        };

        // Repair last frame's order, bounding insertion work after a camera cut.
        int moves = 0;
        int* order = batch.order;
        for (int i = 1; i < batch.count; ++i)
        {
            int current = order[i];
            int position = i;
            while (position && precedes(current, order[position - 1]))
            {
                order[position] = order[position - 1];
                --position;
                if (++moves == batch.count)
                {
                    order[position] = current;
                    std::sort(order, order + batch.count, precedes);
                    return;
                }
            }
            order[position] = current;
        }
    }

    template<class T>
    uint64_t resource_id(const Ref<T>& resource)
    {
        return resource.is_valid() ? uint64_t(resource->get_instance_id()) : 0;
    }

    void submit_surface(MeshInstance3D& source, uint64_t id, const draw_command& command, int offset)
    {
        auto* draw = ObjectDB::get_instance<MeshInstance3D>(ObjectID(id));
        float depth = command.depth + offset;
        if (draw->get_sorting_offset() != depth)
            draw->set_sorting_offset(depth);

        if (command.shapes)
            copy_shapes(source, *draw);
    }

    draw_cursor submit_draws(const draw_batch* batch, draw_cursor cursor)
    {
        if (!cursor.frame)
        {
            uint64_t current = 0;
            AACharacterRig* rig = nullptr;
            for (int i = 0; i < batch->bounds_count; ++i)
            {
                const auto& entry = batch->bounds[i];
                if (entry.rig && entry.rig != current)
                {
                    current = entry.rig;
                    rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(current));
                }

                if (entry.rig && (!rig || unsigned(entry.bone) >= unsigned(rig->get_bone_count())))
                    return {-1, entry.bone};

                const auto world = entry.rig ? aa::compose(entry.world, rig->get_bone_global_pose(entry.bone)) : entry.world;
                batch->keys[entry.key].distance = batch->eye.distance_to(world.xform(entry.minimum)) + batch->eye.distance_to(world.xform(entry.maximum));
            }

            sort_draws(*batch);
        }

        for (; cursor.frame < batch->count; ++cursor.frame)
        {
            const auto& command = batch->commands[batch->order[cursor.frame]];
            if (!command.instance)
                break;

            auto* source = ObjectDB::get_instance<MeshInstance3D>(ObjectID(command.instance));
            if (!source || resource_id(source->get_mesh()) != command.mesh || resource_id(source->get_skin()) != command.skin)
                break;

            int offset = cursor.offset;
            for (int i = 0; i < command.count; ++i)
            {
                const auto& surface = batch->surfaces[command.first + i];
                if (resource_id(source->get_active_material(i)) != surface.material)
                    return cursor;

                submit_surface(*source, surface.color, command, offset++);
                if (surface.outline)
                    submit_surface(*source, surface.outline, command, offset++);
            }

            if (command.shapes && command.caster)
                copy_shapes(*source, *ObjectDB::get_instance<MeshInstance3D>(ObjectID(command.caster)));

            cursor.offset = offset;
        }

        return cursor;
    }

    enum class Side : int { both, left, right };

    struct ShapeMesh
    {
        Vector3 *positions, *normals;
        const Vector3 *first, *last, *first_normals, *last_normals;
        int count;
        float amount;
    };

    struct Mapping
    {
        const uint16_t *vertices, *indices;
        const int* owners;
        const Vector3* fitted;
        int count, limit, channel;
        Side side;
    };

    static_assert(sizeof(ShapeMesh) == 56 && sizeof(Mapping) == 48);

    bool includes(Side side, const Vector3* fitted, int vertex)
    {
        return side == Side::both || (fitted[vertex].x >= 0) == (side == Side::left);
    }

    void interpolate_shape(const ShapeMesh& mesh, const Mapping& mapping)
    {
        for (int i = 0; i < mapping.count; ++i)
        {
            const int vertex = mapping.vertices[i];
            const int index = mapping.indices[i];
            if (vertex >= mesh.count || index >= mapping.limit || mapping.owners[vertex] != mapping.channel || !includes(mapping.side, mapping.fitted, vertex))
                continue;

            mesh.positions[vertex] = mesh.first == mesh.last ? mesh.first[index] : mesh.first[index].lerp(mesh.last[index], mesh.amount);
            if (mesh.normals)
                mesh.normals[vertex] = mesh.first_normals[index].lerp(mesh.last_normals[index], mesh.amount).normalized();
        }
    }

    struct shape_packet
    {
        simd::lane chunks[3];

        static shape_packet side_mask(const Vector3* fitted, Side side)
        {
            using namespace simd;
            #if defined(__aarch64__) || defined(_M_ARM64)
            lane x = vld3q_f32(&fitted->x).val[0];
            #else
            lane x = _mm256_setr_ps(fitted[0].x, fitted[1].x, fitted[2].x, fitted[3].x, fitted[4].x, fitted[5].x, fitted[6].x, fitted[7].x);
            #endif
            lane active = greater_equal(x, zero_lane());
            if (side == Side::right)
                active = flip_bits(active, equal(zero_lane(), zero_lane()));

            // Replicate each vertex decision across its contiguous XYZ components.
            #if defined(__aarch64__) || defined(_M_ARM64)
            shape_packet mask;
            float32x4x3_t axes = {{active, active, active}};
            vst3q_f32(reinterpret_cast<float*>(mask.chunks), axes);
            return mask;
            #else
            return {{
                _mm256_permutevar8x32_ps(active, _mm256_setr_epi32(0, 0, 0, 1, 1, 1, 2, 2)),
                _mm256_permutevar8x32_ps(active, _mm256_setr_epi32(2, 3, 3, 3, 4, 4, 4, 5)),
                _mm256_permutevar8x32_ps(active, _mm256_setr_epi32(5, 5, 6, 6, 6, 7, 7, 7))
            }};
            #endif
        }

        static bool any_changed(simd::lane mask)
        {
            using namespace simd;
            return !all_lanes(flip_bits(mask, equal(zero_lane(), zero_lane())));
        }

        template<bool both>
        static simd::lane apply(const Vector3* first, const Vector3* last, Vector3* output, const shape_packet& mask)
        {
            using namespace simd;
            shape_packet neutral, sampled;
            std::memcpy(neutral.chunks, first, sizeof(neutral));
            std::memcpy(sampled.chunks, last, sizeof(sampled));
            lane changed = zero_lane();
            for (int chunk = 0; chunk < 3; ++chunk)
            {
                auto same = equal(neutral.chunks[chunk], sampled.chunks[chunk]);
                if constexpr (both)
                {
                    changed = either(changed, flip_bits(same, equal(zero_lane(), zero_lane())));
                }
                else
                {
                    changed = either(changed, clear_bits(same, mask.chunks[chunk]));
                    sampled.chunks[chunk] = select(mask.chunks[chunk], sampled.chunks[chunk], neutral.chunks[chunk]);
                }
            }

            if (!both || output != last)
                std::memcpy(output, sampled.chunks, sizeof(sampled));

            return changed;
        }
    };

    static_assert(sizeof(shape_packet) == sizeof(Vector3) * simd::width);

    template<bool both>
    int compose_endpoint(const ShapeMesh& mesh, const Vector3* fitted, Side side)
    {
        using namespace simd;
        lane changes = zero_lane();
        int i = 0;
        for (; i <= mesh.count - int(width); i += width)
        {
            shape_packet mask {};
            if constexpr (!both)
                mask = shape_packet::side_mask(fitted + i, side);

            changes = either(changes, shape_packet::apply<both>(mesh.first + i, mesh.last + i, mesh.positions + i, mask));
            changes = either(changes, shape_packet::apply<both>(mesh.first_normals + i, mesh.last_normals + i, mesh.normals + i, mask));

            if (both && mesh.positions == mesh.last && mesh.normals == mesh.last_normals && shape_packet::any_changed(changes))
                return true;
        }

        bool changed = shape_packet::any_changed(changes);
        for (; i < mesh.count; ++i)
        {
            const bool active = both || includes(side, fitted, i);
            mesh.positions[i] = active ? mesh.last[i] : mesh.first[i];
            mesh.normals[i] = active ? mesh.last_normals[i] : mesh.first_normals[i];
            changed |= active && (mesh.positions[i] != mesh.first[i] || mesh.normals[i] != mesh.first_normals[i]);
        }

        return changed;
    }

    int compose_shape(const ShapeMesh& mesh, const Vector3* fitted, Side side)
    {
        if (mesh.amount == 0)
        {
            if (mesh.positions != mesh.first)
                std::copy_n(mesh.first, mesh.count, mesh.positions);
            if (mesh.normals != mesh.first_normals)
                std::copy_n(mesh.first_normals, mesh.count, mesh.normals);

            return false;
        }

        if (mesh.amount == 1)
            return side == Side::both ? compose_endpoint<true>(mesh, fitted, side) : compose_endpoint<false>(mesh, fitted, side);

        bool changed = false;
        for (int i = 0; i < mesh.count; ++i)
        {
            if (!includes(side, fitted, i))
            {
                mesh.positions[i] = mesh.first[i];
                mesh.normals[i] = mesh.first_normals[i];
                continue;
            }

            mesh.positions[i] = mesh.first[i].lerp(mesh.last[i], mesh.amount);
            mesh.normals[i] = mesh.first_normals[i].lerp(mesh.last_normals[i], mesh.amount).normalized();
            changed |= mesh.positions[i] != mesh.first[i] || mesh.normals[i] != mesh.first_normals[i];
        }

        return changed;
    }


    struct Vertex
    {
        Vector3 position, normal;
        Vector2 uv;
        Vector3 weights;
        uint32_t bones;
    };

    static_assert(sizeof(Vertex) == 48);

    Vector3 read_vector(const Vector3* samples, int index)
    {
        // Packed XA keys may begin at an unaligned byte offset.
        Vector3 point;
        std::memcpy(&point, reinterpret_cast<const uint8_t*>(samples) + index * sizeof(Vector3), sizeof(point));
        return point;
    }

    void write_vertices(Vertex* target, const Mapping& mapping, const ShapeMesh& mesh)
    {
        for (int i = 0; i < mapping.count; ++i)
        {
            const int vertex = mapping.vertices[i];
            const int index = mapping.indices[i];
            if (vertex >= mesh.count || index >= mapping.limit)
                continue;

            const auto position = read_vector(mesh.first, index);
            target[vertex].position = mesh.first == mesh.last ? position : position.lerp(read_vector(mesh.last, index), mesh.amount);
            if (mesh.first_normals)
            {
                const auto normal = read_vector(mesh.first_normals, index);
                target[vertex].normal = mesh.first_normals == mesh.last_normals ? normal : normal.lerp(read_vector(mesh.last_normals, index), mesh.amount);
            }
        }
    }

    struct Adjustment
    {
        struct Endpoint
        {
            Quaternion rotation;
            Vector3 position, scale;
        } first, last;
        int percent, mode;
        enum Mode { move = 1, rotate = 2, scale = 4 };
    };

    static_assert(sizeof(Adjustment) == 88);

    void adjust(Transform3D& local, const Adjustment* changes, int count)
    {
        for (int i = 0; i < count; ++i)
        {
            const auto& change = changes[i];
            const float blend = change.percent * .01f;
            if (change.mode & Adjustment::move)
                local.origin = change.first.position.lerp(change.last.position, blend);

            if (change.mode & Adjustment::rotate)
            {
                const auto rotation = change.first.rotation.slerp(change.last.rotation, blend).normalized();
                local.basis = Basis(rotation).scaled_local(local.basis.get_scale_abs());
            }

            if (change.mode & Adjustment::scale)
            {
                const auto scale = local.basis.get_scale_abs();
                auto target = change.first.scale.lerp(change.last.scale, blend);
                for (int axis = 0; axis < 3; ++axis)
                    target[axis] = scale[axis] == 0 ? 0 : target[axis] / scale[axis];

                local.basis = local.basis.scaled_local(target);
            }
        }
    }

    void scale_eye(Transform3D& local, int width, int height)
    {
        const float horizontal = width * .01f;
        const float vertical = height * .01f;
        local.basis = local.basis.scaled_local(Vector3(.85f + horizontal * .25f, .80f + vertical * .20f, .50f + vertical * .55f));
    }


    struct Geometry
    {
        const Vertex* vertices;
        Vector3 *positions, *normals;
        Transform3D frame;
    };

    struct SurfaceInput
    {
        Geometry open, closed;
        Vector2* uvs;
        int* joints;
        float* weights;
        const int* slots;
        const Transform3D *bones, *blink;
        int count, fallback;
    };

    static_assert(sizeof(Geometry) == 72 && sizeof(SurfaceInput) == 200);

    void copy_vertex(const Geometry& mesh, int index)
    {
        mesh.positions[index] = mesh.vertices[index].position;
        mesh.normals[index] = mesh.vertices[index].normal.normalized();
    }

    void copy_geometry(const Geometry& mesh, int count)
    {
        for (int i = 0; i < count; ++i)
            copy_vertex(mesh, i);
    }

    void add_vertex(const Geometry& mesh, int index, const Transform3D& bone, float weight)
    {
        const auto& vertex = mesh.vertices[index];
        mesh.positions[index] += bone.xform(vertex.position) * weight;
        mesh.normals[index] += bone.basis.xform(vertex.normal) * weight;
    }

    void finish_vertex(const Geometry& mesh, int index, float total)
    {
        const auto& vertex = mesh.vertices[index];
        mesh.positions[index] = total > 0 ? mesh.positions[index] / total : mesh.frame.xform(vertex.position);
        mesh.normals[index] = (total > 0 ? mesh.normals[index] : mesh.frame.basis.xform(vertex.normal)).normalized();
    }

    template<bool skinned>
    void prepare_vertices(const SurfaceInput& input)
    {
        constexpr int influences = 4;
        for (int i = 0; i < input.count; ++i)
        {
            const auto& vertex = input.open.vertices[i];
            if (input.uvs)
                input.uvs[i] = vertex.uv;

            if constexpr (skinned)
            {
                copy_vertex(input.open, i);
                if (input.closed.positions)
                    copy_vertex(input.closed, i);
            }

            float total = 0;
            const int start = i * influences;
            for (int j = 0; input.slots && j < influences; ++j)
            {
                const auto bone = uint8_t(vertex.bones >> (8 * j));
                if (bone == UINT8_MAX)
                    continue;

                const float weight = j == 3 ? 1 - vertex.weights.x - vertex.weights.y - vertex.weights.z : vertex.weights[j];
                if (weight <= 0)
                    continue;

                const int slot = input.slots[bone];
                if (slot < 0)
                    continue;

                if constexpr (skinned)
                {
                    input.joints[start + j] = slot;
                    input.weights[start + j] = weight;
                }
                else
                {
                    add_vertex(input.open, i, input.bones[slot], weight);
                    if (input.closed.positions)
                        add_vertex(input.closed, i, input.blink ? input.blink[slot] : input.bones[slot], weight);
                }

                total += weight;
            }

            if constexpr (!skinned)
            {
                finish_vertex(input.open, i, total);
                if (input.closed.positions)
                    finish_vertex(input.closed, i, total);
            }
            else if (total == 0)
            {
                input.joints[start] = input.fallback;
                input.weights[start] = 1;
            }
            else if (total != 1)
            {
                float* weights = input.weights + start;
#if defined(__aarch64__) || defined(_M_ARM64)
                simd::store_values(weights, simd::quotient(simd::load_values(weights), simd::splat(total)));
#else
                _mm_storeu_ps(weights, _mm_div_ps(_mm_loadu_ps(weights), _mm_set1_ps(total)));
#endif
            }
        }
    }

    void prepare_surface(const SurfaceInput& input)
    {
        if (input.joints)
            prepare_vertices<true>(input);
        else
            prepare_vertices<false>(input);
    }

    struct FigureSection
    {
        const uint16_t* indices;
        const Vector3* normals;
        const Vector2* uvs;
    };

    void fit_section(Vertex* vertices, const FigureSection* groups, int count, int size)
    {
        const auto& first = groups[0];
        const auto& last = groups[1];
        const float weight = size <= 50 ? size * .02f : 1.f;
        for (int i = 0; i < count; ++i)
        {
            auto& vertex = vertices[first.indices[i]];
            if (first.normals && last.normals)
                vertex.normal = first.normals[i].lerp(last.normals[i], weight);
            if (first.uvs && last.uvs)
                vertex.uv = first.uvs[i].lerp(last.uvs[i], weight);
        }
    }

    void sample_times(float* times, float maximum, float minimum, const Vector2* cycle)
    {
        int count = 0;
        if (cycle)
        {
            times[count++] = cycle->x;
            times[count++] = cycle->x + cycle->y * .5f;
            times[count++] = cycle->x + cycle->y;
        }
        else
        {
            const float range = std::min(maximum, openness_cap) - minimum;
            times[count++] = 0;
            times[count++] = maximum_openness;
            if (range != 0)
            {
                for (int i = 1; i < samples - 1; ++i)
                {
                    const float time = (i - minimum) * maximum_openness / range;
                    if (time > 0 && time < maximum_openness)
                        times[count++] = time;
                }
            }

            std::sort(times, times + count);
            count = int(std::unique(times, times + count) - times);
        }

        while (count < samples)
        {
            int largest = 0;
            for (int i = 1; i < count - 1; ++i)
                if (times[i + 1] - times[i] > times[largest + 1] - times[largest])
                    largest = i;

            const float midpoint = (times[largest] + times[largest + 1]) * .5f;
            std::move_backward(times + largest + 1, times + count, times + count + 1);
            times[largest + 1] = midpoint;
            ++count;
        }
    }


    void select_key(const int* times, int count, float time, Key* selection)
    {
        for (int i = 0; i + 1 < count; ++i)
        {
            if (time >= times[i] && time <= times[i + 1])
            {
                *selection = { i, i + 1, (time - times[i]) / (times[i + 1] - times[i]) };
                return;
            }
        }

        const int index = time >= times[count - 1] ? count - 1 : 0;
        *selection = { index, index, 0 };
    }


    enum class ExpressionMode : int { current = 0, previous = 1, baked = 2, palette = 3, timed = 4 };
    enum class MorphChannel : int { none = -1, eyes = 0, mouth = 1, brows = 2 };

    struct ExpressionSource
    {
        int eyes, previous_eyes, mouth, previous_mouth, brow, previous_brow, style;
        float eye_limit, mouth_limit, mouth_minimum, start;
        int timed;
    };

    struct ChannelExpression
    {
        int current, previous;
        float maximum, minimum;
    };

    struct ExpressionSelection
    {
        ChannelExpression eyes, mouth, brows;
    };

    struct ExpressionRequest
    {
        ChannelExpression channel;
        float openness;
        ExpressionMode mode;
        MorphChannel kind;
        int style;
    };

    static_assert(sizeof(ExpressionRequest) == 32 && sizeof(ExpressionSource) == 48 && sizeof(ExpressionSelection) == 48);
    constexpr int brows_per_style = 7;

    void select_channels(const ExpressionSource& source, ExpressionSelection& selection)
    {
        const int brow = source.style * brows_per_style;
        selection.eyes = { source.eyes, source.previous_eyes < 0 ? source.eyes : source.previous_eyes, source.eye_limit, 0 };
        selection.brows = { brow + source.brow, brow + (source.previous_brow < 0 ? source.brow : source.previous_brow), source.eye_limit, 0 };
        selection.mouth = source.timed ? ChannelExpression{ 0, 0, source.start, 0 } : ChannelExpression{ source.mouth, source.previous_mouth < 0 ? source.mouth : source.previous_mouth, source.mouth_limit, source.mouth_minimum };
    }

    Key expression_block(const int* times, int count, int expression, float openness)
    {
        const auto* first = std::lower_bound(times, times + count, expression, [](int time, int index) { return time / samples < index; });
        if (first == times + count || *first / samples != expression)
            return { -1, -1, 0 };

        const auto* last = first + 1;
        while (last < times + count && *last / samples == expression)
            ++last;

        Key key;
        select_key(first, int(last - first), float(expression) * samples + openness, &key);
        key.first += int(first - times);
        key.last += int(first - times);

        return key;
    }

    void resolve_expression(const int* times, int count, const ExpressionRequest& request, Key& result)
    {
        if (!count)
        {
            result = { -1, -1, 0 };
            return;
        }

        const auto& channel = request.channel;
        const int neutral = request.kind == MorphChannel::brows ? request.style * brows_per_style : 0;
        float position = request.openness;
        switch (request.mode)
        {
            case ExpressionMode::timed:
                select_key(times, count, position, &result);
                return;
            case ExpressionMode::palette:
                result = expression_block(times, count, neutral + channel.current, coordinate(position, maximum_openness, 0));
                return;
            case ExpressionMode::baked:
                position = coordinate(position, channel.maximum, channel.minimum);
                break;
            case ExpressionMode::current:
            case ExpressionMode::previous:
                break;
        }

        result = expression_block(times, count, channel.current, position);
        if (result.first < 0)
        {
            if (request.mode == ExpressionMode::baked)
                position = request.kind == MorphChannel::mouth ? 0 : coordinate(maximum_openness, maximum_openness, 0);

            result = expression_block(times, count, neutral, position);
        }

        if (request.mode != ExpressionMode::previous || result.first < 0 || channel.current == channel.previous)
            return;

        // The previous pair shares the current expression's interpolation fraction.
        const Key old = expression_block(times, count, channel.previous, position);
        if (old.first >= 0)
        {
            result.first = old.first;
            result.last = old.last;
        }
    }

    enum class AppearanceMode : int { timed = 1, eyes = 3, alternate = 4, mouth = 5, brows = 6 };

    struct Appearance
    {
        AppearanceMode mode;
        int style, eyes, mouth, brow, restore;
        float eye_opening, eye_limit, mouth_opening, mouth_limit, mouth_minimum;
    };

    struct AppearanceKey
    {
        int time, available;
    };

    struct AppearanceSelection
    {
        int first = -1, last = -1;
        float blend = 0;
        int closed = -1;
    };

    static_assert(sizeof(Appearance) == 44 && sizeof(AppearanceSelection) == 16);

    void select_appearance(const AppearanceKey* keys, int count, const Appearance& source, AppearanceSelection& result)
    {
        result = {};
        if (!count)
            return;

        const float eyes = coordinate(source.eye_opening, source.eye_limit, 0);
        int neutral;
        float time;
        switch (source.mode)
        {
            case AppearanceMode::eyes:
            case AppearanceMode::alternate:
                neutral = samples - 1;
                time = source.eyes * samples + eyes;
                break;
            case AppearanceMode::mouth:
                neutral = 0;
                time = source.mouth * samples + coordinate(source.mouth_opening, source.mouth_limit, source.mouth_minimum);
                break;
            case AppearanceMode::brows:
                neutral = source.style * brows_per_style * samples + samples - 1;
                time = (source.style * brows_per_style + source.brow) * samples + eyes;
                break;
            case AppearanceMode::timed:
            default:
                return;
        }

        const int block = int(std::floor(time / samples));
        const int closed = source.eyes * samples;
        int first = -1, last = -1, fallback = -1;
        const bool blink = source.mode == AppearanceMode::eyes || source.mode == AppearanceMode::alternate;
        for (int i = 0; i < count; ++i)
        {
            const auto& key = keys[i];
            if (key.time == neutral && key.available)
                fallback = key.time;

            if (blink && (key.time == 0 || key.time == closed))
                result.closed = key.available ? key.time : -1;

            if (key.time / samples != block)
                continue;

            if (first < 0)
                first = i;

            last = i;
        }

        if (first < 0)
        {
            result.first = result.last = fallback;
            return;
        }

        for (int i = first; i < last; ++i)
        {
            if (time < keys[i].time || time > keys[i + 1].time || !keys[i].available || !keys[i + 1].available)
                continue;

            result.first = keys[i].time;
            result.last = keys[i + 1].time;
            result.blend = (time - result.first) / (result.last - result.first);
            if (source.mode != AppearanceMode::brows || !source.restore)
                return;

            // Restored cards apply the brow style twice and reuse the cover interval fraction.
            const float restored = uint8_t(2 * source.style * brows_per_style) * samples + eyes;
            for (int j = 0; j + 1 < count; ++j)
            {
                if (keys[j].time % samples == 0 && keys[j].time <= restored && restored <= keys[j + 1].time && keys[j].available && keys[j + 1].available)
                {
                    result.first = keys[j].time;
                    result.last = keys[j + 1].time;
                    break;
                }
            }

            return;
        }

        const auto& endpoint = keys[time <= keys[first].time ? first : last];
        if (endpoint.available)
            result.first = result.last = endpoint.time;
    }

    void bind_palette(const PaletteBinding& binding, const int* slots, int count)
    {
        auto* mesh = ObjectDB::get_instance<Mesh>(ObjectID(binding.geometry));
        if (!mesh)
            return;

        Vector<int> sources;
        sources.resize(count);
        if (count)
            std::copy_n(slots, count, sources.ptrw());

        mesh->set_meta(SNAME("_aa_palette"), sources);
    }


    enum class Effect : int { blush = 0, lines = 1, tears = 2, highlights = 3 };

    struct Overlay
    {
        uint64_t mesh;
        Effect effect;
        int surface;
        uint64_t material;
        float opacity;
        int has_tint;
        Vector4 tint;
    };

    struct EffectInput
    {
        float blush, lines;
        int tear_mode, highlights;
    };

    struct MotionEffects
    {
        float blush, lines, tears, hide;
        float base_blush, base_lines;
        int tear_mode, show_tears, highlights, override_blush, override_lines, override_tears;
    };

    struct EffectState
    {
        float applied[4];
        int initialized;
    };

    static_assert(sizeof(Overlay) == 48 && sizeof(EffectInput) == 16 && sizeof(MotionEffects) == 48 && sizeof(EffectState) == 20);

    bool tears_visible(int mode)
    {
        constexpr int tears = 1;
        constexpr int tears_and_shimmer = 3;
        return mode == tears || mode == tears_and_shimmer;
    }

    Ref<ShaderMaterial> simple_overlay(MeshInstance3D& mesh, int surface)
    {
        Ref<ShaderMaterial> material = mesh.get_surface_override_material(surface);
        if (material.is_valid() && material->get_shader().is_valid() && material->get_shader()->get_path() == "res://game/shaders/characters/encounter_simple_body.gdshader")
            return material;

        return {};
    }

    void apply_effects(const Overlay* overlays, int count, const EffectInput& input)
    {
        for (int i = 0; i < count; ++i)
        {
            const auto& overlay = overlays[i];
            auto* mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(overlay.mesh));
            if (!mesh)
                continue;

            if (overlay.effect == Effect::highlights)
            {
                if (input.highlights >= 0)
                    mesh->set_visible(input.highlights != 0);

                continue;
            }

            if (overlay.effect == Effect::tears)
            {
                mesh->set_visible(tears_visible(input.tear_mode));
                continue;
            }

            const auto alpha = overlay.effect == Effect::lines ? input.lines : input.blush;
            const auto opacity = std::isfinite(alpha) ? std::clamp(alpha, 0.f, 1.f) : 0.f;
            mesh->set_visible(opacity > 0);
            const auto geometry = mesh->get_mesh();
            if (geometry.is_null())
                continue;

            for (int surface = 0; surface < geometry->get_surface_count(); ++surface)
            {
                Ref<ShaderMaterial> simple = simple_overlay(*mesh, surface);
                Ref<ShaderMaterial> shader;
                if (simple.is_null())
                    shader = mesh->get_active_material(surface);
                else if (mesh->has_meta(SNAME("ordinary_mesh_material")))
                    shader = mesh->get_meta(SNAME("ordinary_mesh_material"));
                else if (simple->has_meta(SNAME("ordinary_surface_material")))
                    shader = simple->get_meta(SNAME("ordinary_surface_material"));
                else
                    shader = geometry->surface_get_material(surface);

                if (shader.is_null())
                    continue;

                shader->set_shader_parameter(SNAME("opacity"), opacity);
                if (simple.is_valid())
                    simple->set_shader_parameter(SNAME("material_alpha"), opacity);
            }
        }
    }

    void motion_effects(const Overlay* overlays, int count, const MotionEffects& input, EffectState& state)
    {
        const bool tears = tears_visible(input.tear_mode) || (input.tear_mode == 0 && input.show_tears);
        const float strengths[] = {
            !input.override_blush && input.blush > 0 ? input.blush : input.base_blush,
            !input.override_lines && input.lines > 0 ? input.lines : input.base_lines,
            !input.override_tears && input.tears > 0 ? input.tears : float(tears),
            input.hide > 0 || input.highlights ? 1 - input.hide : 0
        };

        if (state.initialized && std::equal(std::begin(strengths), std::end(strengths), state.applied))
            return;

        for (int i = 0; i < count; ++i)
        {
            const auto& overlay = overlays[i];
            const int channel = int(overlay.effect);
            if (state.initialized && strengths[channel] == state.applied[channel])
                continue;

            auto* mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(overlay.mesh));
            auto* material = ObjectDB::get_instance<Material>(ObjectID(overlay.material));
            if (!mesh || !material)
                continue;

            const float opacity = overlay.opacity * strengths[channel];
            mesh->set_visible(opacity > 0);
            if (auto* shader = Object::cast_to<ShaderMaterial>(material))
            {
                if (overlay.has_tint)
                    shader->set_shader_parameter(SNAME("tint"), Vector4(overlay.tint.x, overlay.tint.y, overlay.tint.z, opacity));
                else
                    shader->set_shader_parameter(SNAME("opacity"), opacity);
            }
            else if (auto* standard = Object::cast_to<BaseMaterial3D>(material))
            {
                Color albedo = standard->get_albedo();
                albedo.a = opacity;
                standard->set_albedo(albedo);
            }

            Ref<ShaderMaterial> simple = simple_overlay(*mesh, overlay.surface);
            if (simple.is_valid())
                simple->set_shader_parameter(SNAME("material_alpha"), opacity);
        }

        std::copy_n(strengths, 4, state.applied);
        state.initialized = 1;
    }

    struct EyeBinding
    {
        int observation, iris;
    };

    struct Eyes
    {
        EyeBinding right, left;
    };

    struct EyePoses
    {
        Transform3D right, left;
    };

    static_assert(sizeof(Brow) == 24 && sizeof(Eyes) == 16 && sizeof(EyePoses) == 96);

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

    void apply_eyes(uint64_t id, const Eyes& eyes, const EyePoses* poses, const Vector2& degrees)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
        if (!rig)
            return;

        const Basis rotation = poses ? Basis() : Basis::from_euler(Vector3(-Math::deg_to_rad(degrees.y), Math::deg_to_rad(degrees.x), 0));
        apply_eye(*rig, eyes.right, poses ? &poses->right : nullptr, rotation);
        apply_eye(*rig, eyes.left, poses ? &poses->left : nullptr, rotation);
    }
}

const void* aa::face_api()
{
    static const struct
    {
        decltype(&gaze<1>) neck;
        decltype(&gaze<2>) eyes;
        decltype(&close_eyes) initialize_blink;
        decltype(&blink) update_blink;
        decltype(&interval) initialize_mouth;
        decltype(&mouth) update_mouth;
        decltype(&shimmer) update_shimmer;
        decltype(&select_channels_at_time) select;
        decltype(&advance_expression) advance;
        decltype(&coordinate) sample_coordinate;
        decltype(&brow) sample_brow;
        decltype(&update_weights) sample_morph;
        decltype(&photo) sample_photo;
        decltype(&accumulate) add_weights;
        decltype(&target) resolve_target;
        decltype(&apply_eyes) eye_pose;
        decltype(&bind_tongue) tongue_binding;
        decltype(&tongue_frame) sample_tongue;
        decltype(&tongue_width) width_pose;
        decltype(&apply_tongue) submit_tongue;
        decltype(&preview_blink) preview;
        decltype(&set_weights) set_weights_fn;
        decltype(&apply_palette) apply_palette_fn;
        decltype(&copy_weights) copy_weights_fn;
        decltype(&mask_photo) mask_photo_fn;
        decltype(&interpolate_shape) interpolate_shape_fn;
        decltype(&compose_shape) compose_shape_fn;
        decltype(&write_vertices) write_vertices_fn;
        decltype(&adjust) adjust_fn;
        decltype(&scale_eye) scale_eye_fn;
        decltype(&copy_geometry) copy_geometry_fn;
        decltype(&prepare_surface) prepare_surface_fn;
        decltype(&fit_section) fit_section_fn;
        decltype(&sample_times) sample_times_fn;
        decltype(&bind_palette) bind_palette_fn;
        decltype(&seek_shimmer) seek_shimmer_fn;
        decltype(&resolve_expression) resolve_expression_fn;
        decltype(&select_channels) select_channels_fn;
        decltype(&select_appearance) select_appearance_fn;
        decltype(&apply_effects) apply_effects_fn;
        decltype(&motion_effects) motion_effects_fn;
        decltype(&brow_time) brow_time_fn;
        decltype(&photo_mouth) photo_mouth_fn;
        decltype(&sync_casters) sync_casters_fn;
        decltype(&submit_draws) submit_draws_fn;
        decltype(&update_transforms) update_transforms_fn;
    } api = { gaze<1>, gaze<2>, close_eyes, blink, interval, mouth, shimmer, select_channels_at_time, advance_expression, coordinate, brow, update_weights, photo, accumulate, target, apply_eyes, bind_tongue, tongue_frame, tongue_width, apply_tongue, preview_blink, set_weights, apply_palette, copy_weights, mask_photo, interpolate_shape, compose_shape, write_vertices, adjust, scale_eye, copy_geometry, prepare_surface, fit_section, sample_times, bind_palette, seek_shimmer, resolve_expression, select_channels, select_appearance, apply_effects, motion_effects, brow_time, photo_mouth, sync_casters, submit_draws, update_transforms };

    return &api;
}
