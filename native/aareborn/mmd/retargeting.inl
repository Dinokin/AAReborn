struct BendPlane
{
    Vector3 axis, keyed, forward;
    Quaternion parent_rotation;
};

struct LegChain
{
    Transform3D parent_inverse, thigh;
    Vector3 knee, ankle;
    float upper_length = thigh.origin.distance_to(knee);
    float lower_length = knee.distance_to(ankle);
};

struct LegSample
{
    Transform3D foot_controller;
    Vector3 target;
    LegChain chain;
    float weight, lift;
};

struct AnkleFit
{
    float foot_weight, toe_weight, chain_weight, grounding;
};

struct WaistGeometry
{
    Basis parent_basis;
    Vector3 scale;
};

struct ArmTargets
{
    Vector3 current_elbow, fitted_elbow, wrist;
};

struct JointState
{
    Transform3D parent;
    Vector3 position;
    Quaternion rotation;
    Vector3 scale;
};

struct ChainPose
{
    Transform3D parent, root;
    Vector3 middle, end;
};

constexpr Vector3 up_axis(0, 1, 0);
constexpr Vector3 back_axis(0, 0, 1);
constexpr auto NeckPitchAtHeadFraction = 0.5f;
constexpr float WaistBlendFraction = 1.f / 3.f;
constexpr auto FullWaistBlendAlignmentSquared = 0.0625f;
constexpr auto MinimumReach = 0.00001f;
constexpr auto ReliableBend = 0.24f;
constexpr auto AmbiguousBend = 0.11f;
constexpr auto ArmReachReserve = 0.99f;
constexpr auto MaximumShoulderSwing = 0.24f;
constexpr auto MaximumChestReachFraction = 0.10f;
constexpr auto ReferenceUpperArmFraction = 0.585f;
constexpr auto CloseWristDistanceFraction = 0.15f;
constexpr auto OpenWristDistanceFraction = 0.37f;
constexpr auto CrossedWristFadeFraction = 0.035f;
constexpr auto HandSeparationFit = 0.5f;
constexpr Vector2 BendConfidence(AmbiguousBend, ReliableBend);

struct LegReach
{
    Basis ParentInverse;
    Vector3 Offset;
    float Length, Contact;
    static constexpr auto BentReachFraction = 0.995f;
    static constexpr auto ReachTransitionFraction = 0.015f;
    static constexpr auto MaximumPelvisDropFraction = 0.12f;
    static constexpr auto MaximumExtraDropFraction = 0.05f;
    static constexpr auto MaximumPelvisSlideFraction = 0.10f;
    static constexpr auto ResidualDropWeight = 0.45f;

    float Lowering() const
    {
        if (Contact <= 0.f)
            return 0.f;

        float bentReach = Length * BentReachFraction;
        float reachSquared = Offset.length_squared();

        if (reachSquared <= bentReach * bentReach)
            return 0.f;

        Vector3 localUp = ParentInverse * up_axis;
        float units = localUp.length();
        float belowHip = -Offset.dot(localUp / units);
        float horizontalSquared = reachSquared - belowHip * belowHip;
        float heightAtReach = Math::sqrt(std::max(0.f, bentReach * bentReach - horizontalSquared));
        float lowering = std::clamp(belowHip - heightAtReach, 0.f, Length * MaximumPelvisDropFraction);
        float approach = Math::smoothstep(0.f, Length * ReachTransitionFraction, Math::sqrt(reachSquared) - bentReach);

        return lowering * Contact * approach / units;
    }

