using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;

namespace AAReborn.Characters.Rendering.LowDetail;

internal readonly record struct CampusAffectionGestures(CampusGesture Initiator, CampusGesture Recipient)
{
    internal CampusEyeExpression InitiatorEyes { get; init; }
    internal CampusEyeExpression RecipientEyes { get; init; }
}

internal enum CampusGesture
{
    StalkFallbackWalk = 1,
    KissReceiveEqual = 11,
    KissGiveEqual = 12,
    KissReceiveTaller = 13,
    KissGiveTaller = 14,
    KissReceiveTallest = 15,
    KissGiveTallest = 16,
    KissReceiveShorter = 17,
    KissGiveShorter = 18,
    KissReceiveShortest = 19,
    KissGiveShortest = 20,
    HugReceive = 21,
    HugGive = 22,
    HeadPatReceive = 23,
    HeadPatGive = 24,
    TouchFemaleReceive = 25,
    TouchFemaleGive = 26,
    TouchMaleGive = 29,
    TouchMaleReceive = 30,
    FightStance0 = 43,
    FightReceive0 = 44,
    FightStance1 = 45,
    FightReceive1 = 46,
    FightStance2 = 47,
    FightReceive2 = 48,
    FightFall = 49,
    SoloEncounter = 50,
    CallGroup = 51,
    MassageReceive = 52,
    MassageGive = 53,
    RefusalFirst = 54,
    RefusalSecond = 55,
    KaraokeSeated = 56,
    KaraokeSinging = 57,
    DeskSleep = 58,
    EncounterSecondarySelector19 = 27,
    EncounterPrimarySelector19 = 28,
    EncounterSecondarySelector20 = 31,
    EncounterPrimarySelector20 = 32,
    EncounterSecondarySelector21 = 33,
    EncounterPrimarySelector21 = 34,
    EncounterPrimarySelector22 = 35,
    EncounterSecondarySelector22 = 36,
    EncounterPrimarySelector23 = 37,
    EncounterSecondarySelector23 = 38,
    EncounterSecondarySelector24 = 39,
    EncounterPrimarySelector24 = 40,
    EncounterSecondarySelector25 = 41,
    EncounterPrimarySelector25 = 42
}

internal sealed record CampusMotionCheckpoint(CampusMotion.Playback Current, CampusMotion.Playback? Pending, uint FadeElapsedMilliseconds, float StandingPhaseDegrees);

internal sealed class CampusMotion
{
    private const float StaticPosePeriod = 0.001f;
    private static readonly ConditionalWeakTable<byte[], WeakReference<MotionData>> SharedMotions = new();

    private readonly CharacterPose.ClipFields[] _clips;

    // A roster submission borrows these pinned arrays until the synchronous batch returns.
    private readonly NativePlayback.Clock[] _playback = GC.AllocateArray<NativePlayback.Clock>(1, true);
    private byte[] _digest;
    private CharacterPose.QuaternionKey[] _keys;
    private string[] _names;
    private ulong _rig;
    private MotionData? _source;
    private Track[] _tracks;

