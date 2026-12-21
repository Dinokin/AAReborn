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
                if (track.target < 0 || track.lower < 0 || track.upper < 0 || track.target >= bones || track.lower >= bones || track.upper >= bones)
                    return false;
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
            if (!source.side && (body.chest.sides & (1 << source.mirrored)))
            {
                ++i;
                continue;
            }

            auto& spring = body.springs[i];
            bool animated = body.mask & source.side;
            double dt = source.side ? glute_step : chest_step;
            if (dt > 0 && (!animated || source.animated_root))
            {
                Transform3D anchor = source.side || source.has_anchor ? source.anchor : rig.get_bone_pose(source.bone);
                Transform3D parent = source.parent < 0 ? world : compose(world, rig.get_bone_global_pose(source.parent));
                Transform3D frame = compose(parent, anchor);
                if (source.contact_tip >= 0)
                    spring.contact(source, rig, { frame.basis, world.basis }, static_cast<float>(dt));

                spring.advance(frame, animated ? body.animated : source.spring, dt, source.side != 0);
            }

            // Physics restores its temporary pose immediately. Only later groups can read it.
            if (seconds > 0 && body.chains.back().source == static_cast<int>(i))
                break;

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

        if (body.chest.sides && seconds == 0)
            animate_chest(body.chest, rig);
    }

    class AABodyPlayback : public Node
    {
        GDCLASS(AABodyPlayback, Node);

        handle actor = 0;

    protected:
        static void _bind_methods() {}

        void _notification(int what)
        {
            if (what != NOTIFICATION_INTERNAL_PHYSICS_PROCESS)
                return;

            // The scene node can outlive a simulation during a body replacement.
            auto* character = scene ? scene->actors.find(actor) : nullptr;
            if (!character)
                return;

            auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(character->body_rig));
            auto* skeleton = Object::cast_to<Node3D>(get_parent()->get_parent());
            ERR_FAIL_NULL(rig);
            ERR_FAIL_NULL(skeleton);
            temporary_pose scope(*rig);
            apply(character->body, *rig, skeleton->get_global_transform(), get_physics_process_delta_time());
        }

    public:
        static bool configure(handle id, schedule& input)
        {
            if (!input.driver && !input.enabled)
                return true;

            auto* owner = ObjectDB::get_instance<Node>(ObjectID(input.owner));
            ERR_FAIL_NULL_V(owner, false);
            auto* driver = input.driver ? ObjectDB::get_instance<AABodyPlayback>(ObjectID(input.driver)) : memnew(AABodyPlayback);
            ERR_FAIL_NULL_V(driver, false);
            driver->actor = id;
            driver->set_physics_process_internal(input.enabled != 0);
            if (!input.driver)
            {
                driver->set_physics_process_priority(input.priority);
                owner->add_child(driver, false, Node::INTERNAL_MODE_BACK);
                input.driver = driver->get_instance_id();
            }

            return true;
        }
    };

    bool schedule_body(handle actor, character_state& character, schedule& request)
    {
        if (!AABodyPlayback::configure(actor, request))
            return false;

        if (!request.enabled)
            character.body.reset();

        character.modes.apply({ simulation_part::body, request.enabled ? change_action::run : change_action::suspend });

        return true;
    }

    bool bind(handle actor, character_state& character, const binding_input& input)
    {
        auto rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(input.rig));
        if (!rig || input.rig != character.body_rig)
            return false;

        auto& body = character.body;
        switch (static_cast<operation>(input.operation))
        {
            case operation::fit:
            {
                if (input.size != sizeof(binding))
                    return false;

                const auto& fit = *static_cast<const binding*>(input.payload);
                if (!body.fit(fit, *rig) || (fit.animation && !bind_chest(body, *fit.animation, rig->get_bone_count())))
                    return false;

                return !fit.playback || schedule_body(actor, character, *fit.playback);
            }
            case operation::mask:
                if (input.size != sizeof(int32_t))
                    return false;
                body.mask = *static_cast<const int32_t*>(input.payload);
                return true;
            case operation::chest_animation:
                return input.size == sizeof(chest_binding) && bind_chest(body, *static_cast<const chest_binding*>(input.payload), rig->get_bone_count());
            case operation::schedule:
                return input.size == sizeof(schedule) && schedule_body(actor, character, *static_cast<schedule*>(input.payload));
            default:
                return false;
        }
    }
}