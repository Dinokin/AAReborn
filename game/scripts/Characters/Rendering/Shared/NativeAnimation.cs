using System.Runtime.InteropServices;
using AAReborn.Formats.Original;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal static unsafe class NativeAnimation
{
    private const int ApiVersion = 14;

    private const string Service = "AARemakeAnimation";
    private static readonly Api* Runtime = Load();
    internal static nint CampusHair => Runtime->CampusHair;
    internal static nint Face => Runtime->Face;
    internal static nint Mmd => Runtime->Mmd;
    internal static nint Encounter => Runtime->Encounter;
    internal static nint PlaybackApi => Runtime->PlaybackApi;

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

    internal static void Map(Frame[] frames)
    {
        fixed (Frame* input = frames)
        {
            Runtime->Map(input, frames.Length);
        }
    }

    internal static long Joint(in CharacterSkeleton.Request request) => Runtime->Joint(request);

    internal static void Attach(CharacterSkeleton rig, in Transform3D delta, bool reset)
    {
        Runtime->Attach(rig.Handle, delta, reset ? 1 : 0);
    }

    internal static void Submit(CharacterSkeleton rig, Span<Bone> bones, Frame[]? frames = null)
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
        internal delegate* unmanaged[Cdecl]<Frame*, int, void> Map;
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

    internal struct Frame
    {
        internal Transform3D Local;
        internal Transform3D Global;
        internal int Parent;
        internal int Changed;
    }

    internal struct Bone
    {
        internal int Index;
        internal int Frame;
        internal int ParentFrame;
        internal int ParentBone;
        internal Transform3D Pose;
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