struct Turn
{
    Quaternion from, to;
    float progress, rate;
    Basis orientation;
};

void advance_turn(Turn& turn, double elapsed_ms)
{
    constexpr auto minimum_ms = 17;
    constexpr auto maximum_ms = 50;
    constexpr auto rate_scale = 0.1f;
    const auto milliseconds = static_cast<int>(std::clamp(elapsed_ms, static_cast<double>(minimum_ms), static_cast<double>(maximum_ms)));
    const float step = milliseconds * (1.0f / minimum_ms) * (turn.rate * rate_scale);
    turn.progress = std::clamp(step + turn.progress, 0.0f, 1.0f);
    turn.orientation = Basis(turn.from.slerp(turn.to, turn.progress));
}

using aa::Wind;

void seed_wind(Wind& wind)
{
    constexpr auto vertical_range = .2f;
    const Vector3 direction {aa::runtime_random::unit() * 2 - 1, aa::runtime_random::unit() * (2 * vertical_range) - vertical_range, aa::runtime_random::unit() * 2 - 1};
    // AA2 consumes a fourth draw with zero amplitude before the strength sample.
    aa::runtime_random::draw();
    const float target = aa::runtime_random::unit();
    wind = {0, target, target, direction == Vector3() ? Vector3(0, 0, 1) : direction.normalized(), 0};
}

void advance_wind(Wind& wind, double seconds)
{
    constexpr auto interval = 0.5;
    constexpr auto step = 0.025f;
    constexpr auto strength_scale = 0.5f;

    if (wind.elapsed >= interval)
    {
        wind.previous = wind.target;
        const double strength = wind.previous;
        const double remaining = 1.0 - strength;
        double next = strength >= 0.5 ? strength - 2 * remaining * remaining : (2 * strength + 1) * strength;

        if (std::abs(next - strength) < step)
            next = static_cast<float>(next) + static_cast<double>((aa::runtime_random::draw() & 1) == 0 ? -step : step);

        if (next >= 1.0f - step)
            next -= step;

        if (next < step)
            next += step;

        wind.target = static_cast<float>(next);
        wind.elapsed = 0;
    }

    const auto amount = static_cast<float>(wind.elapsed / interval);
    wind.elapsed += seconds;

    wind.strength = strength_scale * (wind.previous + (wind.target - wind.previous) * amount);
}

static_assert(sizeof(Turn) == 76 && sizeof(Wind) == 32);

struct Launch
{
    Transform3D camera, target;
    Vector3 origin, direction;
    float yaw, yaw_range, elevation, offset, elevation_range, roll_range, speed;
    Transform3D local;
    Vector3 velocity;
};

static_assert(sizeof(Launch) == 208);

uint32_t launch(Launch& shot, uint32_t threshold)
{
    using namespace aa::runtime_random;
    float yaw = shot.yaw + (fraction() * 2 - 1) * shot.yaw_range;
    float elevation = shot.elevation + shot.offset + (fraction() * 2 - 1) * shot.elevation_range;
    float roll = (fraction() * 2 - 1) * shot.roll_range;
    Vector3 angles(Math::deg_to_rad(-elevation), Math::deg_to_rad(yaw), Math::deg_to_rad(roll));
    Basis basis = Basis::looking_at(shot.direction, Vector3::UP, true) * Basis::from_euler(angles);
    shot.local = shot.target.affine_inverse() * Transform3D(basis, shot.camera.xform(shot.origin));
    shot.velocity = basis.get_column(2) * shot.speed;

    uint32_t draw = next();
    while (draw < threshold)
        draw = next();

    return draw;
}
