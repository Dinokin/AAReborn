#include "playback.h"
#include "runtime_random.h"
#include "core/os/os.h"
#include "scene/3d/node_3d.h"
#include "physics/lanes.h"
#include "core/math/transform_3d.h"

#include <algorithm>
#include <cmath>
#include <cstring>

namespace
{
    enum class Easing : uint8_t { Linear, QuadraticIn, QuadraticOut, Cosine };
    enum class Mode : int32_t { Conversation, Campus, Restore };

    struct Clip
    {
        float duration, start, end;
        uint8_t loop, limit, transition;
        int32_t successor;
        uint8_t reverse;
        uint32_t fade;
        Easing easing;

        bool valid() const
        {
            return std::isfinite(duration) && std::isfinite(start) && std::isfinite(end) && duration >= 0 && start >= 0 && end >= start;
        }
    };

    struct Cursor
    {
        int32_t slot;
        float frame;
        int32_t loops;
    };

    struct Clock
    {
        Cursor current, pending;
        double elapsed;
        float phase, offset, weight;
        int32_t held;
    };

    struct Tick
    {
        double delta;
        float rate;
        Mode mode;
        int32_t count;
    };

    static_assert(sizeof(Clip) == 32 && sizeof(Clock) == 48 && sizeof(Tick) == 24);
    constexpr double milliseconds_per_second = 1000;

    float ease(Easing easing, float fraction)
    {
        switch (easing)
        {
            case Easing::QuadraticIn:
                return fraction * fraction;
            case Easing::QuadraticOut:
                return (2 - fraction) * fraction;
            case Easing::Cosine:
                return (1 - Math::cos(float(Math::PI) * fraction)) * 0.5f;
            case Easing::Linear:
            default:
                return fraction;
        }
    }

    bool advance(Cursor& cursor, const Clip& clip, const Tick& tick, bool fading)
    {
        float width = clip.end - clip.start;

        if (clip.duration == 0 || width == 0)
            return false;

        if (tick.mode == Mode::Campus)
        {
            double delta = width * (tick.delta / (clip.duration * milliseconds_per_second)) * tick.rate;
            cursor.frame = float(cursor.frame + (clip.reverse ? -delta : delta));
        }
        else
        {
            float delta = float(width * tick.delta / clip.duration);
            cursor.frame += clip.reverse ? -delta : delta;
        }

        float excess = clip.reverse ? clip.start - cursor.frame : cursor.frame - clip.end;

        if (excess <= 0)
            return false;

        if (!fading && clip.loop == 1 && (!clip.transition || ++cursor.loops < clip.limit))
        {
            float distance = std::ceil(excess / width) * width;
            cursor.frame += clip.reverse ? distance : -distance;

            return false;
        }

        if (!fading && clip.transition && uint32_t(clip.successor) < uint32_t(tick.count))
            return true;

        cursor.frame = clip.reverse ? clip.start : clip.end;

        return false;
    }

