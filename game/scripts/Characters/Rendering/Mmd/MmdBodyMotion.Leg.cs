using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdBodyMotion
{
    private readonly record struct LegSample(Transform3D FootController, Vector3 Target, LegChain? Chain, float Weight, float Lift);

    private readonly record struct LegChain(Transform3D ParentInverse, Transform3D Thigh, Vector3 Knee, Vector3 Ankle)
    {
        internal float UpperLength { get; } = Thigh.Origin.DistanceTo(Knee);
        internal float LowerLength { get; } = Knee.DistanceTo(Ankle);
    }

    private readonly record struct LegReach(Basis ParentInverse, Vector3 Offset, float Length, float Contact)
    {
        private const float BentReachFraction = 0.995f;
        private const float ReachTransitionFraction = 0.015f;
        private const float MaximumPelvisDropFraction = 0.12f;
        private const float MaximumExtraDropFraction = 0.05f;
        private const float MaximumPelvisSlideFraction = 0.10f;
        private const float ResidualDropWeight = 0.45f;

        internal float Lowering()
        {
            if (Contact <= 0f)
                return 0f;

            float bentReach = Length * BentReachFraction;
            float reachSquared = Offset.LengthSquared();

            if (reachSquared <= bentReach * bentReach)
                return 0f;

            Vector3 localUp = ParentInverse * Vector3.Up;
            float units = localUp.Length();
            float belowHip = -Offset.Dot(localUp / units);
            float horizontalSquared = reachSquared - belowHip * belowHip;
            float heightAtReach = Mathf.Sqrt(Mathf.Max(0f, bentReach * bentReach - horizontalSquared));
            float lowering = Mathf.Clamp(belowHip - heightAtReach, 0f, Length * MaximumPelvisDropFraction);
            float approach = Mathf.SmoothStep(0f, Length * ReachTransitionFraction, Mathf.Sqrt(reachSquared) - bentReach);

            return lowering * Contact * approach / units;
        }

        internal Vector3 RemainingShift(Vector3 pelvisShift)
        {
            if (Contact <= 0f)
                return Vector3.Zero;

            Vector3 reach = Offset - ParentInverse * pelvisShift;
            float bentReach = Length * BentReachFraction;
            float excessSquared = reach.LengthSquared() - bentReach * bentReach;

            if (excessSquared <= 0f)
                return Vector3.Zero;

            Vector3 rigReach = ParentInverse.Inverse() * reach;
            Vector3 direction = new(rigReach.X, Mathf.Min(rigReach.Y, 0f) * ResidualDropWeight, rigReach.Z);
            Vector3 localDirection = ParentInverse * direction;
            float along = reach.Dot(localDirection);

            if (along <= MinimumReach)
                return Vector3.Zero;

            // Find the first point on the leg's reach sphere along the direction of the shift.
            float directionSquared = localDirection.LengthSquared();
            float discriminant = along * along - directionSquared * excessSquared;
            float distance = discriminant >= 0f ? excessSquared / (along + Mathf.Sqrt(discriminant)) : along / directionSquared;
            Vector3 shift = direction * distance;
            float rigLength = Length / (ParentInverse * Vector3.Up).Length();
            Vector3 horizontal = shift.Slide(Vector3.Up).LimitLength(rigLength * MaximumPelvisSlideFraction);
            float vertical = Mathf.Max(shift.Y, -rigLength * MaximumExtraDropFraction);
            float approach = Mathf.SmoothStep(0f, Length * ReachTransitionFraction, reach.Length() - bentReach);

            return (horizontal + Vector3.Up * vertical) * (Contact * approach);
        }

        internal float LimitShift(Vector3 pelvisShift, Vector3 adjustment)
        {
            if (Length <= 0f)
                return 1f;

            Vector3 reach = Offset - ParentInverse * pelvisShift;
            Vector3 movement = ParentInverse * adjustment;
            float bentReach = Length * BentReachFraction;
            float currentSquared = reach.LengthSquared();
            float allowedSquared = Mathf.Max(currentSquared, bentReach * bentReach);

            if ((reach - movement).LengthSquared() <= allowedSquared)
                return 1f;

            // Preserve the opposite foot's reach as the pelvis moves toward the extending leg.
            float movementSquared = movement.LengthSquared();
            float along = reach.Dot(movement);
            float remaining = allowedSquared - currentSquared;

            return Mathf.Clamp((along + Mathf.Sqrt(along * along + movementSquared * remaining)) / movementSquared, 0f, 1f);
        }
    }

    private sealed class Leg
    {
        private const float FullToeAimReach = 0.65f;
        private const float FullToeHeadingProjection = 0.85f;
        private const float KeyedToeHeadingMiss = 0.65f;
        private const float ReliableToeHeading = 0.85f;
        private const float AmbiguousToeHeading = 0.50f;
        private const float GroundedLiftFraction = 0.025f;
        private const float AirborneLiftFraction = 0.14f;
        private const float FullSlideSpeedFraction = 0.09f;
        private const float MaximumSlidingLiftFraction = 0.055f;
        private const float SlidingContactWeight = 0.65f;
        private const float MinimumFitReachSquaredFraction = 0.95f;
        private const float ContactSampleHalfFrame = 0.5f;
        private static readonly Vector2 ToeConfidence = new(AmbiguousToeHeading, ReliableToeHeading);
        private readonly Joint _ankle;
        private readonly Channel _ankleFk;
        private readonly Channel _ankleOffset;
        private readonly Basis _ankleRestInverse;
        private readonly Vector3 _ankleToToe;
        private readonly Func<float, Vector3> _bendSample;

        private readonly MmdBodyMotion _body;
        private readonly Channel _footIk;
        private readonly VmdMotion.IkTrack? _footSwitch;
        private readonly bool _hasFootOrientation;
        private readonly bool _hasFootTarget;
        private readonly Channel _ikParent;
        private readonly Vector3 _ikParentOrigin;
        private readonly Channel _kneeOffset;
        private readonly Joint? _kneecap;
        private readonly Joint? _outerHip;
        private readonly Vector3 _restForward;
        private readonly Vector3 _restLateral;
        private readonly Joint _shin;
        private readonly Joint _thigh;
        private readonly Channel _thighOffset;
        private readonly Basis _thighParentRest;
        private readonly Joint? _toe;
        private readonly Channel _toeDeformation = Channel.Neutral;
        private readonly Channel _toeEnd = Channel.Neutral;
        private readonly Func<float, Vector3> _toeHeadingSample;
        private readonly Channel _toeIk = Channel.Neutral;
        private readonly VmdMotion.IkTrack? _toeSwitch;
        private readonly Joint? _upperHip;

        internal Leg(MmdBodyMotion body, Side side, Func<string, string?, Channel> read, MmdTrackLookup lookup)
        {
            _body = body;
            _thigh = body.Bone($"Upleg{side.Native}_010");
            _shin = body.Bone($"Leg{side.Native}_01");
            _ankle = Ankle(body._rig, side.Native);
            _toe = body.OptionalBone($"Toes{side.Native}_01");
            _kneecap = body.OptionalBone($"Hiza{side.Native}_01");
            _upperHip = body.OptionalBone($"UplegDD{side.Native}_010");
            _outerHip = body.OptionalBone($"UplegDD{side.Native}_020");
            _thighParentRest = body._rig.GetBoneGlobalRest(_thigh.Parent).Basis;
            Basis thighInverse = _thigh.WorldRest.Inverse();
            _restForward = thighInverse * Vector3.Back;
            _restLateral = thighInverse * Vector3.Right;
            _bendSample = BendAt;
            _toeHeadingSample = ToeHeadingAt;
            _ikParentOrigin = new Vector3(_ankle.Origin.X, body._root.Origin.Y, _ankle.Origin.Z);
            _ikParent = read(side.Japanese + "足IK親", side.Japanese + "足ＩＫ親");
            _footIk = read(side.Japanese + "足ＩＫ", side.Japanese + "足IK");
            _hasFootTarget = _footIk != Channel.Neutral || _ikParent.HasMotion(true);
            _hasFootOrientation = _footIk.HasMotion(false) || _ikParent.HasMotion(false);
            _footSwitch = Switch("足");
            _ankleFk = read(side.Japanese + "足首", null);
            _thighOffset = read(side.Japanese + "足D", null);
            _kneeOffset = read(side.Japanese + "ひざD", side.Japanese + "膝D");
            _ankleOffset = read(side.Japanese + "足首D", null);
            body.Bind(_thigh, new Influence(body._waist, -1f), read("腰キャンセル" + side.Japanese, null), read(side.Japanese + "足", null));
            body.Bind(_shin, read(side.Japanese + "ひざ", side.Japanese + "膝"));
            body.Bind(_ankle, _ankleFk);

            if (_toe is { } toe)
            {
                _ankleRestInverse = _ankle.WorldRest.Inverse();
                _ankleToToe = _ankleRestInverse * (toe.Origin - _ankle.Origin);
                _toeIk = read(side.Japanese + "つま先ＩＫ", side.Japanese + "つま先IK");
                _toeSwitch = Switch("つま先");
                _toeEnd = read(side.Japanese + "つま先", null);
                Channel toeExtra = read(side.Japanese + "足先EX", null);
                // Standard rigs can key the visible toe directly. A separate EX track owns deformation when present.
                _toeDeformation = toeExtra == Channel.Neutral ? _toeEnd : toeExtra;
            }

            VmdMotion.IkTrack? Switch(string joint) => lookup.Ik(side.Japanese + joint + "ＩＫ", side.Japanese + joint + "IK");
        }

        internal int SwitchCount => (_footSwitch is null ? 0 : 1) + (_toeSwitch is null ? 0 : 1);
        internal Vector3 HipPosition => _body._rig.GetBoneGlobalPose(_thigh.Index).Origin;
        internal int LastSwitchFrame => Math.Max(_footSwitch?.LastFrame ?? 0, _toeSwitch?.LastFrame ?? 0);

        internal LegSample Sample(float frame, Transform3D root)
        {
            Transform3D footController = root * _ikParent.Pose.Around(_ikParentOrigin) * _footIk.Pose.Around(_ankle.Origin);
            Vector3 target = footController * _ankle.Origin;
            float lift = target.Y - (root * _ankle.Origin).Y;
            float weight = _hasFootTarget ? _footSwitch?.FitWeight(frame) ?? 1f : 0f;

            if (weight <= 0f)
                return new LegSample(footController, target, null, 0f, lift);

            CharacterSkeleton rig = _body._rig;
            CharacterSkeleton.ChainPose joints = rig.ReadChain(_thigh.Index, _shin.Index, _ankle.Index);
            Transform3D inverse = joints.Parent.AffineInverse();

            return new LegSample(footController, target, new LegChain(inverse, joints.Root, inverse * joints.Middle, inverse * joints.End), weight, lift);
        }

        private static float ContactWeight(float lift, float legLength) => 1f - Mathf.SmoothStep(legLength * GroundedLiftFraction, legLength * AirborneLiftFraction, lift);

        internal LegReach MeasureReach(in LegSample sample, Transform3D root, float frame)
        {
            if (sample.Chain is not { } chain)
                return default;

            float legLength = chain.UpperLength + chain.LowerLength;
            Vector3 reach = chain.ParentInverse * sample.Target - chain.Thigh.Origin;
            float units = (chain.ParentInverse.Basis * Vector3.Up).Length();
            float clearance = sample.Lift * units;
            float contact = sample.Weight * ContactWeight(clearance, legLength);

            if (contact > 0f && reach.LengthSquared() > legLength * legLength * MinimumFitReachSquaredFraction)
            {
                Vector3 before = FootTargetAt(Mathf.Max(0f, frame - ContactSampleHalfFrame), root);
                Vector3 after = FootTargetAt(frame + ContactSampleHalfFrame, root);
                Vector3 movement = (after - before) * units;
                float highest = clearance + (Mathf.Max(before.Y, after.Y) - sample.Target.Y) * units;
                float nearFloor = 1f - Mathf.SmoothStep(legLength * GroundedLiftFraction, legLength * MaximumSlidingLiftFraction, highest);
                float level = 1f - Mathf.SmoothStep(0f, legLength * GroundedLiftFraction, Mathf.Abs(movement.Y));
                float slide = nearFloor * level * Mathf.SmoothStep(0f, legLength * FullSlideSpeedFraction, movement.Slide(Vector3.Up).Length());
                contact *= Mathf.Lerp(1f, SlidingContactWeight, slide);
            }

            return new LegReach(chain.ParentInverse.Basis, reach, legLength, contact);
        }

        internal void Apply(float frame, in LegSample sample)
        {
            CharacterSkeleton rig = _body._rig;

            if (sample.Chain is { } chain)
            {
                Quaternion kneeRotation = rig.GetBonePoseRotation(_shin.Index);
                Solve(chain, sample.Target, frame);

                if (sample.Weight < 1f)
                {
                    BlendJoint(rig, _thigh, chain.Thigh.Basis.GetRotationQuaternion(), sample.Weight);
                    BlendJoint(rig, _shin, kneeRotation, sample.Weight);
                }
            }

            float footWeight = _hasFootOrientation ? sample.Weight : 0f;
            float toeWeight = _toeIk == Channel.Neutral ? 0f : _toeSwitch?.FitWeight(frame) ?? 1f;

            if (footWeight > 0f || toeWeight > 0f)
                PoseAnkle(sample.FootController, new AnkleFit(footWeight, toeWeight, sample.Weight, ContactWeight(sample.Lift, _body._scale * ReferenceLegLength)), frame);

            _toe?.Apply(rig, _toeDeformation.Pose);
            Vector3 thighShift = _thighOffset == Channel.Neutral ? Vector3.Zero : _thigh.ApplyOffset(rig, _thighOffset.Pose);

            if (_kneeOffset != Channel.Neutral)
                _shin.ApplyOffset(rig, _kneeOffset.Pose);

            if (_ankleOffset != Channel.Neutral)
                _ankle.ApplyOffset(rig, _ankleOffset.Pose);

            Quaternion thighRotation = _thigh.ReadRotationDelta(rig);

            if (thighShift != Vector3.Zero)
                thighShift = _thighParentRest * thighShift;

            if (_upperHip is { } upperHip)
                PoseHipHelper(upperHip, thighRotation, thighShift);

            if (_outerHip is { } outerHip)
                PoseHipHelper(outerHip, Quaternion.Identity.Slerp(thighRotation, 0.5f), thighShift * 0.5f);

            _kneecap?.Apply(rig, new Pose(Vector3.Zero, Quaternion.Identity.Slerp(_shin.ReadRotationDelta(rig), 0.5f)));
        }

        private void PoseAnkle(Transform3D footController, AnkleFit fit, float frame)
        {
            CharacterSkeleton rig = _body._rig;
            CharacterSkeleton.JointState state = rig.ReadJoint(_ankle.Index);
            Transform3D parent = state.Parent;
            // DEVIATION: standard foot IK constrains the ankle position only; Poser also preserves keyed foot orientation on the fitted AA2 rig.
            Quaternion rotation = state.Rotation;

            if (fit.FootWeight > 0f)
            {
                Quaternion keyed = _ankle.LocalRotation(parent.Basis, footController.Basis.GetRotationQuaternion() * _ankleFk.Pose.Rotation);
                rotation = fit.FootWeight == 1f ? keyed : rotation.Slerp(keyed, fit.FootWeight);
            }

            if (fit.ToeWeight > 0f && _toe is { } toe)
            {
                Quaternion beforeToe = rotation;
                Vector3 endpoint = _ankleToToe + _ankleRestInverse * _toeEnd.Pose.Position;
                Vector3 current = rotation * (state.Scale * endpoint);
                Transform3D inverse = parent.AffineInverse();
                Vector3 toePosition = toe.Origin + _toeIk.Pose.Position;
                Vector3 target = inverse * (footController * toePosition) - state.Position;
                float currentLength = current.Length();
                float targetLength = target.Length();
                float fullReach = FullToeAimReach * currentLength;

                if (fit.ChainWeight > 0f)
                {
                    Vector3 keyedTarget = inverse.Basis * (footController.Basis * (toePosition - _ankle.Origin));
                    // Favor the authored ankle-to-toe vector when ankle reach error dominates it.
                    float miss = (keyedTarget - target).Length();
                    float agreement = 1f - Mathf.SmoothStep(0f, currentLength * KeyedToeHeadingMiss, miss);
                    target = keyedTarget.Lerp(target, Mathf.Lerp(1f, agreement, fit.Grounding) * Mathf.SmoothStep(0f, fullReach, targetLength));
                    targetLength = target.Length();
                }

                if (currentLength > MinimumReach && targetLength > MinimumReach)
                {
                    Vector3 up = (inverse.Basis * Vector3.Up).Normalized();
                    Vector3 currentHeading = current.Slide(up);
                    Vector3 targetHeading = target.Slide(up);
                    float currentRun = currentHeading.Length();
                    float targetRun = targetHeading.Length();
                    float pitchWeight = Mathf.SmoothStep(0f, fullReach, targetLength);

                    // DEVIATION: solve heading and pitch separately so a 180-degree turn does not roll the fitted foot over.
                    if (currentRun > MinimumReach)
                    {
                        Vector3 currentDirection = currentHeading / currentRun;
                        // Nearly vertical toe targets can set pitch, but their heading is poorly determined.
                        float headingWeight = Mathf.Min(1f, targetRun / (FullToeHeadingProjection * targetLength)) * Mathf.SmoothStep(0f, fullReach, targetRun);
                        Vector3 fallback = ToeHeadingFallback(currentDirection, inverse.Basis, up, fit.ChainWeight > 0f);
                        Vector3 instantaneous = fallback.Lerp(targetHeading.Normalized(), headingWeight);
                        float yaw = currentDirection.SignedAngleTo(instantaneous, up);

                        if (fit.Grounding > 0f && fit.ChainWeight > 0f)
                        {
                            Vector3 stable = targetHeading;
                            float stableWeight = Mathf.SmoothStep(0f, FullToeHeadingProjection * targetLength, targetRun) * Mathf.SmoothStep(0f, fullReach, targetRun);

                            if (targetRun < ReliableToeHeading * currentLength)
                            {
                                var bend = new BendPlane(up, targetHeading / currentLength, fallback, parent.Basis.GetRotationQuaternion());
                                stable = FitBendPlane(bend, frame, _toeHeadingSample, ToeConfidence);
                                float ambiguity = 1f - Mathf.SmoothStep(AmbiguousToeHeading, ReliableToeHeading, targetRun / currentLength);
                                float lengthWeight = Mathf.SmoothStep(0f, AmbiguousToeHeading * currentLength, targetLength);
                                stableWeight = Mathf.Lerp(stableWeight, lengthWeight, ambiguity);
                            }

                            float fitted = currentDirection.SignedAngleTo(fallback, up) + fallback.SignedAngleTo(stable, up) * stableWeight;
                            yaw = Mathf.LerpAngle(yaw, fitted, fit.Grounding * fit.ChainWeight);
                        }

                        var heading = new Quaternion(up, yaw);
                        float pitch = Mathf.Atan2(target.Dot(up), targetRun) - Mathf.Atan2(current.Dot(up), currentRun);
                        Vector3 pitchAxis = currentDirection.Cross(up);
                        rotation = heading * new Quaternion(pitchAxis, pitchWeight * pitch) * rotation;
                    }
                    else
                    {
                        var correction = new Quaternion(current / currentLength, target / targetLength);
                        rotation = Quaternion.Identity.Slerp(correction, pitchWeight) * rotation;
                    }
                }

                if (fit.ToeWeight < 1f)
                    rotation = beforeToe.Slerp(rotation, fit.ToeWeight);
            }

            rig.SetBonePoseRotation(_ankle.Index, rotation.Normalized());
        }

        private Vector3 ToeHeadingFallback(Vector3 keyedHeading, Basis parentInverse, Vector3 up, bool footEnabled)
        {
            if (!footEnabled || Mathf.Abs(_footIk.Pose.Rotation.W) < 1f || Mathf.Abs(_ikParent.Pose.Rotation.W) < 1f || Mathf.Abs(_ankleFk.Pose.Rotation.W) < 1f)
                return keyedHeading;

            // Use the body's turn to resolve an ambiguous toe heading when the foot has no keyed rotation.
            Quaternion turn = _body._parent.Pose.Rotation * _body._center.Pose.Rotation;
            Vector3 bodyHeading = (parentInverse * (turn * Vector3.Back)).Slide(up);

            return bodyHeading.LengthSquared() > MinimumReach * MinimumReach ? bodyHeading.Normalized() : keyedHeading;
        }

        private void PoseHipHelper(Joint helper, Quaternion rotation, Vector3 thighShift)
        {
            // These skin joints are siblings of the thigh and must orbit its pivot.
            Vector3 offset = helper.Origin - _thigh.Origin;
            helper.Apply(_body._rig, new Pose(thighShift + rotation * offset - offset, rotation));
        }

        private void Solve(in LegChain chain, Vector3 target, float frame)
        {
            CharacterSkeleton rig = _body._rig;
            Transform3D parent = rig.GetBoneGlobalPose(_thigh.Parent);
            Transform3D thigh = chain.Thigh;
            Vector3 reach = chain.ParentInverse.Basis * (target - parent.Origin) - thigh.Origin;
            float distance = reach.Length();
            Vector3 direction = distance > MinimumReach ? reach / distance : (chain.Ankle - thigh.Origin).Normalized();
            float upperLength = chain.UpperLength;
            float lowerLength = chain.LowerLength;
            float bounded = Mathf.Clamp(distance, Mathf.Max(Mathf.Abs(upperLength - lowerLength), MinimumReach), upperLength + lowerLength);
            float along = (upperLength * upperLength - lowerLength * lowerLength + bounded * bounded) / (2f * bounded);
            float perpendicular = Mathf.Sqrt(Mathf.Max(upperLength * upperLength - along * along, 0f));
            Vector3 bend = direction.Cross((thigh.Basis * _restLateral).Normalized());

            if (perpendicular > MinimumReach && bend.LengthSquared() < ReliableBend * ReliableBend)
                bend = FitBendPlane(new BendPlane(direction, bend, thigh.Basis * _restForward, parent.Basis.GetRotationQuaternion()), frame, _bendSample, BendConfidence);

            Vector3 desiredKnee = thigh.Origin + direction * along + bend.Normalized() * perpendicular;
            Aim(rig, _thigh.Index, parent * chain.Knee, parent * desiredKnee);
            Aim(rig, _shin.Index, rig.GetBoneGlobalPose(_ankle.Index).Origin, parent * (thigh.Origin + direction * bounded));
        }

        private Vector3 BendAt(float frame)
        {
            Transform3D parent = _body.BaseBoneAt(_thigh.Parent, frame);
            Transform3D thigh = _body.LocalBoneAt(_thigh.Index, frame, parent.Basis);
            Transform3D root = _body._parent.At(frame, _body._scale).Around(_body._root.Origin);
            Vector3 target = FootTargetAt(frame, root);
            Vector3 reach = parent.AffineInverse() * target - thigh.Origin;

            return parent.Basis.GetRotationQuaternion() * reach.Normalized().Cross((thigh.Basis * _restLateral).Normalized());
        }

        private Vector3 FootTargetAt(float frame, Transform3D root) => root * _ikParent.At(frame, _body._scale).Around(_ikParentOrigin) * (_ankle.Origin + _footIk.At(frame, _body._scale).Position);

        private Vector3 ToeHeadingAt(float frame)
        {
            Vector3 offset = _toe!.Value.Origin - _ankle.Origin;
            Vector3 direction = offset + _toeIk.At(frame, _body._scale).Position;
            Quaternion rotation = _body._parent.At(frame, _body._scale).Rotation * _ikParent.At(frame, _body._scale).Rotation * _footIk.At(frame, _body._scale).Rotation;

            return (rotation * direction).Slide(Vector3.Up) / offset.Length();
        }

        private readonly record struct AnkleFit(float FootWeight, float ToeWeight, float ChainWeight, float Grounding);
    }
}