    Vector3 RemainingShift(Vector3 pelvisShift) const
    {
        if (Contact <= 0.f)
            return Vector3();

        Vector3 reach = Offset - ParentInverse * pelvisShift;
        float bentReach = Length * BentReachFraction;
        float excessSquared = reach.length_squared() - bentReach * bentReach;

        if (excessSquared <= 0.f)
            return Vector3();

        Vector3 rigReach = ParentInverse.inverse() * reach;
        auto direction = Vector3(rigReach.x, std::min(rigReach.y, 0.f) * ResidualDropWeight, rigReach.z);
        Vector3 localDirection = ParentInverse * direction;
        float along = reach.dot(localDirection);

        if (along <= MinimumReach)
            return Vector3();

        // Find the first point on the leg's reach sphere along the direction of the shift.
        float directionSquared = localDirection.length_squared();
        float discriminant = along * along - directionSquared * excessSquared;
        float distance = discriminant >= 0.f ? excessSquared / (along + Math::sqrt(discriminant)) : along / directionSquared;
        Vector3 shift = direction * distance;
        float rigLength = Length / (ParentInverse * up_axis).length();
        Vector3 horizontal = shift.slide(up_axis).limit_length(rigLength * MaximumPelvisSlideFraction);
        float vertical = std::max(shift.y, -rigLength * MaximumExtraDropFraction);
        float approach = Math::smoothstep(0.f, Length * ReachTransitionFraction, reach.length() - bentReach);

        return (horizontal + up_axis * vertical) * (Contact * approach);
    }

    float LimitShift(Vector3 pelvisShift, Vector3 adjustment) const
    {
        if (Length <= 0.f)
            return 1.f;

        Vector3 reach = Offset - ParentInverse * pelvisShift;
        Vector3 movement = ParentInverse * adjustment;
        float bentReach = Length * BentReachFraction;
        float currentSquared = reach.length_squared();
        float allowedSquared = std::max(currentSquared, bentReach * bentReach);

        if ((reach - movement).length_squared() <= allowedSquared)
            return 1.f;

        // Preserve the opposite foot's reach as the pelvis moves toward the extending leg.
        float movementSquared = movement.length_squared();
        float along = reach.dot(movement);
        float remaining = allowedSquared - currentSquared;

        return std::clamp((along + Math::sqrt(along * along + movementSquared * remaining)) / movementSquared, 0.f, 1.f);
    }
};

struct Player
{
    AACharacterRig& rig;
    const Playback& request;
    const Body& body;
    Channel* channels;

    void SetBonePosePosition(int index, Vector3 position)
    {
        if (rig.poses[index].local.origin != position)
            rig.modify(index).local.origin = position;
    }

    void SetBonePoseRotation(int index, Quaternion rotation)
    {
        if (rig.poses[index].rotation == rotation)
            return;

        auto& pose = rig.modify(index);
        pose.rotation = rotation;
        pose.dirty = true;
    }

    Transform3D parent_of(int index)
    {
        int parent = rig.get_bone_parent(index);

        return parent < 0 ? Transform3D() : rig.get_bone_global_pose(parent);
    }

    JointState ReadJoint(int index)
    {
        auto& pose = rig.poses[index];

        return {parent_of(index), pose.local.origin, pose.rotation, pose.scale};
    }

    ChainPose ReadChain(int root, int middle, int end)
    {
        return {parent_of(root), rig.get_bone_pose(root), rig.get_bone_global_pose(middle).origin, rig.get_bone_global_pose(end).origin};
    }

    Pose FittedWaist(Pose spine, Quaternion lower)
    {
        if (body.fit_waist)
            spine.rotation = FitWaistRotation(spine.rotation, lower);

        return spine;
    }

