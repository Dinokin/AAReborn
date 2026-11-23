using Godot;
using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;

namespace AAReborn.Characters.Rendering.LowDetail;

internal readonly record struct CampusAffectionGestures(CampusGesture Initiator, CampusGesture Recipient);


internal enum CampusGesture
{
    LunchWithdrawal = 4,
    EncounterObservation = 8,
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

internal static class CampusMotion
{
    private const int BreathingSampleCount = 73;
    private const float BreathingSampleIntervals = 72f;
    private const float BreathingAmplitude = 0.05f;
    private const float StandingPeriod = 3.6f;
    private const float StaticPosePeriod = 0.001f;

    private readonly record struct Clip(
        int Slot,
        float Duration,
        float StartFrame,
        float EndFrame,
        bool Loop)
    {
        internal bool IsStanding
        {
            get
            {
                return Duration >= 0 && StartFrame >= 0 && StartFrame == EndFrame && (StartFrame > 0 || Duration > 0);
            }
        }

        internal bool HasMotion
        {
            get
            {
                return Duration > 0 && StartFrame >= 0 && EndFrame > StartFrame;
            }
        }

        internal bool IsStatic
        {
            get
            {
                return Duration == 0 && StartFrame > 0;
            }
        }
    }
    private readonly record struct AnimationKeyframe(
        int FrameIndex,
        Quaternion Rotation,
        Vector3 Position,
        Vector3 Scale);

    internal static string GestureName(CampusGesture gesture)
    {
        return gesture.ToString();
    }

    internal static AnimationLibrary Read(
        byte[] animationBytes,
        IReadOnlySet<string> boneNames,
        RosterMember member,
        int height)
    {
        if (!CharacterPose.IsAnimationOnly(animationBytes))
        {
            throw new InvalidDataException("Unsupported campus avatar animation format.");
        }

        var locomotion = Assets.Instance.Personalities.CampusClips(member.Personality, member.Gender != 0, height);
        var standing = CharacterPose.IsClipIndex(locomotion.Standing) ? ReadClip(animationBytes, locomotion.Standing, allowInvalid: true) : default;
        if (!standing.IsStanding && !standing.HasMotion)
            standing = ReadClip(animationBytes, OriginalPersonalityCatalog.DefaultCampusClips.Standing);

        var walking = ReadClip(animationBytes, locomotion.Walking);
        if (!walking.HasMotion)
            walking = ReadClip(animationBytes, OriginalPersonalityCatalog.DefaultCampusClips.Walking);

        if ((!standing.IsStanding && !standing.HasMotion) || !walking.HasMotion)
        {
            throw new InvalidDataException("Invalid campus idle or walk animation bounds.");
        }

        var clips = new List<(string Name, Clip Clip, Animation Animation)>
        {
            ("idle", standing, MakeAnimation(standing, breathing: standing.IsStanding)),
            ("walk", walking, MakeAnimation(walking)),
        };
        var running = ReadClip(animationBytes, locomotion.Running);
        if (!running.HasMotion)
            running = ReadClip(animationBytes, OriginalPersonalityCatalog.DefaultCampusClips.Running);

        if (running.HasMotion)
        {
            var animation = MakeAnimation(running);
            var runningClipEntry = (Name: "run", Clip: running, Animation: animation);
            clips.Add(runningClipEntry);
        }

        foreach (var gesture in Enum.GetValues<CampusGesture>())
        {
            byte[] gestureAnimationBytes = animationBytes;
            int gestureClipSlot = (int)gesture;
            var clip = ReadClip(gestureAnimationBytes, gestureClipSlot);
            if (clip.HasMotion || clip.IsStatic)
            {
                string name = GestureName(gesture);
                var animation = MakeAnimation(clip);
                var gestureClipEntry = (Name: name, Clip: clip, Animation: animation);
                clips.Add(gestureClipEntry);
            }
        }

        foreach (var track in CharacterPose.ReadTracks(animationBytes, 0, "Invalid campus animation track count."))
        {
            string bone = track.Name;
            if (!boneNames.Contains(bone))
                continue;

            if (track.TransformEncoding != CharacterPose.TrackMode.Quaternion)
            {
                string unsupportedTrackModeMessage = $"Unsupported campus animation track mode for '{bone}'.";
                throw new InvalidDataException(unsupportedTrackModeMessage);
            }

            var keys = new AnimationKeyframe[track.KeyCount];
            for (int sourceKeyIndex = 0; sourceKeyIndex < track.KeyCount; sourceKeyIndex++)
            {
                var key = CharacterPose.ReadQuaternionKey(animationBytes.AsSpan(track.KeyOffset(sourceKeyIndex)));
                keys[sourceKeyIndex] = new(key.Frame, key.Rotation.Normalized(), key.Position, key.Scale);
            }
            foreach (var (name, clip, animation) in clips)
            {
                // DEVIATION: original applies the standing spine offset by clip slot; now only single-frame idles get the offset. Reason: animated personality idles supply authored spine motion.
                bool breathing = name == "idle" && clip.IsStanding && (bone is "LPA_N_spin" or "LPS_N_spin");
                AddTrack(animation, bone, keys, clip, breathing);
            }
        }
        if (clips[0].Animation.GetTrackCount() == 0)
        {
            throw new InvalidDataException("The campus animation does not match its body rig.");
        }

        var library = new AnimationLibrary();
        foreach (var (name, _, animation) in clips)
        {
            library.AddAnimation(name, animation);
        }

        return library;
    }

