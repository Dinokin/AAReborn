using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using Godot;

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
    private const int FirstStandingSlot = 59;
    private const int LastStandingSlot = 80;
    private const double MillisecondsPerSecond = 1000;
    private const float DegreesPerMillisecond = 0.1f;
    private const float FullRotationDegrees = 360f;
    private const float BreathingAmplitude = 0.05f;
    private const float StaticPosePeriod = 0.001f;

    private readonly CharacterPose.ClipFields[] _clips;
    private Playback _current;
    private byte[] _digest;
    private uint _fadeElapsedMilliseconds;
    private CharacterPose.QuaternionKey[] _keys;
    private string[] _names;
    private Playback? _pending;
    private ulong _rig;
    private Track[] _tracks;

    private CampusMotion(CharacterPose.ClipFields[] clips, OriginalCampusClips locomotion, List<CharacterPose.Track> sources, byte[] bytes)
    {
        _clips = clips;
        _tracks = new Track[sources.Count];
        _names = new string[sources.Count];
        var total = 0;

        for (var index = 0; index < sources.Count; index++)
        {
            CharacterPose.Track source = sources[index];
            _names[index] = source.Name;
            int count = source.SamplingKeyCount(bytes);
            _tracks[index] = new Track(total, count);
            total += count;
        }

        _keys = new CharacterPose.QuaternionKey[total];
        var next = 0;

        for (var track = 0; track < sources.Count; track++)
        {
            CharacterPose.Track source = sources[track];

            for (var index = 0; index < _tracks[track].Count; index++)
            {
                CharacterPose.QuaternionKey key = CharacterPose.ReadQuaternionKey(bytes.AsSpan(source.KeyOffset(index)));
                _keys[next++] = key with { Rotation = key.Rotation.Normalized() };
            }
        }

        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(MemoryMarshal.AsBytes(_tracks.AsSpan()));
        digest.AppendData(MemoryMarshal.AsBytes(_keys.AsSpan()));
        _digest = digest.GetHashAndReset();
        Locomotion = locomotion;
        _current = Start(locomotion.Standing);
    }

    internal float StandingPhaseDegrees { get; set; }

    internal OriginalCampusClips Locomotion { get; }
    internal int CurrentSlot => _current.Slot;

    internal static CampusMotion Read(byte[] animationBytes, IReadOnlySet<string> boneNames, RosterMember member, int height)
    {
        if (!CharacterPose.IsAnimationOnly(animationBytes))
            throw new InvalidDataException("Unsupported campus avatar animation format.");

        var clips = new CharacterPose.ClipFields[CharacterPose.ClipCount];

        for (var slot = 0; slot < clips.Length; slot++)
            clips[slot] = CharacterPose.ReadClip(animationBytes, slot);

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

        _tracks = [];
        _keys = [];
        _names = [];
        _digest = [];
    }

    internal bool Select(int slot)
    {
        // 0x557FF0 leaves a current or already queued clip at its existing phase.
        if (_current.Slot == slot || _pending?.Slot == slot)
            return false;

        _current = Start(slot);
        _pending = null;

        return true;
    }

    internal void KeepStandingPhase(CampusMotion previous)
    {
        StandingPhaseDegrees = previous.StandingPhaseDegrees;
    }

    internal CampusMotionCheckpoint CaptureCheckpoint() => new(_current, _pending, _fadeElapsedMilliseconds, StandingPhaseDegrees);

    internal void RestoreCheckpoint(CampusMotionCheckpoint checkpoint)
    {
        _current = checkpoint.Current;
        _pending = checkpoint.Pending;
        _fadeElapsedMilliseconds = checkpoint.FadeElapsedMilliseconds;
        StandingPhaseDegrees = checkpoint.StandingPhaseDegrees;
        Submit([PreparePose(0)]);
    }

    internal FrameRequest Advance(uint milliseconds, float rate)
    {
        if (_pending is { } pending)
        {
            _current = ClampToEndpoint(AdvanceFrame(_current, milliseconds, rate));
            _pending = ClampToEndpoint(AdvanceFrame(pending, milliseconds, rate));
            _fadeElapsedMilliseconds += milliseconds;

            if (_fadeElapsedMilliseconds >= _clips[_current.Slot].FadeMilliseconds)
            {
                _current = _pending.Value;
                _pending = null;
            }
        }
        else
        {
            AdvanceCurrent(milliseconds, rate);
        }

        return PreparePose(milliseconds);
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

    private Playback Start(int slot)
    {
        CharacterPose.ClipFields clip = _clips[slot];

        return new Playback(slot, clip.Reverse ? clip.EndFrame : clip.StartFrame);
    }

    private Playback AdvanceFrame(Playback playback, uint milliseconds, float rate)
    {
        CharacterPose.ClipFields clip = _clips[playback.Slot];

        if (clip.Duration == 0)
            return playback;

        double advance = (clip.EndFrame - clip.StartFrame) * (milliseconds / (clip.Duration * MillisecondsPerSecond)) * rate;

        return playback with { Frame = (float)(playback.Frame + (clip.Reverse ? -advance : advance)) };
    }

    private void AdvanceCurrent(uint milliseconds, float rate)
    {
        _current = AdvanceFrame(_current, milliseconds, rate);
        CharacterPose.ClipFields clip = _clips[_current.Slot];

        if (clip.Reverse ? _current.Frame >= clip.StartFrame : _current.Frame <= clip.EndFrame)
            return;

        if (clip.LoopFlag == 1)
        {
            if (clip.HasSuccessor)
                _current = _current with { Loops = _current.Loops + 1 };

            if (!clip.HasSuccessor || _current.Loops < clip.LoopLimit)
            {
                float width = clip.EndFrame - clip.StartFrame;
                float overflow = clip.Reverse ? clip.StartFrame - _current.Frame : _current.Frame - clip.EndFrame;
                float distance = MathF.Ceiling(overflow / width) * width;
                _current = _current with { Frame = _current.Frame + (clip.Reverse ? distance : -distance) };

                return;
            }
        }

        if (clip.HasSuccessor && CharacterPose.IsClipIndex(clip.Successor) && HasBounds(_clips[clip.Successor]))
        {
            if (clip.FadeMilliseconds == 0)
            {
                _current = Start(clip.Successor);
            }
            else
            {
                _pending = Start(clip.Successor);
                _fadeElapsedMilliseconds = 0;
            }

            return;
        }

        _current = ClampToEndpoint(_current);
    }

    private Playback ClampToEndpoint(Playback playback)
    {
        CharacterPose.ClipFields clip = _clips[playback.Slot];

        return clip.Reverse ? playback with { Frame = Math.Max(playback.Frame, clip.StartFrame) } : playback with { Frame = Math.Min(playback.Frame, clip.EndFrame) };
    }

    private FrameRequest PreparePose(uint milliseconds)
    {
        CharacterPose.ClipFields clip = _clips[_current.Slot];
        bool breathes = _current.Slot is >= FirstStandingSlot and <= LastStandingSlot;

        if (breathes)
        {
            StandingPhaseDegrees += milliseconds * DegreesPerMillisecond;

            if (StandingPhaseDegrees > FullRotationDegrees)
                StandingPhaseDegrees = 0;
        }

        float spineOffset = breathes ? BreathingAmplitude * Mathf.Cos(Mathf.DegToRad(StandingPhaseDegrees)) : 0;
        bool held = _pending is null && clip.StartFrame == clip.EndFrame;

        return new FrameRequest(_rig, _current.Frame, _pending.GetValueOrDefault().Frame, _pending.HasValue ? FadeWeight(clip) : 0, spineOffset, _pending.HasValue ? 1 : 0, held ? 1 : 0);
    }

    internal static unsafe void Submit(ReadOnlySpan<FrameRequest> frames)
    {
        if (frames.IsEmpty)
            return;

        fixed (FrameRequest* start = frames)
        {
            if (NativeAnimation.Joint(new CharacterSkeleton.Request(0, CharacterSkeleton.Command.Campus, frames.Length, 0, (nint)start)) < 0)
                throw new InvalidOperationException("Invalid campus motion binding.");
        }
    }

    private float FadeWeight(CharacterPose.ClipFields outgoing)
    {
        float fraction = _fadeElapsedMilliseconds / (float)outgoing.FadeMilliseconds;

        return (FadeEasing)outgoing.Easing switch
        {
            FadeEasing.Linear => fraction,
            FadeEasing.QuadraticIn => fraction * fraction,
            FadeEasing.QuadraticOut => (2 - fraction) * fraction,
            FadeEasing.Cosine => (1 - Mathf.Cos(Mathf.Pi * fraction)) * 0.5f,
            _ => fraction
        };
    }

    private enum FadeEasing : byte
    {
        Linear = 0,
        QuadraticIn = 1,
        QuadraticOut = 2,
        Cosine = 3
    }

    internal readonly record struct Playback(int Slot, float Frame, int Loops = 0);
    private readonly record struct Track(int Start, int Count);
    private readonly record struct Binding(nint Keys, nint Tracks, nint Bones, nint Digest, int KeyCount, int Spine);
    internal readonly record struct FrameRequest(ulong Rig, float Frame, float Incoming, float Weight, float Offset, int Blend, int Held);
}