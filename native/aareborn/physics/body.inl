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
            auto reference = world.basis * rig.get_bone_global_pose(c.reference).basis;
            float secondary = source.suppress_positive && reference[1].z > 0 ? 0 : reference[1].z;
            float angle = source.correction * (1 - std::abs(reference[1].y)) * (-reference[1].x + (c.mirrored ? -secondary : secondary));
            pose.basis *= Basis(Vector3(0, 1, 0), angle);
        }

        return pose;
    }

    void apply(state& body, AACharacterRig& rig, const Transform3D& world, double seconds)
    {
        constexpr double milliseconds = 1000;
        constexpr auto maximum_step = .1;
        double glute_step = 0;
        if (seconds > 0)
        {
            double elapsed = seconds * milliseconds + body.fraction;
            double whole = std::floor(elapsed);
            body.fraction = elapsed - whole;
            glute_step = std::min(whole / milliseconds, maximum_step);
        }

        double chest_step = std::min(seconds, maximum_step);
        size_t i = 0;
        while (i < body.chains.size())
        {
            const auto& source = body.chains[i];
            auto& spring = body.springs[i];
            bool animated = body.mask & source.side;
            double dt = source.side ? glute_step : chest_step;
            if (dt > 0 && (!animated || source.animated_root))
            {
                Transform3D anchor = source.side || source.has_anchor ? source.anchor : rig.get_bone_pose(source.bone);
                Transform3D parent = source.parent < 0 ? world : world * rig.get_bone_global_pose(source.parent);
                Transform3D frame = parent * anchor;
                if (source.contact_tip >= 0)
                    spring.contact(source, rig, { frame.basis, world.basis }, static_cast<float>(dt));

                spring.advance(frame, animated ? body.animated : source.spring, dt, source.side != 0);
            }

            if (animated)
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
    }

    bool bind(character_state& character, const binding_input& input)
    {
        auto rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
        if (!rig || input.rig != character.body_rig)
            return false;

        auto& body = character.body;
        switch (static_cast<operation>(input.operation))
        {
            case operation::fit:
                return input.size == sizeof(binding) && body.fit(*static_cast<const binding*>(input.payload), *rig);
            case operation::mask:
                if (input.size != sizeof(int32_t))
                    return false;
                body.mask = *static_cast<const int32_t*>(input.payload);
                return true;
            case operation::advance:
            {
                if (input.size != sizeof(tick))
                    return false;

                const auto& step = *static_cast<const tick*>(input.payload);
                temporary_pose scope(*rig);
                apply(body, *rig, step.world, step.seconds);
                return true;
            }
            default:
                return false;
        }
    }
}