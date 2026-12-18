#pragma once

constexpr auto body_units = .0875f;
constexpr auto region_limit = 4;

struct body_layer
{
    Vec3 low = Vec3::sZero();
    Vec3 high = Vec3::sZero();
    float influence = 0;
    int count = 0;
    bool body = false;

    void include(Vec3Arg point, float weight)
    {
        constexpr auto minimum_influence = .12f;
        if (weight <= minimum_influence)
            return;

        low = count ? Vec3::sMin(low, point) : point;
        high = count ? Vec3::sMax(high, point) : point;
        influence += weight;
        ++count;
    }

    Vec3 extent() const { return (high - low) * body_units; }
};

struct region_layers
{
    std::vector<body_layer> layers;

    void add(body_layer layer, bool body)
    {
        constexpr auto minimum_samples = 8;
        if (layer.count < minimum_samples)
            return;

        layer.body = body;
        layers.push_back(layer);
    }

    secondary_fit fit(Vec3Arg root, Vec3Arg tip, float flexibility) const
    {
        float depth = std::clamp((root - tip).Length() * body_units, .018f, .09f);
        float radius = depth;
        float best = 0;
        for (const auto& layer : layers)
        {
            float score = layer.influence * (layer.body ? 10 : 1);
            if (score <= best)
                continue;

            best = score;
            Vec3 size = layer.extent();
            radius = std::clamp((size.GetX() + size.GetY()) * .25f, depth, .11f);
        }

        float support = 0;
        for (const auto& layer : layers)
        {
            if (layer.body)
                continue;

            Vec3 size = layer.extent();
            float coverage = std::min(1.f, size.GetX() * size.GetY() / (4 * radius * radius));
            float gap = (tip - Vec3::sClamp(tip, layer.low, layer.high)).Length() * body_units;
            support += coverage * layer.influence / layer.count / (1 + gap / depth);
        }

        return {secondary_kind::tissue, radius, depth, support / (1 + support), flexibility};
    }
};

enum class piece_shape : int32_t
{
    excluded = 0,
    rigid = 1,
    hanging = 2
};

piece_shape classify_piece(Vec3Arg size)
{
    if (size.GetY() * body_units < .015f)
        return piece_shape::excluded;

    return size.GetY() > std::max(size.GetX(), size.GetZ()) * 1.1f ? piece_shape::hanging : piece_shape::rigid;
}

float piece_freedom(secondary_kind kind, float distance) { return kind == secondary_kind::ribbon ? distance * distance : distance; }

secondary_fit mount_fit(secondary_kind kind, float height, float scale)
{
    float length = std::clamp(height * std::abs(scale) * body_units, .012f, .45f);
    return {kind, length * .16f, length, 0, 1};
}

struct part_motion
{
    secondary_fit fit {};
    aa::handle handle = 0;
    secondary* simulation = nullptr;
    Float3 offset {0, 0, 0};
    uint64_t frame = UINT64_MAX;
};

struct body_settings
{
    float flexibility;
    int32_t mask;
};

struct body_state
{
    body_settings settings {1, 0};
    struct swing
    {
        uint64_t rig, placement, target;
        part_motion motion;
    }; uint64_t rig = 0; bool dirty = true; std::vector<swing> swings;
};

struct dynamic_part
{
    struct weighted_point
    {
        Vector3 rest;
        float weight;
    }; float contact_scale = 0; Basis axes; Vector3 pivot; Basis to_local; int source = -1; dynamic_draw draw; std::vector<weighted_point> points;
    part_motion motion;
    int bone = -1, tip = -1, start = -1, end = -1;
    int mask = 0;
};

struct swing_space
{
    float scale;
    bool mirrored;

    static swing_space from(float determinant, float display_scale) { return {determinant == 0 || display_scale == 0 ? 0 : body_units / display_scale, determinant < 0}; }

    Float3 tip(Float3 offset) const
    {
        if (mirrored)
            offset.x = -offset.x;

        return offset;
    }
};
