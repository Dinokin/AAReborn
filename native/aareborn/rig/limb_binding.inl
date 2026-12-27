using editor_limb = limb_solver<Vector3, Basis, Quaternion, Transform3D>;

struct limb_bones
{
    int32_t upper, bend, end;
};

static void resolve_limb(AACharacterRig& rig, limb_bones& bones, int mirror)
{
    auto has_ancestor = [&](int bone, int ancestor)
    {
        for (int parent = rig.get_bone_parent(bone); parent >= 0; parent = rig.get_bone_parent(parent))
        {
            if (parent == ancestor)
                return true;
        }

        return false;
    };

    if (bones.upper >= 0 && bones.bend >= 0 && has_ancestor(bones.end, bones.bend) && has_ancestor(bones.bend, bones.upper))
        return;

    auto parent_with_length = [&](int bone)
    {
        const Vector3 position = rig.get_bone_global_rest(bone).origin;
        constexpr float minimum = editor_limb::minimum_distance;

        for (int parent = rig.get_bone_parent(bone); parent >= 0; parent = rig.get_bone_parent(parent))
        {
            if (mirror >= 0 && (parent == mirror || has_ancestor(mirror, parent)))
                break;

            if (position.distance_squared_to(rig.get_bone_global_rest(parent).origin) >= minimum * minimum)
                return parent;
        }

        return -1;
    };

    bones.bend = parent_with_length(bones.end);
    bones.upper = bones.bend < 0 ? -1 : parent_with_length(bones.bend);
}

struct limb_capture
{
    editor_limb chain;
    Basis world;
    int32_t upper, bend, end, foot, mirror;
};

static_assert(sizeof(limb_capture) == 560);

static bool capture_limb(AACharacterRig& rig, limb_capture& capture)
{
    auto& chain = capture.chain;
    const Transform3D& anchor = rig.get_bone_global_pose(capture.upper);
    if (Math::is_zero_approx(anchor.basis.determinant()))
        return false;

    // Work before the upper adjustment so scaled parents keep their reach.
    const Basis from_rig = chain.upper.adjustment.basis * anchor.basis.inverse();
    Basis world_to_rig = capture.world.inverse();
    if (capture.mirror)
        world_to_rig[0] = -world_to_rig[0];

    chain.from_rig = from_rig * world_to_rig;
    chain.upper.to_joint = Basis();
    if (capture.upper == capture.end)
        return true;

    auto bind_joint = [&](int bone, editor_limb::bone_joint& joint)
    {
        const Transform3D& pose = rig.get_bone_global_pose(bone);
        const Basis axes = from_rig * pose.basis;
        if (Math::is_zero_approx(axes.determinant()))
            return false;

        joint.position = from_rig.xform(pose.origin - anchor.origin);
        joint.to_joint = joint.adjustment.basis * axes.inverse();

        return true;
    };

    if (!bind_joint(capture.end, chain.end))
        return false;

    chain.segments = 1;
    if (capture.bend < 0)
        return true;

    if (!bind_joint(capture.bend, chain.bend))
        return false;

    chain.segments = 2;
    chain.upper_length = chain.bend.position.length();
    chain.lower_length = chain.end.position.distance_to(chain.bend.position);
    constexpr float minimum = editor_limb::minimum_distance;
    if (chain.upper_length < minimum || chain.lower_length < minimum)
        return false;

    const Vector3 direction = chain.end.position.normalized();
    Vector3 pole = direction.is_zero_approx() ? chain.bend.position : chain.bend.position.slide(direction);
    if (pole.length_squared() < minimum * minimum)
        pole = from_rig.xform(Vector3(0, 0, capture.foot ? 1 : -1));

    chain.pole = pole.normalized();

    return true;
}
