namespace
{
    void rotate_photo(Transform3D& joint, Transform3D* mirror, const Vector3& radians)
    {
        const Basis rotation = Basis::from_euler(radians);
        joint.basis = rotation.scaled_local(joint.basis.get_scale());

        if (mirror)
        {
            const Basis reflection = Basis::from_scale(Vector3(-1, 1, 1));
            mirror->basis = (reflection * rotation * reflection).scaled_local(mirror->basis.get_scale());
        }
    }

    enum class PhotoPhase : int32_t
    {
        Adjust = 0,
        Apply = 1,
        Restore = 2
    };

    struct PhotoJoint
    {
        int32_t bone, slot;
        Transform3D offset, base, applied;
        int32_t extra;
    };

    struct PhotoUpdate
    {
        uint64_t rig;
        PhotoJoint* joints;
        LocalSlot* locals;
        int32_t count;
        PhotoPhase phase;
    };

    static_assert(sizeof(PhotoJoint) == 156 && sizeof(PhotoUpdate) == 32);

    int32_t adjust_photo(const PhotoUpdate* update)
    {
        auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(update->rig));
        ERR_FAIL_NULL_V(rig, 0);
        auto changed = false;

        for (auto i = 0; i < update->count; ++i)
        {
            auto& joint = update->joints[i];
            const int bone = joint.bone;

            if (update->phase == PhotoPhase::Adjust)
            {
                const bool root = bone >= 0 && rig->get_bone_parent(bone) < 0;
                joint.extra = bone >= 0 && (root || joint.extra) && joint.offset != Transform3D();

                if (root || joint.slot < 0)
                    continue;

                auto& local = update->locals[joint.slot];

                if (local.active || bone >= 0)
                {
                    local.pose = aa::compose(local.active ? local.pose : rig->rest(bone), joint.offset);
                    local.active = 1;
                }

                continue;
            }

            if (!joint.extra)
                continue;

            if (update->phase == PhotoPhase::Restore)
            {
                // Physics may have replaced this joint after the photo pose was applied.
                if (rig->get_bone_pose(bone).is_equal_approx(joint.applied))
                    rig->set_bone_pose(bone, joint.base);
            }
            else
            {
                joint.base = rig->get_bone_pose(bone);
                rig->set_bone_pose(bone, aa::compose(joint.base, joint.offset));
                joint.applied = rig->get_bone_pose(bone);
                changed = true;
            }
        }

        return changed;
    }
}
