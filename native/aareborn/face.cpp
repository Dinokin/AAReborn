#include "face.h"
#include "core/io/image.h"
#include "playback.h"
#include "runtime_random.h"
#include "scene/3d/mesh_instance_3d.h"
#include "scene/3d/camera_3d.h"
#include "scene/main/viewport.h"
#include "scene/resources/mesh.h"
#include "scene/resources/3d/skin.h"
#include "scene/resources/material.h"
#include "rig.h"
#include "transform_simd.h"
#include "core/math/transform_3d.h"
#include "core/math/vector2.h"
#include <algorithm>
#include <cmath>
#include <optional>

namespace
{
    constexpr float maximum_openness = 9;
    constexpr auto openness_cap = 8.99899959564209f;
    constexpr double milliseconds_per_second = 1000;
    constexpr Vector3 up(0, 1, 0);
    constexpr Vector3 forward(0, 0, 1);

    uint32_t advance(double seconds, double& fraction)
    {
        if (!std::isfinite(seconds) || seconds <= 0)
            return 0;

        double elapsed = seconds * milliseconds_per_second + fraction;
        auto milliseconds = static_cast<uint32_t>(std::min(elapsed, static_cast<double>(UINT32_MAX)));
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
        Basis rotation;

        explicit Axis(const Vector3& target, float cap = -1) : direction(forward.cross(target).normalized()), angle(angle_between(target, forward))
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

            if ((projected ? bound > 0 : bound >= 0) && angle >= bound)
                angle = wrap && angle > static_cast<float>(Math::PI) - bound ? static_cast<float>(Math::PI) - angle : bound;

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
                    shared_pitch = Axis(Vector3(0, -relative.y, relative.z), relative.y >= 0 ? selected.pitch_positive : -selected.pitch_negative).rotation;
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

    using Blink = aa::Blink;
    using Phase = aa::BlinkPhase;

    int blink_duration(RandomPCG& random)
    {
        constexpr auto duration_divisor = 0x28f;
        constexpr auto minimum_duration = 150;
        return aa::runtime_random::draw(random) / duration_divisor + minimum_duration;
    }

    void start_blink(Blink* state, int now, RandomPCG& random)
    {
        constexpr auto repeat_divisor = 0x2aaa;
        state->duration = blink_duration(random);
        state->due = static_cast<int>(static_cast<uint32_t>(now) + state->duration);
        state->repeat = aa::runtime_random::draw(random) / repeat_divisor + 1;
        state->phase = Phase::closing;
    }

    float blink_at(Blink* state, int now, RandomPCG& random)
    {
        constexpr auto scale = 30;
        constexpr auto wait_multiplier = 200;
        auto remaining = static_cast<int>(static_cast<uint32_t>(state->due) - now);
        float fraction = std::max(remaining, 0) / static_cast<float>(state->duration);
        float openness = maximum_openness;
        switch (state->phase)
        {
            case Phase::waiting:
                if (now > state->due)
                    start_blink(state, now, random);

                break;
            case Phase::opening:
                openness *= 1 - fraction;
                if (now > state->due)
                {
                    float bucket = (aa::runtime_random::draw(random) / (aa::runtime_random::maximum / scale)) / static_cast<float>(scale);
                    state->due = static_cast<int>(static_cast<uint32_t>(now) + static_cast<int>((2 - bucket) * bucket * scale) * wait_multiplier);
                    state->phase = Phase::waiting;
                }

                break;
            case Phase::closing:
                openness *= fraction;
                if (now > state->due && --state->repeat < 1)
                {
                    state->duration = blink_duration(random);
                    state->due = static_cast<int>(static_cast<uint32_t>(now) + state->duration);
                    state->phase = Phase::opening;
                }

                break;
        }

        return std::clamp(openness, 0.f, maximum_openness);
    }

    void close_eyes(Blink* state, int now)
    {
        start_blink(state, now, aa::runtime_random::generator());
    }

    float blink(Blink* state, double delta)
    {
        state->clock += std::max(0., delta) * milliseconds_per_second;
        auto now = static_cast<int>(std::min(state->clock, static_cast<double>(INT32_MAX)));
        return blink_at(state, now, aa::runtime_random::generator());
    }

    float preview_blink(float* clock, float delta)
    {
        constexpr auto closing = .08f;
        constexpr auto opening = .14f;
        constexpr auto duration = .22f;
        constexpr auto minimum_pause = 1.5f;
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

    uint32_t mouth_interval(RandomPCG& random)
    {
        constexpr auto interval_range = 101;
        constexpr auto minimum_interval = 100;
        return aa::runtime_random::draw(random) % interval_range + minimum_interval;
    }

    uint32_t interval()
    {
        return mouth_interval(aa::runtime_random::generator());
    }

    float mouth(Mouth* state, uint32_t elapsed, const Width* limits, RandomPCG& random)
    {
        constexpr uint32_t transition = 50;
        constexpr float minimum_openness = 2;
        constexpr double coordinate_scale = 10;
        constexpr auto unit = .1f;
        state->elapsed += elapsed;

        if (state->elapsed >= state->interval)
        {
            // 0x511490 discards overshoot and schedules at most one new width.
            state->elapsed = 0;
            state->interval = mouth_interval(random);
            state->previous = state->target;
            state->target = 1;
            double low = std::trunc(limits->minimum * coordinate_scale);
            double high = std::trunc(limits->maximum * coordinate_scale);

            if (low >= INT32_MIN && high <= INT32_MAX && high >= low && high - low < INT32_MAX)
                state->target = (aa::runtime_random::draw(random) % (static_cast<int>(high - low) + 1) + static_cast<int>(low)) * unit;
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
        constexpr auto amplitude = .009f;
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
        constexpr auto stroke = 50;
        const int elapsed = static_cast<int>(std::fmod(seconds, .1) * 1000) + stroke / 2;
        Shimmer state {0, static_cast<uint32_t>(elapsed % stroke), elapsed / stroke % 2};

        return shimmer(&state, 0);
    }

    enum class HighlightMode : int
    {
        clear,
        advance,
        seek,
        hold
    };

    float apply_shimmer(Shimmer& state, double seconds, uint64_t rig_id, HighlightMode mode)
    {
        float offset = 0;
        switch (mode)
        {
            case HighlightMode::advance:
                offset = shimmer(&state, seconds);
                break;
            case HighlightMode::seek:
                offset = seek_shimmer(seconds);
                break;
            case HighlightMode::clear:
                break;
            case HighlightMode::hold: default:
                return 0;
        }

        if (auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(rig_id)))
            aa::apply_expression(*rig, {1, offset, 1, 1});

        return offset;
    }

    struct ExpressionInput
    {
        uint64_t rig;
        Width limits;
        float eye_scale, highlight;
        HighlightMode mode;
    };

    static_assert(sizeof(ExpressionInput) == 32);

    float apply_mouth(Mouth& state, double delta, Shimmer& light, ExpressionInput& input)
    {
        auto elapsed = std::min(advance(delta, state.fraction), static_cast<uint32_t>(INT32_MAX));
        const float width = mouth(&state, elapsed, &input.limits, aa::runtime_random::generator());
        if (input.mode == HighlightMode::advance)
            input.highlight = shimmer(&light, delta);

        if (auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig)))
            aa::apply_expression(*rig, {width, input.mode == HighlightMode::clear ? 0.f : input.highlight, input.eye_scale, 0});

        return width;
    }

