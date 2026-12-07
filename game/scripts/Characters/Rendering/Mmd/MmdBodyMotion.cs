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
    private readonly record struct Side(string Japanese, string Native, int LateralSign);
    private readonly Skeleton3D _rig;
    private readonly float _scale;
    private readonly Channel[] _channels;
    private readonly List<Binding> _bindings = [];
    private readonly Leg[] _legs;
    private readonly Joint _root;
    private readonly Joint _hip;
    private readonly Channel _parent;
    private readonly Channel _center;
    private readonly Channel _groove;
    private readonly Channel _waist;
    private readonly Vector3 _centerPivot;
    private readonly Vector3 _groovePivot;
    private readonly Vector3 _waistPivot;

    internal int BoundTrackCount { get; }
    internal int LastFrame { get; }

    internal MmdBodyMotion(Skeleton3D skeleton, VmdMotion motion)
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
        Bind(lowerBody, Read("下半身"));
        Bind(Bone("Spin_010"), Read("上半身"));
        Bind(Bone("Spin_020"), Read("上半身2", "上半身２"));
        Bind(Bone("Neck_01"), Read("首"));
        Bind(Bone("Neck_03"), Read("頭"));
        var left = new Side("左", "L", 1);
        var right = new Side("右", "R", -1);
        BindArm(left);
        BindArm(right);
        _legs = [new(this, left, Read, motion.Ik), new(this, right, Read, motion.Ik)];
        _channels = [.. channels.Values];
        BoundTrackCount = _channels.Length;
        foreach (var track in channels.Keys)
            LastFrame = Math.Max(LastFrame, track.LastFrame);

        foreach (var leg in _legs)
        {
            BoundTrackCount += leg.SwitchCount;
            LastFrame = Math.Max(LastFrame, leg.LastSwitchFrame);
        }

        Channel Read(string name, string? alias = null)
        {
            if (!motion.Bones.TryGetValue(name, out var track) && (alias is null || !motion.Bones.TryGetValue(alias, out track)))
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
            Channel upperArm = Read(side.Japanese + "腕");
            Channel upperTwist = Read(side.Japanese + "腕捩", side.Japanese + "腕捻");
            Channel elbow = Read(side.Japanese + "ひじ", side.Japanese + "肘");
            Channel wristTwist = Read(side.Japanese + "手捩", side.Japanese + "手捻");
            var arm = Bone($"Arm{side.Native}_01");
            var forearm = Bone($"Ude{side.Native}_01");
            float slope = Mathf.DegToRad(ReferenceArmSlopeDegrees);
            var referenceDirection = new Vector3(side.LateralSign * Mathf.Cos(slope), -Mathf.Sin(slope), 0f);
            var armCorrection = new Quaternion((forearm.Origin - arm.Origin).Normalized(), referenceDirection);
            Bind(Bone($"Arm{side.Native}_00"), shoulderParent, shoulder);
            Bind(OptionalBone($"Kata{side.Native}_01"), shoulderParent, shoulder);
            Bind(arm, new Calibration(Quaternion.Identity, armCorrection), new Influence(shoulderParent, -1f), upperArm, upperTwist);
            var calibrated = new Calibration(armCorrection, armCorrection);
            Bind(OptionalBone($"Arm{side.Native}_02"), calibrated, new Influence(upperTwist, -0.5f));
            Bind(forearm, calibrated, elbow);
            Bind(OptionalBone($"Hiji{side.Native}_01"), calibrated, new Influence(elbow, 0.5f));
            Bind(OptionalBone($"Ude{side.Native}_02"), calibrated, new Influence(wristTwist, 0.5f));
            Bind(OptionalBone($"Tekubi{side.Native}_01"), calibrated, new Influence(wristTwist, 0.5f));
            Bind(Bone($"Hand{side.Native}_01"), calibrated, wristTwist, Read(side.Japanese + "手首"));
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

        if (stageSupport is not null)
            SupportPelvis(stageSupport);
        foreach (var leg in _legs)
            leg.Apply(frame);
    }

    private void SupportPelvis(RayCast3D support)
    {
        var left = _rig.ToGlobal(_legs[0].HipPosition);
        var right = _rig.ToGlobal(_legs[1].HipPosition);
        var center = (left + right) * 0.5f;
        float radius = left.DistanceTo(right) * 0.5f;
        support.GlobalPosition = center + Vector3.Up * radius;
        support.TargetPosition = Vector3.Down * (2f * radius);
        support.ForceRaycastUpdate();
        if (!support.IsColliding() || support.GetCollisionNormal().Y <= 0f)
            return;

        // A retargeted deep sit can drive both hip sockets into the deck. Lift the pelvis before solving the planted feet.
        float lift = support.GetCollisionPoint().Y - (center.Y - radius);
        var parent = _rig.GlobalBasis * _rig.GetBoneGlobalPose(_rig.GetBoneParent(_hip.Index)).Basis;
        _rig.SetBonePosePosition(_hip.Index, _rig.GetBonePosePosition(_hip.Index) + parent.Inverse() * (Vector3.Up * lift));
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

    private sealed class Binding(Joint joint, Calibration calibration, Influence[] influences)
    {
        private readonly Quaternion _parentInverse = calibration.Parent.Inverse();

        internal void Apply(Skeleton3D rig)
        {
            var pose = Pose.Identity;
            foreach (var influence in influences)
                pose *= influence.Sample();

            joint.Apply(rig, new(_parentInverse * pose.Position, _parentInverse * pose.Rotation * calibration.Bone));
        }
    }

    private readonly struct Joint
    {
        internal readonly int Index;
        internal readonly Vector3 Origin;
        internal readonly Basis WorldRest;
        private readonly Vector3 _restPosition;
        private readonly Basis _parentInverse;
        private readonly Quaternion _parentInverseRotation;
        private readonly Quaternion _restRotation;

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
            int parent = rig.GetBoneParent(index);
            var parentBasis = parent < 0 ? Basis.Identity : rig.GetBoneGlobalRest(parent).Basis;
            var rest = rig.GetBoneGlobalRest(index);
            Origin = rest.Origin;
            WorldRest = rest.Basis;
            var localRest = rig.GetBoneRest(index);
            _restPosition = localRest.Origin;
            _parentInverse = parentBasis.Inverse();
            var parentRotation = parentBasis.GetRotationQuaternion();
            _parentInverseRotation = parentRotation.Inverse();
            _restRotation = parentRotation * localRest.Basis.GetRotationQuaternion();
        }

        internal void Apply(Skeleton3D rig, Pose pose)
        {
            rig.SetBonePosePosition(Index, _restPosition + _parentInverse * pose.Position);
            rig.SetBonePoseRotation(Index, (_parentInverseRotation * pose.Rotation * _restRotation).Normalized());
        }

        internal Quaternion ReadRotationDelta(Skeleton3D rig)
        {
            return _parentInverseRotation.Inverse() * rig.GetBonePoseRotation(Index) * _restRotation.Inverse();
        }
    }
}
