using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;

namespace AAReborn.Rendering.Characters.LowDetail;

internal sealed record CampusMotionCheckpoint(CampusMotion.Playback Current, CampusMotion.Playback? Pending, uint FadeElapsedMilliseconds, float StandingPhaseDegrees);

internal sealed class CampusMotion
{
    private const int StackTrackLimit = 128;
    private const float StaticPosePeriod = 0.001f;
    private static readonly ConditionalWeakTable<byte[], MotionFile> SharedMotions = new();
    private static readonly Lock MotionBindingGate = new();

    private readonly XaAnimation.ClipFields[] _clips;

    // A roster submission borrows these pinned arrays until the synchronous batch returns.
    private readonly NativePlayback.Clock[] _playback = GC.AllocateArray<NativePlayback.Clock>(1, true);
    private ulong _rig;
    private MotionData? _source;

    private CampusMotion(XaAnimation.ClipFields[] clips, OriginalCampusClips locomotion, MotionData source)
    {
        _clips = clips;
        _source = source;
        Locomotion = locomotion;
        _clock = new NativePlayback.Clock(new NativePlayback.Cursor(locomotion.Standing, clips[locomotion.Standing].InitialFrame));
    }

    private ref NativePlayback.Clock _clock => ref _playback[0];

    internal float StandingPhaseDegrees
    {
        get => _clock.Phase;
        set => _clock.Phase = value;
    }

    internal OriginalCampusClips Locomotion { get; }
    internal int CurrentSlot => _clock.Current.Slot;

    internal int PendingSlot => _clock.Weight > 0 ? _clock.Pending.Slot : -1;

    private static MotionData IndexTracks(XaAnimation.Track[] tracks, ReadOnlySpan<int> selection, byte[] bytes)
    {
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var blocks = new NativeAnimation.KeyBlock[selection.Length];
        var total = 0;

        for (var index = 0; index < selection.Length; index++)
        {
            XaAnimation.Track source = tracks[selection[index]];
            int count = source.SamplingKeyCount(bytes);
            blocks[index] = new NativeAnimation.KeyBlock(source.KeysByteOffset, total, count);
            digest.AppendData(bytes.AsSpan(source.KeysByteOffset, count * XaAnimation.KeySize));
            total += count;
        }

        digest.AppendData(MemoryMarshal.AsBytes(blocks.AsSpan()));

        return new MotionData(bytes, tracks, selection.ToArray(), blocks, total, digest.GetHashAndReset());
    }

    internal static uint ElapsedMilliseconds(ref double remainder, double seconds)
    {
        const int millisecondsPerSecond = 1000;
        remainder += seconds * millisecondsPerSecond;
        var elapsed = (uint)remainder;
        remainder -= elapsed;

        return elapsed;
    }

    internal static CampusMotion Read(byte[] animationBytes, IReadOnlySet<string> boneNames, RosterMember member, int height)
    {
        if (!XaAnimation.IsAnimationOnly(animationBytes))
            throw new InvalidDataException("Unsupported campus avatar animation format.");

        MotionFile file = SharedMotions.GetValue(animationBytes, ReadFile);
        XaAnimation.ClipFields[] clips = file.Clips;
        OriginalCampusClips requested = Assets.Instance.Personalities.Movement.Clips(member.Personality, member.Gender != 0, height);
        OriginalCampusClips defaults = OriginalCampusMovement.DefaultClips;
        int standing = XaAnimation.IsClipIndex(requested.Standing) && CanStand(clips[requested.Standing]) ? requested.Standing : defaults.Standing;
        int walking = HasMotion(clips[requested.Walking]) ? requested.Walking : defaults.Walking;
        int running = HasMotion(clips[requested.Running]) ? requested.Running : defaults.Running;

        if (!CanStand(clips[standing]) || !HasMotion(clips[walking]))
            throw new InvalidDataException("Invalid campus idle or walk animation bounds.");

        if (!HasMotion(clips[running]))
            running = walking;

        Span<int> selection = file.Tracks.Length <= StackTrackLimit ? stackalloc int[file.Tracks.Length] : new int[file.Tracks.Length];
        var count = 0;

        for (var i = 0; i < file.Tracks.Length; i++)
        {
            ref readonly XaAnimation.Track track = ref file.Tracks[i];

            if (!boneNames.Contains(track.Name))
                continue;

            if (track.TransformEncoding != XaAnimation.TrackMode.Quaternion)
                throw new InvalidDataException($"Unsupported campus animation track mode for '{track.Name}'.");

            selection[count++] = i;
        }

        if (count == 0)
            throw new InvalidDataException("The campus animation does not match its body rig.");

        selection = selection[..count];

        lock (file)
        {
            if (file.Selection is null || !selection.SequenceEqual(file.Selection.Indices))
                file.Selection = IndexTracks(file.Tracks, selection, animationBytes);

            return new CampusMotion(clips, new OriginalCampusClips(standing, walking, running), file.Selection);
        }
    }

