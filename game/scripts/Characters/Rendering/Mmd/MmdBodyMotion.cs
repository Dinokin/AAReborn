using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed partial class MmdBodyMotion
{
    private const float ReferenceLegLength = 9.42f;
    private const float ReferenceCenterHeight = 8f;
    private const float ReferenceGrooveOffset = 0.2f;
    private const float ReferenceArmSlopeDegrees = 37f;
    private const float WaistThighFraction = 0.6f;
    private const float WaistDepthRatio = 0.02f;
    private const float NeckPitchAtHeadFraction = 0.5f;
    private const float WaistBlendFraction = 1f / 3f;
    private const float FullWaistBlendAlignmentSquared = 0.0625f;
    private const float MinimumReach = 0.00001f;
    private readonly record struct Side(string Japanese, string Native, int LateralSign);
    private readonly Skeleton3D _rig;
    private readonly float _scale;
    private readonly Channel[] _channels;
    private readonly List<Binding> _bindings = [];
    private readonly Leg[] _legs;
    private readonly List<ArmIk> _armIk = [];
    private readonly Joint _root;
    private readonly Joint _hip;
    private readonly Joint _spine;
    private readonly Joint _chest;
    private readonly Joint _neck;
    private readonly Joint _head;
    private readonly Channel _parent;
    private readonly Channel _center;
    private readonly Channel _groove;
    private readonly Channel _waist;
    private readonly Channel _lowerBodyMotion;
    private readonly Channel _spineMotion;
    private readonly Channel _chestMotion;
    private readonly Channel _neckMotion;
    private readonly Channel _headMotion;
    private readonly bool _fitWaist;
    private readonly bool _hasLowerBodyRotation;
    private readonly Vector3 _centerPivot;
    private readonly Vector3 _groovePivot;
    private readonly Vector3 _waistPivot;

    internal int BoundTrackCount { get; }
    internal int LastFrame { get; }

    internal MmdBodyMotion(Skeleton3D skeleton, MmdTrackLookup lookup)
    {
        _rig = skeleton;
        _scale = TranslationScale(skeleton);
        var channels = new Dictionary<VmdMotion.Track, Channel>();
        _root = new(skeleton, "a01_N_Zentai_010");
        _hip = new(skeleton, "a01_J_Hip_010");
        _parent = Read("全ての親");
        _center = Read("センター");
        _groove = Read("グルーブ");
        _waist = Read("腰");
        _centerPivot = _root.Origin + Vector3.Up * (ReferenceCenterHeight * _scale);
        _groovePivot = _centerPivot + Vector3.Up * (ReferenceGrooveOffset * _scale);
        var lowerBody = new Joint(skeleton, "a01_J_Kosi_010");
        var thigh = new Joint(skeleton, "a01_J_UplegL_010");
        _waistPivot = new(_hip.Origin.X, Mathf.Lerp(lowerBody.Origin.Y, thigh.Origin.Y, WaistThighFraction), lowerBody.Origin.Z - (lowerBody.Origin.Y - _root.Origin.Y) * WaistDepthRatio);
        _lowerBodyMotion = Read("下半身");
        Bind(lowerBody, _lowerBodyMotion);
        _spine = Bone("Spin_010");
        _chest = Bone("Spin_020");
        _spineMotion = Read("上半身");
        _chestMotion = Read("上半身2", "上半身２");
        var upperChest = OptionalBone("Spin_021");
        var upperSpine = upperChest is null ? Channel.Neutral : Read("上半身3", "上半身３");
        _hasLowerBodyRotation = _lowerBodyMotion.HasMotion(includeTranslation: false);
        _fitWaist = _chest.Parent == _spine.Index && (_hasLowerBodyRotation || _spineMotion.HasMotion(includeTranslation: false)) && !_chestMotion.HasMotion(includeTranslation: true) && !upperSpine.HasMotion(includeTranslation: true);
        if (upperSpine != Channel.Neutral)
            Bind(upperChest, upperSpine);

        _neck = Bone("Neck_01");
        _head = Bone("Neck_03");
        _neckMotion = Read("首");
        _headMotion = Read("頭");
        var left = new Side("左", "L", 1);
        var right = new Side("右", "R", -1);
        BindArm(left);
        BindArm(right);
        _legs = [new(this, left, Read, lookup), new(this, right, Read, lookup)];
        _channels = [.. channels.Values];
        BoundTrackCount = _channels.Length;
        foreach (var track in channels.Keys)
            LastFrame = Math.Max(LastFrame, track.LastFrame);

        foreach (var arm in _armIk)
        {
            BoundTrackCount += arm.SwitchCount;
            LastFrame = Math.Max(LastFrame, arm.LastSwitchFrame);
        }

        foreach (var leg in _legs)
        {
            BoundTrackCount += leg.SwitchCount;
            LastFrame = Math.Max(LastFrame, leg.LastSwitchFrame);
        }

        Channel Read(string name, string? alias = null)
        {
            if (lookup.Bone(name, alias) is not { } track)
                return Channel.Neutral;

            if (!channels.TryGetValue(track, out var channel))
            {
                channel = new(track);
                channels.Add(track, channel);
            }

            return channel;
        }

        void BindArm(Side side)
        {
            Channel shoulderParent = Read(side.Japanese + "肩P", side.Japanese + "肩Ｐ");
            Channel shoulder = Read(side.Japanese + "肩");
            Channel shoulderChild = Read(side.Japanese + "肩C", side.Japanese + "肩Ｃ");
            Channel upperArm = Read(side.Japanese + "腕");
            Channel upperTwist = Read(side.Japanese + "腕捩", side.Japanese + "腕捻");
            Channel elbow = Read(side.Japanese + "ひじ", side.Japanese + "肘");
            Channel wristTwist = Read(side.Japanese + "手捩", side.Japanese + "手捻");
            var arm = Bone($"Arm{side.Native}_01");
            var forearm = Bone($"Ude{side.Native}_01");
            var elbowSkin = OptionalBone($"Hiji{side.Native}_01");
            var hand = Bone($"Hand{side.Native}_01");
            float slope = Mathf.DegToRad(ReferenceArmSlopeDegrees);
            var referenceDirection = new Vector3(side.LateralSign * Mathf.Cos(slope), -Mathf.Sin(slope), 0f);
            var armCorrection = new Quaternion((forearm.Origin - arm.Origin).Normalized(), referenceDirection);
            var collar = Bone($"Arm{side.Native}_00");
            // The neck and shoulder skin already descend from the upper chest, but the arm sockets are its siblings.
            PivotMotion? collarSpine = upperChest is { } chest && upperSpine != Channel.Neutral ? new(upperSpine, collar.Origin - chest.Origin) : null;
            _bindings.Add(new(collar, new(Quaternion.Identity, Quaternion.Identity), [shoulderParent, shoulder], collarSpine));
            Bind(OptionalBone($"Kata{side.Native}_01"), shoulderParent, shoulder);
            Bind(arm, new Calibration(Quaternion.Identity, armCorrection), new Influence(shoulderParent, -1f), shoulderChild, upperArm, upperTwist);
            var calibrated = new Calibration(armCorrection, armCorrection);
            if (OptionalBone($"Arm{side.Native}_02") is { } upperArmSkin)
                Bind(upperArmSkin, calibrated, new Influence(upperTwist, -0.5f), Read(side.Japanese + "腕捩2", side.Japanese + "腕捻2"));
            Bind(forearm, calibrated, elbow);
            Bind(elbowSkin, calibrated, new Influence(elbow, 0.5f));
            if (OptionalBone($"Ude{side.Native}_02") is { } forearmSkin)
                Bind(forearmSkin, calibrated, new Influence(wristTwist, 0.5f), Read(side.Japanese + "手捩2", side.Japanese + "手捻2"));
            if (OptionalBone($"Tekubi{side.Native}_01") is { } wristSkin)
                Bind(wristSkin, calibrated, new Influence(wristTwist, 0.5f), Read(side.Japanese + "手捩3", side.Japanese + "手捻3"));
            Bind(hand, calibrated, wristTwist, Read(side.Japanese + "手首"));
            // mmd_tools_helper names the root-level two-link wrist target after the last link, the elbow.
            string armTarget = $"elbow_IK_{side.Native}";
            Channel target = Read(armTarget);
            if (target != Channel.Neutral)
                _armIk.Add(new(skeleton, new(arm, forearm, hand, elbowSkin), new(arm.Origin + armCorrection * (hand.Origin - arm.Origin), target), lookup.Ik(armTarget)));
            BindFinger("親指", "Oya", 0);
            BindFinger("人指", "Hito", 1);
            BindFinger("中指", "Naka", 1);
            BindFinger("薬指", "Kusuri", 1);
            BindFinger("小指", "Ko", 1);

            void BindFinger(string finger, string native, int firstSegment)
            {
                const string fullWidthDigits = "０１２３";
                var name = side.Japanese + finger;
                for (int segment = 0; segment < 3; segment++)
                {
                    if (OptionalBone($"{native}{side.Native}_0{segment + 1}") is not { } fingerJoint)
                        continue;

                    int digit = firstSegment + segment;
                    Bind(fingerJoint, calibrated, Read(name + fullWidthDigits[digit], name + digit));
                }
            }
        }
    }

    internal static float TranslationScale(Skeleton3D rig)
    {
        var thigh = new Joint(rig, "a01_J_UplegL_010");
        var shin = new Joint(rig, "a01_J_LegL_01");
        var foot = Ankle(rig, "L");

        return (thigh.Origin.DistanceTo(shin.Origin) + shin.Origin.DistanceTo(foot.Origin)) / ReferenceLegLength;
    }

    internal static Vector3 ToScenePosition(Vector3 source)
    {
        return new(source.X, source.Y, -source.Z);
    }

    internal static Quaternion ToSceneRotation(Quaternion source)
    {
        return new(-source.X, -source.Y, source.Z, source.W);
    }

    internal void Apply(float frame, RayCast3D? stageSupport)
    {
        foreach (var channel in _channels)
            channel.Sample(frame, _scale);

        _root.Apply(_rig, _parent.Pose);
        var center = _center.Pose.Around(_centerPivot) * _groove.Pose.Around(_groovePivot) * _waist.Pose.Around(_waistPivot);
        _hip.Apply(_rig, new(center * _hip.Origin - _hip.Origin, center.Basis.GetRotationQuaternion()));
        foreach (var binding in _bindings)
            binding.Apply(_rig);
        ApplyNeck();
        ApplySpine();

        var root = _parent.Pose.Around(_root.Origin);
        var leftFoot = _legs[0].Sample(frame, root);
        var rightFoot = _legs[1].Sample(frame, root);
        // DEVIATION: move the AA2 pelvis toward near-ground targets before its knees run out of reach.
        var pelvisShift = FitPelvis(_legs[0].MeasureReach(leftFoot, root), _legs[1].MeasureReach(rightFoot, root));
        if (pelvisShift != Vector3.Zero)
            ShiftPelvis(pelvisShift);
        if (stageSupport is not null)
            SupportPelvis(stageSupport, pelvisShift);
        _legs[0].Apply(frame, leftFoot);
        _legs[1].Apply(frame, rightFoot);
        foreach (var arm in _armIk)
            arm.Apply(frame);
    }

    private void ApplySpine()
    {
        var spine = _spineMotion.Pose;
        var chest = _chestMotion.Pose;
        var waistRotation = _fitWaist ? FitWaistRotation(spine.Rotation) : spine.Rotation;
        var localWaist = _spine.LocalPose(spine with { Rotation = waistRotation });
        var localChest = _chest.LocalPose(chest);
        if (waistRotation != spine.Rotation)
            localChest = PreserveChestPose(_spine.PoseRotation(spine.Rotation), localWaist.Rotation, localChest);

        _spine.ApplyLocal(_rig, localWaist);
        _chest.ApplyLocal(_rig, localChest);
    }

    private Quaternion FitWaistRotation(Quaternion upper)
    {
        if (_hasLowerBodyRotation)
        {
            // DEVIATION: the AA2 waist connects the independently keyed MMD hips and chest.
            var lower = _lowerBodyMotion.Pose.Rotation;
            float alignment = upper.Dot(lower);
            // The shortest route between the two rotations changes at a half turn.
            float weight = WaistBlendFraction * Mathf.SmoothStep(0f, FullWaistBlendAlignmentSquared, alignment * alignment);

            return upper.Slerp(lower, weight);
        }

        float twistSquared = upper.Y * upper.Y + upper.W * upper.W;
        if ((upper.X == 0f && upper.Z == 0f) || twistSquared <= MinimumReach)
            return upper;

        // Without a lower-body rotation the waist carries the turn and shares the bend with the chest.
        var yaw = new Quaternion(0f, upper.Y, 0f, upper.W).Normalized();
        var bend = yaw.Inverse() * upper;
        float bendWeight = WaistBlendFraction * Mathf.SmoothStep(0f, FullWaistBlendAlignmentSquared, twistSquared);

        return yaw * bend.Slerp(Quaternion.Identity, bendWeight);
    }

    private Pose PreserveChestPose(Quaternion authoredWaistRotation, Quaternion fittedWaistRotation, Pose chest)
    {
        var parentBasis = _rig.GetBoneGlobalPose(_spine.Parent).Basis;
        var waistScale = Basis.FromScale(_rig.GetBonePoseScale(_spine.Index));
        var authoredWaist = parentBasis * new Basis(authoredWaistRotation) * waistScale;
        var posedWaist = parentBasis * new Basis(fittedWaistRotation) * waistScale;
        var inverse = posedWaist.Inverse();

        // Changing the waist pivot must preserve the chest's path through the character's nonuniform figure scale.
        var authoredChestRotation = (authoredWaist * new Basis(chest.Rotation)).GetRotationQuaternion();

        return new(inverse * (authoredWaist * chest.Position), (inverse * new Basis(authoredChestRotation)).GetRotationQuaternion());
    }

    private void ApplyNeck()
    {
        var neck = _neckMotion.Pose;
        var head = _headMotion.Pose;
        if (Mathf.Abs(neck.Rotation.X) > MinimumReach)
        {
            // DEVIATION: MMD applies all keyed neck pitch at its neck pivot; split it on AA2 to shorten the head's arc around the lower neck.
            var pitch = new Quaternion(neck.Rotation.X, 0f, 0f, neck.Rotation.W).Normalized();
            if (pitch.W == 0f && pitch.X < 0f)
                pitch = -pitch;

            var headPitch = Quaternion.Identity.Slerp(pitch, NeckPitchAtHeadFraction);
            neck = neck with { Rotation = neck.Rotation * headPitch.Inverse() };
            head = new Pose(Vector3.Zero, headPitch) * head;
        }

        _neck.Apply(_rig, neck);
        _head.Apply(_rig, head);
    }

    private static Vector3 FitPelvis(in LegReach left, in LegReach right)
    {
        var lowering = Vector3.Down * Mathf.Max(left.Lowering(), right.Lowering());
        var towardLeft = left.RemainingShift(lowering);
        var towardRight = right.RemainingShift(lowering);
        float leftWeight = towardLeft.LengthSquared();
        float rightWeight = towardRight.LengthSquared();
        float weight = leftWeight + rightWeight;
        if (weight <= MinimumReach * MinimumReach)
            return lowering;

        var adjustment = (towardLeft * leftWeight + towardRight * rightWeight) / weight;
        float allowed = Mathf.Min(left.LimitShift(lowering, adjustment), right.LimitShift(lowering, adjustment));

        return lowering + adjustment * allowed;
    }

    private void SupportPelvis(RayCast3D support, Vector3 pelvisShift)
    {
        var left = _rig.ToGlobal(_legs[0].HipPosition);
        var right = _rig.ToGlobal(_legs[1].HipPosition);
        var center = (left + right) * 0.5f;
        float radius = left.DistanceTo(right) * 0.5f;
        var rigBasis = _rig.GlobalBasis;
        float lift = ProbeSupport(support, center, radius, -(rigBasis * pelvisShift).Y);
        var slide = pelvisShift.Slide(Vector3.Up);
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
        var parent = _rig.GetBoneGlobalPose(_hip.Parent).Basis;
        _rig.SetBonePosePosition(_hip.Index, _rig.GetBonePosePosition(_hip.Index) + parent.Inverse() * shift);
    }

    private Joint Bone(string native)
    {
        return new(_rig, "a01_J_" + native);
    }

    private Joint? OptionalBone(string native)
    {
        int index = _rig.FindBone("a01_J_" + native);

        return index < 0 ? null : new Joint(_rig, index);
    }

    private static Joint Ankle(Skeleton3D rig, string suffix)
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
            _bindings.Add(new(mapped, calibration, influences));
    }

    private readonly record struct Calibration(Quaternion Parent, Quaternion Bone);
    private readonly record struct PivotMotion(Channel Channel, Vector3 Offset)
    {
        internal Pose Sample()
        {
            var pose = Channel.Pose;

            return pose with { Position = pose.Position + pose.Rotation * Offset - Offset };
        }
    }

    private readonly record struct Pose(Vector3 Position, Quaternion Rotation)
    {
        internal static Pose Identity => new(Vector3.Zero, Quaternion.Identity);

        internal Transform3D Around(Vector3 pivot)
        {
            return new(new Basis(Rotation), Position + pivot - Rotation * pivot);
        }

        public static Pose operator *(Pose parent, Pose child)
        {
            return new(parent.Position + parent.Rotation * child.Position, parent.Rotation * child.Rotation);
        }
    }

    private sealed class Channel(VmdMotion.Track? track)
    {
        internal static readonly Channel Neutral = new(null);
        internal Pose Pose { get; private set; } = Pose.Identity;

        internal bool HasMotion(bool includeTranslation)
        {
            if (track is not null)
            {
                foreach (var key in track.Keys)
                {
                    var pose = key.Sample.Pose;
                    if (pose.Rotation.X != 0f || pose.Rotation.Y != 0f || pose.Rotation.Z != 0f || (includeTranslation && pose.Position != Vector3.Zero))
                        return true;
                }
            }

            return false;
        }

        internal void Sample(float frame, float scale)
        {
            var pose = track!.Sample(frame);
            Pose = new(ToScenePosition(pose.Position) * scale, ToSceneRotation(pose.Rotation));
        }
    }

    private readonly record struct Influence(Channel Channel, float Weight)
    {
        public static implicit operator Influence(Channel channel)
        {
            return new(channel, 1f);
        }

        internal Pose Sample()
        {
            var pose = Channel.Pose;
            if (Weight == 1f)
                return pose;

            // Append cancellation and mesh helper bones inherit rotation only.
            Quaternion rotation = Weight < 0 ? pose.Rotation.Inverse() : pose.Rotation;

            return new(Vector3.Zero, Mathf.Abs(Weight) == 1f ? rotation : Quaternion.Identity.Slerp(rotation, Mathf.Abs(Weight)));
        }
    }

    private sealed class Binding(Joint joint, Calibration calibration, Influence[] influences, PivotMotion? upstream = null)
    {
        private readonly Quaternion _parentInverse = calibration.Parent.Inverse();

        internal void Apply(Skeleton3D rig)
        {
            var pose = upstream?.Sample() ?? Pose.Identity;
            foreach (var influence in influences)
                pose *= influence.Sample();

            joint.Apply(rig, new(_parentInverse * pose.Position, _parentInverse * pose.Rotation * calibration.Bone));
        }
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

        internal Joint(Skeleton3D rig, string name) : this(rig, RequiredIndex(rig, name))
        {
        }

        private static int RequiredIndex(Skeleton3D rig, string name)
        {
            int index = rig.FindBone(name);
            if (index < 0)
                throw new InvalidDataException($"Character skeleton is missing MMD joint {name}.");

            return index;
        }

        internal Joint(Skeleton3D rig, int index)
        {
            Index = index;
            Parent = rig.GetBoneParent(index);
            var parentBasis = Parent < 0 ? Basis.Identity : rig.GetBoneGlobalRest(Parent).Basis;
            var rest = rig.GetBoneGlobalRest(index);
            Origin = rest.Origin;
            WorldRest = rest.Basis;
            var localRest = rig.GetBoneRest(index);
            _restPosition = localRest.Origin;
            _parentInverse = parentBasis.Inverse();
            var parentRotation = parentBasis.GetRotationQuaternion();
            _parentInverseRotation = parentRotation.Inverse();
            _restRotation = parentRotation * localRest.Basis.GetRotationQuaternion();
            _restInverseRotation = _restRotation.Inverse();
        }

        internal void Apply(Skeleton3D rig, Pose pose)
        {
            ApplyLocal(rig, LocalPose(pose));
        }

        internal void ApplyLocal(Skeleton3D rig, Pose pose)
        {
            rig.SetBonePosePosition(Index, pose.Position);
            rig.SetBonePoseRotation(Index, pose.Rotation);
        }

        internal Pose LocalPose(Pose pose)
        {
            return new(_restPosition + _parentInverse * pose.Position, PoseRotation(pose.Rotation));
        }

        internal Quaternion PoseRotation(Quaternion rotation)
        {
            return (_parentInverseRotation * rotation * _restRotation).Normalized();
        }

        internal Quaternion ReadRotationDelta(Skeleton3D rig)
        {
            return _parentInverseRotation.Inverse() * rig.GetBonePoseRotation(Index) * _restInverseRotation;
        }

        internal Quaternion LocalRotation(Basis parentBasis, Quaternion worldDelta)
        {
            return parentBasis.GetRotationQuaternion().Inverse() * worldDelta * _restRotation;
        }

        internal Vector3 ApplyOffset(Skeleton3D rig, Pose offset)
        {
            var rotation = rig.GetBonePoseRotation(Index);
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

    private static void Aim(Skeleton3D rig, int joint, Vector3 endpoint, Vector3 target)
    {
        var inverse = rig.GetBoneGlobalPose(rig.GetBoneParent(joint)).AffineInverse();
        var pivot = rig.GetBonePosePosition(joint);
        Vector3 current = inverse * endpoint - pivot;
        Vector3 desired = inverse * target - pivot;
        if (desired.LengthSquared() <= MinimumReach * MinimumReach)
            return;

        var correction = new Quaternion(current.Normalized(), desired.Normalized());
        rig.SetBonePoseRotation(joint, (correction * rig.GetBonePoseRotation(joint)).Normalized());
    }

    private readonly record struct ArmChain(Joint Arm, Joint Elbow, Joint Wrist, Joint? ElbowSkin);
    private readonly record struct ArmTarget(Vector3 Origin, Channel Channel);

    private sealed class ArmIk(Skeleton3D rig, ArmChain chain, ArmTarget target, VmdMotion.IkTrack? enabled)
    {
        internal int SwitchCount => enabled is null ? 0 : 1;
        internal int LastSwitchFrame => enabled?.LastFrame ?? 0;
        internal void Apply(float frame)
        {
            if (enabled?.Sample(frame) == false)
                return;

            var parent = rig.GetBoneGlobalPose(chain.Arm.Parent);
            var inverse = parent.AffineInverse();
            var arm = rig.GetBonePosePosition(chain.Arm.Index);
            var elbow = inverse * rig.GetBoneGlobalPose(chain.Elbow.Index).Origin;
            var wrist = inverse * rig.GetBoneGlobalPose(chain.Wrist.Index).Origin;
            var reach = inverse * (target.Origin + target.Channel.Pose.Position) - arm;
            float distance = reach.Length();
            Vector3 direction = distance > MinimumReach ? reach / distance : (wrist - arm).Normalized();
            float armLength = arm.DistanceTo(elbow);
            float forearmLength = elbow.DistanceTo(wrist);
            float bounded = Mathf.Clamp(distance, Mathf.Max(Mathf.Abs(armLength - forearmLength), MinimumReach), armLength + forearmLength);
            float along = (armLength * armLength - forearmLength * forearmLength + bounded * bounded) / (2f * bounded);
            float perpendicular = Mathf.Sqrt(Mathf.Max(armLength * armLength - along * along, 0f));
            Vector3 bend = (elbow - arm).Slide(direction);
            if (bend.LengthSquared() < MinimumReach)
            {
                bend = (inverse.Basis * Vector3.Forward).Slide(direction);
                if (bend.LengthSquared() < MinimumReach)
                    bend[(int)direction.Abs().MinAxisIndex()] = 1f;
            }

            Aim(rig, chain.Arm.Index, parent * elbow, parent * (arm + direction * along + bend.Normalized() * perpendicular));
            var elbowBefore = rig.GetBonePoseRotation(chain.Elbow.Index);
            Aim(rig, chain.Elbow.Index, rig.GetBoneGlobalPose(chain.Wrist.Index).Origin, parent * (arm + direction * bounded));
            if (chain.ElbowSkin is { } skin)
            {
                var turn = rig.GetBonePoseRotation(chain.Elbow.Index) * elbowBefore.Inverse();
                rig.SetBonePoseRotation(skin.Index, (Quaternion.Identity.Slerp(turn, 0.5f) * rig.GetBonePoseRotation(skin.Index)).Normalized());
            }
        }
    }
}
