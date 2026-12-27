enum Shape
{
    OpenA,
    SpreadI,
    RoundedU,
    OpenE,
    RoundedO,
    StrongA,
    StrongI,
    StrongU,
    StrongE,
    StrongO,
    OpenSmile,
    Grin,
    MouthWide,
    Pursed,
    Angular,
    Cat,
    OpenCat,
    TongueMouth,
    RaisedLeftCorner,
    RaisedRightCorner,
    LoweredLeftCorner,
    LoweredRightCorner,
    BlinkLeft,
    BlinkRight,
    SmileLeft,
    SmileRight,
    WinkLeft,
    WinkRight,
    HalfClosedLeft,
    HalfClosedRight,
    TenseLeft,
    TenseRight,
    SquintLeft,
    SquintRight,
    WideLeft,
    WideRight,
    RaisedLeftBrow,
    RaisedRightBrow,
    LoweredLeftBrow,
    LoweredRightBrow,
    SeriousLeftBrow,
    SeriousRightBrow,
    WorriedLeftBrow,
    WorriedRightBrow,
    SmilingLeftBrow,
    SmilingRightBrow,
    AngryLeftBrow,
    AngryRightBrow,
    AuthoredLeftMouth,
    AuthoredRightMouth,
    AuthoredLeftEye,
    AuthoredRightEye,
    AuthoredLeftBrow,
    AuthoredRightBrow,
    ClosedMouth,
    TongueOut,
    Surprise,
    SmallPupils,
    Blush,
    BlushLines,
    Tears,
    HideHighlights,
    Count
};

enum class Side : int
{
    Both,
    Left,
    Right
};

struct NativeMorph
{
    Timeline<float> track;
    Shape pose;
    Side side;
};

struct EyeJoint
{
    int bone;
    bool left;
    Transform3D rest;
    Basis parent_axes, parent_inverse, translation_axes;
};

struct IrisJoint
{
    int bone;
    Transform3D rest;
};

struct Face
{
    uint64_t rig;
    float* weights;
    NativeMorph* lips;
    NativeMorph* expressions;
    const EyeJoint* eyes;
    const IrisJoint* irises;
    int lip_count, expression_count, eye_count, iris_count;
    Timeline<BoneKey> both, left, right, tongue_bone;
    aa::EyeRotations gaze;
    float lip_frame, expression_frame;
    float scale, iris_scale, base_mouth, base_tongue, base_eye;
    float vowel_weight, tongue_drop, openness, tongue, eye_openness;
    Transform3D tongue_motion;
    bool authored_tongue, reset, keyed_mouth, apply_tongue, preview_default;

    void accumulate(NativeMorph* tracks, int count, float frame)
    {
        for (auto i = 0; i < count; ++i)
        {
            NativeMorph& track = tracks[i];
            float weight = std::clamp(morph(track.track, track.track.locate_cached(frame)), 0.f, 1.f);
            int slot = track.pose;

            if (track.side != Side::Right)
                weights[slot] = std::max(weights[slot], weight);

            if (track.side != Side::Left && slot >= RaisedLeftCorner && slot <= AngryLeftBrow)
                weights[slot + 1] = std::max(weights[slot + 1], weight);
        }
    }

    void scale_weights(int start, int end, float factor)
    {
        for (; end - start >= static_cast<int>(simd::width); start += simd::width)
        {
            #if defined(__aarch64__) || defined(_M_ARM64)
            vst1q_f32(weights + start, vmulq_n_f32(vld1q_f32(weights + start), factor));
            #else
            _mm256_storeu_ps(weights + start, _mm256_mul_ps(_mm256_loadu_ps(weights + start), _mm256_set1_ps(factor)));
            #endif
        }

        for (; start < end; ++start)
            weights[start] *= factor;
    }

    float normalize(int start, int end, float strength, int stride = 1)
    {
        float sum = 0;
        for (int slot = start; slot < end; slot += stride)
            sum += weights[slot];

        float factor = strength / std::max(1.f, sum);
        if (factor != 1 && stride == 1)
            scale_weights(start, end, factor);
        else if (factor != 1)
            for (int slot = start; slot < end; slot += stride)
                weights[slot] *= factor;

        return sum * factor;
    }

    float eyelid(int side)
    {
        float blink = weights[BlinkLeft + side];
        float expression = normalize(SmileLeft + side, RaisedLeftBrow, 1 - blink, 2);
        weights[AuthoredLeftEye + side] = blink + expression > 0 ? 0 : 1;
        weights[AuthoredLeftBrow + side] = normalize(RaisedLeftBrow + side, AuthoredLeftMouth, 1, 2) > 0 ? 0 : 1;

        return blink + weights[SmileLeft + side] + weights[WinkLeft + side];
    }

