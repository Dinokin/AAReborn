using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Godot;

internal readonly record struct CampusAffectionGestures(CampusGesture Initiator, CampusGesture Recipient);

internal readonly record struct CampusPersonalityMotion(int Standing, int Group);

internal readonly record struct CampusPersonalityGait(int Standing, int GaitOffset);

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
    private const int TouchEncounterSelector = 15;
    private const int ShiftJisCodePage = 932;
    private const int MaximumHeightDifference = 2;
    private const int MaleHeightOffset = 0x429;
    private const int FemaleHeightOffset = 0x42a;
    private const int DefaultHeightCategory = 1;
    private const int AnimationHeaderLength = 10;
    private const int MaximumTrackCount = 8192;
    private const int KeyPaddingLength = 8;
    private const int ClipDurationOffset = 64;
    private const int ClipStartOffset = 72;
    private const int ClipEndOffset = 76;
    private const int ClipLoopOffset = 80;
    private const int StrengthGradeOffset = 0x691;
    private const int RainbowTraitOffset = 0x6c8;
    private const float StrengthRatePerGrade = 0.2f;
    private const int RainbowRate = 3;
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
    // 5565C0/556CD0: delta(ms) * (1/17) * 90 * 0.003 * gait table * actor rate.
    private const float TranslationPerSecond = 1000f * 0.05882353f * 90f * 0.003f;
    private static readonly Dictionary<(int Gender, int Personality, int Height, bool Running), float> MovementCoefficients = [];
    private const int DefaultStanding = 59;
    private const int LastMaleStandingSlot = 63;
    private const int LastFemaleStandingSlot = 80;
    private const int PairedGestureStride = 2;
    private const int WalkBase = 1;
    private const int RunBase = 6;
    private const float StandingPeriod = 3.6f;
    private const float StaticPosePeriod = 0.001f;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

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
                return StartFrame > 0 && StartFrame == EndFrame;
            }
        }

        internal bool HasMotion
        {
            get
            {
                return Duration > 0 && EndFrame > StartFrame;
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

    internal static int HeightCategory(RosterMember member)
    {
        if (member.NativeCard is not { } card)
        {
            return DefaultHeightCategory;
        }

        int heightFieldOffset = RosterCard.PreviewLength(card) + FemaleHeightOffset;

        return (uint)heightFieldOffset < card.Length ? card[heightFieldOffset] : DefaultHeightCategory;
    }

    internal static AnimationLibrary Read(
        byte[] animationBytes,
        Skeleton3D rig,
        bool female,
        int personality,
        int height)
    {
        if (!CharacterPose.IsAnimationOnly(animationBytes))
        {
            throw new InvalidDataException("Unsupported campus avatar animation format.");
        }

        var (standingSlot, gaitOffset) = ReadPersonalityMotion(personality, female, height);
        var standing = ReadClip(animationBytes, standingSlot);
        if (!standing.IsStanding)
        {
            standing = ReadClip(animationBytes, DefaultStanding);
        }

        byte[] walkingAnimationBytes = animationBytes;
        int walkingClipSlot = WalkBase + gaitOffset;
        var walking = ReadClip(walkingAnimationBytes, walkingClipSlot);
        if (!walking.HasMotion)
        {
            walking = ReadClip(animationBytes, WalkBase);
        }

        if (!standing.IsStanding || !walking.HasMotion)
        {
            throw new InvalidDataException("Invalid campus idle or walk animation bounds.");
        }

        var clips = new List<(string Name, Clip Clip, Animation Animation)>
        {
            ("idle", standing, MakeAnimation(standing, standing: true)),
            ("walk", walking, MakeAnimation(walking)),
        };
        byte[] runningAnimationBytes = animationBytes;
        int runningClipSlot = RunBase + gaitOffset;
        var running = ReadClip(runningAnimationBytes, runningClipSlot);
        if (!running.HasMotion)
        {
            running = ReadClip(animationBytes, RunBase);
        }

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
            if (keyCount == 0 || rig.FindBone(bone) < 0)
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
            foreach (var (_, clip, animation) in clips)
            {
                global::Godot.Animation targetAnimation = animation;
                string boneName = bone;
                global::CampusMotion.AnimationKeyframe[] boneKeys = keys;
                global::CampusMotion.Clip animationClip = clip;
                bool addBreathingMotion = clip.Slot == standing.Slot && clip.IsStanding && (bone is "LPA_N_spin" or "LPS_N_spin");
                AddTrack(
                    targetAnimation,
                    boneName,
                    boneKeys,
                    animationClip,
                    breathing: addBreathingMotion);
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

    private static Animation MakeAnimation(Clip clip, bool standing = false)
    {
        var animation = new Animation
        {
            Length = standing ? StandingPeriod : clip.IsStatic ? StaticPosePeriod : clip.Duration,
            LoopMode = standing || clip.Loop ? Animation.LoopModeEnum.Linear : Animation.LoopModeEnum.None,
        };
        animation.SetMeta("native_clip", clip.Slot);

        return animation;
    }

    internal static int PersonalityMotionGroup(int personality)
    {
        return ReadPersonalityMotion(personality)?.Group ?? 0;
    }

    internal static CampusGesture StandingGesture(RosterMember member)
    {
        return (CampusGesture)(ReadPersonalityMotion(member.Personality)?.Standing ?? DefaultStanding);
    }

    internal static float MovementSpeed(RosterMember member, bool running, float rate = 1)
    {
        return TranslationPerSecond * MovementCoefficient(member, running) * rate;
    }

    internal static float TurningRate(RosterMember member, float rate)
    {
        return MovementCoefficient(member, false) * rate;
    }

    private static float MovementCoefficient(RosterMember member, bool running)
    {
        var card = member.NativeCard!;
        int previewLength = RosterCard.PreviewLength(card);
        var cardFields = card.AsSpan(previewLength);
        int height = cardFields[member.Gender == 0 ? MaleHeightOffset : FemaleHeightOffset];
        var gaitCacheKey = (member.Gender, member.Personality, height, running);
        if (!MovementCoefficients.TryGetValue(gaitCacheKey, out float speed))
        {
            bool female = member.Gender != 0;
            var (_, gait) = ReadPersonalityMotion(member.Personality, female, height);
            int movementRowIndex = (running ? RunBase : WalkBase) + gait - 1;
            if (member.Gender == 0 && movementRowIndex is >= 5 and <= 7)
            {
                movementRowIndex -= 2;
            }
            // 56C460 loads female then male tables; 56CAA0 selects the height column after the ID.
            string name = member.Gender == 0 ? "jg2_00_00_01.lst" : "jg2_00_00_00.lst";
            var movementTableBytes = Assets.Instance.ReadMember("jg2p00_00_00", name);
            if (movementTableBytes is null)
            {
                string message = $"Missing campus movement table '{name}'.";
                throw new InvalidDataException(message);
            }
            var rows = Encoding.ASCII.GetString(movementTableBytes).Split('\n');
            float coefficient = 1;
            if ((uint)movementRowIndex < rows.Length)
            {
                var columns = rows[movementRowIndex].TrimEnd('\r', '\0').Split('\t');
                if (height + 1 < columns.Length && float.TryParse(
                    columns[height + 1],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float parsedCoefficient))
                {
                    coefficient = parsedCoefficient;
                }
            }
            MovementCoefficients[gaitCacheKey] = speed = coefficient;
        }

        return speed;
    }

    internal static float PlayerAnimationRate(RosterMember member)
    {
        var card = member.NativeCard!;
        int previewLength = RosterCard.PreviewLength(card);
        var cardFields = card.AsSpan(previewLength);
        // 56C6A0: strength rank and Rainbow; the PC bypasses teacher/mood scaling.
        float rate = (1 + cardFields[StrengthGradeOffset] * StrengthRatePerGrade) * (cardFields[RainbowTraitOffset] != 0 ? RainbowRate : 1);
        if (CampusSocialRules.AdditionalFlag("pc_speed_enabled"))
        {
            rate *= GameSettings.Instance.GetValue("additional", "pc_speed").AsSingle();
        }

        return rate;
    }

    private static CampusPersonalityGait ReadPersonalityMotion(int personality, bool female, int height)
    {
        var (standing, gait) = ReadPersonalityMotion(personality) ?? new CampusPersonalityMotion(DefaultStanding, 0);
        // Native selectors 0x56CBF0 and 0x56CC50 give the explicit male gait priority over height.
        if (!female && gait is not (1 or 2))
        {
            gait = height == 3 ? 2 : 0;
        }

        int maximumStanding = female ? LastFemaleStandingSlot : LastMaleStandingSlot;
        int standingSlot = standing <= maximumStanding ? standing : DefaultStanding;

        return new(standingSlot, gait);
    }

    private static CampusPersonalityMotion? ReadPersonalityMotion(int personality)
    {
        var assets = Assets.Instance;
        const string registry = "jg2p_00_00_00_00.lst";
        // The registry copy at 0x534CAC / 0x534EBC supplies properties 2 and 9 for add-on personalities.
        foreach (string pack in assets.MemberPacks("jg2p05_", registry))
        {
            var registryData = assets.ReadMember(pack, registry);
            if (FindMotion(
                registryData,
                1,
                14,
                8) is { } motion)
            {
                return motion;
            }
        }

        var personalityData = assets.ReadMember("jg2e00_00_00", "jg2e_00_01_00_00.lst");

        return FindMotion(
            personalityData,
            0,
            15,
            3);

        CampusPersonalityMotion? FindMotion(
            byte[]? personalityTableBytes,
            int idColumn,
            int standColumn,
            int gaitColumn)
        {
            if (personalityTableBytes is null)
            {
                return null;
            }

            string text = ShiftJis.GetString(personalityTableBytes);
            using var rows = new StringReader(text);
            while (rows.ReadLine() is { } tableRow)
            {
                var columns = tableRow.Split('\t');
                if (columns.Length <= standColumn || !int.TryParse(columns[idColumn], out int personalityId) || personalityId != personality)
                {
                    continue;
                }

                int pose = int.TryParse(columns[standColumn], out int poseId) && poseId >= DefaultStanding ? poseId : DefaultStanding;
                int gaitOffset = int.TryParse(columns[gaitColumn], out int gaitId) && gaitId is >= 0 and <= 4 ? gaitId : 0;

                return new(pose, gaitOffset);
            }

            return null;
        }
    }

    private static Clip ReadClip(byte[] animationBytes, int clipSlot)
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
        var path = new NodePath(boneTrackPath);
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
        foreach (float fraction in fractions)
        {
            global::CampusMotion.AnimationKeyframe[] sourceKeys = keys;
            float sampleFrame = Mathf.Lerp(clip.StartFrame, clip.EndFrame, fraction);
            var sampledKeyframe = Sample(sourceKeys, sampleFrame);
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

    private static AnimationKeyframe Sample(AnimationKeyframe[] keys, float frame)
    {
        int upper = Array.FindIndex(
            keys,
            key => key.FrameIndex >= frame);
        if (upper < 0)
        {
            return keys[^1];
        }

        var after = keys[upper];
        int previousIndex = upper - 1;
        var before = keys[Math.Max(0, previousIndex)];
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
