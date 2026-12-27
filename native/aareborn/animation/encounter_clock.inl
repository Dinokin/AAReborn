struct LoopAxis
{
    double remaining;
    float current, rate, target;
};

static_assert(sizeof(LoopAxis) == 24);

enum class EncounterPhase : int32_t
{
    plain,
    loop,
    completion,
    recovery
};

struct EncounterClock
{
    double elapsed, cooldown;
    LoopAxis amplitude, direction, ending;
    float speed, impulse, weight;
    int32_t changed, second;
};

void advance_axis(LoopAxis& axis, double seconds)
{
    axis.current += (axis.target - axis.current) * std::min(1.f, axis.rate * static_cast<float>(seconds));
}

void ending_speed(EncounterClock& clock, double seconds, RandomPCG& random)
{
    using namespace aa::runtime_random;
    auto& axis = clock.ending;
    if (axis.remaining <= 0)
    {
        constexpr auto offset = 0.75f;
        constexpr auto spread = 2.25f;
        constexpr auto wrap = 1.5f;
        constexpr float minimum_rate = 2;
        constexpr float rate_range = 3;
        constexpr auto minimum_ms = 500;
        constexpr auto limit_ms = 2001;
        axis.target = std::fmod(clock.speed + offset + fraction(random) * spread, wrap) + offset;
        axis.remaining = range(minimum_ms, limit_ms, random) / milliseconds_per_second;
        axis.rate = minimum_rate + fraction(random) * rate_range;
    }
    else
    {
        axis.remaining -= seconds;
    }

    axis.current = clock.speed;
    advance_axis(axis, seconds);
    clock.speed = axis.current;
}

struct VariationInput
{
    Vector2 durations;
    EncounterPhase phase;
    float minimum_speed, speed_range;
};

void variation(EncounterClock& clock, double seconds, const VariationInput& input, RandomPCG& random)
{
    bool completion = input.phase == EncounterPhase::completion;
    float speed = (clock.speed - input.minimum_speed) / input.speed_range;
    using namespace aa::runtime_random;
    constexpr float impulse_decay = 10;
    constexpr auto sudden_threshold = 0.75f;
    constexpr double cooldown = 3;
    constexpr auto midpoint = 0.5f;
    constexpr auto sudden_scale = 0.2f;
    constexpr auto direction_scale = 0.3f;
    constexpr auto direction_offset = 0.7f;
    constexpr float regular_exponent = 4;
    constexpr float regular_rate = 2;
    constexpr float speed_rate = 3;
    constexpr auto minimum_ms = 500;
    constexpr auto minimum_speed_ms = 1000;
    constexpr auto limit_ms = 3001;
    constexpr auto completion_minimum_ms = 100;
    constexpr auto completion_limit_ms = 501;
    constexpr auto axis_bias_choices = 3;
    constexpr float minimum_sudden_rate = 3;
    constexpr float maximum_sudden_rate = 5;
    constexpr auto minimum_regular_rate = 0.5f;

    // 0x4953E0 detects a sharp increase, then 0x495AA0 resamples both axes.
    if (!clock.changed)
        clock.impulse = std::max(0.f, clock.impulse - static_cast<float>(seconds) * impulse_decay);

    clock.changed = 0;
    clock.cooldown -= seconds;
    bool sudden = !completion && clock.cooldown <= 0 && clock.impulse >= sudden_threshold;
    if (sudden)
    {
        clock.impulse = 0;
        clock.cooldown = cooldown;
    }

    auto update_axis = [&](LoopAxis& axis)
    {
        if (sudden || axis.remaining <= 0)
        {
            int duration = completion ? range(completion_minimum_ms, completion_limit_ms, random) : range(minimum_ms, limit_ms, random);
            int speed_duration = completion ? range(completion_minimum_ms, completion_limit_ms, random) : range(minimum_speed_ms, limit_ms, random);
            axis.remaining = (duration + speed_duration * (1 - speed)) / milliseconds_per_second;
            float draw = fraction(random);

            if (&axis == &clock.amplitude)
            {
                float offset = sudden ? draw * sudden_scale : std::pow(draw, regular_exponent) * midpoint;
                bool high = sudden ? axis.current <= midpoint : range(0, 2, random) != 0;
                axis.target = high ? 1 - offset : offset;
            }
            else
            {
                axis.target = sudden ? draw * direction_scale + direction_offset : 1 - std::pow(draw, regular_exponent);
                if (!sudden && axis.target < midpoint && range(0, axis_bias_choices, random) != 0)
                    axis.target += midpoint;
            }

            float distance = axis.target - axis.current;
            float minimum_rate = sudden ? minimum_sudden_rate : minimum_regular_rate;
            float maximum_rate = sudden ? maximum_sudden_rate : (regular_rate + speed * speed_rate) * (1 - distance * distance);
            axis.rate = minimum_rate + (maximum_rate - minimum_rate) * fraction(random);
        }
        else
        {
            axis.remaining -= seconds;
        }

        advance_axis(axis, seconds);
    };

    update_axis(clock.amplitude);
    update_axis(clock.direction);
}

