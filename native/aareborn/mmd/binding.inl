constexpr auto ReferenceLegLength = 9.42f;

struct Joint
{
    int index, parent;
    Vector3 origin;
    Vector3 rest_position;
    Basis parent_inverse;
    Quaternion parent_inverse_rotation, rest_rotation, rest_inverse_rotation;

    Quaternion pose_rotation(Quaternion rotation) const
    {
        return (parent_inverse_rotation * rotation * rest_rotation).normalized();
    }

    Pose local_pose(Pose pose) const
    {
        return {rest_position + parent_inverse * pose.position, pose_rotation(pose.rotation)};
    }

    Quaternion read_rotation_delta(AACharacterRig& rig) const
    {
        return parent_inverse_rotation.inverse() * rig.poses[index].rotation * rest_inverse_rotation;
    }

    Quaternion local_rotation(Basis parent_basis, Quaternion world_delta) const
    {
        return parent_basis.get_rotation_quaternion().inverse() * world_delta * rest_rotation;
    }

    void write(AACharacterRig& rig, Pose local) const
    {
        rig.set_motion(index, local.position, local.rotation);
    }

    void apply(AACharacterRig& rig, Pose pose) const
    {
        write(rig, local_pose(pose));
    }

    Vector3 apply_offset(AACharacterRig& rig, Pose offset) const
    {
        Quaternion rotation = rig.poses[index].rotation;
        Vector3 shift;

        if (offset.position != Vector3())
        {
            shift = rotation * (rest_inverse_rotation * offset.position);
            rig.modify(index).local.origin += shift;
        }

        if (offset.rotation != Quaternion())
        {
            auto& pose = rig.modify(index);
            pose.rotation = (rotation * rest_inverse_rotation * offset.rotation * rest_rotation).normalized();
            pose.dirty = true;
        }

        return shift;
    }
};

struct Influence
{
    int index;
    float weight;
    Vector3 curl_splay_axis;

    Pose weighted(Pose pose) const
    {
        if (curl_splay_axis != Vector3())
        {
            constexpr auto full_curl = 55.f;
            constexpr float splay = -8.f;
            float curl = 2.f * Math::atan2(Math::abs(pose.rotation.z), Math::abs(pose.rotation.w));
            float amount = std::min(1.f, curl / Math::deg_to_rad(full_curl));

            return {Vector3(), Quaternion(curl_splay_axis, Math::deg_to_rad(splay) * (weight * amount))};
        }

        if (weight == 1.f)
            return pose;

        Quaternion rotation = weight < 0 ? pose.rotation.inverse() : pose.rotation;

        return {Vector3(), Math::abs(weight) == 1.f ? rotation : Quaternion().slerp(rotation, Math::abs(weight))};
    }
};

struct Binding
{
    Joint joint;
    Quaternion parent_inverse, bone;
    Vector3 offset;
    int upstream, count;
    Influence influences[4];

    template <bool cached>
    Pose local_at(const Channel* channels, float frame, float scale) const
    {
        auto read = [&](int index)
        {
            return cached ? channels[index].pose : channels[index].at(frame, scale);
        };

        Pose pose;
        if (upstream)
        {
            pose = read(upstream);
            pose.position = pose.position + pose.rotation * offset - offset;
        }

        for (auto i = 0; i < count; ++i)
            pose = pose * influences[i].weighted(read(influences[i].index));

        return joint.local_pose({parent_inverse * pose.position, parent_inverse * pose.rotation * bone});
    }
};

struct ArmChain
{
    Joint collar, arm, elbow, wrist, elbow_skin;
    Vector3 target_origin;
    int target;
    Switches switches;
};

struct LegBinding
{
    Joint thigh, shin, ankle, toe, kneecap, upper_hip, outer_hip;
    Basis thigh_parent_rest, ankle_rest_inverse;
    Vector3 rest_forward, rest_lateral, ik_parent_origin, ankle_to_toe;
    int ik_parent, foot_ik, ankle_fk, thigh_offset, knee_offset, ankle_offset, toe_ik, toe_end, toe_deformation;
    bool has_foot_target, has_foot_orientation;
    Switches foot_switch, toe_switch;
};