    void update(Clock& clock, const Clip* clips, const Tick& tick)
    {
        const Clip& outgoing = clips[clock.current.slot];
        bool campus = tick.mode != Mode::Conversation;

        if (tick.mode != Mode::Restore)
        {
            if (clock.pending.slot >= 0)
            {
                advance(clock.current, outgoing, tick, true);
                advance(clock.pending, clips[clock.pending.slot], tick, true);
                clock.elapsed += campus ? tick.delta : tick.delta * milliseconds_per_second;

                if (clock.elapsed >= outgoing.fade)
                {
                    clock.current = clock.pending;
                    clock.pending.slot = -1;
                }
            }
            else if (advance(clock.current, outgoing, tick, false))
            {
                const Clip& next = clips[outgoing.successor];

                if (!next.valid())
                {
                    clock.current.frame = outgoing.reverse ? outgoing.start : outgoing.end;
                }
                else if (campus || clock.current.slot != outgoing.successor)
                {
                    Cursor incoming{outgoing.successor, next.reverse ? next.end : next.start, 0};

                    if (outgoing.fade == 0)
                    {
                        clock.current = incoming;
                    }
                    else
                    {
                        clock.pending = incoming;
                        clock.elapsed = 0;
                    }
                }
            }
        }

        const Clip& clip = clips[clock.current.slot];
        clock.weight = 0;

        if (clock.pending.slot >= 0 && clip.fade > 0)
        {
            float fraction = campus ? float(clock.elapsed) / clip.fade : float(clock.elapsed / clip.fade);
            clock.weight = ease(clip.easing, std::clamp(fraction, 0.f, 1.f));
        }

        if (!campus)
            return;

        clock.held = clock.pending.slot < 0 && clip.start == clip.end;
        clock.offset = 0;
        constexpr int first_standing = 59, last_standing = 80;
        constexpr float degrees_per_ms = 0.1f, amplitude = 0.05f;

        if (clock.current.slot >= first_standing && clock.current.slot <= last_standing)
        {
            clock.phase += float(tick.delta) * degrees_per_ms;

            if (clock.phase > 360)
                clock.phase = 0;

            clock.offset = amplitude * Math::cos(Math::deg_to_rad(clock.phase));
        }
    }

    enum class Command : int32_t { Select, Immediate, Campus, Seek };

    struct Selection
    {
        Command command;
        int32_t slot;
        float frame;
    };

    int32_t select_clip(Clock& clock, const Clip* clips, const Selection& request)
    {
        const Clip& outgoing = clips[clock.current.slot];

        if (request.command == Command::Seek)
        {
            clock.current.frame = std::clamp(request.frame, outgoing.start, outgoing.end);

            return 1;
        }

        if (clock.pending.slot == request.slot || (clock.current.slot == request.slot && (clock.pending.slot < 0 || request.command == Command::Campus)))
            return 0;

        const Clip& clip = clips[request.slot];
        Cursor incoming{request.slot, clip.reverse ? clip.end : clip.start, 0};
        clock.weight = 0;

        if (request.command == Command::Select && outgoing.fade > 0)
        {
            clock.pending = incoming;
            clock.elapsed = 0;
        }
        else
        {
            clock.current = incoming;
            clock.pending.slot = -1;
        }

        return 1;
    }

    float match_phase(const Clip& clip, const Clip& source, float frame)
    {
        float width = source.end - source.start;
        float travel = source.reverse ? source.end - frame : frame - source.start;
        float fraction = width > 0 ? std::clamp(travel / width, 0.f, 1.f) : 0;

        return clip.reverse ? Math::lerp(clip.end, clip.start, fraction) : Math::lerp(clip.start, clip.end, fraction);
    }

    enum class ConversationMode : int { conversation = 0, editor = 1, fixed_preview = 2 };
    enum class ConversationClip : int { show = 31, alternate = 32, gust = 36, lift = 37, fidget = 38 };

    struct ConversationState
    {
        double clock;
        int period, clip;
        bool breathe, hold_front, show_item;
    };

    static_assert(sizeof(ConversationState) == 24);

    void configure_clip(ConversationState& state, ConversationMode mode, int clip)
    {
        constexpr int first_suppressed = 1, last_suppressed = 42, extra_suppressed = 44;
        const bool suppressed = (clip >= first_suppressed && clip <= last_suppressed) || clip == extra_suppressed;
        state.clip = clip;
        state.breathe = mode == ConversationMode::fixed_preview || (mode == ConversationMode::conversation && !suppressed);
        state.hold_front = false;
        state.show_item = false;
        switch (ConversationClip(clip))
        {
            case ConversationClip::show:
            case ConversationClip::alternate:
                state.show_item = true;
                break;
            case ConversationClip::gust:
            case ConversationClip::lift:
            case ConversationClip::fidget:
                state.hold_front = true;
                break;
            default:
                break;
        }
    }