    void mouth(float frame)
    {
        constexpr auto maximum = 9.f;
        constexpr auto vowel_boost = .5f;
        constexpr auto spread_width = .35f;
        constexpr auto smile_drop = .65f;
        constexpr float drop[] = {1.33f, .38f, .18f, .65f, 1, 1.33f, .38f, .28f, .65f, 1};
        float closed = weights[ClosedMouth];
        float limit = 1 - closed;
        float strength = normalize(OpenA, OpenSmile, limit);

        if (strength > 0 && strength < limit)
        {
            // DEVIATION: MMD uses the sampled weights directly; give partial vowel shapes more travel on the AA2 face.
            float factor = 1 + vowel_boost * (limit - strength);
            scale_weights(OpenA, OpenSmile, factor);

            strength *= factor;
        }

        float tongue_out = weights[TongueOut];
        weights[TongueMouth] = tongue_out * (1 - strength);
        float expression = normalize(OpenSmile, RaisedLeftCorner, 1);
        float spread = weights[SpreadI] + weights[StrongI];
        float width = std::min(spread * spread_width, std::min(limit - strength, 1 - expression));
        weights[MouthWide] = std::max(weights[MouthWide], width);

        float left_corners = normalize(RaisedLeftCorner, BlinkLeft, 1, 2);
        float right_corners = normalize(RaisedRightCorner, BlinkLeft, 1, 2);
        keyed_mouth = closed > 0 || strength > 0 || expression > 0 || left_corners > 0 || right_corners > 0;
        weights[AuthoredLeftMouth] = keyed_mouth ? 0 : 1;
        weights[AuthoredRightMouth] = weights[AuthoredLeftMouth];
        vowel_weight = authored_tongue ? 0 : std::max(strength, weights[OpenSmile] * limit);

        if (vowel_weight > 0)
        {
            for (int i = OpenA; i < OpenSmile; ++i)
                tongue_drop += weights[i] * drop[i];

            tongue_drop = std::min(1.f, std::max(tongue_drop, weights[OpenSmile] * limit * smile_drop));
        }

        float authored = keyed_mouth ? 0 : base_mouth;
        float opening = authored_tongue ? Math::lerp(authored, maximum, strength) : authored;
        openness = Math::lerp(opening, std::max(opening, maximum * .5f), tongue_out);
        tongue = keyed_mouth ? tongue_out : base_tongue / maximum;

        if (tongue_bone.count)
        {
            Pose motion = sample(tongue_bone, frame).scene(scale);
            tongue_motion = Transform3D(Basis(motion.rotation), motion.position);
        }
    }

    void eyes_pose(AACharacterRig& skeleton, float frame)
    {
        constexpr auto contraction = .2f;
        float size = (1 - weights[Surprise] * contraction) * (1 - weights[SmallPupils] * contraction);
        if (size != iris_scale || (reset && size != 1))
        {
            iris_scale = size;
            Basis resize = Basis::from_scale(Vector3(size, 1, size));
            for (auto i = 0; i < iris_count; ++i)
            {
                Transform3D pose = irises[i].rest;
                pose.basis *= resize;
                skeleton.set_bone_pose(irises[i].bone, pose);
            }
        }

        Pose combined = sample(both, frame);
        auto eye_pose = [&](const Timeline<BoneKey>& track)
        {
            Pose individual = sample(track, frame);

            return Pose {combined.position + individual.position, combined.rotation * individual.rotation}.scene(scale);
        };

        Pose left_eye = eye_pose(left);
        Pose right_eye = eye_pose(right);
        for (auto i = 0; i < eye_count; ++i)
        {
            const EyeJoint& eye = eyes[i];
            Transform3D pose = eye.rest;
            if (!both.count && !(eye.left ? left.count : right.count))
            {
                pose.basis = (eye.left ? gaze.left : gaze.right) * pose.basis;
            }
            else
            {
                const Pose& motion = eye.left ? left_eye : right_eye;
                pose.origin += eye.translation_axes * motion.position;
                pose.basis = eye.parent_inverse * Basis(motion.rotation) * eye.parent_axes * pose.basis;
            }

            skeleton.set_bone_pose(eye.bone, pose);
        }
    }
};

static_assert(sizeof(EyeJoint) == 164 && sizeof(Face) == 304);

struct EyeBinding
{
    uint64_t rig;
    EyeJoint* eyes;
    IrisJoint* irises;
    int eye_count, iris_count;
};

