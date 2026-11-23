using System.Buffers.Binary;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Characters.Rendering.LowDetail;

internal readonly record struct CampusAffectionGestures(CampusGesture Initiator, CampusGesture Recipient);

internal readonly record struct CampusControllerMotion(bool Walking, bool Running, float Rate);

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
    private const int FightStyleStride = 2;

    internal static CampusGesture FightStance(int style)
    {
        return (CampusGesture)((int)CampusGesture.FightStance0 + FightStyleStride * style);
    }

    internal static CampusGesture FightReceive(int style)
    {
        return (CampusGesture)((int)CampusGesture.FightReceive0 + FightStyleStride * style);
    }

    private const int TouchEncounterSelector = 15;
    private const int MaximumHeightDifference = 2;
    private const int AnimationHeaderLength = 10;
    private const int MaximumTrackCount = 8192;
    private const int KeyPaddingLength = 8;
    private const int ClipDurationOffset = 64;
    private const int ClipStartOffset = 72;
    private const int ClipEndOffset = 76;
    private const int ClipLoopOffset = 80;
    private const int BreathingSampleCount = 73;
    private const float BreathingSampleIntervals = 72f;
    private const float BreathingAmplitude = 0.05f;
    private const int FirstPairedEncounterSelector = 16;
    private const int RequestMassageAction = 69;
    private const int SkipClassSurpriseEncounterAction = 74;
    private const int ShowUnderwearAction = 76;
    private const int ExchangeItemsAction = 78;
    private const int LewdRewardAction = 80;
    private const int FollowForEncounterAction = 102;
    private static readonly CampusGesture[,] EncounterGestures =
    {

        {
            CampusGesture.HugGive,
            CampusGesture.HugReceive
        },

        {
            CampusGesture.HeadPatGive,
            CampusGesture.HeadPatReceive
        },

        {
            CampusGesture.TouchFemaleGive,
            CampusGesture.TouchFemaleReceive
        },

        {
            CampusGesture.EncounterPrimarySelector19,
            CampusGesture.EncounterSecondarySelector19
        },

        {
            CampusGesture.EncounterPrimarySelector20,
            CampusGesture.EncounterSecondarySelector20
        },

        {
            CampusGesture.EncounterPrimarySelector21,
            CampusGesture.EncounterSecondarySelector21
        },

        {
            CampusGesture.EncounterPrimarySelector22,
            CampusGesture.EncounterSecondarySelector22
        },

        {
            CampusGesture.EncounterPrimarySelector23,
            CampusGesture.EncounterSecondarySelector23
        },

        {
            CampusGesture.EncounterPrimarySelector24,
            CampusGesture.EncounterSecondarySelector24
        },

        {
            CampusGesture.EncounterPrimarySelector25,
            CampusGesture.EncounterSecondarySelector25
        },
    };

    // 56D5E0 maps H_Style's selector to two distinct native gesture IDs.
    internal static CampusGesture? EncounterGesture(int selector, bool isPrimary, int secondGender)
    {
        if (selector == TouchEncounterSelector)
        {
            return secondGender == 0
                ? isPrimary ? CampusGesture.TouchMaleGive : CampusGesture.TouchMaleReceive
                : isPrimary ? CampusGesture.TouchFemaleGive : CampusGesture.TouchFemaleReceive;
        }

        int gesturePairIndex = selector - FirstPairedEncounterSelector;

        return (uint)gesturePairIndex < EncounterGestures.GetLength(0) ? EncounterGestures[gesturePairIndex, isPrimary ? 0 : 1] : null;
    }

    // 558C80 initializes the dynamic approach mover to ten model units.
    internal const float ConversationDistance = 10;
    private const int PairedGestureStride = 2;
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

    internal static bool HasRefusal(int action)
    {
        return action is >= (int)CampusAction.Apologize and <= (int)CampusAction.Reprimand or
            >= (int)CampusAction.GetAlongWithSomeone and <= (int)CampusAction.SpreadBadRumor or
            >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.MeetLater or
            >= RequestMassageAction and <= SkipClassSurpriseEncounterAction or ShowUnderwearAction or
            >= ExchangeItemsAction and <= LewdRewardAction or FollowForEncounterAction;
    }

    internal static CampusAffectionGestures Affection(int action, int heightDifference,
        int recipientGender = 0)
    {
        // 56D010 supplies the paired slots; 56CCB0 adjusts the kiss for both figures.
        switch (action)
        {
            case (int)CampusAction.Caress:
                return new(CampusGesture.HeadPatReceive, CampusGesture.HeadPatGive);
            case (int)CampusAction.Hug:
                return new(CampusGesture.HugGive, CampusGesture.HugReceive);
            case (int)CampusAction.RequestHug:
                return new(CampusGesture.HugReceive, CampusGesture.HugGive);
            case (int)CampusAction.RequestKiss:
                var kiss = KissGestures(heightDifference);

                return new(kiss.Recipient, kiss.Initiator);
            case (int)CampusAction.Touch:
                // 56D010 mode 15 selects both Touch slots using the recipient's gender.
                return recipientGender == 0
                    ? new(CampusGesture.TouchMaleGive, CampusGesture.TouchMaleReceive)
                    : new(CampusGesture.TouchFemaleGive, CampusGesture.TouchFemaleReceive);
            case (int)CampusAction.Kiss:
            default:
                return KissGestures(heightDifference);
        }
    }

    private static CampusAffectionGestures KissGestures(int heightDifference)
    {
        int difference = Math.Clamp(heightDifference, -MaximumHeightDifference, MaximumHeightDifference);
        int heightPairIndex = difference < 0 ? MaximumHeightDifference - difference : difference;

        var initiator = (CampusGesture)((int)CampusGesture.KissGiveEqual + PairedGestureStride * heightPairIndex);
        var recipient = (CampusGesture)((int)CampusGesture.KissReceiveEqual + PairedGestureStride * heightPairIndex);

        return new(initiator, recipient);
    }

    internal static Basis AffectionFacing(int action, Basis initiator, Basis recipient)
    {
        return action == (int)CampusAction.Caress ? initiator : recipient;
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

        using var stream = new MemoryStream(animationBytes, writable: false);
        using var reader = new BinaryReader(stream);
        stream.Position = AnimationHeaderLength + CharacterPose.ClipCount * CharacterPose.ClipSize;
        int trackCount = reader.ReadInt32();
        if (trackCount is < 0 or > MaximumTrackCount)
        {
            throw new InvalidDataException("Invalid campus animation track count.");
        }

        for (int trackIndex = 0; trackIndex < trackCount; trackIndex++)
        {
            var (bone, keyCount, trackMode) = CharacterPose.ReadTrackHeader(reader);
            if (keyCount == 0 || !boneNames.Contains(bone))
            {
                stream.Position += (long)keyCount * CharacterPose.KeySize;
                continue;
            }
            if (trackMode != 0)
            {
                string unsupportedTrackModeMessage = $"Unsupported campus animation track mode for '{bone}'.";
                throw new InvalidDataException(unsupportedTrackModeMessage);
            }

            var keys = new AnimationKeyframe[keyCount];
            for (int sourceKeyIndex = 0; sourceKeyIndex < keyCount; sourceKeyIndex++)
            {
                int frame = reader.ReadInt32();
                float rotationX = reader.ReadSingle();
                float rotationY = reader.ReadSingle();
                float rotationZ = reader.ReadSingle();
                float rotationW = reader.ReadSingle();
                var rotation = new Quaternion(
                    rotationX,
                    rotationY,
                    rotationZ,
                    rotationW);
                stream.Position += KeyPaddingLength;
                var targetKeys = keys;
                int keyIndex = sourceKeyIndex;
                int keyFrame = frame;
                var normalizedRotation = rotation.Normalized();
                var position = CharacterPose.ReadVector(reader);
                var scale = CharacterPose.ReadVector(reader);
                targetKeys[keyIndex] = new AnimationKeyframe(
                    keyFrame,
                    normalizedRotation,
                    position,
                    scale);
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
        int clipByteOffset = AnimationHeaderLength + clipSlot * CharacterPose.ClipSize;
        var clipBytes = animationBytes.AsSpan(clipByteOffset);
        var durationField = clipBytes[ClipDurationOffset..];
        float duration = BinaryPrimitives.ReadSingleLittleEndian(durationField);
        var startField = clipBytes[ClipStartOffset..];
        float startFrame = BinaryPrimitives.ReadSingleLittleEndian(startField);
        var endField = clipBytes[ClipEndOffset..];
        float endFrame = BinaryPrimitives.ReadSingleLittleEndian(endField);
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
        bool loop = clipBytes[ClipLoopOffset] != 0;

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