    void seed_breath(ConversationState& state, ConversationMode mode)
    {
        constexpr int preview_period = 4000, minimum_period = 3000, range = 2001;
        switch (mode)
        {
            case ConversationMode::fixed_preview:
                state.period = preview_period;
                state.clock = double(OS::get_singleton()->get_ticks_msec() % preview_period);
                break;
            case ConversationMode::conversation:
                state.period = minimum_period + aa::runtime_random::draw() % range;
                state.clock = minimum_period + aa::runtime_random::draw() % range;
                break;
            case ConversationMode::editor:
                state.period = 0;
                state.clock = 0;
                break;
        }
    }

    struct Breath
    {
        double seconds;
        Vector3 camera, reference;
        Transform3D world;
    };

    void breathe(ConversationState& state, const Breath& breath, Transform3D& spine)
    {
        if (std::isfinite(breath.seconds) && breath.seconds > 0 && state.period)
            state.clock = std::fmod(state.clock + breath.seconds * milliseconds_per_second, state.period);

        if (!state.period)
            return;

        constexpr float near_distance = 5, range = 15, amplitude = 0.03f;
        const float weight = (breath.camera.distance_to(breath.world.xform(breath.reference)) - near_distance) * (1.f / range);
        const float phase = Math::deg_to_rad(float(state.clock / state.period) * 360.f);
        spine.origin += spine.basis.get_column(1) * (amplitude * std::clamp(weight, 0.f, 1.f) * Math::cos(phase));
    }

    void place_item(uint64_t id, const Transform3D* pose)
    {
        if (auto* node = ObjectDB::get_instance<Node3D>(ObjectID(id)))
        {
            if (pose)
                node->set_transform(*pose);

            node->set_visible(pose != nullptr);
        }
    }

    struct Key
    {
        int32_t frame;
        Quaternion rotation;
        Vector3 position, scale;
    };

    struct Track
    {
        int32_t first, count;
    };

    struct Appearance
    {
        const Track* tracks;
        const Key* keys;
        Transform3D* output;
        int32_t count;
        float coordinate;
    };

    static_assert(sizeof(Key) == 44);

    struct AppearanceSampler
    {
        float coordinate;
        int next = 1;

        Transform3D sample(const Key* keys, int count)
        {
            const Key* last = keys + count - 1;

            if (coordinate <= keys->frame)
            {
                last = keys;
            }
            else if (coordinate <= last->frame)
            {
                if (next >= count || keys[next - 1].frame >= coordinate || keys[next].frame < coordinate)
                    next = int(std::lower_bound(keys + 1, last, coordinate, [](const Key& key, float frame) { return key.frame < frame; }) - keys);

                const Key& upper = keys[next];
                const Key& lower = keys[next - 1];
                float weight = (coordinate - lower.frame) / (upper.frame - lower.frame);
                Basis rotation(lower.rotation.slerp(upper.rotation, weight));

                return Transform3D(rotation.scaled_local(lower.scale.lerp(upper.scale, weight)), lower.position.lerp(upper.position, weight));
            }

            return Transform3D(Basis(last->rotation).scaled_local(last->scale), last->position);
        }
    };

    void appearance(const Appearance& request)
    {
        AppearanceSampler sampler {request.coordinate};
        for (int i = 0; i < request.count; ++i)
        {
            const Track& track = request.tracks[i];
            request.output[i] = sampler.sample(request.keys + track.first, track.count);
        }
    }

    struct Voice
    {
        double seconds;
        int32_t length, rate, channels, eight_bit;
        float previous;
    };