    private CampusMotion(CharacterPose.ClipFields[] clips, OriginalCampusClips locomotion, List<CharacterPose.Track> sources, byte[] bytes)
    {
        _clips = clips;
        WeakReference<MotionData> slot = SharedMotions.GetValue(bytes, static _ => new WeakReference<MotionData>(null!));

        lock (slot)
        {
            if (!slot.TryGetTarget(out _source) || !CollectionsMarshal.AsSpan(sources).SequenceEqual(_source.Selection))
            {
                _source = Decode(sources, bytes);
                slot.SetTarget(_source);
            }

            _tracks = _source.Tracks;
            _names = _source.Names;
            _keys = _source.Keys;
            _digest = _source.Digest;
        }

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

    private static MotionData Decode(List<CharacterPose.Track> sources, byte[] bytes)
    {
        var tracks = new Track[sources.Count];
        var names = new string[sources.Count];
        var total = 0;

        for (var index = 0; index < sources.Count; index++)
        {
            CharacterPose.Track source = sources[index];
            names[index] = source.Name;
            int count = source.SamplingKeyCount(bytes);
            tracks[index] = new Track(total, count);
            total += count;
        }

        var keys = new CharacterPose.QuaternionKey[total];
        var next = 0;

        for (var track = 0; track < sources.Count; track++)
        {
            CharacterPose.Track source = sources[track];

            for (var index = 0; index < tracks[track].Count; index++)
            {
                CharacterPose.QuaternionKey key = CharacterPose.ReadQuaternionKey(bytes.AsSpan(source.KeyOffset(index)));

                keys[next++] = key with
                {
                    Rotation = key.Rotation.Normalized()
                };
            }
        }

        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(MemoryMarshal.AsBytes(tracks.AsSpan()));
        digest.AppendData(MemoryMarshal.AsBytes(keys.AsSpan()));
        byte[] digestBytes = digest.GetHashAndReset();

        return new MotionData(sources.ToArray(), tracks, names, keys, digestBytes);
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
        if (!CharacterPose.IsAnimationOnly(animationBytes))
            throw new InvalidDataException("Unsupported campus avatar animation format.");

        CharacterPose.ClipFields[] clips = GC.AllocateArray<CharacterPose.ClipFields>(CharacterPose.ClipCount, true);

        const int firstStanding = 59;
        const int lastStanding = 80;

        for (var slot = 0; slot < clips.Length; slot++)
        {
            clips[slot] = CharacterPose.ReadClip(animationBytes, slot) with
            {
                StandingSway = slot is >= firstStanding and <= lastStanding
            };
        }

        OriginalCampusClips requested = Assets.Instance.Personalities.CampusClips(member.Personality, member.Gender != 0, height);
        OriginalCampusClips defaults = OriginalPersonalityCatalog.DefaultCampusClips;
        int standing = CharacterPose.IsClipIndex(requested.Standing) && CanStand(clips[requested.Standing]) ? requested.Standing : defaults.Standing;
        int walking = HasMotion(clips[requested.Walking]) ? requested.Walking : defaults.Walking;
        int running = HasMotion(clips[requested.Running]) ? requested.Running : defaults.Running;

        if (!CanStand(clips[standing]) || !HasMotion(clips[walking]))
            throw new InvalidDataException("Invalid campus idle or walk animation bounds.");

        if (!HasMotion(clips[running]))
            running = walking;

        var tracks = new List<CharacterPose.Track>();

        foreach (CharacterPose.Track track in CharacterPose.ReadTracks(animationBytes, 0, "Invalid campus animation track count."))
        {
            if (!boneNames.Contains(track.Name))
                continue;

            if (track.TransformEncoding != CharacterPose.TrackMode.Quaternion)
                throw new InvalidDataException($"Unsupported campus animation track mode for '{track.Name}'.");

            tracks.Add(track);
        }

        if (tracks.Count == 0)
            throw new InvalidDataException("The campus animation does not match its body rig.");

        return new CampusMotion(clips, new OriginalCampusClips(standing, walking, running), tracks, animationBytes);
    }

    internal unsafe void Bind(CharacterSkeleton rig, string rigPrefix)
    {
        _rig = rig.Handle;
        var indices = new int[_tracks.Length];

        for (var index = 0; index < indices.Length; index++)
            indices[index] = rig.FindBone(_names[index]);

        fixed (CharacterPose.QuaternionKey* keys = _keys)
        {
            fixed (Track* tracks = _tracks)
            {
                fixed (int* bones = indices)
                {
                    fixed (byte* digest = _digest)
                    {
                        var binding = new Binding((nint)keys, (nint)tracks, (nint)bones, (nint)digest, _keys.Length, rig.FindBone(rigPrefix + "_N_spin"));
                        rig.Send(CharacterSkeleton.Command.BindCampus, indices.Length, &binding);
                    }
                }
            }
        }

        _source = null;
        _tracks = [];
        _keys = [];
        _names = [];
        _digest = [];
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

    internal void RestoreCheckpoint(CampusMotionCheckpoint checkpoint)
    {
        Playback current = checkpoint.Current;
        _clock.Current = new NativePlayback.Cursor(current.Slot, current.Frame, current.Loops);
        _clock.Pending = checkpoint.Pending is { } pending ? new NativePlayback.Cursor(pending.Slot, pending.Frame, pending.Loops) : new NativePlayback.Cursor(-1, 0);
        _clock.Elapsed = checkpoint.FadeElapsedMilliseconds;
        StandingPhaseDegrees = checkpoint.StandingPhaseDegrees;
        Submit([Request(1, default, [])], 0);
        GC.KeepAlive(this);
    }

    internal unsafe FrameRequest Request(float rate, Head head, CampusHairPhysics.Hair[] hair)
    {
        fixed (NativePlayback.Clock* clock = _playback)
        {
            fixed (CharacterPose.ClipFields* clips = _clips)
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
        if (animationBytes is null || !CharacterPose.IsAnimationOnly(animationBytes))
            return 0;

        return GestureDuration(CharacterPose.ReadClip(animationBytes, (int)gesture));
    }

    private static bool HasBounds(CharacterPose.ClipFields clip) => float.IsFinite(clip.Duration) && float.IsFinite(clip.StartFrame) && float.IsFinite(clip.EndFrame) && clip.Duration >= 0 && clip.StartFrame >= 0 && clip.EndFrame >= clip.StartFrame;

    private static bool HasMotion(CharacterPose.ClipFields clip) => HasBounds(clip) && clip.Duration > 0 && clip.EndFrame > clip.StartFrame;

    private static bool CanStand(CharacterPose.ClipFields clip) => HasMotion(clip) || (HasBounds(clip) && clip.StartFrame == clip.EndFrame && (clip.StartFrame > 0 || clip.Duration > 0));

    private static float GestureDuration(CharacterPose.ClipFields clip)
    {
        if (HasMotion(clip))
            return clip.Duration;

        return HasBounds(clip) && clip.Duration == 0 && clip.StartFrame > 0 ? StaticPosePeriod : 0;
    }

    internal static unsafe void Submit(ReadOnlySpan<FrameRequest> frames, uint milliseconds)
    {
        if (frames.IsEmpty)
            return;

        fixed (FrameRequest* start = frames)
        {
            if (NativeAnimation.Joint(new CharacterSkeleton.Request(0, CharacterSkeleton.Command.Campus, frames.Length, milliseconds, (nint)start)) < 0)
                throw new InvalidOperationException("Invalid campus motion binding.");
        }
    }

    private sealed record MotionData(CharacterPose.Track[] Selection, Track[] Tracks, string[] Names, CharacterPose.QuaternionKey[] Keys, byte[] Digest);

    internal readonly record struct Playback(int Slot, float Frame, int Loops = 0);
    private readonly record struct Track(int Start, int Count);
    private readonly record struct Binding(nint Keys, nint Tracks, nint Bones, nint Digest, int KeyCount, int Spine);
    internal readonly record struct Head(ulong Node, int Bone);
    internal readonly record struct FrameRequest(ulong Rig, nint Clock, nint Clips, int Count, float Rate, ulong HeadNode, int HeadBone, int HairCount, nint Hair);
}