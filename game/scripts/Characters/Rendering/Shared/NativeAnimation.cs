using System.Runtime.InteropServices;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal static unsafe class NativeAnimation
{
    private const int ApiVersion = 34;

    private const string Service = "AARemakeAnimation";
    private static readonly Api* Runtime = Load();
    internal static nint CampusHair => Runtime->CampusHair;
    internal static nint Face => Runtime->Face;
    internal static nint Mmd => Runtime->Mmd;
    internal static nint Encounter => Runtime->Encounter;
    internal static nint PlaybackApi => Runtime->PlaybackApi;

    internal static nint Sequence => Runtime->Sequence;
    internal static nint Simulation => Runtime->Simulation;

    private static Api* Load()
    {
        if (!Engine.HasSingleton(Service))
            throw new InvalidOperationException("Use the remake's Godot editor or template built by native/build.py.");

        var api = (Api*)Engine.GetSingleton(Service).Call("get_api", ApiVersion).AsInt64();

        if (api == null)
            throw new InvalidOperationException("Rebuild the remake's Godot animation module.");

        return api;
    }

    internal static OpusLength ReadOpus(ReadOnlySpan<byte> bytes, bool soundtrack, Span<byte> pcm = default)
    {
        fixed (byte* source = bytes)
        {
            fixed (byte* destination = pcm)
            {
                OpusLength audio = Runtime->ReadOpus(new OpusSource(source, bytes.Length, soundtrack), (short*)destination, pcm.Length / sizeof(short));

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
        const int batchSize = 64;
        InitialTrack* samples = stackalloc InitialTrack[batchSize];

        fixed (byte* bytes = animation)
        {
            for (var start = 0; start < tracks.Length; start += batchSize)
            {
                int count = Math.Min(batchSize, tracks.Length - start);

                for (var i = 0; i < count; i++)
                {
                    samples[i].Offset = tracks[start + i].KeysByteOffset;
                    samples[i].Count = tracks[start + i].KeyCount;
                }

                Runtime->Initial(bytes, samples, count, frame);

                for (var i = 0; i < count; i++)
                {
                    string name = tracks[start + i].Name;

                    switch (samples[i].Result)
                    {
                        case PoseResult.Sample:
                            poses[name] = samples[i].Pose;

                            break;
                        case PoseResult.Fallback:
                            poses.TryAdd(name, samples[i].Pose);

                            break;
                        case PoseResult.Missing:
                            break;
                        default:
                            throw new InvalidOperationException();
                    }
                }
            }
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

    internal static Transform3D FitChest(Transform3D first, in Transform3D last, int size)
    {
        Runtime->FitChest(ref first, last, size);

        return first;
    }

    internal static void BindSkin(Skin? skin, Span<SkinBind> bindings)
    {
        fixed (SkinBind* entries = bindings)
        {
            Runtime->BindSkin(skin?.GetInstanceId() ?? 0, entries, bindings.Length);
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

    internal static void PlaceAttachment(Node3D node, in Transform3D delta, Transform3D? offset = null)
    {
        Transform3D rest = offset.GetValueOrDefault();
        Runtime->PlaceAttachment(node.GetInstanceId(), delta, offset.HasValue ? &rest : null);
    }

    internal static void Map(in PoseFrames pose, bool first, Waist waist, ref Transform3D authored)
    {
        fixed (Frame* frames = pose.Frames)
        {
            fixed (LocalSlot* locals = pose.Locals)
            {
                var mapping = new Mapping((nint)frames, (nint)locals, pose.Frames.Length, first ? 1 : 0, waist);
                Runtime->Map(mapping, ref authored);
            }
        }
    }

    internal static void Scatter(ReadOnlySpan<Transform3D> sampled, int[] slots, in PoseFrames pose, in Ribbons ribbons)
    {
        CharacterModel.RibbonFit rotations = ribbons.Rotations.GetValueOrDefault();

        fixed (Transform3D* samples = sampled)
        {
            fixed (int* destinations = slots)
            {
                fixed (LocalSlot* locals = pose.Locals)
                {
                    fixed (Frame* frames = pose.Frames)
                    {
                        var request = new ScatterRequest((nint)samples, (nint)destinations, (nint)locals, (nint)frames, ribbons.Rotations.HasValue ? (nint)(&rotations) : 0, sampled.Length, ribbons.Regular, ribbons.Alternate);
                        Runtime->Scatter(request);
                    }
                }
            }
        }
    }

    internal static Transform3D Resolve(Frame[] frames, LocalSlot[] locals, int index, Vector3 scale)
    {
        Transform3D pose;

        fixed (Frame* input = frames)
        {
            fixed (LocalSlot* slots = locals)
            {
                var mapping = new Mapping((nint)input, (nint)slots, frames.Length, 0, new Waist(-1, scale));
                Runtime->Resolve(mapping, index, &pose);
            }
        }

        return pose;
    }

    internal static Transform3D HeadDelta(in Transform3D neck, in Transform3D inverse, in Transform3D adjustment)
    {
        Transform3D delta;

        fixed (Transform3D* offset = &adjustment)
        {
            Runtime->HeadDelta(neck, inverse, offset, &delta);
        }

        return delta;
    }

    internal static Transform3D Compose(in Transform3D parent, in Transform3D local)
    {
        Transform3D delta;
        Runtime->HeadDelta(parent, local, null, &delta);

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

    internal static void Attach(CharacterSkeleton rig, in Transform3D delta, bool reset)
    {
        Runtime->Attach(rig.Handle, delta, reset ? 1 : 0);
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

    internal static void Submit(CharacterSkeleton rig, Span<Bone> bones, Frame[] frames)
    {
        fixed (Frame* input = frames)
        {
            fixed (Bone* output = bones)
            {
                Runtime->Submit(new Submission
                {
                    Skeleton = rig.Handle,
                    Frames = input,
                    Bones = output,
                    Count = bones.Length
                });
            }
        }
    }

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
    private readonly record struct ScatterRequest(nint Samples, nint Slots, nint Output, nint Frames, nint Rotations, int Count, int Ribbon, int Alternate);

    internal readonly record struct PoseFrames(Frame[] Frames, LocalSlot[] Locals);

    internal readonly record struct HeadPiece(ulong Instance, int Bone, Transform3D Rest);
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
        internal delegate* unmanaged[Cdecl]<in Sampling, void> Sample;
        internal delegate* unmanaged[Cdecl]<in Mapping, ref Transform3D, void> Map;
        internal delegate* unmanaged[Cdecl]<in Submission, void> Submit;
        internal delegate* unmanaged[Cdecl]<ulong, in Transform3D, int, void> Attach;
        internal delegate* unmanaged[Cdecl]<in CharacterSkeleton.Request, long> Joint;
        internal nint Simulation;
        internal delegate* unmanaged[Cdecl]<byte*, int, byte*, int, long> DecodeZstd;
        internal nint CampusHair;
        internal nint Face;
        internal nint Mmd;
        internal nint Encounter;
        internal nint PlaybackApi;
        internal nint Sequence;
        internal delegate* unmanaged[Cdecl]<in ScatterRequest, void> Scatter;
        internal delegate* unmanaged[Cdecl]<ulong, IndexedBone*, Transform3D*, int, void> SubmitIndexed;
        internal delegate* unmanaged[Cdecl]<in HeadBinding, HeadPiece*, int, int, void> MoveHead;
        internal delegate* unmanaged[Cdecl]<in PhotoUpdate, int> Photo;
        internal delegate* unmanaged[Cdecl]<in Mapping, int, Transform3D*, void> Resolve;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in Transform3D, in Transform3D, Transform3D*, Transform3D*, void> HeadDelta;
        internal delegate* unmanaged[Cdecl]<Transform3D*, Transform3D*, in Vector3, void> RotatePhoto;
        internal delegate* unmanaged[Cdecl]<byte*, InitialTrack*, int, float, void> Initial;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, int, int, Transform3D*, void> FitHead;
        internal delegate* unmanaged[Cdecl]<int, int, Vector3*, void> FitWaist;
        internal delegate* unmanaged[Cdecl]<int, int, int, CharacterModel.RibbonFit*, void> FitRibbons;
        internal delegate* unmanaged[Cdecl]<ref Transform3D, in Transform3D, int, void> FitChest;
        internal delegate* unmanaged[Cdecl]<ulong, SkinBind*, int, void> BindSkin;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<ref Transform3D, void> Inverse;
        internal delegate* unmanaged[Cdecl]<ulong, in Transform3D, Transform3D*, void> PlaceAttachment;
        internal delegate* unmanaged[Cdecl]<ulong, RestBind*, int, void> BindRest;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<AauSrt*, in AauSrt, AauSliderOperation, int> AdjustSlider;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in AauSrt, int, Transform3D*, void> ComposeSlider;
        internal delegate* unmanaged[Cdecl, SuppressGCTransition]<in SliderPreview, SliderResult*, void> PreviewSlider;
        internal delegate* unmanaged[Cdecl]<in OpusSource, short*, int, OpusLength> ReadOpus;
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

    private struct Submission
    {
        internal ulong Skeleton;
        internal Frame* Frames;
        internal Bone* Bones;
        internal int Count;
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

        internal ReadOnlySpan<Transform3D> Sample(Playback playback)
        {
            if (_active != 0 && _lastSample != playback)
            {
                if (_previousSample == playback)
                {
                    if (_previousPoses is not null)
                        return _previousPoses;

                    // Allocate a second sample only when two interleaved phases actually repeat.
                    _previousPoses = (Transform3D[])_poses.Clone();
                }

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
                            });
                        }
                    }
                }

                _lastSample = playback;
            }

            return _poses;
        }
    }
}