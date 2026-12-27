namespace body_springs
{
    struct endpoint
    {
        float values[sizeof(parameters) / sizeof(float)];
        float translation, upward, rotation, correction;
        int correct, suppress;
    };

    static_assert(sizeof(endpoint) == 168);

    void blend_chain(chain& result, const endpoint& first, const endpoint& last, float weight)
    {
        constexpr unsigned count = sizeof(parameters) / sizeof(float);
        float blended[count];
        for (unsigned i = 0; i < count; ++i)
            blended[i] = first.values[i] + (last.values[i] - first.values[i]) * weight;

        std::memcpy(&result.spring, blended, sizeof(blended));
        result.translation = first.translation + (last.translation - first.translation) * weight;
        result.upward = first.upward + (last.upward - first.upward) * weight;
        result.rotation = first.rotation + (last.rotation - first.rotation) * weight;
        result.correction = first.correct ? first.correction + (last.correction - first.correction) * weight : 0;
        result.suppress_positive = static_cast<uint8_t>(first.suppress);
    }

    // AA2Play shape, control and tip tables (54E790, 54DC60, 54F830).
    constexpr float ShapeCurves[][18] = {
        {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, -0.10471976f, 0.0f, 0.07f, 0.0f, -0.03f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, -0.10471976f, -0.13962634f, 0.07f, 0.08f, -0.03f, -0.04f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, -0.08726647f, 0.0f, 0.06f, 0.0f, -0.05f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, -0.08726647f, -0.12217305f, 0.06f, 0.1f, -0.05f, -0.1f},
        {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, -0.12217305f, 0.0f, 0.13f, 0.0f, -0.05f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, -0.12217305f, -0.17453294f, 0.13f, 0.14f, -0.05f, -0.03f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f},
        {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f},
        {1.0f, 1.0f, 1.0f, 1.0f, 1.2f, 1.2f, 1.0f, 0.9f, 1.0f, 0.9f, 1.1f, 1.15f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.2f, 1.15f, 0.9f, 0.9f, 0.9f, 0.9f, 1.15f, 1.05f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.2f, 1.15f, 1.0f, 0.95f, 1.0f, 0.95f, 1.1f, 1.15f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.15f, 1.15f, 0.95f, 0.95f, 0.95f, 0.95f, 1.15f, 1.1f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f},
        {1.0f, 1.0f, 1.0f, 1.0f, 1.2f, 1.25f, 1.0f, 0.95f, 1.0f, 0.95f, 1.1f, 1.1f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.0f, 1.0f, 1.0f, 1.25f, 1.1f, 0.95f, 0.95f, 0.95f, 0.95f, 1.1f, 1.15f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.05f, 1.05f, 1.0f, 1.0f, 1.4f, 1.4f, 0.7f, 0.7f, 0.7f, 0.7f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.05f, 1.1f, 1.0f, 1.05f, 1.4f, 1.3f, 0.7f, 0.7f, 0.7f, 0.7f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f},
        {1.1f, 1.1f, 1.1f, 1.05f, 1.4f, 1.5f, 0.8f, 0.8f, 0.8f, 0.8f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.1f, 1.1f, 1.05f, 1.1f, 1.5f, 1.45f, 0.8f, 0.8f, 0.8f, 0.8f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.0f, 1.05f, 1.0f, 1.05f, 1.4f, 1.5f, 0.8f, 0.8f, 0.8f, 0.8f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}, {1.05f, 1.05f, 1.05f, 1.05f, 1.5f, 1.45f, 0.8f, 0.8f, 0.8f, 0.8f, 1.0f, 1.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f, 0.0f}
    };

    constexpr float ControlCurves[][28] = {
        {0.10471976f, 0.296706f, 0.10471976f, 0.17453294f, 0.0f, 0.0f, -0.10471976f, -0.296706f, -0.10471976f, -0.17453294f, 0.0f, -0.17453294f, -0.15707964f, -0.17453294f, -0.06f, -0.08f, 0.15707964f, 0.43633232f, 0.12f, 0.16f, -0.09f, -0.3f, 0.15f, 0.3f, -0.03f, -0.1f, 0.03f, 0.1f},
        {0.296706f, 0.31415927f, 0.17453294f, 0.22689281f, 0.0f, 0.0f, -0.296706f, -0.31415927f, -0.17453294f, -0.22689281f, -0.17453294f, -0.22689281f, -0.17453294f, -0.2617994f, -0.08f, -0.18f, 0.43633232f, 0.43633232f, 0.16f, 0.12f, -0.3f, -0.3f, 0.3f, 0.3f, -0.1f, -0.15f, 0.1f, 0.15f},
        {0.15707964f, 0.34906587f, 0.10471976f, 0.2617994f, 0.0f, 0.0f, -0.15707964f, -0.27925268f, -0.10471976f, -0.20943952f, 0.0f, -0.20943952f, -0.20943952f, -0.17453294f, -0.08f, -0.12f, 0.20943952f, 0.43633232f, 0.16f, 0.24f, -0.12f, -0.35f, 0.2f, 0.35f, -0.05f, -0.2f, 0.05f, 0.2f},
        {0.34906587f, 0.2617994f, 0.2617994f, 0.34906587f, 0.0f, 0.0f, -0.27925268f, -0.20943952f, -0.20943952f, -0.27925268f, -0.20943952f, -0.20943952f, -0.17453294f, -0.20943952f, -0.12f, -0.18f, 0.43633232f, 0.34906587f, 0.24f, 0.12f, -0.35f, -0.3f, 0.35f, 0.3f, -0.2f, -0.2f, 0.2f, 0.2f},
        {0.15707964f, 0.34906587f, 0.10471976f, 0.2617994f, 0.0f, 0.0f, -0.15707964f, -0.34906587f, -0.10471976f, -0.2617994f, 0.0f, -0.2617994f, -0.20943952f, -0.17453294f, -0.06f, -0.12f, 0.20943952f, 0.43633232f, 0.12f, 0.24f, -0.08f, -0.35f, 0.2f, 0.35f, -0.05f, -0.2f, 0.05f, 0.2f},
        {0.34906587f, 0.296706f, 0.2617994f, 0.2617994f, 0.0f, 0.0f, -0.34906587f, -0.296706f, -0.2617994f, -0.2617994f, -0.2617994f, -0.2617994f, -0.17453294f, -0.2617994f, -0.12f, -0.18f, 0.43633232f, 0.43633232f, 0.24f, 0.12f, -0.35f, -0.3f, 0.35f, 0.3f, -0.2f, -0.2f, 0.2f, 0.2f}
    };

    constexpr float TipDepths[][2] = {{0.198f, 0.27f}, {0.198f, 0.27f}, {0.198f, 0.27f}, {0.198f, 0.27f}, {0.198f, 0.27f}, {0.198f, 0.27f}, {0.195f, 0.24f}, {0.19f, 0.25f}, {0.195f, 0.24f}, {0.195f, 0.23f}, {0.195f, 0.23f}, {0.19f, 0.23f}};

    enum class spring_shape : int32_t
    {
        preset = 0,
        curved = 1,
        directional = 2
    };

    struct chest_fit
    {
        spring_shape mode;
        int32_t shape_curve, control_curve, tip_curve;
        float weight, blend, roundness, direction, height, spacing, depth;

        float interpolate(const float* endpoints, int column) const
        {
            return endpoints[column] + (endpoints[column + 1] - endpoints[column]) * blend;
        }

        float evaluate(float slider, int low, int high) const
        {
            return interpolate(ControlCurves[control_curve], slider < 0 ? low : high) * std::abs(slider);
        }
    };

    enum class chest_chain : int
    {
        root,
        middle,
        tip,
        end
    };

    void configure_chest(const chest_fit& fit, parameters& group, chest_chain chain)
    {
        const auto* shape = ShapeCurves[fit.shape_curve];
        const bool directional = fit.mode == spring_shape::directional;
        switch (chain)
        {
            case chest_chain::root:
                group.angles.x = fit.evaluate(fit.direction, 0, 6);
                group.angles.y = fit.evaluate(fit.spacing, 12, 16);
                group.angles.z = 0;
                group.translation.x = fit.evaluate(fit.spacing, 14, 18);
                group.translation.y = fit.evaluate(fit.height, 20, 22);
                group.translation.z = fit.evaluate(fit.depth, 24, 26);
                group.scale.x = 1;
                group.scale.y = 1 + (1.3f - 1) * fit.roundness * .01f;
                group.scale.z = 1;
                break;
            case chest_chain::middle:
                group.angles.x = fit.evaluate(fit.direction, 2, 8);
                group.angles.y = 0;
                group.angles.z = 0;
                group.scale.x = fit.interpolate(shape, 0);
                group.scale.y = fit.interpolate(shape, 2);
                group.scale.z = fit.interpolate(shape, 4);
                break;
            case chest_chain::tip:
                group.angles.x = directional ? fit.evaluate(fit.direction, 4, 10) : 0;
                group.angles.y = directional ? 0 : fit.interpolate(shape, 14);
                group.angles.z = directional ? 0 : fit.interpolate(shape, 16);
                group.translation.x = fit.interpolate(shape, 12);
                group.translation.y = 0;
                group.translation.z = 0;
                group.scale.x = fit.interpolate(shape, 6);
                group.scale.y = fit.interpolate(shape, 8);
                group.scale.z = fit.interpolate(shape, 10);
                break;
            case chest_chain::end:
                return;
        }
    }

    struct chain_fit
    {
        Transform3D anchor_upper, output_upper;
        int parent_source, group, blend_anchor, blend_output;
    };

    struct spring_range
    {
        endpoint lower, upper;
    };

    struct spring_batch
    {
        chain* chains;
        const chain_fit* helpers;
        const spring_range* endpoints;
        int count;
    };

    static_assert(sizeof(chain_fit) == 112 && sizeof(spring_range) == 336 && sizeof(spring_batch) == 32);

    int prepare_springs(uint64_t skeleton, const chest_fit& fit, const spring_batch& batch)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(skeleton));
        if (!rig || !batch.chains || !batch.helpers || !batch.endpoints)
            return 0;

        if (static_cast<unsigned>(fit.shape_curve) >= std::size(ShapeCurves) || static_cast<unsigned>(fit.control_curve) >= std::size(ControlCurves) || static_cast<unsigned>(fit.tip_curve) >= std::size(TipDepths))
            return 0;

        constexpr auto tip_weight = .3f;
        const auto& depths = TipDepths[fit.tip_curve];
        const float tip_depth = depths[0] + (depths[1] - depths[0]) * tip_weight;
        for (auto i = 0; i < batch.count; ++i)
        {
            auto& chain = batch.chains[i];
            const auto& helper = batch.helpers[i];
            if (static_cast<unsigned>(helper.parent_source) >= static_cast<unsigned>(rig->get_bone_count()))
                return 0;

            chain.parent = rig->get_bone_parent(helper.parent_source);
            if (chain.side)
                continue;

            if (static_cast<unsigned>(helper.group) >= chest_chains)
                return 0;

            const auto& range = batch.endpoints[helper.group];
            blend_chain(chain, range.lower, range.upper, fit.weight);
            if (fit.mode != spring_shape::preset)
                configure_chest(fit, chain.spring, static_cast<chest_chain>(helper.group));

            if (helper.blend_anchor)
                chain.anchor = chain.anchor.interpolate_with(helper.anchor_upper, fit.blend);
            if (helper.blend_output)
                chain.output = chain.output.interpolate_with(helper.output_upper, fit.blend);
            if (helper.group == static_cast<int>(chest_chain::end))
                chain.tip_depth = tip_depth;
        }

        return 1;
    }

    static_assert(sizeof(chest_fit) == 44);
}