    private static MotionFile ReadFile(byte[] animationBytes)
    {
        XaAnimation.ClipFields[] clips = GC.AllocateArray<XaAnimation.ClipFields>(XaAnimation.ClipCount, true);

        const int firstStanding = 59;
        const int lastStanding = 80;

        for (var slot = 0; slot < clips.Length; slot++)
        {
            clips[slot] = XaAnimation.ReadClip(animationBytes, slot) with
            {
                StandingSway = slot is >= firstStanding and <= lastStanding
            };
        }

        return new MotionFile(clips, XaAnimation.ReadTrackArray(animationBytes, "Invalid campus animation track count."));
    }

    internal unsafe void Bind(CharacterSkeleton rig, string rigPrefix)
    {
        _rig = rig.Handle;
        MotionData source = _source!;
        Span<int> indices = source.Indices.Length <= StackTrackLimit ? stackalloc int[source.Indices.Length] : new int[source.Indices.Length];

        for (var index = 0; index < indices.Length; index++)
            indices[index] = rig.FindBone(source.Tracks[source.Indices[index]].Name);

        fixed (byte* bytes = source.Bytes, digest = source.Digest)
        {
            fixed (NativeAnimation.KeyBlock* blocks = source.Blocks)
            {
                fixed (int* bones = indices)
                {
                    var binding = new Binding((nint)bytes, (nint)blocks, (nint)bones, (nint)digest, source.KeyCount, rig.FindBone(rigPrefix + "_N_spin"));

                    // Native bind_campus compacts a shared weak motion table during each rig bind.
                    lock (MotionBindingGate)
                    {
                        if (NativeCampus.Runtime->BindMotion(_rig, in binding, indices.Length) < 0)
                            throw new InvalidOperationException("Invalid campus motion binding.");
                    }
                }
            }
        }

        _source = null;
    }

    internal bool Select(int slot) => _clock.Select(_clips, NativePlayback.Command.Campus, slot);

    internal void KeepStandingPhase(CampusMotion previous)
    {
        StandingPhaseDegrees = previous.StandingPhaseDegrees;
    }

    internal CampusMotionCheckpoint CaptureCheckpoint()
    {
        NativePlayback.Cursor current = _clock.Current;
        NativePlayback.Cursor pending = _clock.Pending;

        return new CampusMotionCheckpoint(new Playback(current.Slot, current.Frame, current.Loops), pending.Slot < 0 ? null : new Playback(pending.Slot, pending.Frame, pending.Loops), (uint)_clock.Elapsed, StandingPhaseDegrees);
    }

    internal void RestoreCheckpoint(CampusMotionCheckpoint checkpoint, bool clockOnly)
    {
        Playback current = checkpoint.Current;
        _clock.Current = new NativePlayback.Cursor(current.Slot, current.Frame, current.Loops);
        _clock.Pending = checkpoint.Pending is { } pending ? new NativePlayback.Cursor(pending.Slot, pending.Frame, pending.Loops) : new NativePlayback.Cursor(-1, 0);
        _clock.Elapsed = checkpoint.FadeElapsedMilliseconds;
        StandingPhaseDegrees = checkpoint.StandingPhaseDegrees;
        ReadOnlySpan<FrameRequest> frames = [Request(1, default, [])];

        if (clockOnly)
            AdvanceClocks(frames, 0);
        else
            Submit(frames, 0);

        GC.KeepAlive(this);
    }

