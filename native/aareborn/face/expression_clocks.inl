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
    state.milliseconds += std::max(0.0, seconds) * milliseconds_per_second;
    state.eye_weight = progress(&state.eyes, state.milliseconds);
    state.mouth_weight = progress(&state.mouth, state.milliseconds);
    state.brow_weight = progress(&state.brow, state.milliseconds);
    state.mouth_sample = timing.cycle > 0 ? timing.start + std::fmod(timing.frame, timing.cycle) : timing.start;
}