    template<class Sample>
    int amplitude(const uint8_t* samples)
    {
        constexpr int window = 220;
        constexpr bool narrow = sizeof(Sample) == 1;
        int i = 0;
        #if defined(__aarch64__) || defined(_M_ARM64)
        auto total = vdupq_n_u32(0);
        for (; i + 8 <= window; i += 8)
        {
            int16x8_t pcm;
            if constexpr (narrow)
                pcm = vmovl_s8(vreinterpret_s8_u8(vld1_u8(samples + i)));
            else
                pcm = vreinterpretq_s16_u8(vld1q_u8(samples + i * 2));

            total = vpadalq_u16(total, vreinterpretq_u16_s16(vabsq_s16(pcm)));
        }
        int sum = vaddvq_u32(total);
        #else
        auto total = _mm256_setzero_si256();
        for (; i + 16 <= window; i += 16)
        {
            __m256i pcm;
            if constexpr (narrow)
                pcm = _mm256_cvtepi8_epi16(_mm_loadu_si128(reinterpret_cast<const __m128i*>(samples + i)));
            else
                pcm = _mm256_loadu_si256(reinterpret_cast<const __m256i*>(samples + i * 2));

            // Multiply by the sign while widening so -32768 contributes +32768.
            auto signs = _mm256_sign_epi16(_mm256_set1_epi16(1), pcm);
            total = _mm256_add_epi32(total, _mm256_madd_epi16(pcm, signs));
        }
        auto halves = _mm_add_epi32(_mm256_castsi256_si128(total), _mm256_extracti128_si256(total, 1));
        auto pairs = _mm_add_epi32(halves, _mm_srli_si128(halves, 8));
        int sum = _mm_cvtsi128_si32(_mm_add_epi32(pairs, _mm_srli_si128(pairs, 4)));
        #endif

        for (; i < window; ++i)
        {
            Sample sample;
            std::memcpy(&sample, samples + i * sizeof(Sample), sizeof(sample));
            sum += std::abs(int(sample));
        }

        return narrow ? sum * 256 : sum;
    }

    float mouth(const Voice& voice, const uint8_t* pcm)
    {
        constexpr int tail_bytes = 443, amplitude_divisor = 110, step = 512;
        constexpr float scale = 0.5f, response = 0.35f, maximum = 9;
        double cursor = std::max(0.0, voice.seconds) * voice.rate * voice.channels;
        int64_t length = voice.eight_bit ? int64_t(voice.length) * 2 : voice.length;
        int sum = 0;

        if (cursor < voice.length && int64_t(cursor) * 2 < length - tail_bytes)
            sum = voice.eight_bit ? amplitude<int8_t>(pcm + int(cursor)) : amplitude<int16_t>(pcm + int(cursor) * 2);

        float target = sum / amplitude_divisor / step * scale;

        return std::min(maximum, target + (voice.previous - target) * response);
    }

    struct Mosaic
    {
        double fraction;
        uint32_t elapsed;
        int32_t phase;
    };

    int32_t mosaic(Mosaic& state, double seconds, int32_t count)
    {
        constexpr uint32_t period_ms = 200;
        state.fraction += seconds * milliseconds_per_second;
        uint32_t elapsed = uint32_t(state.fraction);
        state.fraction -= elapsed;
        state.elapsed += elapsed;

        if (state.elapsed < period_ms)
            return 0;

        // AA2Play 0x50D880 advances once even when a long frame crosses multiple periods.
        state.elapsed %= period_ms;
        state.phase = (state.phase + 1) % count;

        return 1;
    }

    struct Turn
    {
        Quaternion from, to;
        float progress, rate;
        Basis orientation;
    };

    void advance_turn(Turn& turn, double elapsed_ms)
    {
        constexpr int minimum_ms = 17;
        constexpr int maximum_ms = 50;
        constexpr float rate_scale = 0.1f;
        const int milliseconds = int(std::clamp(elapsed_ms, double(minimum_ms), double(maximum_ms)));
        const float step = milliseconds * (1.0f / minimum_ms) * (turn.rate * rate_scale);
        turn.progress = std::clamp(step + turn.progress, 0.0f, 1.0f);
        turn.orientation = Basis(turn.from.slerp(turn.to, turn.progress));
    }

    struct Wind
    {
        double elapsed;
        float previous, target;
        Vector3 direction;
        float strength;
    };

