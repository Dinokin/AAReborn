struct Leg : Player
{
    const LegBinding& leg;

    static constexpr auto FullToeAimReach = 0.65f;
    static constexpr auto FullToeHeadingProjection = 0.85f;
    static constexpr auto KeyedToeHeadingMiss = 0.65f;
    static constexpr auto ReliableToeHeading = 0.85f;
    static constexpr auto AmbiguousToeHeading = 0.50f;
    static constexpr auto GroundedLiftFraction = 0.025f;
    static constexpr auto AirborneLiftFraction = 0.14f;
    static constexpr auto FullSlideSpeedFraction = 0.09f;
    static constexpr auto MaximumSlidingLiftFraction = 0.055f;
    static constexpr auto SlidingContactWeight = 0.65f;
    static constexpr auto MinimumFitReachSquaredFraction = 0.95f;
    static constexpr auto ContactSampleHalfFrame = 0.5f;
    static constexpr auto ToeConfidence = Vector2(AmbiguousToeHeading, ReliableToeHeading);

    LegSample Sample(float frame, Transform3D root)
    {
        Transform3D footController = aa::compose(aa::compose(root, channels[leg.ik_parent].pose.around(leg.ik_parent_origin)), channels[leg.foot_ik].pose.around(leg.ankle.origin));
        Vector3 target = footController * leg.ankle.origin;
        float lift = target.y - (root * leg.ankle.origin).y;
        float weight = leg.has_foot_target ? leg.foot_switch.weight(frame) : 0.f;

        if (weight <= 0.f)
            return LegSample {footController, target, {}, 0.f, lift};

        ChainPose joints = ReadChain(leg.thigh.index, leg.shin.index, leg.ankle.index);
        Transform3D inverse = joints.parent.affine_inverse();

        return LegSample {footController, target, LegChain {inverse, joints.root, inverse * joints.middle, inverse * joints.end}, weight, lift};
    }

    static float ContactWeight(float lift, float legLength)
    {
        return 1.f - Math::smoothstep(legLength * GroundedLiftFraction, legLength * AirborneLiftFraction, lift);
    }

    LegReach MeasureReach(const LegSample& sample, Transform3D root, float frame)
    {
        if (sample.weight <= 0.f)
            return {};

        const LegChain& chain = sample.chain;
        float legLength = chain.upper_length + chain.lower_length;
        Vector3 reach = chain.parent_inverse * sample.target - chain.thigh.origin;
        float units = (chain.parent_inverse.basis * up_axis).length();
        float clearance = sample.lift * units;
        float contact = sample.weight * ContactWeight(clearance, legLength);

        if (contact > 0.f && reach.length_squared() > legLength * legLength * MinimumFitReachSquaredFraction)
        {
            Vector3 before = FootTargetAt(std::max(0.f, frame - ContactSampleHalfFrame), root);
            Vector3 after = FootTargetAt(frame + ContactSampleHalfFrame, root);
            Vector3 movement = (after - before) * units;
            float highest = clearance + (std::max(before.y, after.y) - sample.target.y) * units;
            float nearFloor = 1.f - Math::smoothstep(legLength * GroundedLiftFraction, legLength * MaximumSlidingLiftFraction, highest);
            float level = 1.f - Math::smoothstep(0.f, legLength * GroundedLiftFraction, Math::abs(movement.y));
            float slide = nearFloor * level * Math::smoothstep(0.f, legLength * FullSlideSpeedFraction, movement.slide(up_axis).length());
            contact *= Math::lerp(1.f, SlidingContactWeight, slide);
        }

        return LegReach {chain.parent_inverse.basis, reach, legLength, contact};
    }

    void Apply(float frame, const LegSample& sample)
    {
        if (sample.weight > 0.f)
        {
            const LegChain& chain = sample.chain;
            Quaternion kneeRotation = rig.poses[leg.shin.index].rotation;
            Solve(chain, sample.target);

            if (sample.weight < 1.f)
            {
                BlendJoint(leg.thigh, chain.thigh.basis.get_rotation_quaternion(), sample.weight);
                BlendJoint(leg.shin, kneeRotation, sample.weight);
            }
        }

        float footWeight = leg.has_foot_orientation ? sample.weight : 0.f;
        float toeWeight = leg.toe_ik == 0 ? 0.f : leg.toe_switch.weight(frame);

        if (footWeight > 0.f || toeWeight > 0.f)
            PoseAnkle(sample.foot_controller, AnkleFit {footWeight, toeWeight, sample.weight, ContactWeight(sample.lift, body.scale * ReferenceLegLength)}, frame);

        if (leg.toe.index >= 0)
            leg.toe.apply(rig, channels[leg.toe_deformation].pose);
        Vector3 thighShift = leg.thigh_offset == 0 ? Vector3() : leg.thigh.apply_offset(rig, channels[leg.thigh_offset].pose);

        if (leg.knee_offset != 0)
            (void)leg.shin.apply_offset(rig, channels[leg.knee_offset].pose);

        if (leg.ankle_offset != 0)
            (void)leg.ankle.apply_offset(rig, channels[leg.ankle_offset].pose);

        Quaternion thighRotation = leg.thigh.read_rotation_delta(rig);

        if (thighShift != Vector3())
            thighShift = leg.thigh_parent_rest * thighShift;

        if (leg.upper_hip.index >= 0)
            PoseHipHelper(leg.upper_hip, thighRotation, thighShift);

        if (leg.outer_hip.index >= 0)
            PoseHipHelper(leg.outer_hip, Quaternion().slerp(thighRotation, 0.5f), thighShift * 0.5f);

        if (leg.kneecap.index >= 0)
            leg.kneecap.apply(rig, Pose {Vector3(), Quaternion().slerp(leg.shin.read_rotation_delta(rig), 0.5f)});
    }

    void PoseAnkle(Transform3D footController, AnkleFit fit, float frame)
    {
        JointState state = ReadJoint(leg.ankle.index);
        Transform3D parent = state.parent;
        // DEVIATION: standard foot IK constrains the ankle position only; Poser also preserves keyed foot orientation on the fitted AA2 rig.
        Quaternion rotation = state.rotation;

        if (fit.foot_weight > 0.f)
        {
            Quaternion keyed = leg.ankle.local_rotation(parent.basis, footController.basis.get_rotation_quaternion() * channels[leg.ankle_fk].pose.rotation);
            rotation = fit.foot_weight == 1.f ? keyed : rotation.slerp(keyed, fit.foot_weight);
        }

        if (fit.toe_weight > 0.f && leg.toe.index >= 0)
        {
            Quaternion beforeToe = rotation;
            Vector3 endpoint = leg.ankle_to_toe + leg.ankle_rest_inverse * channels[leg.toe_end].pose.position;
            Vector3 current = rotation * (state.scale * endpoint);
            Transform3D inverse = parent.affine_inverse();
            Vector3 toePosition = leg.toe.origin + channels[leg.toe_ik].pose.position;
            Vector3 target = inverse * (footController * toePosition) - state.position;
            float currentLength = current.length();
            float targetLength = target.length();
            float fullReach = FullToeAimReach * currentLength;

            if (fit.chain_weight > 0.f)
            {
                Vector3 keyedTarget = inverse.basis * (footController.basis * (toePosition - leg.ankle.origin));
                // Favor the authored ankle-to-toe vector when ankle reach error dominates it.
                float miss = (keyedTarget - target).length();
                float agreement = 1.f - Math::smoothstep(0.f, currentLength * KeyedToeHeadingMiss, miss);
                target = keyedTarget.lerp(target, Math::lerp(1.f, agreement, fit.grounding) * Math::smoothstep(0.f, fullReach, targetLength));
                targetLength = target.length();
            }

            if (currentLength > MinimumReach && targetLength > MinimumReach)
            {
                Vector3 up = (inverse.basis * up_axis).normalized();
                Vector3 currentHeading = current.slide(up);
                Vector3 targetHeading = target.slide(up);
                float currentRun = currentHeading.length();
                float targetRun = targetHeading.length();
                float pitchWeight = Math::smoothstep(0.f, fullReach, targetLength);

                // DEVIATION: solve heading and pitch separately so a 180-degree turn does not roll the fitted foot over.
                if (currentRun > MinimumReach)
                {
                    Vector3 currentDirection = currentHeading / currentRun;
                    // Nearly vertical toe targets can set pitch, but their heading is poorly determined.
                    float headingWeight = std::min(1.f, targetRun / (FullToeHeadingProjection * targetLength)) * Math::smoothstep(0.f, fullReach, targetRun);
                    Vector3 fallback = ToeHeadingFallback(currentDirection, inverse.basis, up, fit.chain_weight > 0.f);
                    Vector3 instantaneous = fallback.lerp(targetHeading.normalized(), headingWeight);
                    float yaw = currentDirection.signed_angle_to(instantaneous, up);

                    if (fit.grounding > 0.f && fit.chain_weight > 0.f)
                    {
                        Vector3 stable = targetHeading;
                        float stableWeight = Math::smoothstep(0.f, FullToeHeadingProjection * targetLength, targetRun) * Math::smoothstep(0.f, fullReach, targetRun);

                        if (targetRun < ReliableToeHeading * currentLength)
                        {
                            auto bend = BendPlane {up, targetHeading / currentLength, fallback, parent.basis.get_rotation_quaternion()};
                            stable = FitBendPlane(bend, frame, [&](float at)
                            {
                                return ToeHeadingAt(at);
                            }, ToeConfidence);
                            float ambiguity = 1.f - Math::smoothstep(AmbiguousToeHeading, ReliableToeHeading, targetRun / currentLength);
                            float lengthWeight = Math::smoothstep(0.f, AmbiguousToeHeading * currentLength, targetLength);
                            stableWeight = Math::lerp(stableWeight, lengthWeight, ambiguity);
                        }

                        float fitted = currentDirection.signed_angle_to(fallback, up) + fallback.signed_angle_to(stable, up) * stableWeight;
                        yaw = Math::lerp_angle(yaw, fitted, fit.grounding * fit.chain_weight);
                    }

                    auto heading = Quaternion(up, yaw);
                    float pitch = Math::atan2(target.dot(up), targetRun) - Math::atan2(current.dot(up), currentRun);
                    Vector3 pitchAxis = currentDirection.cross(up);
                    rotation = heading * Quaternion(pitchAxis, pitchWeight * pitch) * rotation;
                }
                else
                {
                    auto correction = Quaternion(current / currentLength, target / targetLength);
                    rotation = Quaternion().slerp(correction, pitchWeight) * rotation;
                }
            }

            if (fit.toe_weight < 1.f)
                rotation = beforeToe.slerp(rotation, fit.toe_weight);
        }

        SetBonePoseRotation(leg.ankle.index, rotation.normalized());
    }

    Vector3 ToeHeadingFallback(Vector3 keyedHeading, Basis parentInverse, Vector3 up, bool footEnabled)
    {
        if (!footEnabled || Math::abs(channels[leg.foot_ik].pose.rotation.w) < 1.f || Math::abs(channels[leg.ik_parent].pose.rotation.w) < 1.f || Math::abs(channels[leg.ankle_fk].pose.rotation.w) < 1.f)
            return keyedHeading;

        // Use the body's turn to resolve an ambiguous toe heading when the foot has no keyed rotation.
        Quaternion turn = channels[body.parent].pose.rotation * channels[body.center].pose.rotation;
        Vector3 bodyHeading = (parentInverse * (turn * back_axis)).slide(up);

        return bodyHeading.length_squared() > MinimumReach * MinimumReach ? bodyHeading.normalized() : keyedHeading;
    }

    void PoseHipHelper(const Joint& helper, Quaternion rotation, Vector3 thighShift)
    {
        // These skin joints are siblings of the thigh and must orbit its pivot.
        Vector3 offset = helper.origin - leg.thigh.origin;
        helper.apply(rig, Pose {thighShift + rotation * offset - offset, rotation});
    }

    Vector3 KneeBend(Vector3 direction, const Basis& thigh, float reach) const
    {
        constexpr auto SwingStart = 0.5f;
        constexpr auto FullSwing = 0.95f;
        constexpr auto FoldedReach = 0.22f;
        constexpr auto FoldTransition = 0.37f;
        Vector3 lateral = (thigh * leg.rest_lateral).normalized();
        Vector3 bend = direction.cross(lateral);
        float alignment = Math::abs(direction.dot(lateral));
        if (alignment <= SwingStart && reach >= FoldTransition)
            return bend.normalized();

        Vector3 forward = (thigh * leg.rest_forward).normalized();

        // DEVIATION: sampling adjacent frames made sideways kicks depend on nearby keys. Swing the thigh axis into the current reach plane.
        if (alignment > SwingStart)
        {
            Vector3 down = lateral.cross(forward).normalized();
            Vector3 swung = direction.cross(Quaternion(down, direction) * lateral);
            float weight = Math::smoothstep(SwingStart, FullSwing, alignment);
            Vector3 blended = bend.lerp(swung, weight);
            float opposition = -bend.dot(swung);
            if (opposition > 0.f && alignment < FullSwing)
            {
                // Linear interpolation can collapse between opposing directions. Turn around the reach axis as the poles diverge.
                Vector3 arc = bend.rotated(direction, bend.signed_angle_to(swung, direction) * weight);
                blended = blended.lerp(arc, Math::smoothstep(0.f, bend.length(), opposition));
            }

            bend = blended;
        }

        // DEVIATION: a folded knee could swing through the waist. Fade out the forward guide when it opposes the bend, so the two directions cannot cancel.
        if (reach < FoldTransition)
        {
            float projection = direction.dot(forward);
            float forwardAlignment = Math::abs(projection);
            if (forwardAlignment < FullSwing)
            {
                Vector3 guide = (forward - direction * projection).normalized();
                float agreement = Math::smoothstep(-1.f, 0.f, bend.normalized().dot(guide));
                float confidence = 1.f - Math::smoothstep(SwingStart, FullSwing, forwardAlignment);
                float folded = 1.f - Math::smoothstep(FoldedReach, FoldTransition, reach);
                bend = bend.lerp(guide, folded * confidence * agreement);
            }
        }

        return bend.normalized();
    }

    void Solve(const LegChain& chain, Vector3 target)
    {
        Transform3D parent = rig.get_bone_global_pose(leg.thigh.parent);
        const Transform3D& thigh = chain.thigh;
        Vector3 reach = chain.parent_inverse.basis * (target - parent.origin) - thigh.origin;
        float distance = reach.length();
        Vector3 direction = distance > MinimumReach ? reach / distance : (chain.ankle - thigh.origin).normalized();
        float legLength = chain.upper_length + chain.lower_length;
        float bounded = std::clamp(distance, std::max(Math::abs(chain.upper_length - chain.lower_length), MinimumReach), legLength);
        float upperSquared = chain.upper_length * chain.upper_length;
        float along = (upperSquared - chain.lower_length * chain.lower_length + bounded * bounded) / (2.f * bounded);
        float perpendicular = Math::sqrt(std::max(upperSquared - along * along, 0.f));
        Vector3 desiredKnee = thigh.origin + direction * along;
        if (perpendicular > MinimumReach)
            desiredKnee += KneeBend(direction, thigh.basis, distance / legLength) * perpendicular;

        Aim(leg.thigh.index, parent * chain.knee, parent * desiredKnee);
        Aim(leg.shin.index, rig.get_bone_global_pose(leg.ankle.index).origin, parent * (thigh.origin + direction * bounded));
    }

    Vector3 FootTargetAt(float frame, Transform3D root)
    {
        return root * channels[leg.ik_parent].at(frame, body.scale).around(leg.ik_parent_origin) * (leg.ankle.origin + channels[leg.foot_ik].at(frame, body.scale).position);
    }

    Vector3 ToeHeadingAt(float frame)
    {
        Vector3 offset = leg.toe.origin - leg.ankle.origin;
        Vector3 direction = offset + channels[leg.toe_ik].at(frame, body.scale).position;
        Quaternion rotation = channels[body.parent].at(frame, body.scale).rotation * channels[leg.ik_parent].at(frame, body.scale).rotation * channels[leg.foot_ik].at(frame, body.scale).rotation;

        return (rotation * direction).slide(up_axis) / offset.length();
    }
};
