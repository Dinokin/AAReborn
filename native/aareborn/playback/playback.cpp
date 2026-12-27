#include "playback.h"
#include "core/object/class_db.h"
#include "scene/resources/image_texture.h"
#include "../runtime_random.h"
#include "scene/3d/node_3d.h"
#include "scene/audio/audio_stream_player.h"
#include "../simd/lanes.h"
#include "core/math/transform_3d.h"

#include <algorithm>
#include <cmath>
#include <cstring>

namespace
{
    enum class Easing : uint8_t
    {
        Linear,
        QuadraticIn,
        QuadraticOut,
        Cosine
    };

    enum class Mode : int32_t
    {
        Conversation,
        Campus,
        Restore
    };

    struct Clip
    {
        float duration, start, end;
        uint8_t loop, limit, transition;
        int32_t successor;
        uint8_t reverse;
        uint32_t fade;
        Easing easing;
        uint8_t standing_sway;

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
                return (1 - Math::cos(static_cast<float>(Math::PI) * fraction)) * 0.5f;
            case Easing::Linear: default:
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
            cursor.frame = static_cast<float>(cursor.frame + (clip.reverse ? -delta : delta));
        }
        else
        {
            auto delta = static_cast<float>(width * tick.delta / clip.duration);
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

        if (!fading && clip.transition && static_cast<uint32_t>(clip.successor) < static_cast<uint32_t>(tick.count))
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
                    Cursor incoming {outgoing.successor, next.reverse ? next.end : next.start, 0};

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
            float fraction = campus ? static_cast<float>(clock.elapsed) / clip.fade : static_cast<float>(clock.elapsed / clip.fade);
            clock.weight = ease(clip.easing, std::clamp(fraction, 0.f, 1.f));
        }

        if (!campus)
            return;

        clock.held = clock.pending.slot < 0 && clip.start == clip.end;
        clock.offset = 0;
        constexpr auto degrees_per_ms = 0.1f, amplitude = 0.05f;

        if (clip.standing_sway)
        {
            clock.phase += static_cast<float>(tick.delta) * degrees_per_ms;

            if (clock.phase > 360)
                clock.phase = 0;

            clock.offset = amplitude * Math::cos(Math::deg_to_rad(clock.phase));
        }
    }

    enum class Command : int32_t
    {
        Select,
        Immediate,
        Campus,
        Seek
    };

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
        Cursor incoming {request.slot, clip.reverse ? clip.end : clip.start, 0};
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

    static_assert(sizeof(aa::BreathClock) == 16);

    struct ConversationTick
    {
        double seconds;
        int32_t count;
        Clock* skirt;
        const Clip* skirt_clips;
    };

    static_assert(sizeof(ConversationTick) == 32);

    void advance_conversation(Clock& clock, const Clip* clips, const ConversationTick& input)
    {
        const Tick tick {input.seconds, 1, Mode::Conversation, input.count};
        update(clock, clips, tick);
        if (input.skirt_clips)
            update(*input.skirt, input.skirt_clips, tick);
    }

    void seed_breath(aa::BreathClock& state)
    {
        constexpr auto minimum_period = 3000, range = 2001;
        state.period = minimum_period + aa::runtime_random::draw() % range;
        state.clock = minimum_period + aa::runtime_random::draw() % range;
    }
}

void aa::breathe(BreathClock& state, const Breath& breath, Transform3D& spine)
{
    if (std::isfinite(breath.seconds) && breath.seconds > 0 && state.period)
        state.clock = std::fmod(state.clock + breath.seconds * milliseconds_per_second, state.period);

    if (!state.period)
        return;

    constexpr float near_distance = 5, range = 15, amplitude = 0.03f;
    const float weight = (breath.camera.distance_to(breath.world.xform(breath.reference)) - near_distance) * (1.f / range);
    const float phase = Math::deg_to_rad(static_cast<float>(state.clock / state.period) * 360.f);
    spine.origin += spine.basis.get_column(1) * (amplitude * std::clamp(weight, 0.f, 1.f) * Math::cos(phase));
}

#include "appearance.inl"
#include "mosaic.inl"

namespace
{
    #include "voice.inl"
    #include "procedural_motion.inl"

    struct Api
    {
        decltype(&advance_conversation) step = advance_conversation;
        decltype(&aa::sample_appearance) sample_tracks = aa::sample_appearance;
        decltype(&mouth) voice = mouth;
        decltype(&AAMosaicPlayback::bind) texture = AAMosaicPlayback::bind;
        decltype(&select_clip) select = select_clip;
        decltype(&match_phase) match = match_phase;
        decltype(&advance_turn) turn = advance_turn;
        decltype(&advance_wind) wind = advance_wind;
        decltype(&seed_wind) initialize_wind = seed_wind;
        decltype(&launch) projectile = launch;
        decltype(&seed_breath) seed = seed_breath;
        decltype(&place_item) item = place_item;
    };
}

const void* aa::playback_api()
{
    static constexpr Api api;
    return &api;
}

void aa::advance_campus(const campus_request& input, uint32_t milliseconds)
{
    auto& clock = *static_cast<Clock*>(input.clock);
    update(clock, static_cast<const Clip*>(input.clips), {static_cast<double>(milliseconds), input.rate, input.head ? Mode::Campus : Mode::Restore, input.count});
}

aa::campus_frame aa::campus_pose(const campus_request& input)
{
    const auto& clock = *static_cast<const Clock*>(input.clock);
    return {clock.current.frame, clock.pending.frame, clock.weight, clock.offset, clock.pending.slot >= 0, clock.held};
}

aa::campus_progress aa::detail_progress(const void* playback, const void* clips)
{
    const auto& clock = *static_cast<const Clock*>(playback);
    auto progress = [clips](const Cursor& cursor)
    {
        const auto& clip = static_cast<const Clip*>(clips)[cursor.slot];
        float width = clip.end - clip.start;

        return width > 0 ? std::clamp((cursor.frame - clip.start) / width, 0.f, 1.f) : 0.f;
    };

    bool blending = clock.pending.slot >= 0 && clock.weight > 0;
    return {clock.current.slot, progress(clock.current), blending ? progress(clock.pending) : 0.f, blending ? clock.weight : 0.f};
}

void aa::advance_loop(loop_clock& clock, float duration, int32_t cycles, double elapsed)
{
    double previous = clock.elapsed;
    clock.elapsed += std::max(0.0, elapsed - clock.absolute);
    clock.absolute = elapsed;
    float limit = duration * cycles;
    clock.boundary = duration > 0 && previous > 0 && (cycles == 0 || previous <= limit) && std::ceil(clock.elapsed / duration) > std::ceil(previous / duration);
    // DEVIATION: restarting at zero discarded up to a render frame per clip.
    // Carry the excess time into the next pose so the physics inputs stay in phase.
    clock.overrun = duration > 0 && cycles > 0 && clock.elapsed > limit ? static_cast<float>(clock.elapsed - limit) : 0;
}
