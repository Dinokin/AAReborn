using System.Buffers;
using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal static unsafe class NativeAnimation
{
    private static readonly Api* Runtime = (Api*)NativeApi.Animation;

    internal static void DecodeKeys(byte* source, TransformKeyframe* destination, KeyBlock* blocks, int count)
    {
        Runtime->DecodeKeys(source, destination, blocks, count);
    }

    internal static Dictionary<string, Transform3D>? InitialPose(byte[] animationBytes, int clip)
    {
        // The native SchoolIn HAE/HSE files use XA v3 with only an animation section.
        if (!XaAnimation.IsClipIndex(clip) || !XaAnimation.IsAnimationOnly(animationBytes))
            return null;

        float sampleFrame = XaAnimation.ReadClip(animationBytes, clip).InitialFrame;

        if (!float.IsFinite(sampleFrame) || sampleFrame < 0)
            return null;

        XaAnimation.Track[] tracks = XaAnimation.ReadTrackArray(animationBytes, "Invalid character pose track count.");

        return InitialPose(animationBytes, tracks, sampleFrame);
    }

    private static Dictionary<string, Transform3D> InitialPose(byte[] animation, XaAnimation.Track[] tracks, float frame)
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

    internal readonly record struct TransformKeyframe(int Frame, Quaternion Rotation, Vector3 Position, Vector3 Scale);
    internal readonly record struct KeyBlock(int SourceBytes, int Destination, int Count);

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

    internal readonly record struct Waist(int Index, Vector3 Scale);
    internal readonly record struct Mapping(nint Frames, nint Locals, int Count, int First, Waist Waist);

    internal readonly record struct Ribbons(int Regular, int Alternate, CharacterModel.RibbonFit? Rotations);
    private readonly record struct ScatterRequest(nint Slots, nint Output, nint Frames, nint Rotations, int Count, int Ribbon, int Alternate);

    internal readonly record struct PoseFrames(Frame[] Frames, LocalSlot[] Locals);

    internal readonly record struct Segment(int Frame, int Lower, int Upper);

    internal struct Track
    {
        internal int Offset;
        internal int Count;
        internal XaAnimation.TrackMode Encoding;
        internal int Dense;
        internal int Destination;
        internal Segment Current;
        internal Segment Incoming;

        internal Track(XaAnimation.Track track, byte[] motion)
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

    internal sealed class Motion
    {
        private readonly int _active;
        private readonly byte[] _bytes;
        private readonly Track[] _tracks;
        private Playback? _lastSample;
        private Transform3D[] _poses;
        private Transform3D[]? _previousPoses;
        private Playback? _previousSample;

        internal Motion(byte[] motion, XaAnimation.Track[] tracks)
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

    [StructLayout(LayoutKind.Sequential)]
    private struct Api
    {
        internal delegate* unmanaged[Cdecl]<in Sampling, int> Bind;
        internal delegate* unmanaged[Cdecl]<in Sampling, ScatterRequest*, void> Sample;
        internal delegate* unmanaged[Cdecl]<in Mapping, in View, NativePlayback.BreathClock*, Neck*, int> UpdateView;
        internal delegate* unmanaged[Cdecl]<in ScatterRequest, Transform3D*, void> Scatter;
        internal delegate* unmanaged[Cdecl]<byte*, InitialTrack*, int, float, void> Initial;
        internal delegate* unmanaged[Cdecl]<byte*, TransformKeyframe*, KeyBlock*, int, void> DecodeKeys;
    }
}