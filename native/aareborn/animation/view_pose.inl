namespace
{
    struct View
    {
        uint64_t model, body;
        double delta;
        int32_t spine, slot, reference, write_spine;
    };

    using aa::Neck;

    static_assert(sizeof(Neck) == 64 && sizeof(View) == 40);

    int update_view(const Mapping& input, const View& view, aa::BreathClock* state, const Neck* neck)
    {
        aa::CameraView camera;
        if (!aa::camera_target(view.model, &camera))
            return 0;

        auto frame = [&input](int index)
        {
            if (index < 0)
                return Transform3D();

            auto pose = resolve(input.frames, input.locals, index);
            if (index == input.waist)
                pose.basis = pose.basis.scaled_local(input.scale);

            return pose;
        };

        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(view.body));
        if (!rig)
            return 0;

        if (view.reference >= 0)
        {
            const aa::Breath breath {view.delta, camera.position, frame(view.reference).origin, camera.world};
            auto spine = view.slot >= 0 && input.locals[view.slot].active ? input.locals[view.slot].pose : rig->rest(view.spine);
            aa::breathe(*state, breath, spine);
            if (view.write_spine)
                input.locals[view.slot] = {spine, 1};
        }

        if (!neck)
            return 0;

        // The neck must see the current breath before the remaining skeleton is mapped.
        Transform3D poses[2];
        poses[1] = frame(neck->parent);
        if (neck->neck >= 0 && neck->neck != input.waist && neck->parent != input.waist && input.frames[neck->neck].parent == neck->parent)
        {
            const auto& joint = input.frames[neck->neck];
            if (joint.slot < 0)
            {
                poses[0] = poses[1];
            }
            else
            {
                const auto& local = input.locals[joint.slot];
                poses[0] = aa::compose(poses[1], local.active ? local.pose : joint.rest);
            }
        }
        else
        {
            poses[0] = frame(neck->neck);
        }

        if (neck->parent < 0 && neck->parent_bone >= 0)
            poses[1] = rig->get_bone_global_pose(neck->parent_bone);

        Vector3 target;
        if (neck->base)
        {
            const auto anchor = neck->anchor >= 0 && neck->anchor == neck->parent ? poses[1] : frame(neck->anchor);
            target = aa::compose(aa::compose(anchor, *neck->base), *neck->offset).origin;
        }
        else if (neck->camera)
        {
            target = camera.local();
        }

        aa::apply_neck(*neck, poses, target);
        if (neck->write_neck)
            input.locals[neck->neck] = {poses[0], 1};

        return 1;
    }
}
