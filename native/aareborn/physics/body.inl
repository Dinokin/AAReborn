#pragma once

namespace tty
{
    Transform3D output_pose(const chain& c, const chain& source, AACharacterRig& rig, const Transform3D& world)
    {
        if (c.side)
            return c.output;

        if (!c.has_output || c.mode == pose_mode::rest)
            return rig.get_bone_pose(c.bone);

        Transform3D pose = c.output;
        if (c.reference >= 0 && source.correction != 0)
        {
            const auto reference = rig.get_bone_global_pose(c.reference).basis.xform_inv(world.basis[1]);
            float secondary = source.suppress_positive && reference.z > 0 ? 0 : reference.z;
            float angle = source.correction * (1 - std::abs(reference.y)) * (-reference.x + (c.mirrored ? -secondary : secondary));
            pose.basis *= Basis(Vector3(0, 1, 0), angle);
        }

        return pose;
    }

    bool bind_chest(state& body, const chest_binding& input, int bones)
    {
        if (input.sides < 0 || input.sides > 3)
            return false;

        for (size_t side = 0; side < input.tracks.size(); ++side)
        {
            if (!(input.sides & (1 << side)))
                continue;

            for (const auto& track : input.tracks[side])
            {
                if (track.target < 0 || track.lower < 0 || track.upper < 0 || track.target >= bones || track.lower >= bones || track.upper >= bones)
                    return false;
            }
        }

        int changed = body.chest.sides ^ input.sides;
        for (size_t i = 0; i < body.chains.size(); ++i)
        {
            const auto& c = body.chains[i];
            if (!c.side && (changed & (1 << c.mirrored)))
                body.springs[i].reset();
        }

        body.mask = input.glutes;
        body.chest = input;
        return true;
    }

    void animate_chest(const chest_binding& chest, AACharacterRig& rig)
    {
        for (size_t side = 0; side < chest.tracks.size(); ++side)
        {
            if (!(chest.sides & (1 << side)))
                continue;

            // AA2Play 0x54F830 blends global matrices. The middle endpoint can be the output itself.
            std::array<Transform3D, chest_chains> poses;
            const auto& tracks = chest.tracks[side];
            for (size_t i = 0; i < chest_chains; ++i)
            {
                const auto& track = tracks[i];
                poses[i] = rig.get_bone_global_pose(track.lower).interpolate_with(rig.get_bone_global_pose(track.upper), chest.weight);
            }

            for (size_t i = 0; i < chest_chains; ++i)
            {
                int bone = tracks[i].target;
                int parent = rig.get_bone_parent(bone);
                rig.modify(bone).assign(parent < 0 ? poses[i] : compose(rig.get_bone_global_pose(parent).affine_inverse(), poses[i]));
            }
        }
    }

    void advance(state& body, AACharacterRig& rig, const Transform3D& world, double seconds)
    {
        auto& ticks = body.ticks;
        ticks.advance(seconds);
        float weights[fixed_step::maximum_ticks];
        for (auto tick = 0; tick < ticks.count; ++tick)
            weights[tick] = ticks.sample(tick);

        const float blend = ticks.blend();
        for (size_t i = 0; i < body.chains.size(); ++i)
        {
            const auto& source = body.chains[i];
            if (source.source != static_cast<int>(i) || (!source.side && (body.chest.sides & (1 << source.mirrored))))
                continue;

            auto& spring = body.springs[i];
            bool animated = body.mask & source.side;
            if (seconds > 0 && (!animated || source.animated_root))
            {
                Transform3D anchor = source.side || source.has_anchor ? source.anchor : rig.get_bone_pose(source.bone);
                Transform3D parent = source.parent < 0 ? world : compose(world, rig.get_bone_global_pose(source.parent));
                Transform3D frame = compose(parent, anchor);
                float target = source.contact_tip >= 0 ? spring.contact(source, rig, {frame.basis, world.basis}) : 0;
                const auto& parameters = animated ? body.animated : source.spring;
                for (auto tick = 0; tick < ticks.count; ++tick)
                {
                    if (weights[tick] == 1 || !spring.sampled)
                        spring.advance(frame, parameters, target);
                    else
                        spring.advance(spring.last_anchor.interpolate_with(frame, weights[tick]), parameters, Math::lerp(spring.last_pressure, target, weights[tick]));
                }

                spring.sampled = true;
                spring.last_anchor = frame;
                spring.last_pressure = target;
                spring.rendered = blend == 0 ? spring.previous : spring.previous.lerp(spring.displacement, blend);
            }
        }
    }

    void apply(state& body, AACharacterRig& rig, const Transform3D& world)
    {
        size_t i = 0;
        while (i < body.chains.size())
        {
            const auto& source = body.chains[i];
            if (!source.side && (body.chest.sides & (1 << source.mirrored)))
            {
                ++i;
                continue;
            }

            auto& spring = body.springs[i];
            if (body.mask & source.side)
            {
                ++i;
                continue;
            }

            // Shared TTY groups read all references before publishing any bone on that side.
            std::array<Transform3D, chest_chains> poses;
            size_t end = i;
            do
            {
                const auto& c = body.chains[end];
                auto& pose = poses[end - i];
                pose = output_pose(c, source, rig, world);
                const auto& anchor = c.side || c.has_anchor ? c.anchor : rig.get_bone_pose(c.bone);
                switch (c.mode)
                {
                    case pose_mode::spring:
                        spring.evaluate(c, source.spring, anchor, pose);
                        break;
                    case pose_mode::anchor:
                        pose.origin = anchor.origin;
                        break;
                    case pose_mode::rest:
                        break;
                }

                if (c.tip_depth > 0)
                    pose.origin.z = c.tip_depth;
                ++end;
            }
            while (end < body.chains.size() && body.chains[end].source == static_cast<int>(i));

            for (size_t j = i; j < end; ++j)
                rig.modify(body.chains[j].bone).assign(poses[j - i]);

            i = end;
        }

        if (body.chest.sides)
            animate_chest(body.chest, rig);
    }

    bool bind(character_state& character, const binding_input& input)
    {
        auto rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
        if (!rig || input.rig != character.body_rig)
            return false;

        auto& body = character.body;
        auto mode = static_cast<operation>(input.operation);
        switch (mode)
        {
            case operation::outfit:
            case operation::fit:
            {
                if (input.size != sizeof(binding))
                    return false;

                const auto& fit = *static_cast<const binding*>(input.payload);
                return body.fit(fit, *rig, mode) && (!fit.animation || bind_chest(body, *fit.animation, rig->get_bone_count()));
            }
            case operation::mask:
                if (input.size != sizeof(int32_t))
                    return false;
                body.mask = *static_cast<const int32_t*>(input.payload);
                return true;
            case operation::chest_animation:
                return input.size == sizeof(chest_binding) && bind_chest(body, *static_cast<const chest_binding*>(input.payload), rig->get_bone_count());
            default:
                return false;
        }
    }
}