void recover(EncounterClock& clock, double seconds, const Vector2& durations, RandomPCG& random)
{
    using namespace aa::runtime_random;
    constexpr double decay_seconds = 60;
    constexpr auto fade_start = 0.5f;
    constexpr auto amplitude_scale = 0.5f;
    constexpr auto amplitude_offset = 0.3f;
    constexpr auto base_rate = 0.75f;
    constexpr auto rate_scale = 1.5f;
    constexpr auto minimum_wait = 500;
    constexpr auto wait_range = 1000;
    constexpr auto variation_range = 3000;
    auto& axis = clock.amplitude;
    if (axis.remaining <= 0 && clock.elapsed < decay_seconds)
    {
        float recovery = 1 - static_cast<float>(clock.elapsed / decay_seconds);
        float decay = recovery * recovery;
        if (decay > 0)
        {
            clock.second = range(0, 2, random);
            float low = amplitude_scale * decay;
            axis.target = low + (std::min(1.f, amplitude_offset + decay) - low) * fraction(random);
            float slow = base_rate * (1 + decay);
            axis.rate = slow + (base_rate + rate_scale * decay - slow) * fraction(random);
            auto cycle = static_cast<int>(durations[clock.second] / axis.rate * milliseconds_per_second + 1);
            float wait = 1 - decay;
            auto delay = static_cast<int>(wait * wait_range + minimum_wait);
            axis.remaining = (cycle + delay + range(0, static_cast<int>(wait * variation_range) + 1, random)) / milliseconds_per_second;
            axis.current = 0;
        }
    }

    float duration = durations[clock.second];
    axis.remaining -= seconds;
    axis.current = std::min(axis.current + axis.rate * static_cast<float>(seconds), duration);
    float progress = axis.current / duration;
    clock.weight = axis.target * (progress <= fade_start ? 1 : (1 - progress) / (1 - fade_start));
}

struct RoleTick
{
    aa::loop_clock clock;
    float duration;
    int32_t cycles;
};

struct EncounterTick
{
    Vector2 durations;
    RoleTick roles[2];
    int32_t count;
    float minimum_speed, speed_range;
};

static_assert(sizeof(RoleTick) == 32 && sizeof(EncounterTick) == 88);

void advance_variation(EncounterClock& clock, double seconds, const VariationInput& input, RandomPCG& random)
{
    if (input.phase == EncounterPhase::completion)
        ending_speed(clock, seconds, random);

    clock.elapsed += seconds * clock.speed;
    switch (input.phase)
    {
        case EncounterPhase::plain:
            break;
        case EncounterPhase::loop:
        case EncounterPhase::completion:
            variation(clock, seconds, input, random);
            break;
        case EncounterPhase::recovery:
            recover(clock, seconds, input.durations, random);
            break;
    }
}

struct PositionClock
{
    EncounterClock committed;
    uint64_t random_state;
    int64_t step;
    float weight, axis;
    int32_t second;
};

static_assert(sizeof(PositionClock) == 144 && sizeof(VariationInput) == 20);

void sample_position(PositionClock& position, double seconds, uint64_t seed, const VariationInput& input)
{
    // DEVIATION: Poser can seek backwards. Advance a private, seeded copy of the gameplay clock at a fixed rate.
    constexpr double frequency = 60;
    constexpr double interval = 1 / frequency;
    double ticks = seconds * frequency;
    auto target = static_cast<int64_t>(ticks);
    RandomPCG random(seed);
    if (target < position.step)
        position = {};

    if (position.step)
        random.set_state(position.random_state);

    auto advance = [&](EncounterClock& clock, double delta)
    {
        clock.speed = 1;
        advance_variation(clock, delta, input, random);
    };

    while (position.step < target)
    {
        advance(position.committed, interval);
        ++position.step;
    }
    position.random_state = random.get_state();

    // Fractional previews must not change the next whole tick or consume its random draws.
    EncounterClock preview = position.committed;
    if (ticks > target)
        advance(preview, (ticks - target) * interval);

    position.axis = preview.amplitude.current;
    position.weight = input.phase == EncounterPhase::recovery ? preview.weight : preview.direction.current;
    position.second = preview.second;
}

void advance_encounter(EncounterClock& clock, double seconds, EncounterPhase phase, EncounterTick& tick)
{
    advance_variation(clock, seconds, {tick.durations, phase, tick.minimum_speed, tick.speed_range}, aa::runtime_random::generator());

    for (auto i = 0; i < tick.count; ++i)
    {
        auto& role = tick.roles[i];
        aa::advance_loop(role.clock, role.duration, role.cycles, clock.elapsed);
    }
}

static_assert(sizeof(EncounterClock) == 112);
