#include "playback.h"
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

    struct Breath
    {
        double clock, seconds;
        Vector3 camera, reference;
        int32_t period;
    };

    void breathe(Breath& breath, Transform3D& spine)
    {
        if (std::isfinite(breath.seconds) && breath.seconds > 0)
            breath.clock = std::fmod(breath.clock + breath.seconds * milliseconds_per_second, breath.period);

        constexpr float near_distance = 5, range = 15, amplitude = 0.03f;
        float weight = (breath.camera.distance_to(breath.reference) - near_distance) * (1.f / range);
        float phase = Math::deg_to_rad(float(breath.clock / breath.period) * 360.f);
        spine.origin += spine.basis.get_column(1) * (amplitude * std::clamp(weight, 0.f, 1.f) * Math::cos(phase));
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

    Transform3D sample(const Key* keys, int count, float coordinate)
    {
        const Key* last = keys + count - 1;

        if (coordinate <= keys->frame)
            last = keys;
        else if (coordinate <= last->frame)
        {
            const Key* upper = std::lower_bound(keys + 1, last, coordinate, [](const Key& key, float frame) { return key.frame < frame; });
            const Key& lower = upper[-1];
            float weight = (coordinate - lower.frame) / (upper->frame - lower.frame);
            Basis rotation(lower.rotation.slerp(upper->rotation, weight));

            return Transform3D(rotation.scaled_local(lower.scale.lerp(upper->scale, weight)), lower.position.lerp(upper->position, weight));
        }

        return Transform3D(Basis(last->rotation).scaled_local(last->scale), last->position);
    }

    void appearance(const Appearance& request)
    {
        for (int i = 0; i < request.count; ++i)
        {
            const Track& track = request.tracks[i];
            request.output[i] = sample(request.keys + track.first, track.count, request.coordinate);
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
    };

    float advance_wind(Wind& wind, double seconds, int32_t (*draw)())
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
                next = float(next) + double((draw() & 1) == 0 ? -step : step);

            if (next >= 1.0f - step)
                next -= step;

            if (next < step)
                next += step;

            wind.target = float(next);
            wind.elapsed = 0;
        }

        const float amount = float(wind.elapsed / interval);
        wind.elapsed += seconds;

        return strength_scale * (wind.previous + (wind.target - wind.previous) * amount);
    }

    struct LoopAxis
    {
        double remaining;
        float current, rate, target;
    };

    static_assert(sizeof(Turn) == 76 && sizeof(Wind) == 16 && sizeof(LoopAxis) == 24);

    void vary(LoopAxis* axes, int32_t count, float seconds)
    {
        for (int i = 0; i < count; ++i)
        {
            auto& axis = axes[i];
            axis.current += (axis.target - axis.current) * std::min(1.0f, axis.rate * seconds);
        }
    }

    float recover(LoopAxis& axis, double seconds, float duration)
    {
        constexpr float fade_start = 0.5f;
        axis.remaining -= seconds;
        axis.current = std::min(axis.current + axis.rate * float(seconds), duration);
        const float progress = axis.current / duration;
        const float envelope = progress <= fade_start ? 1 : (1 - progress) / (1 - fade_start);

        return axis.target * envelope;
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
        decltype(&vary) variation = vary;
        decltype(&recover) recovery = recover;
    };
}

const void* aa::playback_api()
{
    static const Api api;
    return &api;
}