    struct WindSample
    {
        Vector3 direction;
        float strength;
    };

    void seed_wind(Wind& wind)
    {
        constexpr float vertical_range = .2f;
        const Vector3 direction{ aa::runtime_random::unit() * 2 - 1, aa::runtime_random::unit() * (2 * vertical_range) - vertical_range, aa::runtime_random::unit() * 2 - 1 };
        // AA2 consumes a fourth draw with zero amplitude before the strength sample.
        aa::runtime_random::draw();
        const float target = aa::runtime_random::unit();
        wind = { 0, target, target, direction == Vector3() ? Vector3(0, 0, 1) : direction.normalized(), 0 };
    }

    void sample_wind(const Wind& wind, int gust, WindSample& sample)
    {
        constexpr float gust_strength = 3;
        sample = gust ? WindSample{ Vector3(0, 1, 0), gust_strength } : WindSample{ wind.direction, wind.strength };
    }

    void advance_wind(Wind& wind, double seconds)
    {
        constexpr double interval = 0.5;
        constexpr float step = 0.025f;
        constexpr float strength_scale = 0.5f;

        if (wind.elapsed >= interval)
        {
            wind.previous = wind.target;
            const double strength = wind.previous;
            const double remaining = 1.0 - strength;
            double next = strength >= 0.5 ? strength - 2 * remaining * remaining : (2 * strength + 1) * strength;

            if (std::abs(next - strength) < step)
                next = float(next) + double((aa::runtime_random::draw() & 1) == 0 ? -step : step);

            if (next >= 1.0f - step)
                next -= step;

            if (next < step)
                next += step;

            wind.target = float(next);
            wind.elapsed = 0;
        }

        const float amount = float(wind.elapsed / interval);
        wind.elapsed += seconds;

        wind.strength = strength_scale * (wind.previous + (wind.target - wind.previous) * amount);
    }

    struct LoopAxis
    {
        double remaining;
        float current, rate, target;
    };

    static_assert(sizeof(Turn) == 76 && sizeof(Wind) == 32 && sizeof(WindSample) == 16 && sizeof(LoopAxis) == 24);

    enum class EncounterPhase : int32_t { plain, loop, completion, recovery };

    struct EncounterClock
    {
        double elapsed, cooldown;
        LoopAxis amplitude, direction, ending;
        float speed, impulse, weight;
        int32_t changed, second;
    };

    constexpr float minimum_speed = 0.5f;
    constexpr float maximum_speed = 3.5f;

    void change_speed(EncounterClock& clock, float difference)
    {
        float speed = std::clamp(clock.speed + difference, minimum_speed, maximum_speed);
        clock.impulse += std::max(0.f, speed - clock.speed);
        clock.changed = 1;
        clock.speed = speed;
    }

    void advance_axis(LoopAxis& axis, double seconds)
    {
        axis.current += (axis.target - axis.current) * std::min(1.f, axis.rate * float(seconds));
    }

    void ending_speed(EncounterClock& clock, double seconds)
    {
        using namespace aa::runtime_random;
        auto& axis = clock.ending;
        if (axis.remaining <= 0)
        {
            constexpr float offset = 0.75f;
            constexpr float spread = 2.25f;
            constexpr float wrap = 1.5f;
            constexpr float minimum_rate = 2;
            constexpr float rate_range = 3;
            constexpr int minimum_ms = 500;
            constexpr int limit_ms = 2001;
            axis.target = std::fmod(clock.speed + offset + fraction() * spread, wrap) + offset;
            axis.remaining = range(minimum_ms, limit_ms) / milliseconds_per_second;
            axis.rate = minimum_rate + fraction() * rate_range;
        }
        else
            axis.remaining -= seconds;

        axis.current = clock.speed;
        advance_axis(axis, seconds);
        clock.speed = axis.current;
    }