void bind_eyes(const EyeBinding& binding, const aa::EyeAngles& angles, aa::EyeRotations& gaze)
{
    gaze = aa::EyeRotations::from_degrees(angles);
    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(binding.rig));
    if (!rig)
        return;

    for (auto i = 0; i < binding.iris_count; ++i)
        binding.irises[i].rest = rig->rest(binding.irises[i].bone);

    for (auto i = 0; i < binding.eye_count; ++i)
    {
        auto& eye = binding.eyes[i];
        const int parent = rig->get_bone_parent(eye.bone);
        const auto basis = parent < 0 ? Basis() : rig->get_bone_global_rest(parent).basis;
        eye.rest = rig->rest(eye.bone);
        eye.parent_axes = basis.orthonormalized();
        eye.parent_inverse = eye.parent_axes.transposed();
        eye.translation_axes = basis.inverse();
    }
}

void read_gaze(uint64_t id, const EyeJoint* eyes, int count, aa::EyeAngles& angles)
{
    auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(id));
    ERR_FAIL_NULL(rig);
    Vector2 left, right;
    auto left_count = 0;
    for (auto i = 0; i < count; ++i)
    {
        const auto& eye = eyes[i];
        const auto rotation = (rig->get_bone_pose(eye.bone).basis * eye.rest.basis.inverse()).get_euler();
        (eye.left ? left : right) += Vector2(rotation.y, -rotation.x);
        left_count += eye.left;
    }

    if (left_count)
        angles.left = left * (Math::rad_to_deg(1.f) / left_count);
    if (count != left_count)
        angles.right = right * (Math::rad_to_deg(1.f) / (count - left_count));
}

struct FacePlayback
{
    float iris_scale, openness, tongue, vowel_weight, tongue_drop;
    Transform3D motion;
    bool has_motion, keyed, applied;
};

static_assert(sizeof(FacePlayback) == 72);

int release_face(uint64_t handle, const IrisJoint* irises, int count, FacePlayback& state)
{
    if (state.iris_scale != 1)
    {
        if (auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(handle)))
            for (auto i = 0; i < count; ++i)
                rig->set_bone_pose(irises[i].bone, irises[i].rest);

        state.iris_scale = 1;
    }

    bool restore = state.applied;
    state.applied = false;

    return restore;
}

void play_face(Face& face, float frame, FacePlayback& state)
{
    if (face.preview_default || !(face.lip_frame >= 0))
        face.lip_count = 0;

    if (face.preview_default || !(face.expression_frame >= 0))
    {
        face.expression_count = 0;
        face.authored_tongue = false;
    }

    if (face.preview_default || !(frame >= 0))
    {
        face.both = {};
        face.left = {};
        face.right = {};
        face.tongue_bone = {};
    }
    else if (face.tongue_bone.count)
    {
        face.authored_tongue = true;
    }

    std::fill_n(face.weights, Count, 0.f);
    face.accumulate(face.lips, face.lip_count, face.lip_frame);
    face.accumulate(face.expressions, face.expression_count, face.expression_frame);
    float surprise = face.weights[Surprise];

    if (surprise > 0)
        for (Shape slot : {RaisedLeftBrow, RaisedRightBrow, WideLeft, WideRight})
            face.weights[slot] = std::max(face.weights[slot], surprise);

    face.mouth(frame);
    bool motion = face.tongue_bone.count != 0;
    bool active = face.authored_tongue || face.keyed_mouth || state.applied;
    face.apply_tongue = active && (!state.applied || state.keyed != face.keyed_mouth || state.openness != face.openness || state.tongue != face.tongue || state.vowel_weight != face.vowel_weight || state.tongue_drop != face.tongue_drop || state.has_motion != motion || (motion && state.motion != face.tongue_motion));
    if (face.apply_tongue)
    {
        state.applied = true;
        state.keyed = face.keyed_mouth;
        state.openness = face.openness;
        state.tongue = face.tongue;
        state.vowel_weight = face.vowel_weight;
        state.tongue_drop = face.tongue_drop;
        state.has_motion = motion;
        if (motion)
            state.motion = face.tongue_motion;
    }

    face.iris_scale = state.iris_scale;
    face.eye_openness = face.base_eye * (1 - std::min(face.eyelid(0), face.eyelid(1)));

    if (auto* rig = ObjectDB::get_instance<AACharacterRig>(ObjectID(face.rig)))
        face.eyes_pose(*rig, frame);

    state.iris_scale = face.iris_scale;
}
