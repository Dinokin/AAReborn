using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdBodyMotion
{
    private const float ReferenceLegLength = 9.42f;
    private const float ReferenceCenterHeight = 8f;
    private const float ReferenceGrooveOffset = 0.2f;
    private const float ReferenceUpperArmSlopeDegrees = 30f;
    private const float ReferenceForearmSlopeDegrees = 40f;
    private const float ReferencePalmSlopeDegrees = 41f;
    private const float ReferencePalmYawDegrees = 2f;
    private const float ReferencePalmRollDegrees = 12.5f;
    private const float ReferenceFingerSlopeDegrees = 5f;
    private const float IndexSplayDegrees = -8f;
    private const float IndexSplayFullCurlDegrees = 55f;
    private const float ReferenceArmIkSlopeDegrees = 37f;
    private const float WaistThighFraction = 0.6f;
    private const float WaistDepthRatio = 0.02f;
    private const float NeckPitchAtHeadFraction = 0.5f;
    private const float WaistBlendFraction = 1f / 3f;
    private const float FullWaistBlendAlignmentSquared = 0.0625f;
    private const float MinimumReach = 0.00001f;
    private const float ReliableBend = 0.24f;
    private const float AmbiguousBend = 0.11f;
    private const float ArmReachReserve = 0.99f;
    private const float MaximumShoulderSwing = 0.24f;
    private const float MaximumChestReachFraction = 0.10f;
    private const float ReferenceUpperArmFraction = 0.585f;
    private const float CloseWristDistanceFraction = 0.15f;
    private const float OpenWristDistanceFraction = 0.37f;
    private const float CrossedWristFadeFraction = 0.035f;
    private const float HandSeparationFit = 0.5f;
    private static readonly Vector2 BendConfidence = new(AmbiguousBend, ReliableBend);
    private readonly List<ArmIk> _armIk = [];
    private readonly float _armLength;
    private readonly Binding?[] _bindingByBone;
    private readonly List<Binding> _bindings = [];
    private readonly Channel _center;
    private readonly Vector3 _centerPivot;
    private readonly Channel[] _channels;
    private readonly Joint _chest;
    private readonly Channel _chestMotion;
    private readonly bool _fitWaist;
    private readonly Channel _groove;
    private readonly Vector3 _groovePivot;
    private readonly bool _hasLowerBodyRotation;
    private readonly Joint _head;
    private readonly Channel _headMotion;
    private readonly Joint _hip;
    private readonly ArmChain _leftArm;
    private readonly Leg[] _legs;
    private readonly Channel _lowerBodyMotion;
    private readonly Joint _neck;
    private readonly Channel _neckMotion;
    private readonly Channel _parent;
    private readonly CharacterSkeleton _rig;
    private readonly ArmChain _rightArm;
    private readonly Joint _root;
    private readonly float _scale;
    private readonly Joint _spine;
    private readonly Channel _spineMotion;
    private readonly Channel _waist;
    private readonly Vector3 _waistPivot;

    internal MmdBodyMotion(CharacterSkeleton skeleton, MmdTrackLookup lookup)
    {
        _rig = skeleton;
        _scale = TranslationScale(skeleton);
        var channels = new Dictionary<VmdMotion.Track, Channel>();
        _root = new Joint(skeleton, "a01_N_Zentai_010");
        _hip = new Joint(skeleton, "a01_J_Hip_010");
        _parent = Read("全ての親");
        _center = Read("センター");
        _groove = Read("グルーブ");
        _waist = Read("腰");
        _centerPivot = _root.Origin + Vector3.Up * (ReferenceCenterHeight * _scale);
        _groovePivot = _centerPivot + Vector3.Up * (ReferenceGrooveOffset * _scale);
        var lowerBody = new Joint(skeleton, "a01_J_Kosi_010");
        var thigh = new Joint(skeleton, "a01_J_UplegL_010");
        _waistPivot = new Vector3(_hip.Origin.X, Mathf.Lerp(lowerBody.Origin.Y, thigh.Origin.Y, WaistThighFraction), lowerBody.Origin.Z - (lowerBody.Origin.Y - _root.Origin.Y) * WaistDepthRatio);
        _lowerBodyMotion = Read("下半身");
        Bind(lowerBody, _lowerBodyMotion);
        _spine = Bone("Spin_010");
        _chest = Bone("Spin_020");
        _spineMotion = Read("上半身");
        _chestMotion = Read("上半身2", "上半身２");
        Joint? upperChest = OptionalBone("Spin_021");
        Channel upperSpine = upperChest is null ? Channel.Neutral : Read("上半身3", "上半身３");
        _hasLowerBodyRotation = _lowerBodyMotion.HasMotion(false);
        _fitWaist = _chest.Parent == _spine.Index && (_hasLowerBodyRotation || _spineMotion.HasMotion(false)) && !_chestMotion.HasMotion(true) && !upperSpine.HasMotion(true);

        if (upperSpine != Channel.Neutral)
            Bind(upperChest, upperSpine);

        _neck = Bone("Neck_01");
        _head = Bone("Neck_03");
        _neckMotion = Read("首");
        _headMotion = Read("頭");
        var left = new Side("左", "L", 1);
        var right = new Side("右", "R", -1);
        _leftArm = BindArm(left);
        _rightArm = BindArm(right);
        _armLength = (_leftArm.RestLength + _rightArm.RestLength) * 0.5f;
        _legs = [new Leg(this, left, Read, lookup), new Leg(this, right, Read, lookup)];
        _bindingByBone = new Binding[skeleton.GetBoneCount()];

        foreach (Binding binding in _bindings)
            _bindingByBone[binding.Index] = binding;

        _channels = [.. channels.Values];
        BoundTrackCount = _channels.Length;

        foreach (VmdMotion.Track track in channels.Keys)
            LastFrame = Math.Max(LastFrame, track.LastFrame);

        foreach (ArmIk arm in _armIk)
        {
            BoundTrackCount += arm.SwitchCount;
            LastFrame = Math.Max(LastFrame, arm.LastSwitchFrame);
        }

        foreach (Leg leg in _legs)
        {
            BoundTrackCount += leg.SwitchCount;
            LastFrame = Math.Max(LastFrame, leg.LastSwitchFrame);
        }

        Channel Read(string name, string? alias = null)
        {
            if (lookup.Bone(name, alias) is not { } track)
                return Channel.Neutral;

            if (!channels.TryGetValue(track, out Channel? channel))
            {
                channel = new Channel(track);
                channels.Add(track, channel);
            }

            return channel;
        }

        ArmChain BindArm(Side side)
        {
            Channel shoulderParent = Read(side.Japanese + "肩P", side.Japanese + "肩Ｐ");
            Channel shoulder = Read(side.Japanese + "肩");
            Channel shoulderChild = Read(side.Japanese + "肩C", side.Japanese + "肩Ｃ");
            Channel upperArm = Read(side.Japanese + "腕");
            Channel upperTwist = Read(side.Japanese + "腕捩", side.Japanese + "腕捻");
            Channel elbow = Read(side.Japanese + "ひじ", side.Japanese + "肘");
            Channel wristTwist = Read(side.Japanese + "手捩", side.Japanese + "手捻");
            Joint arm = Bone($"Arm{side.Native}_01");
            Joint forearm = Bone($"Ude{side.Native}_01");
            Joint? elbowSkin = OptionalBone($"Hiji{side.Native}_01");
            Joint hand = Bone($"Hand{side.Native}_01");
            Vector3 upperDirection = (forearm.Origin - arm.Origin).Normalized();
            Quaternion upperCorrection = ArmCorrection(upperDirection, ReferenceUpperArmSlopeDegrees);
            Quaternion forearmCorrection = ArmCorrection((hand.Origin - forearm.Origin).Normalized(), ReferenceForearmSlopeDegrees);
            Basis referencePalm = ReferencePalm(side);
            Quaternion handCorrection = PalmCorrection(hand, side, referencePalm, forearmCorrection);
            Joint collar = Bone($"Arm{side.Native}_00");
            // The neck and shoulder skin already descend from the upper chest, but the arm sockets are its siblings.
            PivotMotion? collarSpine = upperChest is { } chest && upperSpine != Channel.Neutral ? new PivotMotion(upperSpine, collar.Origin - chest.Origin) : null;
            _bindings.Add(new Binding(collar, new Calibration(Quaternion.Identity, Quaternion.Identity), [shoulderParent, shoulder], collarSpine));
            Bind(OptionalBone($"Kata{side.Native}_01"), shoulderParent, shoulder);
            Bind(arm, new Calibration(Quaternion.Identity, upperCorrection), new Influence(shoulderParent, -1f), shoulderChild, upperArm, upperTwist);
            var calibratedUpper = new Calibration(upperCorrection, upperCorrection);
            var calibratedForearm = new Calibration(forearmCorrection, forearmCorrection);
            var calibratedElbow = new Calibration(upperCorrection, forearmCorrection);

            if (OptionalBone($"Arm{side.Native}_02") is { } upperArmSkin)
                Bind(upperArmSkin, calibratedUpper, new Influence(upperTwist, -0.5f), Read(side.Japanese + "腕捩2", side.Japanese + "腕捻2"));

            Bind(forearm, calibratedElbow, elbow);
            Bind(elbowSkin, new Calibration(upperCorrection, upperCorrection.Slerp(forearmCorrection, 0.5f)), new Influence(elbow, 0.5f));

            if (OptionalBone($"Ude{side.Native}_02") is { } forearmSkin)
                Bind(forearmSkin, calibratedForearm, new Influence(wristTwist, 0.5f), Read(side.Japanese + "手捩2", side.Japanese + "手捻2"));

            if (OptionalBone($"Tekubi{side.Native}_01") is { } wristSkin)
                Bind(wristSkin, calibratedForearm, new Influence(wristTwist, 0.5f), Read(side.Japanese + "手捩3", side.Japanese + "手捻3"));

            Bind(hand, new Calibration(forearmCorrection, handCorrection), wristTwist, Read(side.Japanese + "手首"));
            // mmd_tools_helper names the root-level two-link wrist target after the last link, the elbow.
            var armTarget = $"elbow_IK_{side.Native}";
            Channel target = Read(armTarget);
            var chain = new ArmChain(collar, arm, forearm, hand, elbowSkin);

            if (target != Channel.Neutral)
                _armIk.Add(new ArmIk(this, chain, new ArmTarget(arm.Origin + ArmCorrection(upperDirection, ReferenceArmIkSlopeDegrees) * (hand.Origin - arm.Origin), target), lookup.Ik(armTarget)));

            BindFinger("親指", "Oya", 0);
            BindFinger("人指", "Hito", 1, true);
            BindFinger("中指", "Naka", 1);
            BindFinger("薬指", "Kusuri", 1);
            BindFinger("小指", "Ko", 1);

            return chain;

            void BindFinger(string finger, string native, int firstSegment, bool splayWithCurl = false)
            {
                const string fullWidthDigits = "０１２３";
                string name = side.Japanese + finger;
                Joint? first = OptionalBone($"{native}{side.Native}_01");
                Joint? second = OptionalBone($"{native}{side.Native}_02");
                Joint? third = OptionalBone($"{native}{side.Native}_03");
                Channel firstMotion = ReadSegment(first, firstSegment);
                Channel secondMotion = ReadSegment(second, firstSegment + 1);
                Channel thirdMotion = ReadSegment(third, firstSegment + 2);
                Quaternion correction = handCorrection;

                if (firstSegment != 0 && first is { } knuckle && second is not null && third is { } distal && (firstMotion.HasMotion(false) || secondMotion.HasMotion(false) || thirdMotion.HasMotion(false)))
                {
                    Vector3 nativeDirection = (distal.Origin - knuckle.Origin).Normalized();
                    Vector3 referenceDirection = referencePalm.X.Rotated(referencePalm.Y, side.LateralSign * Mathf.DegToRad(ReferenceFingerSlopeDegrees));
                    correction = new Quaternion(handCorrection * nativeDirection, referenceDirection) * handCorrection;
                }

                var calibratedKnuckle = new Calibration(handCorrection, correction);

                // The longer AA2 index needs room to pass the opposite palm as it curls.
                if (splayWithCurl && secondMotion != Channel.Neutral)
                    Bind(first, calibratedKnuckle, new Influence(secondMotion, 1f, referencePalm.Z * side.LateralSign), firstMotion);
                else
                    Bind(first, calibratedKnuckle, firstMotion);

                var calibratedFinger = new Calibration(correction, correction);
                Bind(second, calibratedFinger, secondMotion);
                Bind(third, calibratedFinger, thirdMotion);

                Channel ReadSegment(Joint? joint, int digit) => joint is null ? Channel.Neutral : Read(name + fullWidthDigits[digit], name + digit);
            }

            Quaternion ArmCorrection(Vector3 direction, float slopeDegrees)
            {
                float slope = Mathf.DegToRad(slopeDegrees);
                var referenceDirection = new Vector3(side.LateralSign * Mathf.Cos(slope), -Mathf.Sin(slope), 0f);

                return new Quaternion(direction, referenceDirection);
            }
        }
    }

    internal int BoundTrackCount { get; }
    internal int LastFrame { get; }

    private Quaternion PalmCorrection(Joint wrist, Side side, Basis referencePalm, Quaternion forearmCorrection)
    {
        if (OptionalBone($"Hito{side.Native}_01") is not { } index || OptionalBone($"Naka{side.Native}_01") is not { } middle || OptionalBone($"Ko{side.Native}_01") is not { } little)
            return forearmCorrection;

        // Use the knuckles to recover the palm plane independently of the forearm.
        Vector3 along = (middle.Origin - wrist.Origin).Normalized();
        Vector3 across = (index.Origin - little.Origin).Slide(along).Normalized();
        var nativePalm = new Basis(along, across, along.Cross(across));

        return (referencePalm * nativePalm.Transposed()).GetRotationQuaternion();
    }

    private static Basis ReferencePalm(Side side)
    {
        float slope = Mathf.DegToRad(ReferencePalmSlopeDegrees);
        float yaw = Mathf.DegToRad(ReferencePalmYawDegrees);
        var referenceAlong = new Vector3(side.LateralSign * Mathf.Cos(slope) * Mathf.Cos(yaw), -Mathf.Sin(slope) * Mathf.Cos(yaw), Mathf.Sin(yaw));
        Vector3 referenceAcross = Vector3.Back.Slide(referenceAlong).Normalized().Rotated(referenceAlong, -side.LateralSign * Mathf.DegToRad(ReferencePalmRollDegrees));

        return new Basis(referenceAlong, referenceAcross, referenceAlong.Cross(referenceAcross));
    }

    internal static float TranslationScale(CharacterSkeleton rig)
    {
        var thigh = new Joint(rig, "a01_J_UplegL_010");
        var shin = new Joint(rig, "a01_J_LegL_01");
        Joint foot = Ankle(rig, "L");

        return (thigh.Origin.DistanceTo(shin.Origin) + shin.Origin.DistanceTo(foot.Origin)) / ReferenceLegLength;
    }

    internal static Vector3 ToScenePosition(Vector3 source) => new(source.X, source.Y, -source.Z);

    internal static Quaternion ToSceneRotation(Quaternion source) => new(-source.X, -source.Y, source.Z, source.W);

    internal void Apply(float frame, RayCast3D? stageSupport)
    {
        foreach (Channel channel in _channels)
            channel.Sample(frame, _scale);

        const int rootAndHip = 2;
        Span<CharacterSkeleton.JointMotion> motions = stackalloc CharacterSkeleton.JointMotion[_bindings.Count + rootAndHip];
        motions[0] = _root.Motion(_parent.Pose);
        motions[1] = _hip.Motion(HipPose(_center.Pose, _groove.Pose, _waist.Pose));

        for (var index = 0; index < _bindings.Count; index++)
            motions[index + rootAndHip] = _bindings[index].Sample();

        _rig.SetMotions(motions);
        ApplyNeck();
        ApplySpine();

        Transform3D root = _parent.Pose.Around(_root.Origin);
        LegSample leftFoot = _legs[0].Sample(frame, root);
        LegSample rightFoot = _legs[1].Sample(frame, root);
        // DEVIATION: move the AA2 pelvis toward near-ground targets before its knees run out of reach.
        Vector3 pelvisShift = FitPelvis(_legs[0].MeasureReach(leftFoot, root, frame), _legs[1].MeasureReach(rightFoot, root, frame));

        if (pelvisShift != Vector3.Zero)
            ShiftPelvis(pelvisShift);

        if (stageSupport is not null)
            SupportPelvis(stageSupport, pelvisShift);

        _legs[0].Apply(frame, leftFoot);
        _legs[1].Apply(frame, rightFoot);

        if (_armIk.Count != 0)
            ApplyArms(frame, root);
        else
            FitCloseHands();
    }

    private void FitCloseHands()
    {
        Transform3D leftWrist = _rig.GetBoneGlobalPose(_leftArm.Wrist.Index);
        Transform3D rightWrist = _rig.GetBoneGlobalPose(_rightArm.Wrist.Index);
        Vector3 gap = leftWrist.Origin - rightWrist.Origin;
        float openWristDistance = _armLength * OpenWristDistanceFraction;

        if (gap.LengthSquared() >= openWristDistance * openWristDistance)
            return;

        Vector3 leftShoulder = _rig.GetBoneGlobalPose(_leftArm.Arm.Index).Origin;
        Vector3 rightShoulder = _rig.GetBoneGlobalPose(_rightArm.Arm.Index).Origin;
        Vector3 across = (leftShoulder - rightShoulder).Normalized();
        float order = Mathf.SmoothStep(0f, _armLength * CrossedWristFadeFraction, gap.Dot(across));

        if (order <= 0f)
            return;

        Vector3 leftElbow = _rig.GetBoneGlobalPose(_leftArm.Elbow.Index).Origin;
        Vector3 rightElbow = _rig.GetBoneGlobalPose(_rightArm.Elbow.Index).Origin;
        Vector3 difference = WristProportionOffset(leftElbow - leftShoulder, leftWrist.Origin - leftElbow) - WristProportionOffset(rightElbow - rightShoulder, rightWrist.Origin - rightElbow);
        float outward = difference.Dot(across);

        if (outward <= 0f)
            return;

        // Leave crossed wrists and isolated hand gestures to their keys. A close pair can overrun when AA2 has proportionally longer forearms.
        float proximity = 1f - Mathf.SmoothStep(_armLength * CloseWristDistanceFraction, openWristDistance, gap.Length());
        Vector3 shift = across * (outward * HandSeparationFit * 0.5f * order * proximity);
        FitWrist(_leftArm, leftWrist, shift);
        FitWrist(_rightArm, rightWrist, -shift);
    }

    private static Vector3 WristProportionOffset(Vector3 upper, Vector3 lower)
    {
        float upperLength = upper.Length();
        float lowerLength = lower.Length();
        float difference = (upperLength + lowerLength) * ReferenceUpperArmFraction - upperLength;

        return (upper / upperLength - lower / lowerLength) * difference;
    }

    private void FitWrist(ArmChain chain, Transform3D wrist, Vector3 shift)
    {
        CharacterSkeleton.ChainPose joints = _rig.ReadChain(chain.Arm.Index, chain.Elbow.Index, chain.Wrist.Index);
        Transform3D parent = joints.Parent;
        Transform3D inverse = parent.AffineInverse();
        Vector3 shoulder = joints.Root.Origin;
        Vector3 elbow = inverse * joints.Middle;
        Vector3 hand = inverse * wrist.Origin;
        Vector3 offset = inverse.Basis * shift;
        Vector3 reach = hand + offset - shoulder;
        Vector3 direction = reach.Normalized();
        float upperLength = shoulder.DistanceTo(elbow);
        float lowerLength = elbow.DistanceTo(hand);
        float distance = Mathf.Clamp(reach.Length(), Mathf.Max(Mathf.Abs(upperLength - lowerLength), MinimumReach), upperLength + lowerLength);
        float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2f * distance);
        float radius = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - along * along));
        Vector3 bend = (elbow - shoulder).Slide(direction);

        if (bend.LengthSquared() < MinimumReach)
            return;

        AimArm(chain, parent, new ArmTargets(elbow, shoulder + direction * along + bend.Normalized() * radius, shoulder + direction * distance), 1f);
        Quaternion wristParent = _rig.GetBoneGlobalPose(chain.Wrist.Parent).Basis.GetRotationQuaternion();
        _rig.SetBonePoseRotation(chain.Wrist.Index, (wristParent.Inverse() * wrist.Basis.GetRotationQuaternion()).Normalized());
    }

    private void AimArm(ArmChain chain, Transform3D parent, ArmTargets targets, float weight)
    {
        Quaternion armBefore = _rig.GetBonePoseRotation(chain.Arm.Index);
        Quaternion elbowBefore = _rig.GetBonePoseRotation(chain.Elbow.Index);
        Aim(_rig, chain.Arm.Index, parent * targets.CurrentElbow, parent * targets.FittedElbow);
        Aim(_rig, chain.Elbow.Index, _rig.GetBoneGlobalPose(chain.Wrist.Index).Origin, parent * targets.Wrist);

        if (weight < 1f)
        {
            BlendJoint(_rig, chain.Arm, armBefore, weight);
            BlendJoint(_rig, chain.Elbow, elbowBefore, weight);
        }

        if (chain.ElbowSkin is { } skin)
        {
            Quaternion turn = _rig.GetBonePoseRotation(chain.Elbow.Index) * elbowBefore.Inverse();
            _rig.SetBonePoseRotation(skin.Index, (Quaternion.Identity.Slerp(turn, 0.5f) * _rig.GetBonePoseRotation(skin.Index)).Normalized());
        }
    }

    private void ApplyArms(float frame, Transform3D root)
    {
        Vector3 chestReach = Vector3.Zero;
        var count = 0;

        foreach (ArmIk arm in _armIk)
        {
            Vector3 shift = arm.Prepare(frame, root);

            if (arm.Weight <= 0f)
                continue;

            chestReach += shift;
            count++;
        }

        if (chestReach != Vector3.Zero)
        {
            CharacterSkeleton.JointState chest = _rig.ReadJoint(_chest.Index);
            Vector3 offset = chest.Parent.Basis.Inverse() * (chestReach / count);
            _rig.SetBonePosePosition(_chest.Index, chest.Position + offset);
        }

        foreach (ArmIk arm in _armIk)
            arm.Apply(frame);
    }

    private Pose HipPose(Pose center, Pose groove, Pose waist)
    {
        Transform3D transform = center.Around(_centerPivot) * groove.Around(_groovePivot) * waist.Around(_waistPivot);

        return new Pose(transform * _hip.Origin - _hip.Origin, transform.Basis.GetRotationQuaternion());
    }

    private Transform3D BaseBoneAt(int index, float frame)
    {
        int parentIndex = _rig.GetBoneParent(index);
        Transform3D parent = parentIndex < 0 ? Transform3D.Identity : BaseBoneAt(parentIndex, frame);

        return parent * LocalBoneAt(index, frame, parent.Basis);
    }

    private Transform3D LocalBoneAt(int index, float frame, Basis parentBasis)
    {
        Pose local;

        if (index == _root.Index)
        {
            local = _root.LocalPose(_parent.At(frame, _scale));
        }
        else if (index == _hip.Index)
        {
            local = _hip.LocalPose(HipPose(_center.At(frame, _scale), _groove.At(frame, _scale), _waist.At(frame, _scale)));
        }
        else if (index == _spine.Index)
        {
            Pose spine = _spineMotion.At(frame, _scale);
            local = _spine.LocalPose(FittedWaist(spine, _lowerBodyMotion.At(frame, _scale).Rotation));
        }
        else if (index == _chest.Index)
        {
            Pose spine = _spineMotion.At(frame, _scale);
            Pose waist = FittedWaist(spine, _lowerBodyMotion.At(frame, _scale).Rotation);
            local = _chest.LocalPose(_chestMotion.At(frame, _scale));

            if (waist.Rotation != spine.Rotation)
            {
                Quaternion fitted = _spine.PoseRotation(waist.Rotation);
                Vector3 scale = _rig.GetBonePoseScale(_spine.Index);
                Basis waistBasis = new Basis(fitted) * Basis.FromScale(scale);
                local = PreserveChestPose(new WaistGeometry(parentBasis * waistBasis.Inverse(), scale), _spine.PoseRotation(spine.Rotation), fitted, local);
            }
        }
        else if (_bindingByBone[index] is { } binding)
        {
            local = binding.LocalAt(frame, _scale);
        }
        else
        {
            return _rig.GetBonePose(index);
        }

        return new Transform3D(new Basis(local.Rotation) * Basis.FromScale(_rig.GetBonePoseScale(index)), local.Position);
    }

    private void ApplySpine()
    {
        Pose spine = _spineMotion.Pose;
        Pose chest = _chestMotion.Pose;
        Pose waist = FittedWaist(spine, _lowerBodyMotion.Pose.Rotation);
        Pose localWaist = _spine.LocalPose(waist);
        Pose localChest = _chest.LocalPose(chest);

        if (waist.Rotation != spine.Rotation)
        {
            CharacterSkeleton.JointState joint = _rig.ReadJoint(_spine.Index);
            var geometry = new WaistGeometry(joint.Parent.Basis, joint.Scale);
            localChest = PreserveChestPose(geometry, _spine.PoseRotation(spine.Rotation), localWaist.Rotation, localChest);
        }

        _rig.SetMotions([_spine.LocalMotion(localWaist), _chest.LocalMotion(localChest)]);
    }

    private Pose FittedWaist(Pose spine, Quaternion lower) => _fitWaist ? spine with { Rotation = FitWaistRotation(spine.Rotation, lower) } : spine;

    private Quaternion FitWaistRotation(Quaternion upper, Quaternion lower)
    {
        if (_hasLowerBodyRotation)
        {
            // DEVIATION: the AA2 waist connects the independently keyed MMD hips and chest.
            float alignment = upper.Dot(lower);
            // The shortest route between the two rotations changes at a half turn.
            float weight = WaistBlendFraction * Mathf.SmoothStep(0f, FullWaistBlendAlignmentSquared, alignment * alignment);

            return upper.Slerp(lower, weight);
        }

        float twistSquared = upper.Y * upper.Y + upper.W * upper.W;

        if ((upper.X == 0f && upper.Z == 0f) || twistSquared <= MinimumReach)
            return upper;

        // Without a lower-body rotation the waist carries the turn and shares the bend with the chest.
        Quaternion yaw = new Quaternion(0f, upper.Y, 0f, upper.W).Normalized();
        Quaternion bend = yaw.Inverse() * upper;
        float bendWeight = WaistBlendFraction * Mathf.SmoothStep(0f, FullWaistBlendAlignmentSquared, twistSquared);

        return yaw * bend.Slerp(Quaternion.Identity, bendWeight);
    }

    private static Pose PreserveChestPose(WaistGeometry geometry, Quaternion authoredWaistRotation, Quaternion fittedWaistRotation, Pose chest)
    {
        var waistScale = Basis.FromScale(geometry.Scale);
        Basis authoredWaist = geometry.ParentBasis * new Basis(authoredWaistRotation) * waistScale;
        Basis posedWaist = geometry.ParentBasis * new Basis(fittedWaistRotation) * waistScale;
        Basis inverse = posedWaist.Inverse();

        // Changing the waist pivot must preserve the chest's path through the character's nonuniform figure scale.
        Quaternion authoredChestRotation = (authoredWaist * new Basis(chest.Rotation)).GetRotationQuaternion();

        return new Pose(inverse * (authoredWaist * chest.Position), (inverse * new Basis(authoredChestRotation)).GetRotationQuaternion());
    }

    private void ApplyNeck()
    {
        Pose neck = _neckMotion.Pose;
        Pose head = _headMotion.Pose;

        if (Mathf.Abs(neck.Rotation.X) > MinimumReach)
        {
            // DEVIATION: MMD applies all keyed neck pitch at its neck pivot; split it on AA2 to shorten the head's arc around the lower neck.
            Quaternion pitch = new Quaternion(neck.Rotation.X, 0f, 0f, neck.Rotation.W).Normalized();

            if (pitch.W == 0f && pitch.X < 0f)
                pitch = -pitch;

            Quaternion headPitch = Quaternion.Identity.Slerp(pitch, NeckPitchAtHeadFraction);
            neck = neck with { Rotation = neck.Rotation * headPitch.Inverse() };
            head = new Pose(Vector3.Zero, headPitch) * head;
        }

        _rig.SetMotions([_neck.Motion(neck), _head.Motion(head)]);
    }

    private static Vector3 FitPelvis(in LegReach left, in LegReach right)
    {
        Vector3 lowering = Vector3.Down * Mathf.Max(left.Lowering(), right.Lowering());
        Vector3 towardLeft = left.RemainingShift(lowering);
        Vector3 towardRight = right.RemainingShift(lowering);
        float leftWeight = towardLeft.LengthSquared();
        float rightWeight = towardRight.LengthSquared();
        float weight = leftWeight + rightWeight;

        if (weight <= MinimumReach * MinimumReach)
            return lowering;

        Vector3 adjustment = (towardLeft * leftWeight + towardRight * rightWeight) / weight;
        float allowed = Mathf.Min(left.LimitShift(lowering, adjustment), right.LimitShift(lowering, adjustment));

        return lowering + adjustment * allowed;
    }

    private void SupportPelvis(RayCast3D support, Vector3 pelvisShift)
    {
        Vector3 left = _rig.ToGlobal(_legs[0].HipPosition);
        Vector3 right = _rig.ToGlobal(_legs[1].HipPosition);
        Vector3 center = (left + right) * 0.5f;
        float radius = left.DistanceTo(right) * 0.5f;
        Basis rigBasis = _rig.GlobalBasis;
        float lift = ProbeSupport(support, center, radius, -(rigBasis * pelvisShift).Y);
        Vector3 slide = pelvisShift.Slide(Vector3.Up);

        if (slide != Vector3.Zero)
        {
            float originalLift = ProbeSupport(support, center - rigBasis * slide, radius, -pelvisShift.Y * rigBasis.Y.Y);

            if (originalLift > Mathf.Max(0f, lift))
            {
                // Keep the original support when the lateral shift would carry the hips off a seat edge.
                ShiftPelvis(-slide);
                lift = originalLift;
            }
        }

        if (lift > 0f)
            ShiftPelvis(rigBasis.Inverse() * (Vector3.Up * lift));
    }

    private static float ProbeSupport(RayCast3D support, Vector3 center, float radius, float drop)
    {
        // Keep the uncorrected probe's upper reach so the pelvis can still find a raised seat.
        float extension = Mathf.Max(0f, drop);
        support.GlobalPosition = center + Vector3.Up * (radius + extension);
        support.TargetPosition = Vector3.Down * (2f * radius + extension);
        support.ForceRaycastUpdate();

        if (!support.IsColliding() || support.GetCollisionNormal().Y <= 0f)
            return 0f;

        return support.GetCollisionPoint().Y - (center.Y - radius);
    }

    private void ShiftPelvis(Vector3 shift)
    {
        CharacterSkeleton.JointState hip = _rig.ReadJoint(_hip.Index);
        _rig.SetBonePosePosition(_hip.Index, hip.Position + hip.Parent.Basis.Inverse() * shift);
    }

    private Joint Bone(string native) => new(_rig, "a01_J_" + native);

    private Joint? OptionalBone(string native)
    {
        int index = _rig.FindBone("a01_J_" + native);

        return index < 0 ? null : new Joint(_rig, index);
    }

    private static Joint Ankle(CharacterSkeleton rig, string suffix)
    {
        int index = rig.FindBone($"a01_J_Foot{suffix}_02");

        return index < 0 ? new Joint(rig, $"a01_J_Foot{suffix}_01") : new Joint(rig, index);
    }

    private void Bind(Joint? joint, params Influence[] influences)
    {
        Bind(joint, new Calibration(Quaternion.Identity, Quaternion.Identity), influences);
    }

    private void Bind(Joint? joint, Calibration calibration, params Influence[] influences)
    {
        if (joint is { } mapped)
            _bindings.Add(new Binding(mapped, calibration, influences));
    }

    private static void Aim(CharacterSkeleton rig, int joint, Vector3 endpoint, Vector3 target)
    {
        CharacterSkeleton.JointState state = rig.ReadJoint(joint);
        Transform3D inverse = state.Parent.AffineInverse();
        Vector3 current = inverse * endpoint - state.Position;
        Vector3 desired = inverse * target - state.Position;

        if (desired.LengthSquared() <= MinimumReach * MinimumReach)
            return;

        var correction = new Quaternion(current.Normalized(), desired.Normalized());
        rig.SetBonePoseRotation(joint, (correction * state.Rotation).Normalized());
    }

    private static void BlendJoint(CharacterSkeleton rig, Joint joint, Quaternion direct, float weight)
    {
        rig.SetBonePoseRotation(joint.Index, direct.Slerp(rig.GetBonePoseRotation(joint.Index), weight).Normalized());
    }

    private static Vector3 FitBendPlane(BendPlane plane, float frame, Func<float, Vector3> sample, Vector2 confidence)
    {
        const float interval = 0.25f;
        const int searchSteps = 12;
        float strength = plane.Keyed.Length();

        if (strength >= confidence.Y)
            return plane.Keyed / strength;

        Quaternion inverse = plane.ParentRotation.Inverse();
        float beforeFrame = frame;
        float afterFrame = frame;
        float grid = Mathf.Floor(frame / interval) * interval;
        Vector3 before = Find(grid, -interval);
        Vector3 after = Find(grid + interval, interval);
        Vector3 stable;

        if (before != Vector3.Zero && after != Vector3.Zero)
        {
            float t = Mathf.SmoothStep(beforeFrame, afterFrame, frame);
            stable = before.Rotated(plane.Axis, before.SignedAngleTo(after, plane.Axis) * t);
        }
        else if (before != Vector3.Zero || after != Vector3.Zero)
        {
            stable = before != Vector3.Zero ? before : after;
        }
        else
        {
            stable = plane.Forward.Slide(plane.Axis).Normalized();

            if (stable == Vector3.Zero)
            {
                stable[(int)plane.Axis.Abs().MinAxisIndex()] = 1f;
                stable = stable.Slide(plane.Axis).Normalized();
            }
        }

        float weight = Mathf.SmoothStep(confidence.X, confidence.Y, strength);

        return weight <= 0f ? stable : stable.Rotated(plane.Axis, stable.SignedAngleTo(plane.Keyed / strength, plane.Axis) * weight);

        Vector3 Find(float first, float delta)
        {
            for (var step = 0; step < searchSteps; step++)
            {
                float candidateFrame = first + delta * step;

                if (candidateFrame < 0f)
                    break;

                Vector3 candidate = sample(candidateFrame);

                if (candidate.LengthSquared() < confidence.Y * confidence.Y)
                    continue;

                Vector3 projected = (inverse * candidate).Slide(plane.Axis);

                if (projected.LengthSquared() < MinimumReach)
                    continue;

                if (delta < 0f)
                    beforeFrame = candidateFrame;
                else
                    afterFrame = candidateFrame;

                return projected.Normalized();
            }

            return Vector3.Zero;
        }
    }

    private readonly record struct Side(string Japanese, string Native, int LateralSign);

    private readonly record struct ArmTargets(Vector3 CurrentElbow, Vector3 FittedElbow, Vector3 Wrist);

    private readonly record struct WaistGeometry(Basis ParentBasis, Vector3 Scale);

    private readonly record struct Calibration(Quaternion Parent, Quaternion Bone);

    private readonly record struct PivotMotion(Channel Channel, Vector3 Offset)
    {
        internal Pose Sample() => WithPivot(Channel.Pose);

        internal Pose At(float frame, float scale) => WithPivot(Channel.At(frame, scale));

        private Pose WithPivot(Pose pose) => pose with { Position = pose.Position + pose.Rotation * Offset - Offset };
    }

    private readonly record struct Pose(Vector3 Position, Quaternion Rotation)
    {
        internal static Pose Identity => new(Vector3.Zero, Quaternion.Identity);

        internal Transform3D Around(Vector3 pivot) => new(new Basis(Rotation), Position + pivot - Rotation * pivot);

        public static Pose operator *(Pose parent, Pose child) => new(parent.Position + parent.Rotation * child.Position, parent.Rotation * child.Rotation);
    }

    private sealed class Channel(VmdMotion.Track? track)
    {
        internal static readonly Channel Neutral = new(null);
        internal Pose Pose { get; private set; } = Pose.Identity;

        internal bool HasMotion(bool includeTranslation)
        {
            if (track is not null)
                foreach (VmdMotion.Key<VmdMotion.BoneKey> key in track.Keys)
                {
                    VmdMotion.BonePose pose = key.Sample.Pose;

                    if (pose.Rotation.X != 0f || pose.Rotation.Y != 0f || pose.Rotation.Z != 0f || (includeTranslation && pose.Position != Vector3.Zero))
                        return true;
                }

            return false;
        }

        internal void Sample(float frame, float scale)
        {
            Pose = At(frame, scale);
        }

        internal Pose At(float frame, float scale)
        {
            if (track is null)
                return Pose.Identity;

            VmdMotion.BonePose pose = track.Sample(frame);

            return new Pose(ToScenePosition(pose.Position) * scale, ToSceneRotation(pose.Rotation));
        }
    }

    private readonly record struct Influence(Channel Channel, float Weight, Vector3 CurlSplayAxis = default)
    {
        public static implicit operator Influence(Channel channel) => new(channel, 1f);

        internal Pose Sample() => Weighted(Channel.Pose);

        internal Pose At(float frame, float scale) => Weighted(Channel.At(frame, scale));

        private Pose Weighted(Pose pose)
        {
            if (CurlSplayAxis != Vector3.Zero)
            {
                float curl = 2f * Mathf.Atan2(Mathf.Abs(pose.Rotation.Z), Mathf.Abs(pose.Rotation.W));
                float amount = Mathf.Min(1f, curl / Mathf.DegToRad(IndexSplayFullCurlDegrees));

                return new Pose(Vector3.Zero, new Quaternion(CurlSplayAxis, Mathf.DegToRad(IndexSplayDegrees) * (Weight * amount)));
            }

            if (Weight == 1f)
                return pose;

            // Append cancellation and mesh helper bones inherit rotation only.
            Quaternion rotation = Weight < 0 ? pose.Rotation.Inverse() : pose.Rotation;

            return new Pose(Vector3.Zero, Mathf.Abs(Weight) == 1f ? rotation : Quaternion.Identity.Slerp(rotation, Mathf.Abs(Weight)));
        }
    }

    private sealed class Binding(Joint joint, Calibration calibration, Influence[] influences, PivotMotion? upstream = null)
    {
        private readonly Quaternion _parentInverse = calibration.Parent.Inverse();
        internal int Index => joint.Index;

        internal CharacterSkeleton.JointMotion Sample()
        {
            Pose pose = upstream?.Sample() ?? Pose.Identity;

            foreach (Influence influence in influences)
                pose *= influence.Sample();


            return joint.LocalMotion(CalibratedLocal(pose));
        }

        internal Pose LocalAt(float frame, float scale)
        {
            Pose pose = upstream?.At(frame, scale) ?? Pose.Identity;

            foreach (Influence influence in influences)
                pose *= influence.At(frame, scale);

            return CalibratedLocal(pose);
        }

        private Pose CalibratedLocal(Pose pose) => joint.LocalPose(new Pose(_parentInverse * pose.Position, _parentInverse * pose.Rotation * calibration.Bone));
    }

    private readonly struct Joint
    {
        internal readonly int Index;
        internal readonly int Parent;
        internal readonly Vector3 Origin;
        internal readonly Basis WorldRest;
        private readonly Vector3 _restPosition;
        private readonly Basis _parentInverse;
        private readonly Quaternion _parentInverseRotation;
        private readonly Quaternion _restRotation;
        private readonly Quaternion _restInverseRotation;

        internal Joint(CharacterSkeleton rig, string name) : this(rig, RequiredIndex(rig, name))
        {
        }

        private static int RequiredIndex(CharacterSkeleton rig, string name)
        {
            int index = rig.FindBone(name);

            if (index < 0)
                throw new InvalidDataException($"Character skeleton is missing MMD joint {name}.");

            return index;
        }

        internal Joint(CharacterSkeleton rig, int index)
        {
            Index = index;
            Parent = rig.GetBoneParent(index);
            Basis parentBasis = Parent < 0 ? Basis.Identity : rig.GetBoneGlobalRest(Parent).Basis;
            Transform3D rest = rig.GetBoneGlobalRest(index);
            Origin = rest.Origin;
            WorldRest = rest.Basis;
            Transform3D localRest = rig.GetBoneRest(index);
            _restPosition = localRest.Origin;
            _parentInverse = parentBasis.Inverse();
            Quaternion parentRotation = parentBasis.GetRotationQuaternion();
            _parentInverseRotation = parentRotation.Inverse();
            _restRotation = parentRotation * localRest.Basis.GetRotationQuaternion();
            _restInverseRotation = _restRotation.Inverse();
        }

        internal void Apply(CharacterSkeleton rig, Pose pose)
        {
            rig.SetMotions([Motion(pose)]);
        }

        internal CharacterSkeleton.JointMotion Motion(Pose pose) => LocalMotion(LocalPose(pose));

        internal CharacterSkeleton.JointMotion LocalMotion(Pose local) => new(Index, local.Position, local.Rotation);

        internal Pose LocalPose(Pose pose) => new(_restPosition + _parentInverse * pose.Position, PoseRotation(pose.Rotation));

        internal Quaternion PoseRotation(Quaternion rotation) => (_parentInverseRotation * rotation * _restRotation).Normalized();

        internal Quaternion ReadRotationDelta(CharacterSkeleton rig) => _parentInverseRotation.Inverse() * rig.GetBonePoseRotation(Index) * _restInverseRotation;

        internal Quaternion LocalRotation(Basis parentBasis, Quaternion worldDelta) => parentBasis.GetRotationQuaternion().Inverse() * worldDelta * _restRotation;

        internal Vector3 ApplyOffset(CharacterSkeleton rig, Pose offset)
        {
            Quaternion rotation = rig.GetBonePoseRotation(Index);
            Vector3 shift = Vector3.Zero;

            if (offset.Position != Vector3.Zero)
            {
                shift = rotation * (_restInverseRotation * offset.Position);
                rig.SetBonePosePosition(Index, rig.GetBonePosePosition(Index) + shift);
            }

            if (offset.Rotation != Quaternion.Identity)
                rig.SetBonePoseRotation(Index, (rotation * _restInverseRotation * offset.Rotation * _restRotation).Normalized());

            return shift;
        }
    }

    private readonly record struct BendPlane(Vector3 Axis, Vector3 Keyed, Vector3 Forward, Quaternion ParentRotation);

    private readonly record struct ArmChain(Joint Collar, Joint Arm, Joint Elbow, Joint Wrist, Joint? ElbowSkin)
    {
        internal float RestLength => Arm.Origin.DistanceTo(Elbow.Origin) + Elbow.Origin.DistanceTo(Wrist.Origin);
    }

    private readonly record struct ArmTarget(Vector3 Origin, Channel Channel);

    private sealed class ArmIk(MmdBodyMotion body, ArmChain chain, ArmTarget target, VmdMotion.IkTrack? enabled)
    {
        private readonly CharacterSkeleton _rig = body._rig;
        private Func<float, Vector3>? _bendSample;
        private Vector3 _targetPosition;
        internal float Weight { get; private set; }
        internal int SwitchCount => enabled is null ? 0 : 1;
        internal int LastSwitchFrame => enabled?.LastFrame ?? 0;

        internal Vector3 Prepare(float frame, Transform3D root)
        {
            Weight = enabled?.FitWeight(frame) ?? 1f;

            if (Weight <= 0f)
                return Vector3.Zero;

            CharacterSkeleton rig = _rig;
            _targetPosition = root * (target.Origin + target.Channel.Pose.Position);
            CharacterSkeleton.ChainPose joints = rig.ReadChain(chain.Arm.Index, chain.Elbow.Index, chain.Wrist.Index);
            Transform3D parent = joints.Parent;
            Transform3D inverse = parent.AffineInverse();
            Vector3 shoulder = joints.Root.Origin;
            Vector3 elbow = inverse * joints.Middle;
            Vector3 wrist = inverse * joints.End;
            float length = shoulder.DistanceTo(elbow) + elbow.DistanceTo(wrist);
            Vector3 reach = inverse * _targetPosition - shoulder;
            float distance = reach.Length();
            float excess = distance - length * ArmReachReserve;

            if (excess <= 0f)
                return Vector3.Zero;

            CharacterSkeleton.JointState collar = rig.ReadJoint(chain.Collar.Index);
            Transform3D clavicleParent = collar.Parent.AffineInverse();
            Vector3 pivot = collar.Position;
            Vector3 current = clavicleParent * (parent * shoulder) - pivot;
            Vector3 motion = parent.Basis * (reach * (excess / distance));
            Vector3 desired = current + clavicleParent.Basis * motion;
            var swing = new Quaternion(current.Normalized(), desired.Normalized());
            float angle = Quaternion.Identity.AngleTo(swing);

            if (angle > MinimumReach)
            {
                float fit = Mathf.Min(1f, MaximumShoulderSwing / angle) * Weight;
                Quaternion rotation = Quaternion.Identity.Slerp(swing, fit) * collar.Rotation;
                rig.SetBonePoseRotation(chain.Collar.Index, rotation.Normalized());
            }

            Transform3D fittedParent = rig.GetBoneGlobalPose(chain.Arm.Parent);
            Vector3 remaining = fittedParent.AffineInverse() * _targetPosition - shoulder;
            float residual = Mathf.Max(0f, remaining.Length() - length);

            return fittedParent.Basis * (remaining.Normalized() * (Mathf.Min(residual, length * MaximumChestReachFraction) * Weight));
        }

        internal void Apply(float frame)
        {
            if (Weight <= 0f)
                return;

            CharacterSkeleton rig = _rig;
            CharacterSkeleton.ChainPose joints = rig.ReadChain(chain.Arm.Index, chain.Elbow.Index, chain.Wrist.Index);
            Transform3D parent = joints.Parent;
            Transform3D inverse = parent.AffineInverse();
            Vector3 arm = joints.Root.Origin;
            Vector3 elbow = inverse * joints.Middle;
            Vector3 wrist = inverse * joints.End;
            Vector3 reach = inverse * _targetPosition - arm;
            float distance = reach.Length();
            Vector3 direction = distance > MinimumReach ? reach / distance : (wrist - arm).Normalized();
            float armLength = arm.DistanceTo(elbow);
            float forearmLength = elbow.DistanceTo(wrist);
            float bounded = Mathf.Clamp(distance, Mathf.Max(Mathf.Abs(armLength - forearmLength), MinimumReach), armLength + forearmLength);
            float along = (armLength * armLength - forearmLength * forearmLength + bounded * bounded) / (2f * bounded);
            float perpendicular = Mathf.Sqrt(Mathf.Max(armLength * armLength - along * along, 0f));
            Vector3 bend = (elbow - arm).Normalized().Slide(direction);

            if (bend.LengthSquared() < ReliableBend * ReliableBend)
                bend = FitBendPlane(new BendPlane(direction, bend, inverse.Basis * Vector3.Forward, parent.Basis.GetRotationQuaternion()), frame, _bendSample ??= BendAt, BendConfidence);

            var targets = new ArmTargets(elbow, arm + direction * along + bend.Normalized() * perpendicular, arm + direction * bounded);
            body.AimArm(chain, parent, targets, Weight);
        }

        private Vector3 BendAt(float frame)
        {
            Transform3D parent = body.BaseBoneAt(chain.Arm.Parent, frame);
            Transform3D inverse = parent.AffineInverse();
            Vector3 arm = body.LocalBoneAt(chain.Arm.Index, frame, parent.Basis).Origin;
            Vector3 elbow = inverse * body.BaseBoneAt(chain.Elbow.Index, frame).Origin;
            Transform3D root = body._parent.At(frame, body._scale).Around(body._root.Origin);
            Vector3 reach = inverse * (root * (target.Origin + target.Channel.At(frame, body._scale).Position)) - arm;

            return parent.Basis.GetRotationQuaternion() * (elbow - arm).Normalized().Slide(reach.Normalized());
        }
    }
}