    void FitCloseHands()
    {
        Transform3D leftWrist = rig.get_bone_global_pose(body.left_arm.wrist.index);
        Transform3D rightWrist = rig.get_bone_global_pose(body.right_arm.wrist.index);
        Vector3 gap = leftWrist.origin - rightWrist.origin;
        float openWristDistance = body.arm_length * OpenWristDistanceFraction;

        if (gap.length_squared() >= openWristDistance * openWristDistance)
            return;

        Vector3 leftShoulder = rig.get_bone_global_pose(body.left_arm.arm.index).origin;
        Vector3 rightShoulder = rig.get_bone_global_pose(body.right_arm.arm.index).origin;
        Vector3 across = (leftShoulder - rightShoulder).normalized();
        float order = Math::smoothstep(0.f, body.arm_length * CrossedWristFadeFraction, gap.dot(across));

        if (order <= 0.f)
            return;

        Vector3 leftElbow = rig.get_bone_global_pose(body.left_arm.elbow.index).origin;
        Vector3 rightElbow = rig.get_bone_global_pose(body.right_arm.elbow.index).origin;
        Vector3 difference = WristProportionOffset(leftElbow - leftShoulder, leftWrist.origin - leftElbow) - WristProportionOffset(rightElbow - rightShoulder, rightWrist.origin - rightElbow);
        float outward = difference.dot(across);

        if (outward <= 0.f)
            return;

        // Leave crossed wrists and isolated hand gestures to their keys. A close pair can overrun when AA2 has proportionally longer forearms.
        float proximity = 1.f - Math::smoothstep(body.arm_length * CloseWristDistanceFraction, openWristDistance, gap.length());
        Vector3 shift = across * (outward * HandSeparationFit * 0.5f * order * proximity);
        FitWrist(body.left_arm, leftWrist, shift);
        FitWrist(body.right_arm, rightWrist, -shift);
    }

    static Vector3 WristProportionOffset(Vector3 upper, Vector3 lower)
    {
        float upperLength = upper.length();
        float lowerLength = lower.length();
        float difference = (upperLength + lowerLength) * ReferenceUpperArmFraction - upperLength;

        return (upper / upperLength - lower / lowerLength) * difference;
    }

    void FitWrist(const ArmChain& chain, Transform3D wrist, Vector3 shift)
    {
        ChainPose joints = ReadChain(chain.arm.index, chain.elbow.index, chain.wrist.index);
        Transform3D parent = joints.parent;
        Transform3D inverse = parent.affine_inverse();
        Vector3 shoulder = joints.root.origin;
        Vector3 elbow = inverse * joints.middle;
        Vector3 hand = inverse * wrist.origin;
        Vector3 offset = inverse.basis * shift;
        Vector3 reach = hand + offset - shoulder;
        Vector3 direction = reach.normalized();
        float upperLength = shoulder.distance_to(elbow);
        float lowerLength = elbow.distance_to(hand);
        float distance = std::clamp(reach.length(), std::max(Math::abs(upperLength - lowerLength), MinimumReach), upperLength + lowerLength);
        float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2.f * distance);
        float radius = Math::sqrt(std::max(0.f, upperLength * upperLength - along * along));
        Vector3 bend = (elbow - shoulder).slide(direction);

        if (bend.length_squared() < MinimumReach)
            return;