    void variation(EncounterClock& clock, double seconds, bool completion)
    {
        using namespace aa::runtime_random;
        constexpr float impulse_decay = 10;
        constexpr float sudden_threshold = 0.75f;
        constexpr double cooldown = 3;
        constexpr float midpoint = 0.5f;
        constexpr float sudden_scale = 0.2f;
        constexpr float direction_scale = 0.3f;
        constexpr float direction_offset = 0.7f;
        constexpr float regular_exponent = 4;
        constexpr float regular_rate = 2;
        constexpr float speed_rate = 3;
        constexpr int minimum_ms = 500;
        constexpr int minimum_speed_ms = 1000;
        constexpr int limit_ms = 3001;
        constexpr int completion_minimum_ms = 100;
        constexpr int completion_limit_ms = 501;
        constexpr int axis_bias_choices = 3;
        constexpr float minimum_sudden_rate = 3;
        constexpr float maximum_sudden_rate = 5;
        constexpr float minimum_regular_rate = 0.5f;

        // 0x4953E0 detects a sharp increase, then 0x495AA0 resamples both axes.
        if (!clock.changed)
            clock.impulse = std::max(0.f, clock.impulse - float(seconds) * impulse_decay);

        clock.changed = 0;
        clock.cooldown -= seconds;
        bool sudden = !completion && clock.cooldown <= 0 && clock.impulse >= sudden_threshold;
        if (sudden)
        {
            clock.impulse = 0;
            clock.cooldown = cooldown;
        }

        const float speed = (clock.speed - minimum_speed) / (maximum_speed - minimum_speed);
        auto update_axis = [&](LoopAxis& axis)
        {
            if (sudden || axis.remaining <= 0)
            {
                int duration = completion ? range(completion_minimum_ms, completion_limit_ms) : range(minimum_ms, limit_ms);
                int speed_duration = completion ? range(completion_minimum_ms, completion_limit_ms) : range(minimum_speed_ms, limit_ms);
                axis.remaining = (duration + speed_duration * (1 - speed)) / milliseconds_per_second;
                float draw = fraction();

                if (&axis == &clock.amplitude)
                {
                    float offset = sudden ? draw * sudden_scale : std::pow(draw, regular_exponent) * midpoint;
                    bool high = sudden ? axis.current <= midpoint : range(0, 2) != 0;
                    axis.target = high ? 1 - offset : offset;
                }
                else
                {
                    axis.target = sudden ? draw * direction_scale + direction_offset : 1 - std::pow(draw, regular_exponent);
                    if (!sudden && axis.target < midpoint && range(0, axis_bias_choices) != 0)
                        axis.target += midpoint;
                }

                float distance = axis.target - axis.current;
                float minimum_rate = sudden ? minimum_sudden_rate : minimum_regular_rate;
                float maximum_rate = sudden ? maximum_sudden_rate : (regular_rate + speed * speed_rate) * (1 - distance * distance);
                axis.rate = minimum_rate + (maximum_rate - minimum_rate) * fraction();
            }
            else
                axis.remaining -= seconds;

            advance_axis(axis, seconds);
        };

        update_axis(clock.amplitude);
        update_axis(clock.direction);
    }

    void recover(EncounterClock& clock, double seconds, const Vector2& durations)
    {
        using namespace aa::runtime_random;
        constexpr double decay_seconds = 60;
        constexpr float fade_start = 0.5f;
        constexpr float amplitude_scale = 0.5f;
        constexpr float amplitude_offset = 0.3f;
        constexpr float base_rate = 0.75f;
        constexpr float rate_scale = 1.5f;
        constexpr int minimum_wait = 500;
        constexpr int wait_range = 1000;
        constexpr int variation_range = 3000;
        auto& axis = clock.amplitude;
        if (axis.remaining <= 0 && clock.elapsed < decay_seconds)
        {
            float recovery = 1 - float(clock.elapsed / decay_seconds);
            float decay = recovery * recovery;
            if (decay > 0)
            {
                clock.second = range(0, 2);
                float low = amplitude_scale * decay;
                axis.target = low + (std::min(1.f, amplitude_offset + decay) - low) * fraction();
                float slow = base_rate * (1 + decay);
                axis.rate = slow + (base_rate + rate_scale * decay - slow) * fraction();
                int cycle = int(durations[clock.second] / axis.rate * milliseconds_per_second + 1);
                float wait = 1 - decay;
                int delay = int(wait * wait_range + minimum_wait);
                axis.remaining = (cycle + delay + range(0, int(wait * variation_range) + 1)) / milliseconds_per_second;
                axis.current = 0;
            }
        }

        float duration = durations[clock.second];
        axis.remaining -= seconds;
        axis.current = std::min(axis.current + axis.rate * float(seconds), duration);
        float progress = axis.current / duration;
        clock.weight = axis.target * (progress <= fade_start ? 1 : (1 - progress) / (1 - fade_start));
    }

