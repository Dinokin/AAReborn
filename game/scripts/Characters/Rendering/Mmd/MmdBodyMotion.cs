using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed unsafe partial class MmdBodyMotion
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
    private const float ReferenceArmIkSlopeDegrees = 37f;
    private const float WaistThighFraction = 0.6f;
    private const float WaistDepthRatio = 0.02f;
    private readonly int[] _bindingByBone;
    private readonly List<Binding> _bindings = new(64);
    private readonly Body _body;
    private readonly Channel[] _channels;
    private readonly CharacterSkeleton _rig;
    private readonly Joint _root;
    private readonly SampledChannel[] _samples;
    private readonly List<VmdMotion.IkTrack> _switches = [];
    private readonly Channel _waist;

    internal MmdBodyMotion(CharacterSkeleton skeleton, MmdTrackLookup lookup)
    {
        _rig = skeleton;
        float scale = TranslationScale(skeleton);
        var channels = new Dictionary<VmdMotion.Track, Channel>();
        _root = new Joint(skeleton, "a01_N_Zentai_010");
        var hip = new Joint(skeleton, "a01_J_Hip_010");
        Channel parent = Read("全ての親");
        Channel center = Read("センター");
        Channel groove = Read("グルーブ");
        _waist = Read("腰");
        Vector3 centerPivot = _root.Origin + Vector3.Up * (ReferenceCenterHeight * scale);
        Vector3 groovePivot = centerPivot + Vector3.Up * (ReferenceGrooveOffset * scale);
        var lowerBody = new Joint(skeleton, "a01_J_Kosi_010");
        var thigh = new Joint(skeleton, "a01_J_UplegL_010");
        var waistPivot = new Vector3(hip.Origin.X, Mathf.Lerp(lowerBody.Origin.Y, thigh.Origin.Y, WaistThighFraction), lowerBody.Origin.Z - (lowerBody.Origin.Y - _root.Origin.Y) * WaistDepthRatio);
        Channel lowerBodyMotion = Read("下半身");
        Bind(lowerBody, lowerBodyMotion);
        Joint spine = Bone("Spin_010");
        Joint chest = Bone("Spin_020");
        Channel spineMotion = Read("上半身");
        Channel chestMotion = Read("上半身2", "上半身２");
        Joint? upperChest = OptionalBone("Spin_021");
        Channel upperSpine = upperChest is null ? Channel.Neutral : Read("上半身3", "上半身３");
        bool hasLowerBodyRotation = lowerBodyMotion.HasMotion(false);
        bool fitWaist = chest.Parent == spine.Index && (hasLowerBodyRotation || spineMotion.HasMotion(false)) && !chestMotion.HasMotion(true) && !upperSpine.HasMotion(true);

        if (upperSpine != Channel.Neutral)
            Bind(upperChest, upperSpine);

        Joint neck = Bone("Neck_01");
        Joint head = Bone("Neck_03");
        Channel neckMotion = Read("首");
        Channel headMotion = Read("頭");
        var left = new Side("左", "L", 1);
        var right = new Side("右", "R", -1);
        ArmChain leftArm = BindArm(left);
        ArmChain rightArm = BindArm(right);
        float armLength = (leftArm.RestLength + rightArm.RestLength) * 0.5f;
        LegBinding leftLeg = BindLeg(left, Read, lookup);
        LegBinding rightLeg = BindLeg(right, Read, lookup);
        _bindingByBone = new int[skeleton.GetBoneCount()];

        for (var index = 0; index < _bindings.Count; index++)
            _bindingByBone[_bindings[index].Joint.Index] = index + 1;

        _channels = [.. channels.Values];
        BoundTrackCount = _channels.Length;
        _samples = new SampledChannel[_channels.Length + 1];

        foreach (Channel channel in _channels)
            _samples[channel.Index].Track = channel.View;

        _body = new Body
        {
            Root = _root,
            Hip = hip,
            Spine = spine,
            Chest = chest,
            Neck = neck,
            Head = head,
            Parent = parent.Index,
            Center = center.Index,
            Groove = groove.Index,
            Waist = _waist.Index,
            LowerBodyMotion = lowerBodyMotion.Index,
            SpineMotion = spineMotion.Index,
            ChestMotion = chestMotion.Index,
            NeckMotion = neckMotion.Index,
            HeadMotion = headMotion.Index,
            CenterPivot = centerPivot,
            GroovePivot = groovePivot,
            WaistPivot = waistPivot,
            Scale = scale,
            ArmLength = armLength,
            FitWaist = fitWaist,
            HasLowerBodyRotation = hasLowerBodyRotation,
            LeftArm = leftArm,
            RightArm = rightArm,
            LeftLeg = leftLeg,
            RightLeg = rightLeg
        };

        foreach (VmdMotion.Track track in channels.Keys)
            LastFrame = Math.Max(LastFrame, track.LastFrame);

        BoundTrackCount += _switches.Count;

        foreach (VmdMotion.IkTrack track in _switches)
            LastFrame = Math.Max(LastFrame, track.LastFrame);

        Channel Read(string name, string? alias = null)
        {
            if (lookup.Bone(name, alias) is not { } track)
                return Channel.Neutral;

            if (!channels.TryGetValue(track, out Channel? channel))
            {
                channel = new Channel(track, channels.Count + 1);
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
            PivotMotion? collarSpine = upperChest is { } pivotChest && upperSpine != Channel.Neutral ? new PivotMotion(upperSpine, collar.Origin - pivotChest.Origin) : null;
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
            var chain = new ArmChain(collar, arm, forearm, hand, elbowSkin ?? Joint.Missing);

            if (target != Channel.Neutral)
            {
                VmdMotion.IkTrack? enabled = lookup.Ik(armTarget);

                if (enabled is not null)
                    _switches.Add(enabled);

                chain = chain with { TargetOrigin = arm.Origin + ArmCorrection(upperDirection, ReferenceArmIkSlopeDegrees) * (hand.Origin - arm.Origin), Target = target.Index, Switches = enabled?.Switches ?? default };
            }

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

    internal void Apply(float frame, RayCast3D? stageSupport)
    {
        fixed (Body* body = &_body)
        {
            fixed (SampledChannel* samples = _samples)
            {
                fixed (Binding* bindings = CollectionsMarshal.AsSpan(_bindings))
                {
                    fixed (int* byBone = _bindingByBone)
                    {
                        var playback = new Playback { Rig = _rig.Handle, Support = stageSupport?.GetInstanceId() ?? 0, Skeleton = stageSupport is null ? 0 : _rig.GetInstanceId(), Body = body, Channels = samples, Bindings = bindings, ByBone = byBone, ChannelCount = _samples.Length, BindingCount = _bindings.Count };
                        VmdMotion.Native->Body(&playback, frame);
                        GC.KeepAlive(this);
                    }
                }
            }
        }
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

    private void Bind(Joint? joint, params ReadOnlySpan<Influence> influences)
    {
        Bind(joint, new Calibration(Quaternion.Identity, Quaternion.Identity), influences);
    }

    private void Bind(Joint? joint, Calibration calibration, params ReadOnlySpan<Influence> influences)
    {
        if (joint is { } mapped)
            _bindings.Add(new Binding(mapped, calibration, influences));
    }

    private struct Playback
    {
        internal ulong Rig, Support, Skeleton;
        internal Body* Body;
        internal SampledChannel* Channels;
        internal Binding* Bindings;
        internal int* ByBone;
        internal int ChannelCount, BindingCount;
    }

    private struct Body
    {
        internal Joint Root, Hip, Spine, Chest, Neck, Head;
        internal int Parent, Center, Groove, Waist, LowerBodyMotion, SpineMotion, ChestMotion, NeckMotion, HeadMotion;
        internal Vector3 CenterPivot, GroovePivot, WaistPivot;
        internal float Scale, ArmLength;
        internal bool FitWaist, HasLowerBodyRotation;
        internal ArmChain LeftArm, RightArm;
        internal LegBinding LeftLeg, RightLeg;
    }

    private struct SampledChannel
    {
        internal VmdMotion.TrackView Track;
        internal VmdMotion.BonePose Pose;
    }

    private readonly record struct Side(string Japanese, string Native, int LateralSign);

    private readonly record struct Calibration(Quaternion Parent, Quaternion Bone);
    private readonly record struct PivotMotion(Channel Channel, Vector3 Offset);

    private sealed class Channel(VmdMotion.Track? track, int index)
    {
        internal static readonly Channel Neutral = new(null, 0);
        internal int Index => index;
        internal VmdMotion.TrackView View => track!.View;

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
    }

    private readonly record struct Influence(int Index, float Weight, Vector3 CurlSplayAxis)
    {
        internal Influence(Channel channel, float weight, Vector3 curlSplayAxis = default) : this(channel.Index, weight, curlSplayAxis)
        {
        }

        public static implicit operator Influence(Channel channel) => new(channel, 1f);
    }

    [InlineArray(4)]
    private struct Influences
    {
        private Influence _first;
    }

    private struct Binding
    {
        internal readonly Joint Joint;
        private readonly Quaternion _parentInverse, _bone;
        private readonly Vector3 _offset;
        private readonly int _upstream, _count;
        private readonly Influences _influences;

        internal Binding(Joint joint, Calibration calibration, ReadOnlySpan<Influence> influences, PivotMotion? upstream = null)
        {
            Joint = joint;
            _parentInverse = calibration.Parent.Inverse();
            _bone = calibration.Bone;
            _offset = upstream?.Offset ?? default;
            _upstream = upstream?.Channel.Index ?? 0;
            _count = influences.Length;
            influences.CopyTo(_influences);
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

        public Joint() => Index = -1;

        internal static Joint Missing => new();
    }

    private readonly record struct ArmChain(Joint Collar, Joint Arm, Joint Elbow, Joint Wrist, Joint ElbowSkin)
    {
        internal Vector3 TargetOrigin { get; init; }
        internal int Target { get; init; }
        internal VmdMotion.TrackView Switches { get; init; }
        internal float RestLength => Arm.Origin.DistanceTo(Elbow.Origin) + Elbow.Origin.DistanceTo(Wrist.Origin);
    }
}