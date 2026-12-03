using Godot;
using AAReborn.AssetLoading;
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
    EncounterPrimarySelector25 = 42,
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

    private enum FadeEasing : byte
    {
        Linear = 0,
        QuadraticIn = 1,
        QuadraticOut = 2,
        Cosine = 3
    }

    internal readonly record struct Playback(int Slot, float Frame, int Loops = 0);
    private sealed record BoneTrack(string Name, CharacterPose.QuaternionKey[] Keys);
    private readonly record struct BoneBinding(int Index, List<int>? OutfitBones);

    private readonly CharacterPose.ClipFields[] _clips;
    private readonly BoneTrack[] _tracks;
    private Skeleton3D _rig = null!;
    private BoneBinding[] _bones = [];
    private Transform3D[]? _heldPose;
    private float _heldFrame = float.NaN;
    private int _spineIndex;
    private Playback _current;
    private Playback? _pending;
    private uint _fadeElapsedMilliseconds;
    internal float StandingPhaseDegrees { get; set; }

    private CampusMotion(CharacterPose.ClipFields[] clips, OriginalCampusClips locomotion, BoneTrack[] tracks)
    {
        _clips = clips;
        _tracks = tracks;
        Locomotion = locomotion;
        _current = Start(locomotion.Standing);
    }

    internal OriginalCampusClips Locomotion { get; }
    internal int CurrentSlot => _current.Slot;

    internal static CampusMotion Read(byte[] animationBytes, IReadOnlySet<string> boneNames, RosterMember member, int height)
    {
        if (!CharacterPose.IsAnimationOnly(animationBytes))
            throw new InvalidDataException("Unsupported campus avatar animation format.");

        var clips = new CharacterPose.ClipFields[CharacterPose.ClipCount];
        for (int slot = 0; slot < clips.Length; slot++)
            clips[slot] = CharacterPose.ReadClip(animationBytes, slot);

        var requested = Assets.Instance.Personalities.CampusClips(member.Personality, member.Gender != 0, height);
        var defaults = OriginalPersonalityCatalog.DefaultCampusClips;
        int standing = CharacterPose.IsClipIndex(requested.Standing) && CanStand(clips[requested.Standing]) ? requested.Standing : defaults.Standing;
        int walking = HasMotion(clips[requested.Walking]) ? requested.Walking : defaults.Walking;
        int running = HasMotion(clips[requested.Running]) ? requested.Running : defaults.Running;
        if (!CanStand(clips[standing]) || !HasMotion(clips[walking]))
            throw new InvalidDataException("Invalid campus idle or walk animation bounds.");

        if (!HasMotion(clips[running]))
            running = walking;

        var tracks = new List<BoneTrack>();
        foreach (var track in CharacterPose.ReadTracks(animationBytes, 0, "Invalid campus animation track count."))
        {
            if (!boneNames.Contains(track.Name))
                continue;

            if (track.TransformEncoding != CharacterPose.TrackMode.Quaternion)
                throw new InvalidDataException($"Unsupported campus animation track mode for '{track.Name}'.");

            var keys = new CharacterPose.QuaternionKey[track.KeyCount];
            for (int index = 0; index < keys.Length; index++)
            {
                var key = CharacterPose.ReadQuaternionKey(animationBytes.AsSpan(track.KeyOffset(index)));
                keys[index] = key with { Rotation = key.Rotation.Normalized() };
            }

            tracks.Add(new(track.Name, keys));
        }

        if (tracks.Count == 0)
            throw new InvalidDataException("The campus animation does not match its body rig.");

        return new(clips, new(standing, walking, running), [.. tracks]);
    }

    internal void Bind(Skeleton3D rig, string rigPrefix, Dictionary<int, List<int>>? outfitBones)
    {
        _rig = rig;
        _heldFrame = float.NaN;
        _bones = new BoneBinding[_tracks.Length];
        for (int index = 0; index < _tracks.Length; index++)
        {
            int bone = rig.FindBone(_tracks[index].Name);
            _bones[index] = new(bone, outfitBones?.GetValueOrDefault(bone));
        }

        _spineIndex = rig.FindBone(rigPrefix + "_N_spin");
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

    internal CampusMotionCheckpoint CaptureCheckpoint()
    {
        return new(_current, _pending, _fadeElapsedMilliseconds, StandingPhaseDegrees);
    }

    internal void RestoreCheckpoint(CampusMotionCheckpoint checkpoint)
    {
        _current = checkpoint.Current;
        _pending = checkpoint.Pending;
        _fadeElapsedMilliseconds = checkpoint.FadeElapsedMilliseconds;
        StandingPhaseDegrees = checkpoint.StandingPhaseDegrees;
        ApplyPose(0);
    }

    internal void Advance(uint milliseconds, float rate)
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

        ApplyPose(milliseconds);
    }

    internal float GestureDuration(CampusGesture gesture)
    {
        return GestureDuration(_clips[(int)gesture]);
    }

    internal static float ReadGestureDuration(byte[]? animationBytes, CampusGesture gesture)
    {
        if (animationBytes is null || !CharacterPose.IsAnimationOnly(animationBytes))
            return 0;

        return GestureDuration(CharacterPose.ReadClip(animationBytes, (int)gesture));
    }

    private static bool HasBounds(CharacterPose.ClipFields clip)
    {
        return float.IsFinite(clip.Duration) && float.IsFinite(clip.StartFrame) && float.IsFinite(clip.EndFrame) &&
            clip.Duration >= 0 && clip.StartFrame >= 0 && clip.EndFrame >= clip.StartFrame;
    }

    private static bool HasMotion(CharacterPose.ClipFields clip)
    {
        return HasBounds(clip) && clip.Duration > 0 && clip.EndFrame > clip.StartFrame;
    }

    private static bool CanStand(CharacterPose.ClipFields clip)
    {
        return HasMotion(clip) || HasBounds(clip) && clip.StartFrame == clip.EndFrame && (clip.StartFrame > 0 || clip.Duration > 0);
    }

    private static float GestureDuration(CharacterPose.ClipFields clip)
    {
        if (HasMotion(clip))
            return clip.Duration;

        return HasBounds(clip) && clip.Duration == 0 && clip.StartFrame > 0 ? StaticPosePeriod : 0;
    }

    private Playback Start(int slot)
    {
        var clip = _clips[slot];

        return new(slot, clip.Reverse ? clip.EndFrame : clip.StartFrame);
    }

    private Playback AdvanceFrame(Playback playback, uint milliseconds, float rate)
    {
        var clip = _clips[playback.Slot];
        if (clip.Duration == 0)
            return playback;

        double advance = (clip.EndFrame - clip.StartFrame) * (milliseconds / (clip.Duration * MillisecondsPerSecond)) * rate;

        return playback with { Frame = (float)(playback.Frame + (clip.Reverse ? -advance : advance)) };
    }

    private void AdvanceCurrent(uint milliseconds, float rate)
    {
        _current = AdvanceFrame(_current, milliseconds, rate);
        var clip = _clips[_current.Slot];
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
        var clip = _clips[playback.Slot];

        return clip.Reverse ? playback with { Frame = Math.Max(playback.Frame, clip.StartFrame) }
            : playback with { Frame = Math.Min(playback.Frame, clip.EndFrame) };
    }

    private void ApplyPose(uint milliseconds)
    {
        var clip = _clips[_current.Slot];
        bool breathes = _current.Slot is >= FirstStandingSlot and <= LastStandingSlot;
        if (breathes)
        {
            StandingPhaseDegrees += milliseconds * DegreesPerMillisecond;
            if (StandingPhaseDegrees > FullRotationDegrees)
                StandingPhaseDegrees = 0;
        }

        float spineOffset = breathes ? BreathingAmplitude * Mathf.Cos(Mathf.DegToRad(StandingPhaseDegrees)) : 0;
        if (_pending is null && clip.StartFrame == clip.EndFrame)
        {
            ApplyHeldPose(breathes, spineOffset);
            return;
        }

        var pending = _pending;
        float weight = pending.HasValue ? FadeWeight(clip) : 0;
        for (int index = 0; index < _bones.Length; index++)
        {
            var binding = _bones[index];
            if (binding.Index < 0)
                continue;

            var keys = _tracks[index].Keys;
            var pose = Sample(keys, _current.Frame);
            if (pending is { } next)
                pose = pose.InterpolateWith(Sample(keys, next.Frame), weight);

            if (breathes && binding.Index == _spineIndex)
                pose = pose.TranslatedLocal(Vector3.Up * spineOffset);

            SetPose(binding, pose);
        }
    }

    private void ApplyHeldPose(bool breathes, float spineOffset)
    {
        var poses = _heldPose ??= new Transform3D[_bones.Length];
        if (_heldFrame != _current.Frame)
        {
            for (int index = 0; index < _bones.Length; index++)
                if (_bones[index].Index >= 0)
                    poses[index] = Sample(_tracks[index].Keys, _current.Frame);

            _heldFrame = _current.Frame;
        }

        for (int index = 0; index < _bones.Length; index++)
        {
            var binding = _bones[index];
            if (binding.Index < 0)
                continue;

            var pose = poses[index];
            if (breathes && binding.Index == _spineIndex)
                pose = pose.TranslatedLocal(Vector3.Up * spineOffset);

            SetPose(binding, pose);
        }
    }

    private void SetPose(BoneBinding binding, Transform3D pose)
    {
        _rig.SetBonePose(binding.Index, pose);
        if (binding.OutfitBones is { } bones)
            foreach (int bone in bones)
                _rig.SetBonePose(bone, pose);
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
            _ => fraction,
        };
    }

    private static Transform3D Sample(CharacterPose.QuaternionKey[] keys, float frame)
    {
        int lower = 0;
        int upper = keys.Length - 1;
        while (lower + 1 < upper)
        {
            int middle = (lower + upper) / 2;
            if (keys[middle].Frame < frame)
                lower = middle;
            else
                upper = middle;
        }

        var first = keys[lower];
        var last = keys[upper];
        float blend = first.Frame == last.Frame ? 0 : Mathf.Clamp((frame - first.Frame) / (last.Frame - first.Frame), 0, 1);
        var rotation = first.Rotation.Slerp(last.Rotation, blend).Normalized();
        var scale = first.Scale.Lerp(last.Scale, blend);

        return new(new Basis(rotation) * Basis.FromScale(scale), first.Position.Lerp(last.Position, blend));
    }
}