    void advance_encounter(EncounterClock& clock, double seconds, EncounterPhase phase, const Vector2& durations)
    {
        if (phase == EncounterPhase::completion)
            ending_speed(clock, seconds);

        clock.elapsed += seconds * clock.speed;
        switch (phase)
        {
            case EncounterPhase::plain:
                break;
            case EncounterPhase::loop:
            case EncounterPhase::completion:
                variation(clock, seconds, phase == EncounterPhase::completion);
                break;
            case EncounterPhase::recovery:
                recover(clock, seconds, durations);
                break;
        }
    }

    struct Launch
    {
        Transform3D camera, target;
        Vector3 origin, direction;
        float yaw, yaw_range, elevation, offset, elevation_range, roll_range, speed;
        int32_t count;
        Transform3D local;
        Vector3 velocity;
        int32_t asset;
    };

    static_assert(sizeof(EncounterClock) == 112 && sizeof(Launch) == 216);

    void launch(Launch& shot)
    {
        using namespace aa::runtime_random;
        float yaw = shot.yaw + (fraction() * 2 - 1) * shot.yaw_range;
        float elevation = shot.elevation + shot.offset + (fraction() * 2 - 1) * shot.elevation_range;
        float roll = (fraction() * 2 - 1) * shot.roll_range;
        Vector3 angles(Math::deg_to_rad(-elevation), Math::deg_to_rad(yaw), Math::deg_to_rad(roll));
        Basis basis = Basis::looking_at(shot.direction, Vector3::UP, true) * Basis::from_euler(angles);
        shot.local = shot.target.affine_inverse() * Transform3D(basis, shot.camera.xform(shot.origin));
        shot.velocity = basis.get_column(2) * shot.speed;
        shot.asset = range(0, shot.count);
    }

    uint32_t campus_milliseconds(double& remainder, double seconds)
    {
        remainder += seconds * milliseconds_per_second;
        auto elapsed = static_cast<uint32_t>(remainder);
        remainder -= elapsed;

        return elapsed;
    }

    struct Api
    {
        decltype(&update) step = update;
        decltype(&breathe) breath = breathe;
        decltype(&appearance) sample_tracks = appearance;
        decltype(&mouth) voice = mouth;
        decltype(&mosaic) texture = mosaic;
        decltype(&select_clip) select = select_clip;
        decltype(&match_phase) match = match_phase;
        decltype(&advance_turn) turn = advance_turn;
        decltype(&advance_wind) wind = advance_wind;
        decltype(&seed_wind) initialize_wind = seed_wind;
        decltype(&sample_wind) read_wind = sample_wind;
        decltype(&advance_encounter) encounter = advance_encounter;
        decltype(&change_speed) speed = change_speed;
        decltype(&launch) projectile = launch;
        decltype(&seed_breath) seed = seed_breath;
        decltype(&configure_clip) configure = configure_clip;
        decltype(&place_item) item = place_item;
        decltype(&campus_milliseconds) milliseconds = campus_milliseconds;
    };
}

const void* aa::playback_api()
{
    static const Api api;
    return &api;
}