    internal unsafe FrameRequest Request(float rate, Head head, CampusHairPhysics.Hair[] hair)
    {
        fixed (NativePlayback.Clock* clock = _playback)
        {
            fixed (XaAnimation.ClipFields* clips = _clips)
            {
                fixed (CampusHairPhysics.Hair* parts = hair)
                {
                    return new FrameRequest(_rig, (nint)clock, (nint)clips, _clips.Length, rate, head.Node, head.Bone, hair.Length, (nint)parts);
                }
            }
        }
    }

    internal float GestureDuration(CampusGesture gesture) => GestureDuration(_clips[(int)gesture]);

    internal static float ReadGestureDuration(byte[]? animationBytes, CampusGesture gesture)
    {
        if (animationBytes is null || !XaAnimation.IsAnimationOnly(animationBytes))
            return 0;

        return GestureDuration(XaAnimation.ReadClip(animationBytes, (int)gesture));
    }

    private static bool HasBounds(XaAnimation.ClipFields clip) => float.IsFinite(clip.Duration) && float.IsFinite(clip.StartFrame) && float.IsFinite(clip.EndFrame) && clip.Duration >= 0 && clip.StartFrame >= 0 && clip.EndFrame >= clip.StartFrame;

    private static bool HasMotion(XaAnimation.ClipFields clip) => HasBounds(clip) && clip.Duration > 0 && clip.EndFrame > clip.StartFrame;

    private static bool CanStand(XaAnimation.ClipFields clip) => HasMotion(clip) || (HasBounds(clip) && clip.StartFrame == clip.EndFrame && (clip.StartFrame > 0 || clip.Duration > 0));

    private static float GestureDuration(XaAnimation.ClipFields clip)
    {
        if (HasMotion(clip))
            return clip.Duration;

        return HasBounds(clip) && clip.Duration == 0 && clip.StartFrame > 0 ? StaticPosePeriod : 0;
    }

    internal static unsafe void AdvanceClocks(ReadOnlySpan<FrameRequest> frames, uint milliseconds)
    {
        if (frames.IsEmpty)
            return;

        fixed (FrameRequest* start = frames)
        {
            NativeCampus.Runtime->AdvanceClocks(start, frames.Length, milliseconds);
        }
    }

    internal static unsafe void SamplePoses(ReadOnlySpan<FrameRequest> frames)
    {
        if (frames.IsEmpty)
            return;

        fixed (FrameRequest* start = frames)
        {
            if (NativeCampus.Runtime->ApplyPoses(start, frames.Length) < 0)
                throw new InvalidOperationException("Invalid campus motion binding.");
        }
    }

    internal static unsafe void Submit(ReadOnlySpan<FrameRequest> frames, uint milliseconds)
    {
        if (frames.IsEmpty)
            return;

        fixed (FrameRequest* start = frames)
        {
            if (NativeCampus.Runtime->Submit(start, frames.Length, milliseconds) < 0)
                throw new InvalidOperationException("Invalid campus motion binding.");
        }
    }

    private sealed record MotionFile(XaAnimation.ClipFields[] Clips, XaAnimation.Track[] Tracks)
    {
        internal MotionData? Selection;
    }

    private sealed record MotionData(byte[] Bytes, XaAnimation.Track[] Tracks, int[] Indices, NativeAnimation.KeyBlock[] Blocks, int KeyCount, byte[] Digest);

    internal readonly record struct Playback(int Slot, float Frame, int Loops = 0);
    internal readonly record struct Binding(nint Bytes, nint Blocks, nint Bones, nint Digest, int KeyCount, int Spine);
    internal readonly record struct Head(ulong Node, int Bone);
    internal readonly record struct FrameRequest(ulong Rig, nint Clock, nint Clips, int Count, float Rate, ulong HeadNode, int HeadBone, int HairCount, nint Hair);
}