    struct PositionFace
    {
        Blink eyes;
        Mouth lips;
        uint64_t random_state;
        float openness, width;
    };

    static_assert(sizeof(PositionFace) == 64);

    void sample_position_face(PositionFace& face, double seconds, uint64_t seed, const ExpressionInput& input)
    {
        auto now = static_cast<int>(std::fmod(seconds * milliseconds_per_second, INT32_MAX / 2));
        RandomPCG random(seed);
        if (!face.eyes.duration || now < face.eyes.clock)
        {
            face = {};
            start_blink(&face.eyes, 0, random);
            face.openness = maximum_openness;
            face.width = 1;
            face.lips.interval = mouth_interval(random);
            face.lips.previous = face.lips.target = 1;
        }
        else
        {
            random.set_state(face.random_state);
        }

        // DEVIATION: seek directly between random events so frame rate and scrub history cannot change a pose.
        auto cursor = static_cast<int>(face.eyes.clock);
        while (cursor < now)
        {
            int next = std::min({now, std::max(cursor + 1, face.eyes.due + 1), cursor + static_cast<int>(face.lips.interval - face.lips.elapsed)});
            face.openness = blink_at(&face.eyes, next, random);
            face.width = mouth(&face.lips, next - cursor, &input.limits, random);
            cursor = next;
        }

        face.eyes.clock = now;
        face.random_state = random.get_state();
        float highlight = input.mode == HighlightMode::seek ? seek_shimmer(seconds) : 0;
        if (auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig)))
            aa::apply_expression(*rig, {face.width, highlight, input.eye_scale, 0});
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
        return duration == 0 || elapsed == 0 ? 0 : static_cast<float>(elapsed / duration);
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
        constexpr auto first_fixed = 4;
        constexpr auto last_fixed = 7;
        return expression >= first_fixed && expression <= last_fixed ? std::min(maximum, openness_cap) : coordinate(openness, maximum, 0);
    }

    Vector3 brow_position(const BrowKey* keys, int count, const Brow* request)
    {
        const float time = brow_time(request->expression, request->openness, request->maximum);
        auto index = 0;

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
        if (!rig || static_cast<unsigned>(request.bone) >= static_cast<unsigned>(rig->get_bone_count()))
            return;

        auto pose = rig->rest(request.bone);
        if (count)
            pose.origin = brow_position(keys, count, &request);

        rig->set_bone_pose(request.bone, pose);
    }

    constexpr auto samples = 10;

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
        auto lower = 0;

        while (lower < samples - 2 && openness > times[lower + 1])
            ++lower;

        float range = times[lower + 1] - times[lower];
        return {lower, range > 0 ? (openness - times[lower]) / range : 0};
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
        // Timed XA mouths use absolute frame coordinates, even with independently posed eyelids.
        if (mouth_times[0] > maximum_openness)
        {
            sample(std::clamp(openness->z, mouth_times[0], mouth_times[samples - 1]), mouth_times).write(weights + samples * 2, 1);
            return;
        }

        sample(std::min(openness->z, maximum_openness), mouth_times).write(weights + samples * 2, 1);

        // Photo mode exaggerates the closed-to-open displacement beyond the authored track.
        if (openness->z > maximum_openness)
        {
            float amount = openness->z / maximum_openness;
            weights[samples * 2] = 1 - amount;
            weights[samples * 3 - 1] = amount;
        }
    }

    enum class SamplingMode : int
    {
        unset = 0,
        playback = 1,
        photo = 2
    };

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

        state = {pose, request.mode};
        return 1;
    }

    struct Key
    {
        int first, last;
        float fraction;
    };

    void accumulate(const Key* keys, const float* channel, float* weights)
    {
        for (auto index = 0; index < samples * 2; ++index)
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
        result = {sample ? *sample : std::min(mouth, maximum_openness), extension / maximum_openness};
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
        constexpr auto extension_drop = .30f;
        tongue->extension_travel = tongue->forward_travel + tongue->downward_travel * extension_drop;
    }

    float tongue_frame(Tongue& tongue, const MouthInput& input, const MouthExpression* selection)
    {
        auto& expression = tongue.expression;
        auto& mouth = tongue.mouth;
        if (selection)
        {
            bool same_start = expression.timed == selection->timed && (!selection->timed || expression.start == selection->start);
            mouth = {same_start ? mouth.openness : selection->start, 0, 0, 0};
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
            constexpr auto maximum_drop = .45f;
            constexpr auto depth_clearance = .1f;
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

    struct TongueBinding
    {
        uint64_t rig;
        TongueJoint* joints;
        int width_bone, tip;
    };

    void bind_tongue_rig(Tongue* tongue, const TongueBinding& binding, const Basis* head)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(binding.rig));
        ERR_FAIL_NULL(rig);
        for (auto i = 0; i < rig->get_bone_count(); ++i)
            binding.joints[i].root = rig->get_bone_parent(i) < 0;
        if (binding.width_bone < 0)
            return;

        Vector3 ends[2] {};
        if (binding.tip >= 0)
        {
            ends[0] = rig->get_bone_global_rest(binding.width_bone).origin;
            ends[1] = rig->get_bone_global_rest(binding.tip).origin;
        }

        const int parent = rig->get_bone_parent(binding.width_bone);
        const Basis basis = parent < 0 ? Basis() : rig->get_bone_global_rest(parent).basis;
        bind_tongue(tongue, &basis, head, ends);
    }

    enum class TongueMode : int
    {
        playback,
        photo,
        authored
    };

    struct TongueBatch
    {
        uint64_t rig;
        const TongueJoint* joints;
        int32_t count, width_bone;
        aa::AppearanceMotion motion;
        Transform3D head;
        TongueMode mode;
        float sample;
    };

    static_assert(sizeof(TongueJoint) == 56 && sizeof(TongueBatch) == 112);

    void apply_tongue(Tongue* tongue, const MouthInput& input, const MouthExpression* selection, TongueBatch* batch)
    {
        if (batch->mode == TongueMode::playback)
        {
            batch->motion.coordinate = tongue_frame(*tongue, input, selection);
        }
        else
        {
            PhotoMouth pose;
            photo_mouth(input.openness, tongue->extension, batch->mode == TongueMode::authored ? &batch->sample : nullptr, pose);
            tongue->extension = pose.extension;
            batch->motion.coordinate = tongue_frame(*tongue, {pose.openness, 0, 0, 0}, nullptr);
        }

        aa::sample_appearance(batch->motion);

        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(batch->rig));
        ERR_FAIL_NULL(rig);
        ERR_FAIL_COND(batch->count > rig->get_bone_count());

        for (auto bone = 0; bone < batch->count; ++bone)
        {
            const TongueJoint& joint = batch->joints[bone];
            Transform3D local = joint.track < 0 ? joint.rest : batch->motion.output[joint.track];

            if (bone == batch->width_bone)
                tongue_pose(tongue, &local, &tongue->mouth);
            else if (joint.root)
                local = aa::compose(batch->head, local);

            rig->set_bone_pose(bone, local);
        }
    }

    struct JawMotion
    {
        Quaternion rotation;
        Vector3 travel;
    };

    JawMotion bind_jaw(const aa::AppearanceMotion::Track& track, const aa::keyframe* keys, float open)
    {
        Transform3D closed, opened;
        aa::sample_appearance({&track, keys, &closed, 1, 0});
        aa::sample_appearance({&track, keys, &opened, 1, open});

        return {opened.basis.get_rotation_quaternion() * closed.basis.get_rotation_quaternion().inverse(), opened.origin - closed.origin};
    }

    aa::pose_components capture_pose(const AACharacterRig& rig, int bone)
    {
        const auto& pose = rig.poses[bone];

        return {pose.rotation, pose.scale, pose.local.origin};
    }

    enum class FaceJointKind : int32_t
    {
        left_brow = 0,
        right_brow = 1,
        left_iris = 2,
        right_iris = 3,
        mouth = 4,
        tongue = 5
    };

    struct FaceJoint
    {
        int32_t bone;
        FaceJointKind kind;
        aa::pose_components baseline;
    };

    struct FaceRigs
    {
        uint64_t face, tongue;
        Vector3 extension;
        Quaternion jaw_rotation;
        Vector3 jaw_travel;
        uint64_t lips;
        float base_opening;
        int opening_sampled;
    };

    struct FaceAdjustments
    {
        float height_left, height_right, tilt_left, tilt_right;
        float squint_left, squint_right, iris_left, iris_right;
        float opening, width, corner_left, corner_right, extension;
        float tears, highlight_left, highlight_right;
    };

    static_assert(sizeof(FaceJoint) == 48 && sizeof(FaceRigs) == 72 && sizeof(FaceAdjustments) == 64);

    void adjust_brow(aa::pose_components& pose, float height, float tilt)
    {
        constexpr auto travel = .1f;
        constexpr auto radians = Math::deg_to_rad(20.f);
        pose.origin.y += height * travel;

        if (tilt != 0)
            pose.rotation = Quaternion(forward, tilt * radians) * pose.rotation;
    }

    struct LipGap
    {
        int lower, upper;
        float inverse_range;
    };

    void bind_lip_gap(uint64_t mesh_id, const Variant& targets, const Vector3* basis, const LipGap& lips)
    {
        auto* mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(mesh_id));
        ERR_FAIL_NULL(mesh);
        const Array shapes = targets;
        const float rest = basis[lips.upper].y - basis[lips.lower].y;
        PackedFloat32Array gaps;
        gaps.resize(shapes.size());
        float* weights = gaps.ptrw();
        for (auto i = 0; i < shapes.size(); ++i)
        {
            const Array shape = shapes[i];
            const PackedVector3Array positions = shape[Mesh::ARRAY_VERTEX];
            weights[i] = (positions[lips.upper].y - positions[lips.lower].y - rest) * lips.inverse_range;
        }

        mesh->set_meta(SNAME("_aa_lip_gap"), gaps);
    }

    float mouth_opening(uint64_t lips)
    {
        auto* instance = ObjectDB::get_instance<MeshInstance3D>(ObjectID(lips));
        if (!instance)
            return 0;

        const Ref<Mesh>& mesh = instance->get_mesh();
        if (mesh.is_null())
            return 0;

        const PackedFloat32Array gaps = mesh->get_meta(SNAME("_aa_lip_gap"), PackedFloat32Array());
        float opening = 0;
        for (auto i = 0; i < gaps.size(); ++i)
        {
            if (gaps[i] != 0)
                opening += gaps[i] * instance->get_blend_shape_value(i);
        }

        return opening;
    }

    void adjust_tongue(aa::pose_components& pose, FaceRigs& rigs, const FaceAdjustments& amounts)
    {
        if (amounts.opening != 0)
        {
            pose.rotation = Quaternion().slerp(rigs.jaw_rotation, amounts.opening) * pose.rotation;
            pose.origin += rigs.jaw_travel * amounts.opening;
        }

        if (amounts.extension == 0)
            return;

        if (!rigs.opening_sampled)
        {
            rigs.base_opening = mouth_opening(rigs.lips);
            rigs.opening_sampled = 1;
        }

        const float opening = std::clamp(rigs.base_opening + amounts.opening, 0.f, 1.f);
        float travel = amounts.extension;
        float drop = opening;
        if (travel > 0)
        {
            constexpr auto lip_clearance = .3f;
            constexpr auto taper_distance = .3f;
            constexpr auto taper = .28f;
            constexpr auto drop_distance = .5f;
            if (opening <= lip_clearance)
                return;

            // Clear the lower lip before following the jaw down.
            travel *= Math::smoothstep(lip_clearance, 1.f, opening);
            pose.scale.x *= 1 - taper * Math::smoothstep(0.f, taper_distance, travel);
            drop *= Math::smoothstep(0.f, drop_distance, travel);
        }

        // The stock extension vector already includes the drop of a fully open jaw.
        const Quaternion pitch = Quaternion().slerp(rigs.jaw_rotation, drop - 1);
        pose.origin += pitch.xform(rigs.extension) * travel;
    }

    void adjust_face_joints(FaceRigs& rigs, FaceJoint* joints, int count, const FaceAdjustments* amounts)
    {
        auto* face = ObjectDB::get_instance<AACharacterRig>(ObjectID(rigs.face));
        auto* tongue = rigs.tongue ? ObjectDB::get_instance<AACharacterRig>(ObjectID(rigs.tongue)) : nullptr;
        ERR_FAIL_NULL(face);
        ERR_FAIL_COND(rigs.tongue && !tongue);
        constexpr auto scale_range = .5f;
        if (!amounts)
            rigs.opening_sampled = 0;

        for (auto i = 0; i < count; ++i)
        {
            auto& joint = joints[i];
            auto* rig = joint.kind == FaceJointKind::tongue ? tongue : face;
            ERR_FAIL_INDEX(joint.bone, rig->get_bone_count());
            if (!amounts)
            {
                // Keep the original components so restoring never decomposes a rounded matrix.
                joint.baseline = capture_pose(*rig, joint.bone);
                continue;
            }

            auto pose = joint.baseline;
            switch (joint.kind)
            {
                case FaceJointKind::left_brow:
                    adjust_brow(pose, amounts->height_left, amounts->tilt_left);
                    break;
                case FaceJointKind::right_brow:
                    adjust_brow(pose, amounts->height_right, -amounts->tilt_right);
                    break;
                case FaceJointKind::left_iris:
                case FaceJointKind::right_iris:
                {
                    const float size = joint.kind == FaceJointKind::left_iris ? amounts->iris_left : amounts->iris_right;
                    const float scale = 1 + size * scale_range;
                    pose.scale.x *= scale;
                    pose.scale.z *= scale;
                    break;
                }
                case FaceJointKind::tongue:
                    adjust_tongue(pose, rigs, *amounts);
                    break;
                case FaceJointKind::mouth:
                    pose.scale.x *= 1 + amounts->width * scale_range;
                    break;
                default: ERR_FAIL();
            }

            rig->set_components(joint.bone, pose);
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
        int offset, count;
    };

    struct PaletteBatch
    {
        const PaletteBinding* bindings;
        const int* slots;
        int count;
    };

    static_assert(sizeof(PaletteBinding) == 24 && sizeof(PaletteBatch) == 24);

    void set_weight(MeshInstance3D& mesh, int slot, float weight)
    {
        if (mesh.get_blend_shape_value(slot) != weight)
            mesh.set_blend_shape_value(slot, weight);
    }

    struct ShapeUpdate
    {
        uint64_t instance;
        int from_end;
        float weight;
    };

    static_assert(sizeof(ShapeUpdate) == 16);

    void adjust_shapes(const ShapeUpdate* changes, int count)
    {
        for (auto i = 0; i < count;)
        {
            const auto id = changes[i].instance;
            auto* mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(id));
            ERR_FAIL_NULL(mesh);
            const int slots = mesh->get_blend_shape_count();
            do
            {
                const auto& change = changes[i++];
                if (slots >= change.from_end)
                    set_weight(*mesh, slots - change.from_end, change.weight);
            }
            while (i < count && changes[i].instance == id);
        }
    }

    void set_weights(uint64_t handle, int offset, const float* weights, int count)
    {
        auto* mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(handle));
        if (!mesh)
            return;

        count = std::min(count, mesh->get_blend_shape_count() - offset);
        for (auto i = 0; i < count; ++i)
            set_weight(*mesh, offset + i, weights[i]);
    }

    void apply_preview_blink(float* clock, float delta, const uint64_t* meshes, int count)
    {
        const float closure = preview_blink(clock, delta);
        for (auto i = 0; i < count; ++i)
            set_weights(meshes[i], 0, &closure, 1);
    }

    void apply_palette(const PaletteBatch& batch, const float* weights, int length)
    {
        for (auto i = 0; i < batch.count; ++i)
        {
            const auto& binding = batch.bindings[i];
            auto* instance = ObjectDB::get_instance<MeshInstance3D>(ObjectID(binding.instance));
            if (!instance)
                continue;

            const auto geometry = instance->get_mesh();
            if (geometry.is_null() || geometry->get_instance_id() != ObjectID(binding.geometry))
                continue;

            const int slots = std::min(binding.count, instance->get_blend_shape_count());
            for (auto slot = 0; slot < slots; ++slot)
            {
                const int source = batch.slots[binding.offset + slot];
                set_weight(*instance, slot, source < length ? weights[source] : 0.f);
            }
        }
    }

    void copy_shapes(MeshInstance3D& source, MeshInstance3D& destination)
    {
        const int count = std::min(source.get_blend_shape_count(), destination.get_blend_shape_count());
        for (auto i = 0; i < count; ++i)
            set_weight(destination, i, source.get_blend_shape_value(i));
    }

    struct WeightBinding
    {
        uint64_t mesh;
        int offset, source, count, tracks;
    };

    struct WeightTrack
    {
        int channel;
        Key keys[samples * 2];
    };

    struct WeightBatch
    {
        const WeightBinding* bindings;
        const WeightTrack* tracks;
        float* scratch;
        int count;
    };

    static_assert(sizeof(WeightBinding) == 24 && sizeof(WeightTrack) == 244 && sizeof(WeightBatch) == 32);

    void apply_weights(WeightState& state, const WeightRequest& request, const WeightBatch& batch)
    {
        float pose[samples * 8];
        if (!update_weights(state, request, pose))
            return;

        uint64_t current = 0;
        MeshInstance3D* mesh = nullptr;
        auto slots = 0;
        for (auto index = 0; index < batch.count; ++index)
        {
            const auto& binding = batch.bindings[index];
            if (current != binding.mesh)
            {
                current = binding.mesh;
                mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(current));
                slots = mesh ? mesh->get_blend_shape_count() : 0;
            }

            if (!mesh)
                continue;

            if (binding.tracks < 0)
            {
                const int count = std::min(binding.count, slots - binding.offset);
                for (auto i = 0; i < count; ++i)
                    set_weight(*mesh, binding.offset + i, pose[binding.source + i]);

                continue;
            }

            std::fill_n(batch.scratch, binding.count, 0.f);
            for (auto track = 0; track < binding.tracks; ++track)
            {
                const auto& mapping = batch.tracks[binding.source + track];
                accumulate(mapping.keys, pose + mapping.channel, batch.scratch);
            }
            const int count = std::min(binding.count, slots);
            for (auto i = 0; i < count; ++i)
                set_weight(*mesh, i, batch.scratch[i]);
        }
    }

    struct FaceFrame
    {
        Brow brow;
        const BrowKey* keys;
        ExpressionState* transition;
        double delta;
        MouthTiming timing;
        int key_count;
    };

    static_assert(sizeof(FaceFrame) == 64);

    void apply_frame(WeightState& state, WeightRequest& request, const WeightBatch& batch, const FaceFrame& frame)
    {
        if (frame.transition)
        {
            auto& transition = *frame.transition;
            advance_expression(transition, frame.delta, frame.timing);
            request.openness.mouth = transition.mouth_sample;
            if (request.mode == SamplingMode::playback)
            {
                request.openness.eye_blend = transition.eye_weight;
                request.openness.mouth_blend = transition.mouth_weight;
                request.openness.brow_blend = transition.brow_weight;
            }
        }

        apply_weights(state, request, batch);
        if (frame.brow.bone >= 0)
            brow(frame.keys, frame.key_count, frame.brow);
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
        for (auto i = 0; i < count; ++i)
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


    struct draw_command
    {
        uint64_t instance, mesh, skin, shape_target;
        int first, count;
        float depth;
        int shapes;
    };

    struct draw_surface
    {
        uint64_t passes[2], material;
    };

    struct draw_transform
    {
        uint64_t instance;
        int parent, visible, drawable;
        float depth;
        Transform3D world;
    };

    static_assert(sizeof(draw_transform) == 72);

    Vector3 update_branches(draw_transform* branches, int count, uint64_t camera_id)
    {
        auto* camera = ObjectDB::get_instance<Camera3D>(ObjectID(camera_id));
        const auto view = camera->is_inside_tree() ? camera->get_camera_transform() : camera->get_transform();
        const auto eye = view.origin;
        const bool orthographic = camera->get_projection() == Camera3D::PROJECTION_ORTHOGONAL;
        const float near_plane = camera->get_near();
        const Vector3 forward_axis = -view.basis.get_column(2);

        for (auto i = 1; i < count; ++i)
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
            if (!branch.visible)
                continue;

            branch.world = aa::compose(parent.world, node->get_transform());
            if (branch.drawable)
            {
                const auto displacement = branch.world.origin - eye;
                branch.depth = orthographic ? forward_axis.dot(displacement) - near_plane : displacement.length();
            }
        }

        return eye;
    }

    struct draw_view
    {
        uint64_t camera;
        Vector3 eye;
        int count;
    };

    struct draw_bounds
    {
        uint64_t rig;
        int branch, bone;
        float distance;
        Transform3D world;
        Vector3 minimum, maximum;
    };

    struct draw_batch
    {
        const draw_command* commands;
        const draw_surface* surfaces;
        const int* order;
        int count;
    };

    static_assert(sizeof(draw_view) == 24 && sizeof(draw_bounds) == 96 && sizeof(draw_batch) == 32);

    struct draw_cursor
    {
        int frame, offset;
    };

    int update_transforms(draw_transform* branches, int count, draw_bounds* bounds, const draw_view& view)
    {
        const auto eye = branches ? update_branches(branches, count, view.camera) : view.eye;
        uint64_t current = 0;
        AACharacterRig* rig = nullptr;
        for (auto i = 0; i < view.count; ++i)
        {
            auto& entry = bounds[i];
            if (branches && !branches[entry.branch].visible)
                continue;

            if (entry.rig && entry.rig != current)
            {
                current = entry.rig;
                rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(current));
            }

            if (entry.rig && (!rig || static_cast<unsigned>(entry.bone) >= static_cast<unsigned>(rig->get_bone_count())))
                return i;

            const auto& parent = branches ? branches[entry.branch].world : entry.world;
            const auto world = entry.rig ? aa::compose(parent, rig->get_bone_global_pose(entry.bone)) : branches ? aa::compose(parent, entry.world) : entry.world;
            entry.distance = eye.distance_to(world.xform(entry.minimum)) + eye.distance_to(world.xform(entry.maximum));
        }

        return -1;
    }

    template <class T>
    uint64_t resource_id(const Ref<T>& resource)
    {
        return resource.is_valid() ? static_cast<uint64_t>(resource->get_instance_id()) : 0;
    }

    struct shape_targets
    {
        static constexpr auto capacity = 3;
        MeshInstance3D* meshes[capacity];
        int count = 0;

        void sync(MeshInstance3D& source) const
        {
            if (count == 0)
                return;

            if (count == 1)
            {
                copy_shapes(source, *meshes[0]);
                return;
            }

            int limits[capacity];
            auto maximum = 0;
            for (auto target = 0; target < count; ++target)
            {
                limits[target] = meshes[target]->get_blend_shape_count();
                maximum = std::max(maximum, limits[target]);
            }

            maximum = std::min(maximum, source.get_blend_shape_count());
            for (auto slot = 0; slot < maximum; ++slot)
            {
                const auto weight = source.get_blend_shape_value(slot);
                for (auto target = 0; target < count; ++target)
                {
                    if (slot < limits[target])
                        set_weight(*meshes[target], slot, weight);
                }
            }
        }
    };

    draw_cursor submit_draws(const draw_batch* batch, draw_cursor cursor)
    {
        for (; cursor.frame < batch->count; ++cursor.frame)
        {
            const auto& command = batch->commands[batch->order[cursor.frame]];
            if (!command.instance)
                break;

            auto* source = ObjectDB::get_instance<MeshInstance3D>(ObjectID(command.instance));
            if (!source || resource_id(source->get_mesh()) != command.mesh || resource_id(source->get_skin()) != command.skin)
                break;

            int offset = cursor.offset;
            for (auto i = 0; i < command.count; ++i)
            {
                const auto& surface = batch->surfaces[command.first + i];
                if (resource_id(source->get_active_material(i)) != surface.material)
                    return cursor;

                shape_targets targets;
                for (uint64_t pass : surface.passes)
                {
                    if (!pass)
                        continue;

                    auto* draw = ObjectDB::get_instance<MeshInstance3D>(ObjectID(pass));
                    float depth = command.depth + offset++;
                    if (draw->get_sorting_offset() != depth)
                        draw->set_sorting_offset(depth);

                    if (command.shapes)
                        targets.meshes[targets.count++] = draw;
                }

                if (i + 1 == command.count && command.shape_target)
                    targets.meshes[targets.count++] = ObjectDB::get_instance<MeshInstance3D>(ObjectID(command.shape_target));

                targets.sync(*source);
            }

            if (command.count == 0 && command.shape_target)
                copy_shapes(*source, *ObjectDB::get_instance<MeshInstance3D>(ObjectID(command.shape_target)));

            cursor.offset = offset;
        }

        return cursor;
    }

    enum class Side : int
    {
        both,
        left,
        right
    };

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
        for (auto i = 0; i < mapping.count; ++i)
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
            shape_packet mask; float32x4x3_t axes = {{active, active, active}}; vst3q_f32(reinterpret_cast<float*>(mask.chunks), axes); return mask;
            #else
            return {{_mm256_permutevar8x32_ps(active, _mm256_setr_epi32(0, 0, 0, 1, 1, 1, 2, 2)), _mm256_permutevar8x32_ps(active, _mm256_setr_epi32(2, 3, 3, 3, 4, 4, 4, 5)), _mm256_permutevar8x32_ps(active, _mm256_setr_epi32(5, 5, 6, 6, 6, 7, 7, 7))}};
            #endif
        }

        static bool any_changed(simd::lane mask)
        {
            using namespace simd;
            return !all_lanes(flip_bits(mask, equal(zero_lane(), zero_lane())));
        }

        template <bool both>
        static simd::lane apply(const Vector3* first, const Vector3* last, Vector3* output, const shape_packet& mask)
        {
            using namespace simd;
            shape_packet neutral, sampled;
            std::memcpy(neutral.chunks, first, sizeof(neutral));
            std::memcpy(sampled.chunks, last, sizeof(sampled));
            lane changed = zero_lane();
            for (auto chunk = 0; chunk < 3; ++chunk)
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

    template <bool both>
    int compose_endpoint(const ShapeMesh& mesh, const Vector3* fitted, Side side)
    {
        using namespace simd;
        lane changes = zero_lane();
        auto i = 0;
        for (; i <= mesh.count - static_cast<int>(width); i += width)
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

        auto changed = false;
        for (auto i = 0; i < mesh.count; ++i)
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


    struct AdjustmentBasis
    {
        const Vector3 *positions, *normals;
        Side side;
        int corner, measure_lips;
    };

    struct AdjustmentResult
    {
        int changed;
        LipGap lips;
    };

    static_assert(sizeof(AdjustmentBasis) == 32 && sizeof(AdjustmentResult) == 16);

    // Normalized shapes are absolute. Transfer only the XA displacement onto the active mesh basis.
    AdjustmentResult adjustment_shape(const ShapeMesh& mesh, const AdjustmentBasis& basis)
    {
        AdjustmentResult result {};
        float lowest = 0;
        float highest = 0;
        for (auto i = 0; i < mesh.count; ++i)
        {
            mesh.positions[i] = basis.positions[i];
            mesh.normals[i] = basis.normals[i];
            if (!includes(basis.side, mesh.first, i))
                continue;

            auto offset = mesh.last[i] - mesh.first[i];
            if (basis.measure_lips)
            {
                // All expression meshes for this surface share the same XA vertex indices.
                if (i == 0 || offset.y < lowest)
                {
                    lowest = offset.y;
                    result.lips.lower = i;
                }
                if (i == 0 || offset.y > highest)
                {
                    highest = offset.y;
                    result.lips.upper = i;
                }
            }

            if (basis.corner)
            {
                // Fade the smile into the centre seam and keep the existing vowel and jaw opening.
                constexpr auto corner_distance = .12f;
                constexpr auto corner_lift = .03f;
                const float influence = Math::smoothstep(0.f, corner_distance, Math::abs(mesh.first[i].x));
                offset = Vector3(0, std::clamp(offset.y, -corner_lift, corner_lift) * influence, 0);
            }
            if (offset == Vector3())
                continue;

            result.changed = 1;
            mesh.positions[i] += offset;
            if (!basis.corner)
                mesh.normals[i] = (basis.normals[i] + (mesh.last_normals[i] - mesh.first_normals[i])).normalized();
        }

        if (highest - lowest > CMP_EPSILON)
            result.lips.inverse_range = 1.f / (highest - lowest);

        return result;
    }

    struct MorphVertex
    {
        Vector3 position, normal;
    };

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

    template <class Target>
    void write_vertices(Target* target, const Mapping& mapping, const ShapeMesh& mesh)
    {
        for (auto i = 0; i < mapping.count; ++i)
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

        enum Mode
        {
            move = 1,
            rotate = 2,
            scale = 4
        };
    };

    static_assert(sizeof(Adjustment) == 88);

    void apply_scale(Basis& basis, Vector3 target)
    {
        const auto scale = basis.get_scale_abs();
        for (auto axis = 0; axis < 3; ++axis)
            target[axis] = scale[axis] == 0 ? 0 : target[axis] / scale[axis];

        basis = basis.scaled_local(target);
    }

    struct HairScale
    {
        Transform3D rest;
        Vector3 first, last;
        Transform3D pose;
    };

    static_assert(sizeof(HairScale) == 120);

    void scale_hair(HairScale* tracks, int count, int percent)
    {
        const float blend = percent * .01f;
        for (auto i = 0; i < count; ++i)
        {
            auto& track = tracks[i];
            track.pose = track.rest;
            apply_scale(track.pose.basis, track.first.lerp(track.last, blend));
        }
    }

    void adjust(Transform3D& local, const Adjustment* changes, int count)
    {
        for (auto i = 0; i < count; ++i)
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
                apply_scale(local.basis, change.first.scale.lerp(change.last.scale, blend));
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
        const MorphVertex* sampled;
    };

    static_assert(sizeof(Geometry) == 72 && sizeof(SurfaceInput) == 208 && sizeof(MorphVertex) == 24);

    void copy_vertex(const Geometry& mesh, int index)
    {
        mesh.positions[index] = mesh.vertices[index].position;
        mesh.normals[index] = mesh.vertices[index].normal.normalized();
    }

    void copy_geometry(const Geometry& mesh, int count)
    {
        for (auto i = 0; i < count; ++i)
            copy_vertex(mesh, i);
    }

    void add_vertex(const Geometry& mesh, int index, const Transform3D& bone, float weight, const MorphVertex& vertex)
    {
        mesh.positions[index] += bone.xform(vertex.position) * weight;
        mesh.normals[index] += bone.basis.xform(vertex.normal) * weight;
    }

    void finish_vertex(const Geometry& mesh, int index, float total, const MorphVertex& vertex)
    {
        mesh.positions[index] = total > 0 ? mesh.positions[index] / total : mesh.frame.xform(vertex.position);
        mesh.normals[index] = (total > 0 ? mesh.normals[index] : mesh.frame.basis.xform(vertex.normal)).normalized();
    }

    constexpr auto influences = 4;

    template <bool skinned>
    void prepare_vertices(const SurfaceInput& input)
    {
        for (auto i = 0; i < input.count; ++i)
        {
            const auto& vertex = input.open.vertices[i];
            const auto open = input.sampled ? input.sampled[i] : MorphVertex {vertex.position, vertex.normal};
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
            for (auto j = 0; input.slots && j < influences; ++j)
            {
                const auto bone = static_cast<uint8_t>(vertex.bones >> (8 * j));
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
                    add_vertex(input.open, i, input.bones[slot], weight, open);
                    if (input.closed.positions)
                    {
                        const auto& closed = input.closed.vertices[i];
                        add_vertex(input.closed, i, input.blink ? input.blink[slot] : input.bones[slot], weight, {closed.position, closed.normal});
                    }
                }

                total += weight;
            }

            if constexpr (!skinned)
            {
                finish_vertex(input.open, i, total, open);
                if (input.closed.positions)
                {
                    const auto& closed = input.closed.vertices[i];
                    finish_vertex(input.closed, i, total, {closed.position, closed.normal});
                }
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

    struct ImageBuffer
    {
        uint8_t* pixels;
        const uint8_t* mask;
        int64_t size;
    };

    ImageBuffer image_buffer(uint64_t image_id, uint64_t mask_id)
    {
        auto* image = ObjectDB::get_instance<Image>(ObjectID(image_id));
        auto* mask = mask_id ? ObjectDB::get_instance<Image>(ObjectID(mask_id)) : nullptr;
        if (!image || image->is_empty() || image->get_format() != Image::FORMAT_RGBA8 || image->has_mipmaps())
            return {};

        if (mask_id && (!mask || mask->get_format() != Image::FORMAT_RGBA8 || mask->has_mipmaps() || mask->get_size() != image->get_size()))
            return {};

        return {image->ptrw(), mask ? mask->ptr() : nullptr, image->get_data_size()};
    }

    void prepare_surface(const SurfaceInput& input)
    {
        if (input.joints)
            prepare_vertices<true>(input);
        else
            prepare_vertices<false>(input);
    }

    struct MeshTarget
    {
        uint64_t mesh;
        const int* indices;
        int count, skinned;
    };

    void add_surface(const SurfaceInput& source, const MeshTarget& target)
    {
        auto* mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(target.mesh));
        ERR_FAIL_NULL(mesh);

        SurfaceInput input = source;
        PackedVector3Array positions, normals, closed_positions, closed_normals;
        PackedVector2Array uvs;
        PackedInt32Array joints, indices;
        PackedFloat32Array weights;
        positions.resize(input.count);
        normals.resize(input.count);
        uvs.resize_uninitialized(input.count);
        input.open.positions = positions.ptrw();
        input.open.normals = normals.ptrw();
        input.uvs = uvs.ptrw();

        if (target.skinned)
        {
            // Unused influences are skipped by prepare_vertices.
            joints.resize_initialized(input.count * influences);
            weights.resize_initialized(input.count * influences);
            input.joints = joints.ptrw();
            input.weights = weights.ptrw();
        }

        if (input.closed.vertices)
        {
            closed_positions.resize(input.count);
            closed_normals.resize(input.count);
            input.closed.positions = closed_positions.ptrw();
            input.closed.normals = closed_normals.ptrw();
        }

        prepare_surface(input);
        indices.resize_uninitialized(target.count);
        std::copy_n(target.indices, target.count, indices.ptrw());
        Array arrays;
        arrays.resize(Mesh::ARRAY_MAX);
        arrays[Mesh::ARRAY_VERTEX] = positions;
        arrays[Mesh::ARRAY_NORMAL] = normals;
        arrays[Mesh::ARRAY_TEX_UV] = uvs;
        arrays[Mesh::ARRAY_INDEX] = indices;

        if (target.skinned)
        {
            arrays[Mesh::ARRAY_BONES] = joints;
            arrays[Mesh::ARRAY_WEIGHTS] = weights;
        }

        TypedArray<Array> shapes;
        if (input.closed.vertices)
        {
            Array blink;
            blink.resize(Mesh::ARRAY_MAX);
            blink[Mesh::ARRAY_VERTEX] = closed_positions;
            blink[Mesh::ARRAY_NORMAL] = closed_normals;
            shapes.push_back(blink);
        }

        mesh->add_surface_from_arrays(Mesh::PRIMITIVE_TRIANGLES, arrays, shapes);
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
        for (auto i = 0; i < count; ++i)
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
        auto count = 0;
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
                for (auto i = 1; i < samples - 1; ++i)
                {
                    const float time = (i - minimum) * maximum_openness / range;
                    if (time > 0 && time < maximum_openness)
                        times[count++] = time;
                }

            std::sort(times, times + count);
            count = static_cast<int>(std::unique(times, times + count) - times);
        }

        while (count < samples)
        {
            auto largest = 0;
            for (auto i = 1; i < count - 1; ++i)
            {
                if (times[i + 1] - times[i] > times[largest + 1] - times[largest])
                    largest = i;
            }

            const float midpoint = (times[largest] + times[largest + 1]) * .5f;
            std::move_backward(times + largest + 1, times + count, times + count + 1);
            times[largest + 1] = midpoint;
            ++count;
        }
    }


    void select_key(const int* times, int count, float time, Key* selection)
    {
        for (auto i = 0; i + 1 < count; ++i)
        {
            if (time >= times[i] && time <= times[i + 1])
            {
                *selection = {i, i + 1, (time - times[i]) / (times[i + 1] - times[i])};
                return;
            }
        }

        const int index = time >= times[count - 1] ? count - 1 : 0;
        *selection = {index, index, 0};
    }


    enum class ExpressionMode : int
    {
        current = 0,
        previous = 1,
        baked = 2,
        palette = 3,
        timed = 4
    };

    enum class MorphChannel : int
    {
        none = -1,
        eyes = 0,
        mouth = 1,
        brows = 2
    };

    struct ExpressionSource
    {
        int eyes, previous_eyes, mouth, previous_mouth, brow, previous_brow, style;
        float eye_limit, mouth_limit, mouth_minimum, start;
        float cycle;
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
    constexpr auto brows_per_style = 7;

    void select_channels(const ExpressionSource& source, ExpressionSelection& selection, float* eyes, float* mouth_times)
    {
        if (eyes)
            sample_times(eyes, source.eye_limit, 0, nullptr);
        if (mouth_times)
        {
            const Vector2 cycle(source.start, source.cycle);
            sample_times(mouth_times, source.mouth_limit, source.mouth_minimum, source.cycle ? &cycle : nullptr);
        }

        const int brow = source.style * brows_per_style;
        selection.eyes = {source.eyes, source.previous_eyes < 0 ? source.eyes : source.previous_eyes, source.eye_limit, 0};
        selection.brows = {brow + source.brow, brow + (source.previous_brow < 0 ? source.brow : source.previous_brow), source.eye_limit, 0};
        selection.mouth = source.cycle ? ChannelExpression {0, 0, source.start, 0} : ChannelExpression {source.mouth, source.previous_mouth < 0 ? source.mouth : source.previous_mouth, source.mouth_limit, source.mouth_minimum};
    }

    Key expression_block(const int* times, int count, int expression, float openness)
    {
        const auto* first = std::lower_bound(times, times + count, expression, [](int time, int index)
        {
            return time / samples < index;
        });
        if (first == times + count || *first / samples != expression)
            return {-1, -1, 0};

        const auto* last = first + 1;
        while (last < times + count && *last / samples == expression)
            ++last;

        Key key;
        select_key(first, static_cast<int>(last - first), static_cast<float>(expression) * samples + openness, &key);
        key.first += static_cast<int>(first - times);
        key.last += static_cast<int>(first - times);

        return key;
    }

    void resolve_expression(const int* times, int count, const ExpressionRequest& request, Key& result)
    {
        if (!count)
        {
            result = {-1, -1, 0};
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

    struct MorphSource
    {
        const Vector3* positions;
        int count;
    };

    struct ChannelSampling
    {
        const int* times;
        const MorphSource* keys;
        const float* openness;
        ExpressionRequest request;
        int count, first, length;
    };

    static_assert(sizeof(MorphSource) == 16 && sizeof(ChannelSampling) == 72);

    void sample_channel(const ChannelSampling& channel, Key* selection, ShapeMesh* target, Mapping* mapping)
    {
        for (auto i = 0; i < channel.length; ++i)
        {
            const int index = channel.first + i;
            Key key {index, index, 0};
            if (channel.times)
            {
                auto request = channel.request;
                if (channel.openness)
                {
                    const float openness = channel.openness[index % samples];
                    if (request.mode == ExpressionMode::timed)
                    {
                        request.openness = openness;
                    }
                    else
                    {
                        request.mode = index < samples ? ExpressionMode::previous : ExpressionMode::current;
                        request.openness = coordinate(openness, request.channel.maximum, request.channel.minimum);
                    }
                }

                resolve_expression(channel.times, channel.count, request, key);
            }

            if (selection)
            {
                selection[i] = key;
                continue;
            }
            if (key.first < 0)
                continue;

            const auto& lower = channel.keys[key.first];
            const auto& upper = channel.keys[key.last];
            mapping->limit = std::min(lower.count, upper.count);
            if (!mapping->limit)
                continue;

            auto mesh = *target;
            mesh.positions += i * mesh.count;
            if (mesh.normals)
                mesh.normals += i * mesh.count;
            mesh.first = lower.positions;
            mesh.last = upper.positions;
            mesh.first_normals = lower.positions + lower.count;
            mesh.last_normals = upper.positions + upper.count;
            mesh.amount = key.fraction;
            interpolate_shape(mesh, *mapping);
        }
    }

    struct VertexSeries
    {
        MorphVertex* output;
        int count, normals;
    };

    void sample_vertices(const ChannelSampling& channel, Mapping& mapping, const VertexSeries& series)
    {
        const bool mouth_track = channel.request.kind == MorphChannel::mouth;
        for (auto i = 0; i < channel.length; ++i)
        {
            const int index = channel.first + i;
            auto request = channel.request;
            if (mouth_track)
                request.openness = index < samples ? 0.f : channel.openness[index - samples];
            else
                request.openness = index < samples ? channel.openness[index] : maximum_openness;

            Key key;
            resolve_expression(channel.times, channel.count, request, key);
            if (key.first < 0)
                continue;

            const auto& lower = channel.keys[key.first];
            const auto& upper = channel.keys[key.last];
            mapping.limit = std::min(lower.count, upper.count);
            if (!mapping.limit)
                continue;

            ShapeMesh mesh {};
            mesh.count = series.count;
            mesh.first = lower.positions;
            mesh.last = upper.positions;
            mesh.first_normals = series.normals ? lower.positions + lower.count : nullptr;
            mesh.last_normals = upper.positions + upper.count;
            mesh.amount = key.fraction;
            write_vertices(series.output + i * series.count, mapping, mesh);
        }
    }

    enum class AppearanceMode : int
    {
        timed = 1,
        eyes = 3,
        alternate = 4,
        mouth = 5,
        brows = 6
    };

    struct Appearance
    {
        AppearanceMode mode;
        int style, eyes, mouth, brow;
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
        float eye_coordinate = 0;
    };

    static_assert(sizeof(Appearance) == 40 && sizeof(AppearanceSelection) == 20);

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
            case AppearanceMode::timed: default:
                return;
        }

        const auto block = static_cast<int>(std::floor(time / samples));
        const int closed = source.eyes * samples;
        int first = -1, last = -1, fallback = -1;
        const bool blink = source.mode == AppearanceMode::eyes || source.mode == AppearanceMode::alternate;
        for (auto i = 0; i < count; ++i)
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
            result.eye_coordinate = eyes;

            return;
        }

        const auto& endpoint = keys[time <= keys[first].time ? first : last];
        if (endpoint.available)
            result.first = result.last = endpoint.time;
    }

    enum class MaterialWrite : int
    {
        visibility = 0,
        scalar = 1,
        vector = 2,
        albedo_alpha = 3
    };

    struct ProjectionTarget
    {
        uint64_t material, rig;
        int bone;
        Vector3 offset;
    };

    struct ProjectionParameters
    {
        const char *mode, *reference, *center, *up_axis;
        float minimum_determinant;
        int fallback, projected;
    };

    static_assert(sizeof(ProjectionTarget) == 32 && sizeof(ProjectionParameters) == 48);

    int submit_projections(ProjectionTarget* targets, int count, const ProjectionParameters& names, const Transform3D* initial)
    {
        const StringName mode(names.mode), reference(names.reference), center(names.center), up_axis(names.up_axis);
        auto active = 0;
        for (auto i = 0; i < count; ++i)
        {
            const auto& target = targets[i];
            auto* material = ObjectDB::get_instance<ShaderMaterial>(ObjectID(target.material));
            if (!material)
                continue;

            const auto* frame = initial;
            if (!frame)
            {
                auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(target.rig));
                if (!rig || static_cast<unsigned>(target.bone) >= static_cast<unsigned>(rig->get_bone_count()))
                    continue;

                frame = &rig->get_bone_global_pose(target.bone);
            }

            if (active != i)
                targets[active] = target;

            ++active;
            if (!(std::abs(frame->basis.determinant()) > names.minimum_determinant))
            {
                material->set_shader_parameter(mode, names.fallback);
                continue;
            }

            const auto projection = frame->translated_local(target.offset);
            material->set_shader_parameter(mode, names.projected);
            material->set_shader_parameter(reference, projection.affine_inverse());
            material->set_shader_parameter(center, projection.origin);
            material->set_shader_parameter(up_axis, projection.basis.get_column(1).normalized());
        }

        return active;
    }

    struct MaterialParameters
    {
        const char* scalar;
        const char* vector;
        const char* secondary;
    };

    struct MaterialUpdate
    {
        uint64_t instance, material, secondary;
        int visible;
        MaterialWrite write;
        Vector4 color;
    };

    static_assert(sizeof(MaterialUpdate) == 48 && sizeof(MaterialParameters) == 24);

    void submit_materials(const MaterialUpdate* updates, int count, const MaterialParameters& names)
    {
        const StringName scalar(names.scalar);
        const StringName vector(names.vector);
        const StringName secondary(names.secondary);

        for (auto i = 0; i < count; ++i)
        {
            const auto& update = updates[i];
            auto* material = update.material ? ObjectDB::get_instance<Material>(ObjectID(update.material)) : nullptr;
            if (update.material && !material)
                continue;

            if (update.instance)
            {
                auto* mesh = ObjectDB::get_instance<MeshInstance3D>(ObjectID(update.instance));
                if (!mesh)
                    continue;

                mesh->set_visible(update.visible != 0);
            }

            switch (update.write)
            {
                case MaterialWrite::visibility:
                    continue;
                case MaterialWrite::scalar:
                    static_cast<ShaderMaterial*>(material)->set_shader_parameter(scalar, update.color.w);
                    break;
                case MaterialWrite::vector:
                    static_cast<ShaderMaterial*>(material)->set_shader_parameter(vector, update.color);
                    break;
                case MaterialWrite::albedo_alpha:
                {
                    auto* standard = static_cast<BaseMaterial3D*>(material);
                    Color albedo = standard->get_albedo();
                    albedo.a = update.color.w;
                    standard->set_albedo(albedo);
                    break;
                }
            }

            if (update.secondary)
                if (auto* shader = ObjectDB::get_instance<ShaderMaterial>(ObjectID(update.secondary)))
                    shader->set_shader_parameter(secondary, update.color.w);
        }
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

    static_assert(sizeof(Brow) == 24 && sizeof(Eyes) == 16 && sizeof(EyeRig) == 56);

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
}

bool aa::camera_target(uint64_t id, CameraView* view)
{
    auto* model = ObjectDB::get_instance<Node3D>(ObjectID(id));
    auto* camera = model && model->is_inside_tree() ? model->get_viewport()->get_camera_3d() : nullptr;
    if (!camera)
        return false;

    view->world = model->get_global_transform();
    view->position = camera->get_global_position();

    return true;
}

void aa::apply_neck(const Neck& neck, Transform3D* poses, const Vector3& target)
{
    auto* input = static_cast<GazeInput*>(neck.input);
    if (neck.base || neck.camera)
        input->target = target;

    gaze<1>(static_cast<Clock*>(neck.clock), static_cast<Controller*>(neck.controller), input, poses);
}

aa::campus_eyes::campus_eyes() : delay(.85 + 1.65 * runtime_random::unit())
{
    close_eyes(&blink, 0);
}

float aa::campus_eyes::advance(double delta, bool closed)
{
    delay -= delta;
    if (closed)
        return 0;

    return delay > 0 ? openness_cap : std::min(::blink(&blink, delta), openness_cap);
}

const void* aa::face_api()
{
    static const struct
    {
        decltype(&track_eyes) eyes;
        decltype(&close_eyes) initialize_blink;
        decltype(&blink) update_blink;
        decltype(&interval) initialize_mouth;
        decltype(&apply_mouth) update_mouth;
        decltype(&apply_shimmer) update_shimmer;
        decltype(&select_channels_at_time) select;
        decltype(&advance_expression) advance;
        decltype(&sample_channel) sample_channel_fn;
        decltype(&brow) sample_brow;
        decltype(&apply_frame) sample_morph;
        decltype(&apply_eyes) eye_pose;
        decltype(&bind_tongue_rig) tongue_binding;
        decltype(&apply_tongue) submit_tongue;
        decltype(&apply_preview_blink) preview;
        decltype(&apply_palette) apply_palette_fn;
        decltype(&copy_weights) copy_weights_fn;
        decltype(&compose_shape) compose_shape_fn;
        decltype(&write_vertices<Vertex>) write_vertices_fn;
        decltype(&adjust) adjust_fn;
        decltype(&scale_hair) scale_hair_fn;
        decltype(&scale_eye) scale_eye_fn;
        decltype(&copy_geometry) copy_geometry_fn;
        decltype(&prepare_surface) prepare_surface_fn;
        decltype(&fit_section) fit_section_fn;
        decltype(&sample_vertices) sample_vertices_fn;
        decltype(&select_channels) select_channels_fn;
        decltype(&select_appearance) select_appearance_fn;
        decltype(&submit_materials) submit_materials_fn;
        decltype(&brow_time) brow_time_fn;
        decltype(&photo_mouth) photo_mouth_fn;
        decltype(&sync_casters) sync_casters_fn;
        decltype(&submit_draws) submit_draws_fn;
        decltype(&update_transforms) update_transforms_fn;
        decltype(&image_buffer) image_buffer_fn;
        decltype(&add_surface) add_surface_fn;
        decltype(&sample_position_face) position_face_fn;
        decltype(&adjust_face_joints) adjust_face_joints_fn;
        decltype(&adjustment_shape) adjustment_shape_fn;
        decltype(&bind_lip_gap) bind_lip_gap_fn;
        decltype(&bind_jaw) bind_jaw_fn;
        decltype(&adjust_shapes) adjust_shapes_fn;
        decltype(&submit_projections) submit_projections_fn;
        decltype(&aim_eyes) aim_eyes_fn;
    } api = {
        track_eyes, close_eyes, blink, interval, apply_mouth, apply_shimmer, select_channels_at_time, advance_expression, sample_channel, brow, apply_frame, apply_eyes, bind_tongue_rig, apply_tongue, apply_preview_blink, apply_palette, copy_weights, compose_shape, write_vertices<Vertex>, adjust, scale_hair, scale_eye, copy_geometry, prepare_surface, fit_section, sample_vertices, select_channels, select_appearance, submit_materials, brow_time, photo_mouth, sync_casters, submit_draws, update_transforms,
        image_buffer, add_surface, sample_position_face, adjust_face_joints, adjustment_shape, bind_lip_gap, bind_jaw, adjust_shapes, submit_projections, aim_eyes
    };

    return &api;
}
