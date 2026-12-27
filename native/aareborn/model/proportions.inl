namespace
{
    constexpr auto midpoint = 50;
    constexpr auto half_range = .02f;

    float proportion(int size, float low, float high)
    {
        if (size <= midpoint)
            return low + (1 - low) * (size * half_range);

        return 1 + (high - 1) * ((size - midpoint) * half_range);
    }

    void fit_head(Transform3D& neck, int size, int length, const Transform3D* rest)
    {
        const float width = proportion(size, .95f, 1.14f);
        const float height = width * proportion(length, .90f, 1.10f);
        neck.basis = neck.basis.scaled_local(Vector3(width, height, width));
        if (rest)
            neck = aa::compose(neck, rest->affine_inverse());
    }

    void fit_waist(int figure, int size, Vector3& scale)
    {
        constexpr float low[] = {.85f, .8f, .75f};
        constexpr float high[] = {1.2f, 1.18f, 1.1f};
        size = std::clamp(size, 0, 100);
        scale = Vector3(proportion(size, low[figure], high[figure]), 1, proportion(size, .75f, figure == 0 ? 1.1f : 1.f));
    }

    void fit_ribbons(int figure, int size, int height, Basis* rotations)
    {
        constexpr float small[] = {33, 33, 45};
        constexpr float large[] = {-33, -33, -20};
        constexpr float alternate_small[] = {25, 25, 22};
        constexpr float alternate_large[] = {-30, -25, -30};
        constexpr float lift[] = {-20, -10, -20};
        const float fraction = std::abs(size - midpoint) * half_range;
        const float raised = std::max(0, height - midpoint) * half_range;
        const float regular = (size > midpoint ? large : small)[figure] * fraction;
        const float alternate = (size > midpoint ? alternate_large : alternate_small)[figure] * fraction + lift[figure] * raised;
        rotations[0] = Basis(Vector3(1, 0, 0), Math::deg_to_rad(regular));
        rotations[1] = Basis(Vector3(1, 0, 0), Math::deg_to_rad(alternate));
    }

    struct ChestRange
    {
        Transform3D first, last;
        int present;
    };

    void fit_chest(ChestRange* ranges, int count, int size)
    {
        const int offset = size > midpoint ? midpoint : 0;
        const float weight = (std::min(size, 100) - offset) * half_range;
        for (auto i = 0; i < count; ++i)
        {
            if (ranges[i].present)
                ranges[i].first = ranges[i].first.interpolate_with(ranges[i].last, weight);
        }
    }
}