    internal static float ReadGestureDuration(byte[]? animationBytes, CampusGesture gesture)
    {
        if (animationBytes is null || !CharacterPose.IsAnimationOnly(animationBytes))
            return 0;

        var clip = ReadClip(animationBytes, (int)gesture, allowInvalid: true);

        return GestureDuration(clip);
    }

    private static float GestureDuration(Clip clip)
    {
        return clip.IsStatic ? StaticPosePeriod : clip.HasMotion ? clip.Duration : 0;
    }

    private static Animation MakeAnimation(Clip clip, bool breathing = false)
    {
        var animation = new Animation
        {
            Length = breathing ? StandingPeriod : GestureDuration(clip),
            LoopMode = breathing || clip.Loop ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None,
        };
        animation.SetMeta("native_clip", clip.Slot);

        return animation;
    }

    private static Clip ReadClip(byte[] animationBytes, int clipSlot, bool allowInvalid = false)
    {
        var fields = CharacterPose.ReadClip(animationBytes, clipSlot);
        var (duration, startFrame, endFrame) = fields;
        if (!float.IsFinite(duration) || !float.IsFinite(startFrame) || !float.IsFinite(endFrame))
        {
            if (allowInvalid)
                return default;

            throw new InvalidDataException("The campus animation has a non-finite clip boundary.");
        }

        int nativeClipSlot = clipSlot;
        float durationSeconds = duration;
        float clipStartFrame = startFrame;
        float clipEndFrame = endFrame;
        bool loop = fields.LoopFlag != 0;

        return new Clip(
            nativeClipSlot,
            durationSeconds,
            clipStartFrame,
            clipEndFrame,
            loop);
    }

    private static void AddTrack(
        Animation animation,
        string bone,
        AnimationKeyframe[] keys,
        Clip clip,
        bool breathing)
    {
        string boneTrackPath = $"Rig:{bone}";
        using var path = new NodePath(boneTrackPath);
        int position = animation.AddTrack(Animation.TrackType.Position3D);
        int rotation = animation.AddTrack(Animation.TrackType.Rotation3D);
        int scale = animation.AddTrack(Animation.TrackType.Scale3D);
        animation.TrackSetPath(position, path);
        animation.TrackSetPath(rotation, path);
        animation.TrackSetPath(scale, path);
        IEnumerable<float> fractions = breathing ? Enumerable.Range(0, BreathingSampleCount).Select(
            sampleIndex => sampleIndex / BreathingSampleIntervals)
            : clip.IsStatic || clip.IsStanding ? [0f]
            : keys.Where(
                key => key.FrameIndex > clip.StartFrame && key.FrameIndex < clip.EndFrame)
                .Select(
                    key => (key.FrameIndex - clip.StartFrame) / (clip.EndFrame - clip.StartFrame))
                .Prepend(0)
                .Append(1);
        int upperKeyIndex = 0;
        float previousFrame = float.NegativeInfinity;
        foreach (float fraction in fractions)
        {
            float sampleFrame = Mathf.Lerp(clip.StartFrame, clip.EndFrame, fraction);
            // Start over if a track's authored key order sends the sample backward.
            if (!(sampleFrame >= previousFrame))
                upperKeyIndex = 0;

            previousFrame = sampleFrame;
            while (upperKeyIndex < keys.Length && !(keys[upperKeyIndex].FrameIndex >= sampleFrame))
                upperKeyIndex++;

            var sampledKeyframe = Sample(keys, sampleFrame, upperKeyIndex);
            var localPosition = sampledKeyframe.Position;
            if (breathing)
            {
                // Native activity 0x55d6e0 adds a 0.05-unit local Y cosine while standing.
                float angle = Mathf.Tau * fraction;
                localPosition += sampledKeyframe.Rotation * (Vector3.Up * (sampledKeyframe.Scale.Y * BreathingAmplitude * Mathf.Cos(angle)));
            }
            double time = fraction * animation.Length;
            animation.PositionTrackInsertKey(position, time, localPosition);
            animation.RotationTrackInsertKey(rotation, time, sampledKeyframe.Rotation);
            animation.ScaleTrackInsertKey(scale, time, sampledKeyframe.Scale);
        }
    }

    private static AnimationKeyframe Sample(AnimationKeyframe[] keys, float frame, int upperKeyIndex)
    {
        if (upperKeyIndex == keys.Length)
            return keys[^1];

        var after = keys[upperKeyIndex];
        var before = keys[Math.Max(0, upperKeyIndex - 1)];
        if (before.FrameIndex == after.FrameIndex)
        {
            return after;
        }

        float frameFraction = (frame - before.FrameIndex) / (after.FrameIndex - before.FrameIndex);
        float blend = Mathf.Clamp(frameFraction, 0, 1);

        int upperFrameIndex = after.FrameIndex;
        global::Godot.Quaternion interpolatedRotation = before.Rotation.Slerp(after.Rotation, blend).Normalized();
        global::Godot.Vector3 interpolatedPosition = before.Position.Lerp(after.Position, blend);
        global::Godot.Vector3 interpolatedScale = before.Scale.Lerp(after.Scale, blend);

        return new AnimationKeyframe(
            upperFrameIndex,
            interpolatedRotation,
            interpolatedPosition,
            interpolatedScale);
    }
}
