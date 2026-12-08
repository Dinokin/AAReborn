using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdBodyMotion
{
    private readonly record struct LegSample(Transform3D FootController, Vector3 Target, LegChain? Chain);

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

            var rigReach = ParentInverse.Inverse() * reach;
            Vector3 direction = new(rigReach.X, Mathf.Min(rigReach.Y, 0f) * ResidualDropWeight, rigReach.Z);
            Vector3 localDirection = ParentInverse * direction;
            float along = reach.Dot(localDirection);
            if (along <= MinimumReach)
                return Vector3.Zero;

            // Find the first point on the leg's reach sphere along the direction of the shift.
            float directionSquared = localDirection.LengthSquared();
            float discriminant = along * along - directionSquared * excessSquared;
            float distance = discriminant >= 0f ? excessSquared / (along + Mathf.Sqrt(discriminant)) : along / directionSquared;
            var shift = direction * distance;
            float rigLength = Length / (ParentInverse * Vector3.Up).Length();
            var horizontal = shift.Slide(Vector3.Up).LimitLength(rigLength * MaximumPelvisSlideFraction);
            float vertical = Mathf.Max(shift.Y, -rigLength * MaximumExtraDropFraction);
            float approach = Mathf.SmoothStep(0f, Length * ReachTransitionFraction, reach.Length() - bentReach);

            return (horizontal + Vector3.Up * vertical) * (Contact * approach);
        }

        internal float LimitShift(Vector3 pelvisShift, Vector3 adjustment)
        {
            if (Length <= 0f)
                return 1f;

            var reach = Offset - ParentInverse * pelvisShift;
            var movement = ParentInverse * adjustment;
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
        private const float GroundedLiftFraction = 0.025f;
        private const float AirborneLiftFraction = 0.14f;

        private readonly MmdBodyMotion _body;
        private readonly Joint _thigh;
        private readonly Joint _shin;
        private readonly Joint _ankle;
        private readonly Joint? _toe;
        private readonly Joint? _kneecap;
        private readonly Joint? _upperHip;
        private readonly Joint? _outerHip;
        private readonly Channel _ikParent;
        private readonly Channel _footIk;
        private readonly Channel _ankleFk;
        private readonly Channel _toeIk = Channel.Neutral;
        private readonly Channel _toeEnd = Channel.Neutral;
        private readonly Channel _toeDeformation = Channel.Neutral;
        private readonly Channel _thighOffset;
        private readonly Channel _kneeOffset;
        private readonly Channel _ankleOffset;
        private readonly VmdMotion.IkTrack? _footSwitch;
        private readonly VmdMotion.IkTrack? _toeSwitch;
        private readonly Vector3 _ikParentOrigin;
        private readonly Vector3 _ankleToToe;
        private readonly Basis _ankleRestInverse;
        private readonly Basis _thighParentRest;
        private readonly bool _hasFootOrientation;
        private readonly Vector3 _restForward;
        private readonly Vector3 _restLateral;

        internal int SwitchCount => (_footSwitch is null ? 0 : 1) + (_toeSwitch is null ? 0 : 1);
        internal Vector3 HipPosition => _body._rig.GetBoneGlobalPose(_thigh.Index).Origin;
        internal int LastSwitchFrame => Math.Max(_footSwitch?.LastFrame ?? 0, _toeSwitch?.LastFrame ?? 0);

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
            var thighInverse = _thigh.WorldRest.Inverse();
            _restForward = thighInverse * Vector3.Back;
            _restLateral = thighInverse * Vector3.Right;
            _ikParentOrigin = new(_ankle.Origin.X, body._root.Origin.Y, _ankle.Origin.Z);
            _ikParent = read(side.Japanese + "足IK親", side.Japanese + "足ＩＫ親");
            _footIk = read(side.Japanese + "足ＩＫ", side.Japanese + "足IK");
            _hasFootOrientation = _footIk.HasMotion(includeTranslation: false) || _ikParent.HasMotion(includeTranslation: false);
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
                var toeExtra = read(side.Japanese + "足先EX", null);
                // Standard rigs can key the visible toe directly. A separate EX track owns deformation when present.
                _toeDeformation = toeExtra == Channel.Neutral ? _toeEnd : toeExtra;
            }

            VmdMotion.IkTrack? Switch(string joint)
            {
                return lookup.Ik(side.Japanese + joint + "ＩＫ", side.Japanese + joint + "IK");
            }
        }

        internal LegSample Sample(float frame, Transform3D root)
        {
            var footController = root * _ikParent.Pose.Around(_ikParentOrigin) * _footIk.Pose.Around(_ankle.Origin);
            var target = footController * _ankle.Origin;
            if (_footSwitch?.Sample(frame) == false)
                return new(footController, target, null);

            var rig = _body._rig;
            var inverse = rig.GetBoneGlobalPose(_thigh.Parent).AffineInverse();
            var thigh = rig.GetBonePose(_thigh.Index);
            Vector3 knee = inverse * rig.GetBoneGlobalPose(_shin.Index).Origin;
            Vector3 ankle = inverse * rig.GetBoneGlobalPose(_ankle.Index).Origin;

            return new(footController, target, new(inverse, thigh, knee, ankle));
        }

        internal LegReach MeasureReach(in LegSample sample, Transform3D root)
        {
            if (sample.Chain is not { } chain)
                return default;

            float legLength = chain.UpperLength + chain.LowerLength;
            Vector3 reach = chain.ParentInverse * sample.Target - chain.Thigh.Origin;
            float contact = 0f;
            if (_footIk != Channel.Neutral || _ikParent != Channel.Neutral)
            {
                float units = (chain.ParentInverse.Basis * Vector3.Up).Length();
                float clearance = (sample.Target.Y - (root * _ankle.Origin).Y) * units;
                contact = 1f - Mathf.SmoothStep(legLength * GroundedLiftFraction, legLength * AirborneLiftFraction, clearance);
            }

            return new(chain.ParentInverse.Basis, reach, legLength, contact);
        }

        internal void Apply(float frame, in LegSample sample)
        {
            var rig = _body._rig;
            if (sample.Chain is { } chain)
                Solve(chain, sample.Target);

            bool footEnabled = sample.Chain.HasValue;
            Joint? aimToe = _toeSwitch?.Sample(frame) == false ? null : _toe;
            if ((footEnabled && _hasFootOrientation) || aimToe is not null)
                PoseAnkle(sample.FootController, footEnabled, aimToe);

            _toe?.Apply(rig, _toeDeformation.Pose);
            Vector3 thighShift = _thighOffset == Channel.Neutral ? Vector3.Zero : _thigh.ApplyOffset(rig, _thighOffset.Pose);
            if (_kneeOffset != Channel.Neutral)
                _shin.ApplyOffset(rig, _kneeOffset.Pose);
            if (_ankleOffset != Channel.Neutral)
                _ankle.ApplyOffset(rig, _ankleOffset.Pose);

            var thighRotation = _thigh.ReadRotationDelta(rig);
            if (thighShift != Vector3.Zero)
                thighShift = _thighParentRest * thighShift;
            if (_upperHip is { } upperHip)
                PoseHipHelper(upperHip, thighRotation, thighShift);

            if (_outerHip is { } outerHip)
                PoseHipHelper(outerHip, Quaternion.Identity.Slerp(thighRotation, 0.5f), thighShift * 0.5f);

            _kneecap?.Apply(rig, new(Vector3.Zero, Quaternion.Identity.Slerp(_shin.ReadRotationDelta(rig), 0.5f)));
        }

        private void PoseAnkle(Transform3D footController, bool footEnabled, Joint? aimToe)
        {
            var rig = _body._rig;
            var parent = rig.GetBoneGlobalPose(_ankle.Parent);
            // DEVIATION: standard foot IK constrains the ankle position only; Poser also preserves keyed foot orientation on the fitted AA2 rig.
            Quaternion rotation = footEnabled && _hasFootOrientation ? _ankle.LocalRotation(parent.Basis, footController.Basis.GetRotationQuaternion() * _ankleFk.Pose.Rotation) : rig.GetBonePoseRotation(_ankle.Index);
            if (aimToe is { } toe)
            {
                Vector3 endpoint = _ankleToToe + _ankleRestInverse * _toeEnd.Pose.Position;
                Vector3 current = rotation * (rig.GetBonePoseScale(_ankle.Index) * endpoint);
                var inverse = parent.AffineInverse();
                Vector3 toePosition = toe.Origin + _toeIk.Pose.Position;
                Vector3 target = inverse * (footController * toePosition) - rig.GetBonePosePosition(_ankle.Index);
                float currentLength = current.Length();
                float targetLength = target.Length();
                float fullReach = FullToeAimReach * currentLength;
                if (footEnabled && targetLength < fullReach)
                {
                    // A leg that cannot reach its target can pull the solved ankle too close to the toe control.
                    Vector3 keyedTarget = inverse.Basis * (footController.Basis * (toePosition - _ankle.Origin));
                    target = keyedTarget.Lerp(target, Mathf.SmoothStep(0f, fullReach, targetLength));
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
                        if (headingWeight < 1f)
                        {
                            Vector3 fallback = ToeHeadingFallback(currentDirection, inverse.Basis, up, footEnabled);
                            targetHeading = fallback.Lerp(targetHeading.Normalized(), headingWeight);
                        }

                        float yaw = Mathf.Atan2(up.Dot(currentHeading.Cross(targetHeading)), currentHeading.Dot(targetHeading));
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
            }

            rig.SetBonePoseRotation(_ankle.Index, rotation.Normalized());
        }

        private Vector3 ToeHeadingFallback(Vector3 keyedHeading, Basis parentInverse, Vector3 up, bool footEnabled)
        {
            if (!footEnabled || Mathf.Abs(_footIk.Pose.Rotation.W) < 1f || Mathf.Abs(_ikParent.Pose.Rotation.W) < 1f || Mathf.Abs(_ankleFk.Pose.Rotation.W) < 1f)
                return keyedHeading;

            // Use the body's turn to resolve an ambiguous toe heading when the foot has no keyed rotation.
            var turn = _body._parent.Pose.Rotation * _body._center.Pose.Rotation;
            Vector3 bodyHeading = (parentInverse * (turn * Vector3.Back)).Slide(up);

            return bodyHeading.LengthSquared() > MinimumReach * MinimumReach ? bodyHeading.Normalized() : keyedHeading;
        }

        private void PoseHipHelper(Joint helper, Quaternion rotation, Vector3 thighShift)
        {
            // These skin joints are siblings of the thigh and must orbit its pivot.
            Vector3 offset = helper.Origin - _thigh.Origin;
            helper.Apply(_body._rig, new(thighShift + rotation * offset - offset, rotation));
        }

        private void Solve(in LegChain chain, Vector3 target)
        {
            var rig = _body._rig;
            var parent = rig.GetBoneGlobalPose(_thigh.Parent);
            var thigh = chain.Thigh;
            Vector3 reach = chain.ParentInverse.Basis * (target - parent.Origin) - thigh.Origin;
            float distance = reach.Length();
            Vector3 direction = distance > MinimumReach ? reach / distance : (chain.Ankle - thigh.Origin).Normalized();
            float upperLength = chain.UpperLength;
            float lowerLength = chain.LowerLength;
            float bounded = Mathf.Clamp(distance, Mathf.Max(Mathf.Abs(upperLength - lowerLength), MinimumReach), upperLength + lowerLength);
            float along = (upperLength * upperLength - lowerLength * lowerLength + bounded * bounded) / (2f * bounded);
            float perpendicular = Mathf.Sqrt(Mathf.Max(upperLength * upperLength - along * along, 0f));
            Vector3 bend = direction.Cross(thigh.Basis * _restLateral);
            if (bend.LengthSquared() < MinimumReach)
            {
                Vector3 forward = thigh.Basis * _restForward;
                bend = forward - direction * forward.Dot(direction);
            }

            Vector3 desiredKnee = thigh.Origin + direction * along + bend.Normalized() * perpendicular;
            Aim(rig, _thigh.Index, parent * chain.Knee, parent * desiredKnee);
            Aim(rig, _shin.Index, rig.GetBoneGlobalPose(_ankle.Index).Origin, parent * (thigh.Origin + direction * bounded));
        }
    }
}