struct Body
{
    Joint root, hip, spine, chest, neck, head;
    int parent, center, groove, waist, lower_body_motion, spine_motion, chest_motion, neck_motion, head_motion;
    Vector3 center_pivot, groove_pivot, waist_pivot;
    float scale, arm_length;
    bool fit_waist, has_lower_body_rotation;
    ArmChain left_arm, right_arm;
    LegBinding left_leg, right_leg;
};

struct Playback
{
    uint64_t rig, support, skeleton;
    const Body* body;
    Channel* channels;
    const Binding* bindings;
    const int* by_bone;
    int channel_count, binding_count;
    aa::HeadBinding head;
    const aa::HeadPiece* pieces;
    int piece_count, reset_head;
};

static_assert(sizeof(Playback) == 144);

static_assert(sizeof(Joint) == 116);

bool bind_joint(AACharacterRig* rig, Joint& joint)
{
    const int index = joint.index;
    if (index < 0)
        return true;

    if (index >= rig->get_bone_count())
        return false;

    joint.parent = rig->get_bone_parent(index);
    const auto parent = joint.parent < 0 ? Basis() : rig->get_bone_global_rest(joint.parent).basis;
    const auto& rest = rig->get_bone_global_rest(index);
    joint.origin = rest.origin;
    const auto& local = rig->rest(index);
    joint.rest_position = local.origin;
    joint.parent_inverse = parent.inverse();
    const auto rotation = parent.get_rotation_quaternion();
    joint.parent_inverse_rotation = rotation.inverse();
    joint.rest_rotation = rotation * local.basis.get_rotation_quaternion();
    joint.rest_inverse_rotation = joint.rest_rotation.inverse();

    return true;
}

int bind_joints(uint64_t id, Joint* joints, int count)
{
    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
    if (!rig)
        return 0;

    for (auto i = 0; i < count; ++i)
    {
        if (!bind_joint(rig, joints[i]))
            return 0;
    }

    return 1;
}

int bind_leg(uint64_t id, LegBinding& leg)
{
    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
    if (!rig)
        return 0;

    for (auto* joint : {&leg.thigh, &leg.shin, &leg.ankle, &leg.toe, &leg.kneecap, &leg.upper_hip, &leg.outer_hip})
    {
        if (!bind_joint(rig, *joint))
            return 0;
    }

    if (leg.thigh.parent < 0)
        return 0;

    leg.thigh_parent_rest = rig->get_bone_global_rest(leg.thigh.parent).basis;
    const auto inverse = rig->get_bone_global_rest(leg.thigh.index).basis.inverse();
    leg.rest_forward = inverse.get_column(2);
    leg.rest_lateral = inverse.get_column(0);
    if (leg.toe.index >= 0)
    {
        leg.ankle_rest_inverse = rig->get_bone_global_rest(leg.ankle.index).basis.inverse();
        leg.ankle_to_toe = leg.ankle_rest_inverse.xform(leg.toe.origin - leg.ankle.origin);
    }

    return 1;
}

float translation_scale(const Vector3& thigh, const Vector3& shin, const Vector3& foot)
{
    return (thigh.distance_to(shin) + shin.distance_to(foot)) / ReferenceLegLength;
}

float rig_scale(uint64_t id, int thigh, int shin, int foot)
{
    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
    if (!rig || static_cast<unsigned>(thigh) >= static_cast<unsigned>(rig->get_bone_count()) || static_cast<unsigned>(shin) >= static_cast<unsigned>(rig->get_bone_count()) || static_cast<unsigned>(foot) >= static_cast<unsigned>(rig->get_bone_count()))
        return -1;

    return translation_scale(rig->get_bone_global_rest(thigh).origin, rig->get_bone_global_rest(shin).origin, rig->get_bone_global_rest(foot).origin);
}

