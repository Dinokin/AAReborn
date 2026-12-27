struct MouthExpression
{
    float maximum, minimum, start;
    int index, timed;
};

struct MouthInput
{
    float openness, weight, drop;
    int keyed;
};

struct Tongue
{
    Basis rotation_axes, translation_axes;
    Vector3 forward_travel, downward_travel, extension_travel;
    Transform3D base, motion;
    float extension, width;
    int has_motion;
    MouthExpression expression;
    MouthInput mouth;
};

static_assert(sizeof(Tongue) == 252 && sizeof(MouthExpression) == 20 && sizeof(MouthInput) == 16);

struct PhotoMouth
{
    float openness, extension;
};

void photo_mouth(float mouth, float extension, const float* sample, PhotoMouth& result)
{
    result = {sample ? *sample : std::min(mouth, maximum_openness), extension / maximum_openness};
}

void bind_tongue(Tongue* tongue, const Basis* parent, const Basis* head, const Vector3* ends)
{
    Basis orientation = head->orthonormalized();
    Basis inverse = parent->inverse();
    tongue->rotation_axes = parent->orthonormalized().transposed() * orientation;
    tongue->translation_axes = inverse * orientation;
    float length = ends[0].distance_to(ends[1]);
    Basis axes = inverse * *head;
    tongue->forward_travel = axes.get_column(2) * length;
    tongue->downward_travel = -axes.get_column(1) * length;
    constexpr auto extension_drop = .30f;
    tongue->extension_travel = tongue->forward_travel + tongue->downward_travel * extension_drop;
}

float tongue_frame(Tongue& tongue, const MouthInput& input, const MouthExpression* selection)
{
    auto& expression = tongue.expression;
    auto& mouth = tongue.mouth;
    if (selection)
    {
        bool same_start = expression.timed == selection->timed && (!selection->timed || expression.start == selection->start);
        mouth = {same_start ? mouth.openness : selection->start, 0, 0, 0};
        expression = *selection;
    }
    else
    {
        mouth = input;
    }

    if (mouth.keyed)
        return coordinate(mouth.openness, maximum_openness, 0);

    return expression.timed ? mouth.openness : expression.index * samples + coordinate(mouth.openness, expression.maximum, expression.minimum);
}

void tongue_pose(Tongue* tongue, Transform3D* local, const MouthInput* vowel)
{
    if (vowel)
    {
        constexpr auto maximum_drop = .45f;
        constexpr auto depth_clearance = .1f;
        tongue->base = *local;
        tongue->base.origin += tongue->downward_travel * (maximum_drop * vowel->drop) - tongue->forward_travel * (depth_clearance * vowel->weight);
    }

    *local = tongue->base;
    // DEVIATION: the native XA seats the tongue inside the mouth. Photo mode can extend it along the head's forward axis.
    local->origin += tongue->extension_travel * tongue->extension;

    if (tongue->has_motion)
    {
        local->origin += tongue->translation_axes.xform(tongue->motion.origin);
        local->basis = tongue->rotation_axes * tongue->motion.basis * tongue->rotation_axes.transposed() * local->basis;
    }

    local->basis = local->basis.scaled_local(Vector3(tongue->width, 1, 1));
}

struct TongueJoint
{
    int32_t track, root;
    Transform3D rest;
};

struct TongueBinding
{
    uint64_t rig;
    TongueJoint* joints;
    int width_bone, tip;
};

void bind_tongue_rig(Tongue* tongue, const TongueBinding& binding, const Basis* head)
{
    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(binding.rig));
    ERR_FAIL_NULL(rig);
    for (auto i = 0; i < rig->get_bone_count(); ++i)
        binding.joints[i].root = rig->get_bone_parent(i) < 0;
    if (binding.width_bone < 0)
        return;

    Vector3 ends[2] {};
    if (binding.tip >= 0)
    {
        ends[0] = rig->get_bone_global_rest(binding.width_bone).origin;
        ends[1] = rig->get_bone_global_rest(binding.tip).origin;
    }

    const int parent = rig->get_bone_parent(binding.width_bone);
    const Basis basis = parent < 0 ? Basis() : rig->get_bone_global_rest(parent).basis;
    bind_tongue(tongue, &basis, head, ends);
}

enum class TongueMode : int
{
    playback,
    photo,
    authored
};

struct TongueBatch
{
    uint64_t rig;
    const TongueJoint* joints;
    int32_t count, width_bone;
    aa::AppearanceMotion motion;
    Transform3D head;
    TongueMode mode;
    float sample;
};

static_assert(sizeof(TongueJoint) == 56 && sizeof(TongueBatch) == 112);

void apply_tongue(Tongue* tongue, const MouthInput& input, const MouthExpression* selection, TongueBatch* batch)
{
    if (batch->mode == TongueMode::playback)
    {
        batch->motion.coordinate = tongue_frame(*tongue, input, selection);
    }
    else
    {
        PhotoMouth pose;
        photo_mouth(input.openness, tongue->extension, batch->mode == TongueMode::authored ? &batch->sample : nullptr, pose);
        tongue->extension = pose.extension;
        batch->motion.coordinate = tongue_frame(*tongue, {pose.openness, 0, 0, 0}, nullptr);
    }

    aa::sample_appearance(batch->motion);

    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(batch->rig));
    ERR_FAIL_NULL(rig);
    ERR_FAIL_COND(batch->count > rig->get_bone_count());

    for (auto bone = 0; bone < batch->count; ++bone)
    {
        const TongueJoint& joint = batch->joints[bone];
        Transform3D local = joint.track < 0 ? joint.rest : batch->motion.output[joint.track];

        if (bone == batch->width_bone)
            tongue_pose(tongue, &local, &tongue->mouth);
        else if (joint.root)
            local = aa::compose(batch->head, local);

        rig->set_bone_pose(bone, local);
    }
}

struct JawMotion
{
    Quaternion rotation;
    Vector3 travel;
};

JawMotion bind_jaw(const aa::AppearanceMotion::Track& track, const aa::keyframe* keys, float open)
{
    Transform3D closed, opened;
    aa::sample_appearance({&track, keys, &closed, 1, 0});
    aa::sample_appearance({&track, keys, &opened, 1, open});

    return {opened.basis.get_rotation_quaternion() * closed.basis.get_rotation_quaternion().inverse(), opened.origin - closed.origin};
}
