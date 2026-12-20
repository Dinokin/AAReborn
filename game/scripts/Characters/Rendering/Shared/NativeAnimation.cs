using System.Runtime.InteropServices;
using AAReborn.Formats.Original;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal static unsafe class NativeAnimation
{
    private const int ApiVersion = 19;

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

    internal static void Map(Frame[] frames, LocalSlot[] locals, bool first)
    {
        fixed (Frame* input = frames)
        fixed (LocalSlot* poses = locals)
        {
            Runtime->Map(input, frames.Length, poses, first ? 1 : 0);
        }
    }

    internal static void Scatter(ReadOnlySpan<Transform3D> sampled, int[] slots, LocalSlot[] locals)
    {
        fixed (Transform3D* poses = sampled)
        fixed (int* destinations = slots)
        fixed (LocalSlot* output = locals)
        {
            Runtime->Scatter(poses, destinations, output, sampled.Length);
        }
    }

    internal static long Joint(in CharacterSkeleton.Request request) => Runtime->Joint(request);

    internal static void Attach(CharacterSkeleton rig, in Transform3D delta, bool reset)
    {
        Runtime->Attach(rig.Handle, delta, reset ? 1 : 0);
    }

    internal readonly record struct HeadPiece(ulong Instance, int Bone, Transform3D Rest);
    internal readonly record struct HeadBinding(ulong Body, Transform3D InverseNeck, int Neck);

    internal static void MoveHead(in HeadBinding binding, HeadPiece[] pieces, bool reset)
    {
        fixed (HeadPiece* first = pieces)
        {
            Runtime->MoveHead(binding, first, pieces.Length, reset ? 1 : 0);
        }
    }

    internal enum PhotoPhase { Adjust = 0, Apply = 1, Restore = 2 }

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

    internal static bool AdjustPhoto(CharacterSkeleton rig, Span<PhotoJoint> joints, PhotoPhase phase, LocalSlot[]? locals = null)
    {
        fixed (PhotoJoint* start = joints)
        fixed (LocalSlot* slots = locals)
        {
            var update = new PhotoUpdate(rig.Handle, (nint)start, (nint)slots, joints.Length, phase);
            return Runtime->Photo(update) != 0;
        }
    }

    private readonly record struct PhotoUpdate(ulong Rig, nint Joints, nint Locals, int Count, PhotoPhase Phase);

    internal readonly record struct IndexedBone(int Bone, int Track);

    internal static void SubmitIndexed(CharacterSkeleton rig, IndexedBone[] bindings, ReadOnlySpan<Transform3D> samples)
    {
        if (bindings.Length == 0)
            return;

        fixed (IndexedBone* bones = bindings)
        fixed (Transform3D* poses = samples)
        {
            Runtime->SubmitIndexed(rig.Handle, bones, poses, bindings.Length);
        }
    }

    internal static void Submit(CharacterSkeleton rig, Span<Bone> bones, Frame[] frames)
    {
        fixed (Frame* input = frames)
        {
            fixed (Bone* output = bones)
            {
                Runtime->Submit(new Submission { Skeleton = rig.Handle, Frames = input, Bones = output, Count = bones.Length });
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal delegate* unmanaged[Cdecl]<in Sampling, int> Bind;
        internal delegate* unmanaged[Cdecl]<in Sampling, void> Sample;
        internal delegate* unmanaged[Cdecl]<Frame*, int, LocalSlot*, int, void> Map;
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
        internal delegate* unmanaged[Cdecl]<Transform3D*, int*, LocalSlot*, int, void> Scatter;
        internal delegate* unmanaged[Cdecl]<ulong, IndexedBone*, Transform3D*, int, void> SubmitIndexed;
        internal delegate* unmanaged[Cdecl]<in HeadBinding, HeadPiece*, int, int, void> MoveHead;
        internal delegate* unmanaged[Cdecl]<in PhotoUpdate, int> Photo;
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
                        _active = Runtime->Bind(new Sampling { Bytes = bytes, Tracks = bindings, Poses = poses, Count = tracks.Length });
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
                            Runtime->Sample(new Sampling { Bytes = bytes, Tracks = bindings, Poses = poses, Count = _active, Playback = playback });
                        }
                    }
                }

                _lastSample = playback;
            }

            return _poses;
        }
    }
}