void calibrate_body(Body& body, const Vector3& lower, Binding* bindings, int count)
{
    const auto& leg = body.left_leg;
    body.scale = translation_scale(leg.thigh.origin, leg.shin.origin, leg.ankle.origin);
    body.center_pivot = body.root.origin + Vector3(0, 8.f * body.scale, 0);
    body.groove_pivot = body.center_pivot + Vector3(0, .2f * body.scale, 0);
    body.waist_pivot = Vector3(body.hip.origin.x, lower.y + (leg.thigh.origin.y - lower.y) * .6f, lower.z - (lower.y - body.root.origin.y) * .02f);
    body.arm_length = 0;
    for (const auto* arm : {&body.left_arm, &body.right_arm})
        body.arm_length += arm->arm.origin.distance_to(arm->elbow.origin) + arm->elbow.origin.distance_to(arm->wrist.origin);

    body.arm_length *= .5f;
    for (auto* side : {&body.left_leg, &body.right_leg})
        side->ik_parent_origin = Vector3(side->ankle.origin.x, body.root.origin.y, side->ankle.origin.z);

    for (auto i = 0; i < count; ++i)
    {
        auto& binding = bindings[i];
        binding.parent_inverse = binding.parent_inverse.inverse();
        if (binding.upstream)
            binding.offset = binding.joint.origin - binding.offset;
    }
}

struct FingerJoints
{
    Joint first, second, third;
    Quaternion correction;
};

struct ArmJoints
{
    Joint arm, forearm, elbow_skin, hand, collar, shoulder_skin, upper_arm_skin, forearm_skin, wrist_skin;
    FingerJoints thumb, index, middle, ring, little;
};

struct ArmFit
{
    Quaternion upper, forearm, hand, skin;
    Vector3 target, spread;
};

static_assert(sizeof(ArmJoints) == 2864);
static_assert(sizeof(ArmFit) == 88);

Quaternion arm_rotation(const Vector3& direction, int side, float slope)
{
    const float angle = Math::deg_to_rad(slope);
    return Quaternion(direction, Vector3(side * std::cos(angle), -std::sin(angle), 0));
}

int calibrate_arm(uint64_t id, ArmJoints& joints, int side, ArmFit& fit)
{
    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
    if (!rig)
        return 0;

    for (auto* joint : {&joints.arm, &joints.forearm, &joints.elbow_skin, &joints.hand, &joints.collar, &joints.shoulder_skin, &joints.upper_arm_skin, &joints.forearm_skin, &joints.wrist_skin})
    {
        if (!bind_joint(rig, *joint))
            return 0;
    }

    for (auto* finger : {&joints.thumb, &joints.index, &joints.middle, &joints.ring, &joints.little})
    {
        if (!bind_joint(rig, finger->first) || !bind_joint(rig, finger->second) || !bind_joint(rig, finger->third))
            return 0;
    }

    const auto& arm = joints.arm.origin;
    const auto& elbow = joints.forearm.origin;
    const auto& wrist = joints.hand.origin;
    const auto direction = (elbow - arm).normalized();
    fit.upper = arm_rotation(direction, side, 30);
    fit.forearm = arm_rotation((wrist - elbow).normalized(), side, 40);
    fit.skin = fit.upper.slerp(fit.forearm, .5f);
    fit.target = arm + arm_rotation(direction, side, 37).xform(wrist - arm);
    constexpr float slope = Math::deg_to_rad(41.f);
    constexpr float yaw = Math::deg_to_rad(2.f);
    const Vector3 along(side * std::cos(slope) * std::cos(yaw), -std::sin(slope) * std::cos(yaw), std::sin(yaw));
    const auto across = Vector3(0, 0, 1).slide(along).normalized().rotated(along, -side * Math::deg_to_rad(12.5f));
    const Basis palm(along, across, along.cross(across));
    fit.spread = palm.get_column(2) * static_cast<float>(side);
    const auto finger_direction = along.rotated(across, side * Math::deg_to_rad(5.f));
    fit.hand = fit.forearm;
    if (joints.index.first.index >= 0 && joints.middle.first.index >= 0 && joints.little.first.index >= 0)
    {
        const auto forward = (joints.middle.first.origin - wrist).normalized();
        const auto lateral = (joints.index.first.origin - joints.little.first.origin).slide(forward).normalized();
        const Basis native(forward, lateral, forward.cross(lateral));
        fit.hand = (palm * native.transposed()).get_rotation_quaternion();
    }

    for (auto* finger : {&joints.index, &joints.middle, &joints.ring, &joints.little})
    {
        if (finger->first.index < 0 || finger->second.index < 0 || finger->third.index < 0)
            continue;

        const auto axis = (finger->third.origin - finger->first.origin).normalized();
        finger->correction = Quaternion(fit.hand.xform(axis), finger_direction) * fit.hand;
    }

    return 1;
}
