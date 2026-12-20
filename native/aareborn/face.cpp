#include "face.h"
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

    using Draw = int (*)();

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

    int blink_duration(Draw draw)
    {
        constexpr int duration_divisor = 0x28f;
        constexpr int minimum_duration = 150;
        return draw() / duration_divisor + minimum_duration;
    }

    void close_eyes(Blink* state, int now, Draw draw)
    {
        constexpr int repeat_divisor = 0x2aaa;
        state->duration = blink_duration(draw);
        state->due = int(uint32_t(now) + state->duration);
        state->repeat = draw() / repeat_divisor + 1;
        state->phase = Phase::closing;
    }

    float blink(Blink* state, double delta, Draw draw)
    {
        constexpr int random_maximum = 0x7fff;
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
                    close_eyes(state, now, draw);

                break;
            case Phase::opening:
                openness *= 1 - fraction;
                if (now > state->due)
                {
                    float bucket = (draw() / (random_maximum / scale)) / float(scale);
                    state->due = int(uint32_t(now) + int((2 - bucket) * bucket * scale) * wait_multiplier);
                    state->phase = Phase::waiting;
                }

                break;
            case Phase::closing:
                openness *= fraction;
                if (now > state->due && --state->repeat < 1)
                {
                    state->duration = blink_duration(draw);
                    state->due = int(uint32_t(now) + state->duration);
                    state->phase = Phase::opening;
                }

                break;
        }

        return std::clamp(openness, 0.f, maximum_openness);
    }

    float preview_blink(float* clock, float delta, float (*draw)())
    {
        constexpr float closing = .08f;
        constexpr float opening = .14f;
        constexpr float duration = .22f;
        constexpr float minimum_pause = 1.5f;
        constexpr float pause_range = 3;
        *clock += delta;
        float closure = *clock < closing ? *clock / closing : (duration - *clock) / opening;

        if (*clock >= duration)
            *clock = -(minimum_pause + pause_range * draw());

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

    uint32_t interval(Draw draw)
    {
        constexpr int interval_range = 101;
        constexpr int minimum_interval = 100;
        return draw() % interval_range + minimum_interval;
    }

    float mouth(Mouth* state, double delta, const Width* limits, Draw draw)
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
            state->interval = interval(draw);
            state->previous = state->target;
            state->target = 1;
            double low = std::trunc(limits->minimum * coordinate_scale);
            double high = std::trunc(limits->maximum * coordinate_scale);

            if (low >= INT32_MIN && high <= INT32_MAX && high >= low && high - low < INT32_MAX)
                state->target = (draw() % (int(high - low) + 1) + int(low)) * unit;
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
        float openness, maximum;
        int expression;
        Vector3 position;
    };

    void brow(const BrowKey* keys, int count, Brow* request)
    {
        constexpr int first_fixed = 4;
        constexpr int last_fixed = 7;
        float time = request->expression >= first_fixed && request->expression <= last_fixed ? std::min(request->maximum, openness_cap) : coordinate(request->openness, request->maximum, 0);
        int index = 0;

        while (index < count && time > keys[index].frame)
            ++index;

        if (index == 0 || index == count)
        {
            request->position = keys[std::min(index, count - 1)].position;
            return;
        }

        const BrowKey& first = keys[index - 1];
        const BrowKey& last = keys[index];
        request->position = first.position.lerp(last.position, (time - first.frame) / (last.frame - first.frame));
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
        float eyes, mouth, eye_blend, mouth_blend, brow_blend;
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

    struct Tongue
    {
        Basis rotation_axes, translation_axes;
        Vector3 forward_travel, downward_travel, extension_travel;
        Transform3D base, motion;
        float extension, width;
        int has_motion;
    };

    struct MouthPose
    {
        float openness, maximum, minimum, weight, drop;
        int expression, timed, keyed;
    };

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

    float tongue_frame(const MouthPose* pose)
    {
        if (pose->keyed)
            return coordinate(pose->openness, maximum_openness, 0);

        return pose->timed ? pose->openness : pose->expression * samples + coordinate(pose->openness, pose->maximum, pose->minimum);
    }

    void tongue_pose(Tongue* tongue, Transform3D* local, const MouthPose* vowel)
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

    void apply_tongue(Tongue* tongue, const MouthPose* pose, const TongueBatch* batch)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(batch->rig));
        ERR_FAIL_NULL(rig);
        ERR_FAIL_COND(batch->count > rig->get_bone_count());

        for (int bone = 0; bone < batch->count; ++bone)
        {
            const TongueJoint& joint = batch->joints[bone];
            Transform3D local = joint.track < 0 ? joint.rest : batch->samples[joint.track];

            if (bone == batch->width_bone)
                tongue_pose(tongue, &local, pose);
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

    void editor(Transform3D* pose, const Vector2* degrees)
    {
        Basis rotation = Basis::from_euler(Vector3(-Math::deg_to_rad(degrees->y), Math::deg_to_rad(degrees->x), 0));
        pose->basis = rotation * pose->basis;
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
        decltype(&select_expression) select;
        decltype(&progress) sample_progress;
        decltype(&coordinate) sample_coordinate;
        decltype(&brow) sample_brow;
        decltype(&morph) sample_morph;
        decltype(&photo) sample_photo;
        decltype(&accumulate) add_weights;
        decltype(&target) resolve_target;
        decltype(&editor) editor_pose;
        decltype(&bind_tongue) tongue_binding;
        decltype(&tongue_frame) sample_tongue;
        decltype(&tongue_pose) width_pose;
        decltype(&apply_tongue) submit_tongue;
        decltype(&preview_blink) preview;
    } api = { gaze<1>, gaze<2>, close_eyes, blink, interval, mouth, shimmer, select_expression, progress, coordinate, brow, morph, photo, accumulate, target, editor, bind_tongue, tongue_frame, tongue_pose, apply_tongue, preview_blink };

    return &api;
}