        AimArm(chain, parent, ArmTargets {elbow, shoulder + direction * along + bend.normalized() * radius, shoulder + direction * distance}, 1.f);
        Quaternion wristParent = rig.get_bone_global_pose(chain.wrist.parent).basis.get_rotation_quaternion();
        SetBonePoseRotation(chain.wrist.index, (wristParent.inverse() * wrist.basis.get_rotation_quaternion()).normalized());
    }

    void AimArm(const ArmChain& chain, Transform3D parent, ArmTargets targets, float weight)
    {
        Quaternion armBefore = rig.poses[chain.arm.index].rotation;
        Quaternion elbowBefore = rig.poses[chain.elbow.index].rotation;
        Aim(chain.arm.index, parent * targets.current_elbow, parent * targets.fitted_elbow);
        Aim(chain.elbow.index, rig.get_bone_global_pose(chain.wrist.index).origin, parent * targets.wrist);

        if (weight < 1.f)
        {
            BlendJoint(chain.arm, armBefore, weight);
            BlendJoint(chain.elbow, elbowBefore, weight);
        }

        if (chain.elbow_skin.index >= 0)
        {
            Quaternion turn = rig.poses[chain.elbow.index].rotation * elbowBefore.inverse();
            SetBonePoseRotation(chain.elbow_skin.index, (Quaternion().slerp(turn, 0.5f) * rig.poses[chain.elbow_skin.index].rotation).normalized());
        }
    }

    Pose HipPose(Pose center, Pose groove, Pose waist)
    {
        Transform3D transform = center.around(body.center_pivot) * groove.around(body.groove_pivot) * waist.around(body.waist_pivot);

        return Pose {transform * body.hip.origin - body.hip.origin, transform.basis.get_rotation_quaternion()};
    }

    Transform3D BaseBoneAt(int index, float frame, int ancestor = -1, const Transform3D* world = nullptr)
    {
        if (world && index == ancestor)
            return *world;

        int parentIndex = rig.get_bone_parent(index);
        Transform3D parent = parentIndex < 0 ? Transform3D() : BaseBoneAt(parentIndex, frame, ancestor, world);

        return parent * LocalBoneAt(index, frame, parent.basis);
    }

    Transform3D LocalBoneAt(int index, float frame, Basis parentBasis)
    {
        Pose local;

        if (index == body.root.index)
        {
            local = body.root.local_pose(channels[body.parent].at(frame, body.scale));
        }
        else if (index == body.hip.index)
        {
            local = body.hip.local_pose(HipPose(channels[body.center].at(frame, body.scale), channels[body.groove].at(frame, body.scale), channels[body.waist].at(frame, body.scale)));
        }
        else if (index == body.spine.index)
        {
            Pose spine = channels[body.spine_motion].at(frame, body.scale);
            local = body.spine.local_pose(FittedWaist(spine, channels[body.lower_body_motion].at(frame, body.scale).rotation));
        }
        else if (index == body.chest.index)
        {
            Pose spine = channels[body.spine_motion].at(frame, body.scale);
            Pose waist = FittedWaist(spine, channels[body.lower_body_motion].at(frame, body.scale).rotation);
            local = body.chest.local_pose(channels[body.chest_motion].at(frame, body.scale));

            if (waist.rotation != spine.rotation)
            {
                Quaternion fitted = body.spine.pose_rotation(waist.rotation);
                Vector3 scale = rig.poses[body.spine.index].scale;
                Basis waistBasis = Basis(fitted) * Basis::from_scale(scale);
                local = PreserveChestPose(WaistGeometry {parentBasis * waistBasis.inverse(), scale}, body.spine.pose_rotation(spine.rotation), fitted, local);
            }
        }
        else if (request.by_bone[index])
        {
            local = request.bindings[request.by_bone[index] - 1].local_at<false>(channels, frame, body.scale);
        }
        else
        {
            return rig.get_bone_pose(index);
        }

        return Transform3D(Basis(local.rotation) * Basis::from_scale(rig.poses[index].scale), local.position);
    }

    void ApplySpine()
    {
        Pose spine = channels[body.spine_motion].pose;
        Pose chest = channels[body.chest_motion].pose;
        Pose waist = FittedWaist(spine, channels[body.lower_body_motion].pose.rotation);
        Pose localWaist = body.spine.local_pose(waist);
        Pose localChest = body.chest.local_pose(chest);

        if (waist.rotation != spine.rotation)
        {
            JointState joint = ReadJoint(body.spine.index);
            auto geometry = WaistGeometry {joint.parent.basis, joint.scale};
            localChest = PreserveChestPose(geometry, body.spine.pose_rotation(spine.rotation), localWaist.rotation, localChest);
        }

        body.spine.write(rig, localWaist);
        body.chest.write(rig, localChest);
    }

    Quaternion FitWaistRotation(Quaternion upper, Quaternion lower)
    {
        if (body.has_lower_body_rotation)
        {
            // DEVIATION: the AA2 waist connects the independently keyed MMD hips and chest.
            float alignment = upper.dot(lower);
            // The shortest route between the two rotations changes at a half turn.
            float weight = WaistBlendFraction * Math::smoothstep(0.f, FullWaistBlendAlignmentSquared, alignment * alignment);

            return upper.slerp(lower, weight);
        }

        float twistSquared = upper.y * upper.y + upper.w * upper.w;

        if ((upper.x == 0.f && upper.z == 0.f) || twistSquared <= MinimumReach)
            return upper;

        // Without a lower-body rotation the waist carries the turn and shares the bend with the chest.
        Quaternion yaw = Quaternion(0.f, upper.y, 0.f, upper.w).normalized();
        Quaternion bend = yaw.inverse() * upper;
        float bendWeight = WaistBlendFraction * Math::smoothstep(0.f, FullWaistBlendAlignmentSquared, twistSquared);

        return yaw * bend.slerp(Quaternion(), bendWeight);
    }

    static Pose PreserveChestPose(WaistGeometry geometry, Quaternion authoredWaistRotation, Quaternion fittedWaistRotation, Pose chest)
    {
        auto waistScale = Basis::from_scale(geometry.scale);
        Basis authoredWaist = geometry.parent_basis * Basis(authoredWaistRotation) * waistScale;
        Basis posedWaist = geometry.parent_basis * Basis(fittedWaistRotation) * waistScale;
        Basis inverse = posedWaist.inverse();

        // Changing the waist pivot must preserve the chest's path through the character's nonuniform figure scale.
        Quaternion authoredChestRotation = (authoredWaist * Basis(chest.rotation)).get_rotation_quaternion();

        return Pose {inverse * (authoredWaist * chest.position), (inverse * Basis(authoredChestRotation)).get_rotation_quaternion()};
    }

    void ApplyNeck()
    {
        Pose neck = channels[body.neck_motion].pose;
        Pose head = channels[body.head_motion].pose;

        if (Math::abs(neck.rotation.x) > MinimumReach)
        {
            // DEVIATION: MMD applies all keyed neck pitch at its neck pivot; split it on AA2 to shorten the head's arc around the lower neck.
            Quaternion pitch = Quaternion(neck.rotation.x, 0.f, 0.f, neck.rotation.w).normalized();

            if (pitch.w == 0.f && pitch.x < 0.f)
                pitch = -pitch;

            Quaternion headPitch = Quaternion().slerp(pitch, NeckPitchAtHeadFraction);
            neck.rotation = neck.rotation * headPitch.inverse();
            head = Pose {Vector3(), headPitch} * head;
        }

        body.neck.apply(rig, neck);
        body.head.apply(rig, head);
    }

    static Vector3 FitPelvis(const LegReach& left, const LegReach& right)
    {
        Vector3 lowering = (-up_axis) * std::max(left.Lowering(), right.Lowering());
        Vector3 towardLeft = left.RemainingShift(lowering);
        Vector3 towardRight = right.RemainingShift(lowering);
        float leftWeight = towardLeft.length_squared();
        float rightWeight = towardRight.length_squared();
        float weight = leftWeight + rightWeight;

        if (weight <= MinimumReach * MinimumReach)
            return lowering;

        Vector3 adjustment = (towardLeft * leftWeight + towardRight * rightWeight) / weight;
        float allowed = std::min(left.LimitShift(lowering, adjustment), right.LimitShift(lowering, adjustment));

        return lowering + adjustment * allowed;
    }

    void SupportPelvis(Node3D& skeleton, RayCast3D& support, Vector3 pelvisShift)
    {
        Vector3 left = skeleton.to_global(rig.get_bone_global_pose(body.left_leg.thigh.index).origin);
        Vector3 right = skeleton.to_global(rig.get_bone_global_pose(body.right_leg.thigh.index).origin);
        Vector3 center = (left + right) * 0.5f;
        float radius = left.distance_to(right) * 0.5f;
        Basis rigBasis = skeleton.get_global_basis();
        float lift = ProbeSupport(support, center, radius, -(rigBasis * pelvisShift).y);
        Vector3 slide = pelvisShift.slide(up_axis);

        if (slide != Vector3())
        {
            float originalLift = ProbeSupport(support, center - rigBasis * slide, radius, -pelvisShift.y * rigBasis.get_column(1).y);

            if (originalLift > std::max(0.f, lift))
            {
                // Keep the original support when the lateral shift would carry the hips off a seat edge.
                ShiftPelvis(-slide);
                lift = originalLift;
            }
        }

        if (lift > 0.f)
            ShiftPelvis(rigBasis.inverse() * (up_axis * lift));
    }

    static float ProbeSupport(RayCast3D& support, Vector3 center, float radius, float drop)
    {
        // Keep the uncorrected probe's upper reach so the pelvis can still find a raised seat.
        float extension = std::max(0.f, drop);
        support.set_global_position(center + up_axis * (radius + extension));
        support.set_target_position((-up_axis) * (2.f * radius + extension));
        support.force_raycast_update();

        if (!support.is_colliding() || support.get_collision_normal().y <= 0.f)
            return 0.f;

        return support.get_collision_point().y - (center.y - radius);
    }

    void ShiftPelvis(Vector3 shift)
    {
        JointState hip = ReadJoint(body.hip.index);
        SetBonePosePosition(body.hip.index, hip.position + hip.parent.basis.inverse() * shift);
    }

    void Aim(int joint, Vector3 endpoint, Vector3 target)
    {
        JointState state = ReadJoint(joint);
        Transform3D inverse = state.parent.affine_inverse();
        Vector3 current = inverse * endpoint - state.position;
        Vector3 desired = inverse * target - state.position;

        if (desired.length_squared() <= MinimumReach * MinimumReach)
            return;

        auto correction = Quaternion(current.normalized(), desired.normalized());
        SetBonePoseRotation(joint, (correction * state.rotation).normalized());
    }

    void BlendJoint(const Joint& joint, Quaternion direct, float weight)
    {
        SetBonePoseRotation(joint.index, direct.slerp(rig.poses[joint.index].rotation, weight).normalized());
    }

    template <typename Sample>
    static Vector3 FitBendPlane(BendPlane plane, float frame, Sample sample, Vector2 confidence)
    {
        constexpr auto interval = 0.25f;
        constexpr auto searchSteps = 12;
        float strength = plane.keyed.length();

        if (strength >= confidence.y)
            return plane.keyed / strength;

        Quaternion inverse = plane.parent_rotation.inverse();
        float beforeFrame = frame;
        float afterFrame = frame;
        float grid = Math::floor(frame / interval) * interval;
        auto Find = [&](float first, float delta)
        {
            for (auto step = 0; step < searchSteps; step++)
            {
                float candidateFrame = first + delta * step;

                if (candidateFrame < 0.f)
                    break;

                Vector3 candidate = sample(candidateFrame);

                if (candidate.length_squared() < confidence.y * confidence.y)
                    continue;

                Vector3 projected = (inverse * candidate).slide(plane.axis);

                if (projected.length_squared() < MinimumReach)
                    continue;

                if (delta < 0.f)
                    beforeFrame = candidateFrame;
                else
                    afterFrame = candidateFrame;

                return projected.normalized();
            }

            return Vector3();
        };

        Vector3 before = Find(grid, -interval);
        Vector3 after = Find(grid + interval, interval);
        Vector3 stable;

        if (before != Vector3() && after != Vector3())
        {
            float t = Math::smoothstep(beforeFrame, afterFrame, frame);
            stable = before.rotated(plane.axis, before.signed_angle_to(after, plane.axis) * t);
        }
        else if (before != Vector3() || after != Vector3())
        {
            stable = before != Vector3() ? before : after;
        }
        else
        {
            stable = plane.forward.slide(plane.axis).normalized();

            if (stable == Vector3())
            {
                stable[plane.axis.abs().min_axis_index()] = 1.f;
                stable = stable.slide(plane.axis).normalized();
            }
        }

        float weight = Math::smoothstep(confidence.x, confidence.y, strength);

        return weight <= 0.f ? stable : stable.rotated(plane.axis, stable.signed_angle_to(plane.keyed / strength, plane.axis) * weight);
    }
};
