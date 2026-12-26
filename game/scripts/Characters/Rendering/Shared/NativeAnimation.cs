using System.Buffers;
using System.Runtime.InteropServices;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal static unsafe class NativeAnimation
{
    private const int ApiVersion = 58;

    private const string Service = "AARemakeAnimation";
    private static readonly Api* Runtime = Load();
    internal static nint CampusHair => Runtime->CampusHair;
    internal static nint Face => Runtime->Face;
    internal static nint Mmd => Runtime->Mmd;
    internal static nint Encounter => Runtime->Encounter;
    internal static nint PlaybackApi => Runtime->PlaybackApi;

    internal static nint Sequence => Runtime->Sequence;
    internal static nint Simulation => Runtime->Simulation;

    internal static ref readonly ZstdEncoder Encoder => ref Runtime->Encoder;

    private static Api* Load()
    {
        if (!Engine.HasSingleton(Service))
            throw new InvalidOperationException("Use the remake's Godot editor or template built by native/build.py.");

        var api = (Api*)Engine.GetSingleton(Service).Call("get_api", ApiVersion).AsInt64();

        if (api == null)
            throw new InvalidOperationException("Rebuild the remake's Godot animation module.");

        return api;
    }

    internal static OpusLength ReadOpus(ReadOnlySpan<byte> bytes, bool soundtrack, Span<byte> pcm = default, AudioStreamWav? stream = null)
    {
        fixed (byte* source = bytes)
        {
            fixed (byte* destination = pcm)
            {
                OpusLength audio = Runtime->ReadOpus(new OpusSource(source, bytes.Length, soundtrack), (short*)destination, pcm.Length / sizeof(short), stream?.GetInstanceId() ?? 0);
                GC.KeepAlive(stream);

                if (audio.Frames <= 0)
                    throw new InvalidDataException("Invalid or unsupported Ogg Opus audio.");

                return audio;
            }
        }
    }

    internal static bool DecodeZstd(ReadOnlySpan<byte> compressed, Span<byte> decoded)
    {
        fixed (byte* source = compressed)
        {
            fixed (byte* destination = decoded)
            {
                return Runtime->DecodeZstd(destination, decoded.Length, source, compressed.Length) == decoded.Length;
            }
        }
    }

    internal static Dictionary<string, Transform3D> InitialPose(byte[] animation, CharacterPose.Track[] tracks, float frame)
    {
        var poses = new Dictionary<string, Transform3D>(tracks.Length, StringComparer.Ordinal);

        if (tracks.Length == 0)
            return poses;

        const int stackLimit = 64;
        InitialTrack[]? rented = null;
        Span<InitialTrack> samples = tracks.Length <= stackLimit ? stackalloc InitialTrack[tracks.Length] : rented = ArrayPool<InitialTrack>.Shared.Rent(tracks.Length);

        try
        {
            for (var i = 0; i < tracks.Length; i++)
            {
                samples[i].Offset = tracks[i].KeysByteOffset;
                samples[i].Count = tracks[i].KeyCount;
            }

            fixed (byte* bytes = animation)
            {
                fixed (InitialTrack* first = samples)
                {
                    Runtime->Initial(bytes, first, tracks.Length, frame);
                }
            }

            for (var i = 0; i < tracks.Length; i++)
            {
                switch (samples[i].Result)
                {
                    case PoseResult.Sample:
                        poses[tracks[i].Name] = samples[i].Pose;

                        break;
                    case PoseResult.Fallback:
                        poses.TryAdd(tracks[i].Name, samples[i].Pose);

                        break;
                    case PoseResult.Missing:
                        break;
                    default:
                        throw new InvalidOperationException();
                }
            }
        }
        finally
        {
            if (rented is not null)
                ArrayPool<InitialTrack>.Shared.Return(rented);
        }

        return poses;
    }

    internal static Transform3D FitHead(Transform3D neck, byte size, byte length, Transform3D? rest = null)
    {
        Transform3D basis = rest.GetValueOrDefault();
        Runtime->FitHead(ref neck, size, length, rest.HasValue ? &basis : null);

        return neck;
    }

    internal static Vector3 FitWaist(int figure, int size)
    {
        Vector3 scale;
        Runtime->FitWaist(figure, size, &scale);

        return scale;
    }

    internal static CharacterModel.RibbonFit FitRibbons(int figure, byte size, byte height)
    {
        CharacterModel.RibbonFit rotations;
        Runtime->FitRibbons(figure, size, height, &rotations);

        return rotations;
    }

    internal static void FitChest(Span<ChestRange> ranges, int size)
    {
        fixed (ChestRange* entries = ranges)
        {
            Runtime->FitChest(entries, ranges.Length, size);
        }
    }

    internal static void BindSkin(Skin? skin, Span<SkinBind> bindings, int? frameBone)
    {
        fixed (SkinBind* entries = bindings)
        {
            int joint = frameBone.GetValueOrDefault();
            Runtime->BindSkin(skin?.GetInstanceId() ?? 0, entries, bindings.Length, frameBone.HasValue ? &joint : null);
        }
    }

    internal static AauSrt AdjustSlider(AauSrt target, in AauSrt adjustment, AauSliderOperation operation)
    {
        if (Runtime->AdjustSlider(&target, adjustment, operation) == 0)
            throw new ArgumentOutOfRangeException(nameof(operation));

        return target;
    }

    internal static Transform3D ComposeSlider(in AauSrt slider, bool frame)
    {
        Transform3D transform;
        Runtime->ComposeSlider(slider, frame ? 1 : 0, &transform);

        return transform;
    }

    internal static SliderResult PreviewSlider(in SliderPreview input)
    {
        SliderResult result;
        Runtime->PreviewSlider(input, &result);

        return result;
    }

    internal static void BindRest(Skin skin, ReadOnlySpan<RestBind> bindings)
    {
        fixed (RestBind* entries = bindings)
        {
            Runtime->BindRest(skin.GetInstanceId(), entries, bindings.Length);
        }
    }

    internal static Transform3D Inverse(Transform3D frame)
    {
        Runtime->Inverse(ref frame);

        return frame;
    }

    internal static void ComposeHierarchy(Span<ModelFrame> frames)
    {
        fixed (ModelFrame* start = frames)
        {
            Runtime->ComposeHierarchy(start, frames.Length);
        }
    }

    internal static void SliderModifiers(ReadOnlySpan<SliderChange> changes, Span<SliderTarget> targets, bool frame)
    {
        fixed (SliderChange* input = changes)
        {
            fixed (SliderTarget* output = targets)
            {
                if (Runtime->SliderModifiers(input, changes.Length, output, new SliderLayout(targets.Length, frame ? 1 : 0)) == 0)
                    throw new InvalidOperationException("Invalid slider adjustment.");
            }
        }
    }

    internal static bool UpdateView(in PoseFrames pose, Waist waist, in View view, in ViewState state)
    {
        fixed (Frame* frames = pose.Frames)
        {
            fixed (LocalSlot* locals = pose.Locals)
            {
                var mapping = new Mapping((nint)frames, (nint)locals, pose.Frames.Length, 0, waist);

                return Runtime->UpdateView(mapping, view, state.Presentation, state.Neck) != 0;
            }
        }
    }

    internal static Transform3D Compose(in Transform3D parent, in Transform3D local, bool relative = false)
    {
        Transform3D delta;
        Runtime->Compose(parent, local, relative ? 1 : 0, &delta);

        return delta;
    }

    internal static void RotatePhoto(Dictionary<string, Transform3D> joints, string bone, string? mirror, Vector3 radians)
    {
        Transform3D local = joints.GetValueOrDefault(bone, Transform3D.Identity);
        Transform3D other = mirror is null ? default : joints.GetValueOrDefault(mirror, Transform3D.Identity);
        Runtime->RotatePhoto(&local, mirror is null ? null : &other, radians);
        joints[bone] = local;

        if (mirror is not null)
            joints[mirror] = other;
    }

    internal static long Joint(in CharacterSkeleton.Request request) => Runtime->Joint(request);

    internal static void PlaceHead(ReadOnlySpan<HeadPiece> pieces, in Transform3D pose, bool reset, HeadOrigin? origin = null)
    {
        HeadOrigin source = origin.GetValueOrDefault();

        fixed (HeadPiece* first = pieces)
        {
            var placement = new HeadPlacement((nint)first, pieces.Length, reset ? 1 : 0);
            Runtime->PlaceHead(placement, pose, origin.HasValue ? &source : null);
        }
    }

    internal static void MoveHead(in HeadBinding binding, HeadPiece[] pieces, bool reset)
    {
        fixed (HeadPiece* first = pieces)
        {
            Runtime->MoveHead(binding, first, pieces.Length, reset ? 1 : 0);
        }
    }

    internal static bool AdjustPhoto(CharacterSkeleton rig, Span<PhotoJoint> joints, PhotoPhase phase, LocalSlot[]? locals = null)
    {
        fixed (PhotoJoint* start = joints)
        {
            fixed (LocalSlot* slots = locals)
            {
                var update = new PhotoUpdate(rig.Handle, (nint)start, (nint)slots, joints.Length, phase);

                return Runtime->Photo(update) != 0;
            }
        }
    }

    internal static void SubmitIndexed(CharacterSkeleton rig, IndexedBone[] bindings, ReadOnlySpan<Transform3D> samples)
    {
        if (bindings.Length == 0)
            return;

        fixed (IndexedBone* bones = bindings)
        {
            fixed (Transform3D* poses = samples)
            {
                Runtime->SubmitIndexed(rig.Handle, bones, poses, bindings.Length);
            }
        }
    }

    internal static bool Submit(ref Submission submission, in PoseFrames pose, Waist waist, ref Transform3D authored)
    {
        fixed (Frame* frames = pose.Frames)
        {
            fixed (LocalSlot* locals = pose.Locals)
            {
                fixed (Submission* input = &submission)
                {
                    var mapping = new Mapping((nint)frames, (nint)locals, pose.Frames.Length, submission.First, waist);

                    return Runtime->Submit(input, mapping, ref authored) != 0;
                }
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ZstdEncoder
    {
        internal delegate* unmanaged[Cdecl]<nint> Create;
        internal delegate* unmanaged[Cdecl]<nint, byte*, nuint, byte*, nuint, int, nuint> Compress;
        internal delegate* unmanaged[Cdecl]<nint, nuint> Free;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ChestRange(Transform3D First, Transform3D Last, int Present);

    internal readonly record struct ModelFrame(Transform3D Pose, int Parent);
    internal readonly record struct SliderChange(AauSrt Adjustment, int Target, AauSliderOperation Operation);
    internal readonly record struct SliderTarget(AauSrt Combined, Transform3D Pose = default);
    private readonly record struct SliderLayout(int Count, int Frame);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct HeadOrigin(Transform3D Reference, ulong Rig = 0, int Bone = -1, int Inverted = 0);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct HeadPlacement(nint Pieces, int Count, int Reset);

    internal readonly record struct BoundHead(HeadBinding Binding, HeadPiece[] Pieces);

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct OpusSource(byte* bytes, int length, bool soundtrack)
    {
        internal readonly byte* Bytes = bytes;
        internal readonly int Length = length;
        internal readonly int Soundtrack = soundtrack ? 1 : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct OpusLength(int Frames, int Channels);

    private enum PoseResult
    {
        Missing = 0,
        Sample = 1,
        Fallback = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InitialTrack
    {
        internal int Offset, Count;
        internal Transform3D Pose;
        internal PoseResult Result;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SkinBind
    {
        internal Transform3D Bind, Modifier, Open, Closed;
        internal int Joint, Modified, HasOpen, HasClosed;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct SliderPreview(AauSrt Baseline, AauSrt Factors, AauSrt Delta, Basis Offset)
    {
        internal int Frame { get; init; }
    }

    internal readonly record struct SliderResult(Transform3D Modifier, Vector3 Translation);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct RestBind(Transform3D Pose, int Joint);

    internal readonly record struct Waist(int Index, Vector3 Scale);
    private readonly record struct Mapping(nint Frames, nint Locals, int Count, int First, Waist Waist);

    internal readonly record struct Ribbons(int Regular, int Alternate, CharacterModel.RibbonFit? Rotations);
    private readonly record struct ScatterRequest(nint Slots, nint Output, nint Frames, nint Rotations, int Count, int Ribbon, int Alternate);

    internal readonly record struct PoseFrames(Frame[] Frames, LocalSlot[] Locals);

    internal enum HeadPieceKind
    {
        Rig = 0,
        Rigid = 1,
        Glasses = 2
    }

    internal readonly record struct HeadPiece(ulong Instance, HeadPieceKind Kind, Transform3D Rest = default);
    internal readonly record struct HeadBinding(ulong Body, Transform3D InverseNeck, int Neck);

    internal enum PhotoPhase
    {
        Adjust = 0,
        Apply = 1,
        Restore = 2
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PhotoJoint
    {
        internal int Bone;
        internal int Slot;
        internal Transform3D Offset;
        private Transform3D _basis;
        private Transform3D _applied;
        internal int Extra;
    }

    private readonly record struct PhotoUpdate(ulong Rig, nint Joints, nint Locals, int Count, PhotoPhase Phase);

    internal readonly record struct IndexedBone(int Bone, int Track);

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal delegate* unmanaged[Cdecl]<in Sampling, int> Bind;
        internal delegate* unmanaged[Cdecl]<in Sampling, ScatterRequest*, void> Sample;
        internal delegate* unmanaged[Cdecl]<in Mapping, in View, NativePlayback.BreathClock*, Neck*, int> UpdateView;
        internal delegate* unmanaged[Cdecl]<Submission*, in Mapping, ref Transform3D, int> Submit;
        internal delegate* unmanaged[Cdecl]<in HeadPlacement, in Transform3D, HeadOrigin*, void> PlaceHead;
        internal delegate* unmanaged[Cdecl]<in CharacterSkeleton.Request, long> Joint;
        internal nint Simulation;
        internal delegate* unmanaged[Cdecl]<byte*, int, byte*, int, long> DecodeZstd;
        internal ZstdEncoder Encoder;
        internal nint CampusHair;
        internal nint Face;
        internal nint Mmd;
        internal nint Encounter;
        internal nint PlaybackApi;
        internal nint Sequence;
        internal delegate* unmanaged[Cdecl]<in ScatterRequest, Transform3D*, void> Scatter;
        internal delegate* unmanaged[Cdecl]<ulong, IndexedBone*, Transform3D*, int, void> SubmitIndexed;
        internal delegate* unmanaged[Cdecl]<in HeadBinding, HeadPiece*, int, int, void> MoveHead;
        internal delegate* unmanaged[Cdecl]<in PhotoUpdate, int> Photo;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Transform3D, in Transform3D, int, Transform3D*, void> Compose;
        internal delegate* unmanaged[Cdecl]<Transform3D*, Transform3D*, in Vector3, void> RotatePhoto;
        internal delegate* unmanaged[Cdecl]<byte*, InitialTrack*, int, float, void> Initial;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, int, int, Transform3D*, void> FitHead;
        internal delegate* unmanaged[Cdecl]<int, int, Vector3*, void> FitWaist;
        internal delegate* unmanaged[Cdecl]<int, int, int, CharacterModel.RibbonFit*, void> FitRibbons;
        internal delegate* unmanaged[Cdecl]<ChestRange*, int, int, void> FitChest;
        internal delegate* unmanaged[Cdecl]<ulong, SkinBind*, int, int*, void> BindSkin;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ref Transform3D, void> Inverse;
        internal delegate* unmanaged[Cdecl]<ModelFrame*, int, void> ComposeHierarchy;
        internal delegate* unmanaged[Cdecl]<ulong, RestBind*, int, void> BindRest;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<AauSrt*, in AauSrt, AauSliderOperation, int> AdjustSlider;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in AauSrt, int, Transform3D*, void> ComposeSlider;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in SliderPreview, SliderResult*, void> PreviewSlider;
        internal delegate* unmanaged[Cdecl]<in OpusSource, short*, int, ulong, OpusLength> ReadOpus;
        internal delegate* unmanaged[Cdecl]<SliderChange*, int, SliderTarget*, SliderLayout, int> SliderModifiers;
    }

    internal readonly record struct Segment(int Frame, int Lower, int Upper);

    internal struct Track
    {
        internal int Offset;
        internal int Count;
        internal CharacterPose.TrackMode Encoding;
        internal int Dense;
        internal int Destination;
        internal Segment Current;
        internal Segment Incoming;

        internal Track(CharacterPose.Track track, byte[] motion)
        {
            Offset = track.KeysByteOffset;
            Count = track.SamplingKeyCount(motion);
            Encoding = track.TransformEncoding;
        }
    }

    internal readonly record struct LocalSlot(Transform3D Pose, int Active)
    {
        internal Transform3D? Local => Active != 0 ? Pose : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Frame
    {
        internal Transform3D Local;
        internal Transform3D Global;
        internal int Parent;
        internal int Changed;
        internal Transform3D Rest;
        internal int Slot;
    }

    internal struct Bone
    {
        internal int Index;
        internal int Frame;
        internal int ParentFrame;
        internal int ParentBone;
    }

    internal readonly record struct Playback(float Frame, float Incoming, float Weight);

    private struct Sampling
    {
        internal byte* Bytes;
        internal Track* Tracks;
        internal Transform3D* Poses;
        internal int Count;
        internal Playback Playback;
    }

    internal readonly record struct View(ulong Model, ulong Body, double Delta, int Spine, int Slot, int Reference, int WriteSpine);

    internal readonly struct ViewState(NativePlayback.BreathClock* presentation, Neck* neck)
    {
        internal readonly NativePlayback.BreathClock* Presentation = presentation;
        internal readonly Neck* Neck = neck;
    }

    internal struct Neck
    {
        internal NativeFace.Clock* Clock;
        internal NativeFace.Controller* Controller;
        internal NativeFace.GazeInput* Input;
        internal Transform3D* Base;
        internal Transform3D* Offset;
        internal int Index, Parent, ParentBone, Anchor, WriteNeck, Camera;
    }

    internal struct Submission
    {
        internal ulong Skeleton;
        internal Bone* Bones;
        internal IndexedBone* Skirt;
        internal Transform3D* Samples;
        internal PhotoJoint* Photo;
        internal HeadPiece* Pieces;
        internal Transform3D NeckInverse, HeadAdjustment;
        internal int Count, SkirtCount, PhotoCount, PieceCount;
        internal int First, Neck, NeckBone, Reset;
    }

    internal sealed class Motion
    {
        private readonly int _active;
        private readonly byte[] _bytes;
        private readonly Track[] _tracks;
        private Playback? _lastSample;
        private Transform3D[] _poses;
        private Transform3D[]? _previousPoses;
        private Playback? _previousSample;

        internal Motion(byte[] motion, CharacterPose.Track[] tracks)
        {
            _bytes = motion;
            _tracks = new Track[tracks.Length];
            _poses = new Transform3D[tracks.Length];

            for (var index = 0; index < tracks.Length; index++)
                _tracks[index] = new Track(tracks[index], motion);

            fixed (byte* bytes = motion)
            {
                fixed (Track* bindings = _tracks)
                {
                    fixed (Transform3D* poses = _poses)
                    {
                        _active = Runtime->Bind(new Sampling
                        {
                            Bytes = bytes,
                            Tracks = bindings,
                            Poses = poses,
                            Count = tracks.Length
                        });
                    }
                }
            }
        }

        internal void Scatter(Playback playback, int[] slots, in PoseFrames pose, in Ribbons ribbons)
        {
            CharacterModel.RibbonFit rotations = ribbons.Rotations.GetValueOrDefault();

            fixed (int* destinations = slots)
            {
                fixed (LocalSlot* locals = pose.Locals)
                {
                    fixed (Frame* frames = pose.Frames)
                    {
                        var scatter = new ScatterRequest((nint)destinations, (nint)locals, (nint)frames, ribbons.Rotations.HasValue ? (nint)(&rotations) : 0, slots.Length, ribbons.Regular, ribbons.Alternate);
                        Sample(playback, &scatter);
                    }
                }
            }
        }

        internal ReadOnlySpan<Transform3D> Sample(Playback playback) => Sample(playback, null);

        private ReadOnlySpan<Transform3D> Sample(Playback playback, ScatterRequest* scatter)
        {
            if (_active == 0 || _lastSample == playback || (_previousSample == playback && _previousPoses is not null))
            {
                Transform3D[] cached = _lastSample != playback && _previousSample == playback ? _previousPoses! : _poses;

                if (scatter != null)
                    fixed (Transform3D* poses = cached)
                    {
                        Runtime->Scatter(*scatter, poses);
                    }

                return cached;
            }

            // Allocate a second sample only when two interleaved phases actually repeat.
            if (_previousSample == playback)
                _previousPoses = (Transform3D[])_poses.Clone();

            if (_previousPoses is not null)
                (_poses, _previousPoses) = (_previousPoses, _poses);

            _previousSample = _lastSample;

            fixed (byte* bytes = _bytes)
            {
                fixed (Track* bindings = _tracks)
                {
                    fixed (Transform3D* poses = _poses)
                    {
                        Runtime->Sample(new Sampling
                        {
                            Bytes = bytes,
                            Tracks = bindings,
                            Poses = poses,
                            Count = _active,
                            Playback = playback
                        }, scatter);
                    }
                }
            }

            _lastSample = playback;

            return _poses;
        }
    }
}