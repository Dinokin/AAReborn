struct Arm : Player
{
    const ArmChain& chain;
    float Weight = 0;
    Vector3 target_position;

    Vector3 Prepare(float frame, Transform3D root)
    {
        Weight = chain.switches.weight(frame);

        if (Weight <= 0.f)
            return Vector3();

        target_position = root * (chain.target_origin + channels[chain.target].pose.position);
        ChainPose joints = ReadChain(chain.arm.index, chain.elbow.index, chain.wrist.index);
        Transform3D parent = joints.parent;
        Transform3D inverse = parent.affine_inverse();
        Vector3 shoulder = joints.root.origin;
        Vector3 elbow = inverse * joints.middle;
        Vector3 wrist = inverse * joints.end;
        float length = shoulder.distance_to(elbow) + elbow.distance_to(wrist);
        Vector3 reach = inverse * target_position - shoulder;
        float distance = reach.length();
        float excess = distance - length * ArmReachReserve;

        if (excess <= 0.f)
            return Vector3();

        JointState collar = ReadJoint(chain.collar.index);
        Transform3D clavicleParent = collar.parent.affine_inverse();
        Vector3 pivot = collar.position;
        Vector3 current = clavicleParent * (parent * shoulder) - pivot;
        Vector3 motion = parent.basis * (reach * (excess / distance));
        Vector3 desired = current + clavicleParent.basis * motion;
        auto swing = Quaternion(current.normalized(), desired.normalized());
        float angle = Quaternion().angle_to(swing);

        if (angle > MinimumReach)
        {
            float fit = std::min(1.f, MaximumShoulderSwing / angle) * Weight;
            Quaternion rotation = Quaternion().slerp(swing, fit) * collar.rotation;
            SetBonePoseRotation(chain.collar.index, rotation.normalized());
        }

        Transform3D fittedParent = rig.get_bone_global_pose(chain.arm.parent);
        Vector3 remaining = fittedParent.affine_inverse() * target_position - shoulder;
        float residual = std::max(0.f, remaining.length() - length);

        return fittedParent.basis * (remaining.normalized() * (std::min(residual, length * MaximumChestReachFraction) * Weight));
    }

    void Apply(float frame)
    {
        if (Weight <= 0.f)
            return;

        ChainPose joints = ReadChain(chain.arm.index, chain.elbow.index, chain.wrist.index);
        Transform3D parent = joints.parent;
        Transform3D inverse = parent.affine_inverse();
        Vector3 arm = joints.root.origin;
        Vector3 elbow = inverse * joints.middle;
        Vector3 wrist = inverse * joints.end;
        Vector3 reach = inverse * target_position - arm;
        float distance = reach.length();
        Vector3 direction = distance > MinimumReach ? reach / distance : (wrist - arm).normalized();
        float armLength = arm.distance_to(elbow);
        float forearmLength = elbow.distance_to(wrist);
        float bounded = std::clamp(distance, std::max(Math::abs(armLength - forearmLength), MinimumReach), armLength + forearmLength);
        float along = (armLength * armLength - forearmLength * forearmLength + bounded * bounded) / (2.f * bounded);
        float perpendicular = Math::sqrt(std::max(armLength * armLength - along * along, 0.f));
        Vector3 bend = (elbow - arm).normalized().slide(direction);

        if (bend.length_squared() < ReliableBend * ReliableBend)
            bend = FitBendPlane(BendPlane {direction, bend, inverse.basis * (-back_axis), parent.basis.get_rotation_quaternion()}, frame, [&](float at)
            {
                return BendAt(at);
            }, BendConfidence);

        auto targets = ArmTargets {elbow, arm + direction * along + bend.normalized() * perpendicular, arm + direction * bounded};
        AimArm(chain, parent, targets, Weight);
    }

    Vector3 BendAt(float frame)
    {
        Transform3D parent = BaseBoneAt(chain.arm.parent, frame);
        Transform3D inverse = parent.affine_inverse();
        const auto local = LocalBoneAt(chain.arm.index, frame, parent.basis);
        const auto world = parent * local;
        Vector3 arm = local.origin;
        Vector3 elbow = inverse * BaseBoneAt(chain.elbow.index, frame, chain.arm.index, &world).origin;
        Transform3D root = channels[body.parent].at(frame, body.scale).around(body.root.origin);
        Vector3 reach = inverse * (root * (chain.target_origin + channels[chain.target].at(frame, body.scale).position)) - arm;

        return parent.basis.get_rotation_quaternion() * (elbow - arm).normalized().slide(reach.normalized());
    }
};
