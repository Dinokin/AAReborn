using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AAReborn.Formats.Mmd;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters.Mmd;

internal sealed unsafe partial class MmdBodyMotion
{
    private readonly int[] _bindingByBone;
    private readonly List<Binding> _bindings = new(64);
    private readonly Body _body;
    private readonly Channel[] _channels;
    private readonly CharacterSkeleton _rig;
    private readonly ulong _rigId;
    private readonly SampledChannel[] _samples;
    private readonly List<VmdMotion.IkTrack> _switches = [];
    private readonly Channel _waist;

    internal MmdBodyMotion(CharacterSkeleton skeleton, MmdTrackLookup lookup)
    {
        _rig = skeleton;
        _rigId = skeleton.GetInstanceId();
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

        if (NativeMmd.Runtime->Joints(skeleton.Handle, &core, sizeof(CoreJoints) / sizeof(Joint)) == 0)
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

        // The neck and shoulder skin already descend from the upper chest, but the arm sockets are its siblings.
        PivotMotion? collarSpine = upperChest is { } pivotChest && upperSpine != Channel.Neutral ? new PivotMotion(upperSpine, pivotChest.Origin) : null;
        ChannelReader readChannel = Read;
        ArmChain leftArm = BindArm(left, readChannel, lookup, collarSpine);
        ArmChain rightArm = BindArm(right, readChannel, lookup, collarSpine);
        LegBinding leftLeg = BindLeg(left, readChannel, lookup);
        LegBinding rightLeg = BindLeg(right, readChannel, lookup);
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
                NativeMmd.Runtime->Calibrate(body, core.LowerBody.Origin, bindings, _bindings.Count);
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
    }

    internal int BoundTrackCount { get; }
    internal int LastFrame { get; }

    internal static float TranslationScale(CharacterSkeleton rig)
    {
        var thigh = new Joint(rig, "a01_J_UplegL_010");
        var shin = new Joint(rig, "a01_J_LegL_01");
        Joint foot = Ankle(rig, "L");

        float scale = NativeMmd.Runtime->Scale(rig.Handle, thigh.Index, shin.Index, foot.Index);

        return scale < 0 ? throw new InvalidOperationException("Missing MMD rig joint.") : scale;
    }

    internal void Apply(float frame, ulong stageSupportId, in NativeAnimation.BoundHead head = default, bool reset = false)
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
                                Support = stageSupportId,
                                Skeleton = stageSupportId == 0 ? 0 : _rigId,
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

                            NativeMmd.Runtime->Body(&playback, frame);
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

    private delegate Channel ChannelReader(string name, string? alias = null);

    private readonly record struct Side(string Japanese, string Native, int LateralSign);

    private readonly record struct Calibration(Quaternion Parent, Quaternion Bone);
    private readonly record struct PivotMotion(Channel Channel, Vector3 Offset);

    private sealed class Channel(VmdMotion.Track? track, int index)
    {
        internal static readonly Channel Neutral = new(null, 0);
        internal int Index => index;
        internal VmdMotion.TrackView View => track!.View;

        internal bool HasMotion(bool includeTranslation) => track is not null && (track.HasRotation || (includeTranslation && track.HasTranslation));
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
}