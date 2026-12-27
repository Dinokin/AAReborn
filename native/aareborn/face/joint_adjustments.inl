enum class FaceJointKind : int32_t
{
    left_brow = 0,
    right_brow = 1,
    left_iris = 2,
    right_iris = 3,
    mouth = 4,
    tongue = 5
};

struct FaceJoint
{
    int32_t bone;
    FaceJointKind kind;
    aa::pose_components baseline;
};

struct FaceRigs
{
    uint64_t face, tongue;
    Vector3 extension;
    Quaternion jaw_rotation;
    Vector3 jaw_travel;
    uint64_t lips;
    float base_opening;
    int opening_sampled;
};

struct FaceAdjustments
{
    float height_left, height_right, tilt_left, tilt_right;
    float squint_left, squint_right, iris_left, iris_right;
    float opening, width, corner_left, corner_right, extension;
    float tears, highlight_left, highlight_right;
};

static_assert(sizeof(FaceJoint) == 48 && sizeof(FaceRigs) == 72 && sizeof(FaceAdjustments) == 64);

void adjust_brow(aa::pose_components& pose, float height, float tilt)
{
    constexpr auto travel = .1f;
    constexpr auto radians = Math::deg_to_rad(20.f);
    pose.origin.y += height * travel;

    if (tilt != 0)
        pose.rotation = Quaternion(forward, tilt * radians) * pose.rotation;
}

struct LipGap
{
    int lower, upper;
    float inverse_range;
};

void bind_lip_gap(uint64_t mesh_id, const Variant& targets, const Vector3* basis, const LipGap& lips)
{
    auto* mesh = ObjectDB::get_instance<ArrayMesh>(ObjectID(mesh_id));
    ERR_FAIL_NULL(mesh);
    const Array shapes = targets;
    const float rest = basis[lips.upper].y - basis[lips.lower].y;
    PackedFloat32Array gaps;
    gaps.resize(shapes.size());
    float* weights = gaps.ptrw();
    for (auto i = 0; i < shapes.size(); ++i)
    {
        const Array shape = shapes[i];
        const PackedVector3Array positions = shape[Mesh::ARRAY_VERTEX];
        weights[i] = (positions[lips.upper].y - positions[lips.lower].y - rest) * lips.inverse_range;
    }

    mesh->set_meta(SNAME("_aa_lip_gap"), gaps);
}

float mouth_opening(uint64_t lips)
{
    auto* instance = ObjectDB::get_instance<MeshInstance3D>(ObjectID(lips));
    if (!instance)
        return 0;

    const Ref<Mesh>& mesh = instance->get_mesh();
    if (mesh.is_null())
        return 0;

    const PackedFloat32Array gaps = mesh->get_meta(SNAME("_aa_lip_gap"), PackedFloat32Array());
    float opening = 0;
    for (auto i = 0; i < gaps.size(); ++i)
    {
        if (gaps[i] != 0)
            opening += gaps[i] * instance->get_blend_shape_value(i);
    }

    return opening;
}

void adjust_tongue(aa::pose_components& pose, FaceRigs& rigs, const FaceAdjustments& amounts)
{
    if (amounts.opening != 0)
    {
        pose.rotation = Quaternion().slerp(rigs.jaw_rotation, amounts.opening) * pose.rotation;
        pose.origin += rigs.jaw_travel * amounts.opening;
    }

    if (amounts.extension == 0)
        return;

    if (!rigs.opening_sampled)
    {
        rigs.base_opening = mouth_opening(rigs.lips);
        rigs.opening_sampled = 1;
    }

    const float opening = std::clamp(rigs.base_opening + amounts.opening, 0.f, 1.f);
    float travel = amounts.extension;
    float drop = opening;
    if (travel > 0)
    {
        constexpr auto lip_clearance = .3f;
        constexpr auto taper_distance = .3f;
        constexpr auto taper = .28f;
        constexpr auto drop_distance = .5f;
        if (opening <= lip_clearance)
            return;

        // Clear the lower lip before following the jaw down.
        travel *= Math::smoothstep(lip_clearance, 1.f, opening);
        pose.scale.x *= 1 - taper * Math::smoothstep(0.f, taper_distance, travel);
        drop *= Math::smoothstep(0.f, drop_distance, travel);
    }

    // The stock extension vector already includes the drop of a fully open jaw.
    const Quaternion pitch = Quaternion().slerp(rigs.jaw_rotation, drop - 1);
    pose.origin += pitch.xform(rigs.extension) * travel;
}

void adjust_face_joints(FaceRigs& rigs, FaceJoint* joints, int count, const FaceAdjustments* amounts)
{
    auto* face = ObjectDB::get_instance<AACharacterRig>(ObjectID(rigs.face));
    auto* tongue = rigs.tongue ? ObjectDB::get_instance<AACharacterRig>(ObjectID(rigs.tongue)) : nullptr;
    ERR_FAIL_NULL(face);
    ERR_FAIL_COND(rigs.tongue && !tongue);
    constexpr auto scale_range = .5f;
    if (!amounts)
        rigs.opening_sampled = 0;

    for (auto i = 0; i < count; ++i)
    {
        auto& joint = joints[i];
        auto* rig = joint.kind == FaceJointKind::tongue ? tongue : face;
        ERR_FAIL_INDEX(joint.bone, rig->get_bone_count());
        if (!amounts)
        {
            // Keep the original components so restoring never decomposes a rounded matrix.
            joint.baseline = capture_pose(*rig, joint.bone);
            continue;
        }

        auto pose = joint.baseline;
        switch (joint.kind)
        {
            case FaceJointKind::left_brow:
                adjust_brow(pose, amounts->height_left, amounts->tilt_left);
                break;
            case FaceJointKind::right_brow:
                adjust_brow(pose, amounts->height_right, -amounts->tilt_right);
                break;
            case FaceJointKind::left_iris:
            case FaceJointKind::right_iris:
            {
                const float size = joint.kind == FaceJointKind::left_iris ? amounts->iris_left : amounts->iris_right;
                const float scale = 1 + size * scale_range;
                pose.scale.x *= scale;
                pose.scale.z *= scale;
                break;
            }
            case FaceJointKind::tongue:
                adjust_tongue(pose, rigs, *amounts);
                break;
            case FaceJointKind::mouth:
                pose.scale.x *= 1 + amounts->width * scale_range;
                break;
            default: ERR_FAIL();
        }

        rig->set_components(joint.bone, pose);
    }
}
