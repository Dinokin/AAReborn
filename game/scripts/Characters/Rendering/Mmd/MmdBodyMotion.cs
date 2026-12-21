using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed unsafe partial class MmdBodyMotion
{
    private readonly int[] _bindingByBone;
    private readonly List<Binding> _bindings = new(64);
    private readonly Body _body;
    private readonly Channel[] _channels;
    private readonly CharacterSkeleton _rig;
    private readonly SampledChannel[] _samples;
    private readonly List<VmdMotion.IkTrack> _switches = [];
    private readonly Channel _waist;

    internal MmdBodyMotion(CharacterSkeleton skeleton, MmdTrackLookup lookup)
    {
        _rig = skeleton;
        var channels = new Dictionary<VmdMotion.Track, Channel>();

        var core = new CoreJoints
        {
            Root = new Joint(skeleton, "a01_N_Zentai_010"),
            Hip = Bone("Hip_010"),
            LowerBody = Bone("Kosi_010"),
            Spine = Bone("Spin_010"),
            Chest = Bone("Spin_020"),
            UpperChest = OptionalBone("Spin_021"),
            Neck = Bone("Neck_01"),
            Head = Bone("Neck_03")
        };

        if (VmdMotion.Native->Joints(skeleton.Handle, &core, sizeof(CoreJoints) / sizeof(Joint)) == 0)
            throw new InvalidOperationException("Missing MMD rig joint.");

        Channel parent = Read("全ての親");
        Channel center = Read("センター");
        Channel groove = Read("グルーブ");
        _waist = Read("腰");
        Channel lowerBodyMotion = Read("下半身");
        Bind(core.LowerBody, lowerBodyMotion);
        Channel spineMotion = Read("上半身");
        Channel chestMotion = Read("上半身2", "上半身２");
        Joint? upperChest = core.UpperChest.Optional;
        Channel upperSpine = upperChest is null ? Channel.Neutral : Read("上半身3", "上半身３");
        bool hasLowerBodyRotation = lowerBodyMotion.HasMotion(false);
        bool fitWaist = core.Chest.Parent == core.Spine.Index && (hasLowerBodyRotation || spineMotion.HasMotion(false)) && !chestMotion.HasMotion(true) && !upperSpine.HasMotion(true);

        if (upperSpine != Channel.Neutral)
            Bind(upperChest, upperSpine);

        Channel neckMotion = Read("首");
        Channel headMotion = Read("頭");
        var left = new Side("左", "L", 1);
        var right = new Side("右", "R", -1);
        ArmChain leftArm = BindArm(left);
        ArmChain rightArm = BindArm(right);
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
            Root = core.Root,
            Hip = core.Hip,
            Spine = core.Spine,
            Chest = core.Chest,
            Neck = core.Neck,
            Head = core.Head,
            Parent = parent.Index,
            Center = center.Index,
            Groove = groove.Index,
            Waist = _waist.Index,
            LowerBodyMotion = lowerBodyMotion.Index,
            SpineMotion = spineMotion.Index,
            ChestMotion = chestMotion.Index,
            NeckMotion = neckMotion.Index,
            HeadMotion = headMotion.Index,
            FitWaist = fitWaist,
            HasLowerBodyRotation = hasLowerBodyRotation,
            LeftArm = leftArm,
            RightArm = rightArm,
            LeftLeg = leftLeg,
            RightLeg = rightLeg
        };

        fixed (Body* body = &_body)
        {
            fixed (Binding* bindings = CollectionsMarshal.AsSpan(_bindings))
            {
                VmdMotion.Native->Calibrate(body, core.LowerBody.Origin, bindings, _bindings.Count);
            }
        }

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

            var joints = new ArmJoints
            {
                Arm = Bone($"Arm{side.Native}_01"),
                Forearm = Bone($"Ude{side.Native}_01"),
                ElbowSkin = OptionalBone($"Hiji{side.Native}_01"),
                Hand = Bone($"Hand{side.Native}_01"),
                Collar = Bone($"Arm{side.Native}_00"),
                ShoulderSkin = OptionalBone($"Kata{side.Native}_01"),
                UpperArmSkin = OptionalBone($"Arm{side.Native}_02"),
                ForearmSkin = OptionalBone($"Ude{side.Native}_02"),
                WristSkin = OptionalBone($"Tekubi{side.Native}_01"),
                Thumb = Finger("Oya"),
                Index = Finger("Hito"),
                Middle = Finger("Naka"),
                Ring = Finger("Kusuri"),
                Little = Finger("Ko")
            };

            var fit = new VmdMotion.ArmFit();

            if (VmdMotion.Native->Arm(_rig.Handle, &joints, side.LateralSign, ref fit) == 0)
                throw new InvalidOperationException("Missing MMD rig joint.");

            // The neck and shoulder skin already descend from the upper chest, but the arm sockets are its siblings.
            PivotMotion? collarSpine = upperChest is { } pivotChest && upperSpine != Channel.Neutral ? new PivotMotion(upperSpine, pivotChest.Origin) : null;
            _bindings.Add(new Binding(joints.Collar, new Calibration(Quaternion.Identity, Quaternion.Identity), [shoulderParent, shoulder], collarSpine));
            Bind(joints.ShoulderSkin.Optional, shoulderParent, shoulder);
            Bind(joints.Arm, new Calibration(Quaternion.Identity, fit.Upper), new Influence(shoulderParent, -1f), shoulderChild, upperArm, upperTwist);
            var calibratedUpper = new Calibration(fit.Upper, fit.Upper);
            var calibratedForearm = new Calibration(fit.Forearm, fit.Forearm);
            var calibratedElbow = new Calibration(fit.Upper, fit.Forearm);

            if (joints.UpperArmSkin.Optional is { } upperArmSkin)
                Bind(upperArmSkin, calibratedUpper, new Influence(upperTwist, -0.5f), Read(side.Japanese + "腕捩2", side.Japanese + "腕捻2"));

            Bind(joints.Forearm, calibratedElbow, elbow);
            Bind(joints.ElbowSkin.Optional, new Calibration(fit.Upper, fit.Skin), new Influence(elbow, 0.5f));

            if (joints.ForearmSkin.Optional is { } forearmSkin)
                Bind(forearmSkin, calibratedForearm, new Influence(wristTwist, 0.5f), Read(side.Japanese + "手捩2", side.Japanese + "手捻2"));

            if (joints.WristSkin.Optional is { } wristSkin)
                Bind(wristSkin, calibratedForearm, new Influence(wristTwist, 0.5f), Read(side.Japanese + "手捩3", side.Japanese + "手捻3"));

            Bind(joints.Hand, new Calibration(fit.Forearm, fit.Hand), wristTwist, Read(side.Japanese + "手首"));
            // mmd_tools_helper names the root-level two-link wrist target after the last link, the elbow.
            var armTarget = $"elbow_IK_{side.Native}";
            Channel target = Read(armTarget);
            var chain = new ArmChain(joints.Collar, joints.Arm, joints.Forearm, joints.Hand, joints.ElbowSkin);

            if (target != Channel.Neutral)
            {
                VmdMotion.IkTrack? enabled = lookup.Ik(armTarget);

                if (enabled is not null)
                    _switches.Add(enabled);

                chain = chain with
                {
                    TargetOrigin = fit.Target,
                    Target = target.Index,
                    Switches = enabled?.Switches ?? default
                };
            }

            BindFinger("親指", joints.Thumb, 0);
            BindFinger("人指", joints.Index, 1, true);
            BindFinger("中指", joints.Middle, 1);
            BindFinger("薬指", joints.Ring, 1);
            BindFinger("小指", joints.Little, 1);

            return chain;

            FingerJoints Finger(string native) => new()
            {
                First = OptionalBone($"{native}{side.Native}_01"),
                Second = OptionalBone($"{native}{side.Native}_02"),
                Third = OptionalBone($"{native}{side.Native}_03"),
                Correction = default
            };

            void BindFinger(string finger, in FingerJoints segments, int firstSegment, bool splayWithCurl = false)
            {
                const string fullWidthDigits = "０１２３";
                string name = side.Japanese + finger;
                Joint? first = segments.First.Optional;
                Joint? second = segments.Second.Optional;
                Joint? third = segments.Third.Optional;
                Channel firstMotion = ReadSegment(first, firstSegment);
                Channel secondMotion = ReadSegment(second, firstSegment + 1);
                Channel thirdMotion = ReadSegment(third, firstSegment + 2);
                Quaternion correction = fit.Hand;

                if (firstSegment != 0 && first is not null && second is not null && third is not null && (firstMotion.HasMotion(false) || secondMotion.HasMotion(false) || thirdMotion.HasMotion(false)))
                    correction = segments.Correction;

                var calibratedKnuckle = new Calibration(fit.Hand, correction);

                // The longer AA2 index needs room to pass the opposite palm as it curls.
                if (splayWithCurl && secondMotion != Channel.Neutral)
                    Bind(first, calibratedKnuckle, new Influence(secondMotion, 1f, fit.Spread), firstMotion);
                else
                    Bind(first, calibratedKnuckle, firstMotion);

                var calibratedFinger = new Calibration(correction, correction);
                Bind(second, calibratedFinger, secondMotion);
                Bind(third, calibratedFinger, thirdMotion);

                Channel ReadSegment(Joint? joint, int digit) => joint is null ? Channel.Neutral : Read(name + fullWidthDigits[digit], name + digit);
            }
        }
    }

    internal int BoundTrackCount { get; }
    internal int LastFrame { get; }

    internal static float TranslationScale(CharacterSkeleton rig)
    {
        var thigh = new Joint(rig, "a01_J_UplegL_010");
        var shin = new Joint(rig, "a01_J_LegL_01");
        Joint foot = Ankle(rig, "L");

        float scale = VmdMotion.Native->Scale(rig.Handle, thigh.Index, shin.Index, foot.Index);

        return scale < 0 ? throw new InvalidOperationException("Missing MMD rig joint.") : scale;
    }

    internal void Apply(float frame, RayCast3D? stageSupport, in NativeAnimation.BoundHead head = default, bool reset = false)
    {
        fixed (Body* body = &_body)
        {
            fixed (SampledChannel* samples = _samples)
            {
                fixed (Binding* bindings = CollectionsMarshal.AsSpan(_bindings))
                {
                    fixed (NativeAnimation.HeadPiece* pieces = head.Pieces)
                    {
                        fixed (int* byBone = _bindingByBone)
                        {
                            var playback = new Playback
                            {
                                Rig = _rig.Handle,
                                Support = stageSupport?.GetInstanceId() ?? 0,
                                Skeleton = stageSupport is null ? 0 : _rig.GetInstanceId(),
                                Body = body,
                                Channels = samples,
                                Bindings = bindings,
                                ByBone = byBone,
                                ChannelCount = _samples.Length,
                                BindingCount = _bindings.Count,
                                Head = head.Binding,
                                Pieces = pieces,
                                PieceCount = head.Pieces?.Length ?? 0,
                                ResetHead = reset ? 1 : 0
                            };

                            VmdMotion.Native->Body(&playback, frame);
                            GC.KeepAlive(this);
                        }
                    }
                }
            }
        }
    }

    private Joint Bone(string native) => new(_rig, "a01_J_" + native);

    private Joint OptionalBone(string native) => new(_rig.FindBone("a01_J_" + native));

    private static Joint Ankle(CharacterSkeleton rig, string suffix)
    {
        int index = rig.FindBone($"a01_J_Foot{suffix}_02");

        return index < 0 ? new Joint(rig, $"a01_J_Foot{suffix}_01") : new Joint(index);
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
        internal NativeAnimation.HeadBinding Head;
        internal NativeAnimation.HeadPiece* Pieces;
        internal int PieceCount, ResetHead;
    }

    [StructLayout(LayoutKind.Sequential)]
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
            _parentInverse = calibration.Parent;
            _bone = calibration.Bone;
            _offset = upstream?.Offset ?? default;
            _upstream = upstream?.Channel.Index ?? 0;
            _count = influences.Length;
            influences.CopyTo(_influences);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Joint
    {
        internal readonly int Index;
        internal readonly int Parent;
        internal readonly Vector3 Origin;
        private readonly Vector3 _restPosition;
        private readonly Basis _parentInverse;
        private readonly Quaternion _parentInverseRotation;
        private readonly Quaternion _restRotation;
        private readonly Quaternion _restInverseRotation;

        internal Joint(CharacterSkeleton rig, string name) : this(RequiredIndex(rig, name))
        {
        }

        private static int RequiredIndex(CharacterSkeleton rig, string name)
        {
            int index = rig.FindBone(name);

            if (index < 0)
                throw new InvalidDataException($"Character skeleton is missing MMD joint {name}.");

            return index;
        }

        internal Joint(int index) => Index = index;

        internal Joint? Optional => Index < 0 ? null : this;
    }

    private struct CoreJoints
    {
        internal Joint Root, Hip, LowerBody, Spine, Chest, UpperChest, Neck, Head;
    }

    private struct ArmJoints
    {
        internal Joint Arm, Forearm, ElbowSkin, Hand, Collar, ShoulderSkin, UpperArmSkin, ForearmSkin, WristSkin;
        internal FingerJoints Thumb, Index, Middle, Ring, Little;
    }

    private struct FingerJoints
    {
        internal Joint First, Second, Third;
        internal Quaternion Correction;
    }

    private readonly record struct ArmChain(Joint Collar, Joint Arm, Joint Elbow, Joint Wrist, Joint ElbowSkin)
    {
        internal Vector3 TargetOrigin { get; init; }
        internal int Target { get; init; }
        internal VmdMotion.TrackView Switches { get; init; }
    }
}