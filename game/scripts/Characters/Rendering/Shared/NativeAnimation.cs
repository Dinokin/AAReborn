using AAReborn.Formats.Original;
using Godot;

namespace AAReborn.Characters.Rendering.Shared;

internal static unsafe class NativeAnimation
{
    private const int ApiVersion = 1;
    private const string Service = "AARemakeAnimation";
    private static readonly Api* Runtime = Load();

    private static Api* Load()
    {
        if (!Engine.HasSingleton(Service))
            throw new InvalidOperationException("Use the remake's Godot editor or template built by native/build.py.");

        var api = (Api*)Engine.GetSingleton(Service).Call("get_api", ApiVersion).AsInt64();
        if (api == null)
            throw new InvalidOperationException("Rebuild the remake's Godot animation module.");

        return api;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Api
    {
        internal delegate* unmanaged[Cdecl]<in Sampling, void> Sample;
        internal delegate* unmanaged[Cdecl]<Frame*, int, void> Map;
        internal delegate* unmanaged[Cdecl]<in Submission, void> Submit;
        internal delegate* unmanaged[Cdecl]<ulong, in Transform3D, int, void> Attach;
    }

    internal readonly record struct Segment(int Frame, int Lower, int Upper);

    internal struct Track
    {
        internal int Offset;
        internal int Count;
        internal CharacterPose.TrackMode Encoding;
        internal int Dense;
        internal Segment Current;
        internal Segment Incoming;

        internal Track(CharacterPose.Track track, byte[] motion)
        {
            Offset = track.KeysByteOffset;
            Count = track.KeyCount;
            Encoding = track.TransformEncoding;
            Dense = Count == 1 || CharacterPose.ReadKeyFrame(motion.AsSpan(track.KeyOffset(Count - 1))) < Count ? 1 : 0;
            Current = new(-1, 0, 0);
            Incoming = new(-1, 0, 0);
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

    internal static void Sample(byte[] motion, Track[] tracks, Transform3D[] poses, Playback playback)
    {
        fixed (byte* bytes = motion)
        fixed (Track* input = tracks)
        fixed (Transform3D* output = poses)
            Runtime->Sample(new Sampling { Bytes = bytes, Tracks = input, Poses = output, Count = tracks.Length, Playback = playback });
    }

    internal static void Map(Frame[] frames)
    {
        fixed (Frame* input = frames)
            Runtime->Map(input, frames.Length);
    }

    internal static void Attach(Skeleton3D rig, in Transform3D delta, bool reset)
    {
        Runtime->Attach(rig.GetInstanceId(), delta, reset ? 1 : 0);
    }

    internal static void Submit(Skeleton3D rig, Span<Bone> bones, Frame[]? frames = null)
    {
        fixed (Frame* input = frames)
        fixed (Bone* output = bones)
            Runtime->Submit(new Submission { Skeleton = rig.GetInstanceId(), Frames = input, Bones = output, Count = bones.Length });
    }
}
