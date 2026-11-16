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
    EncounterSecondary19 = 27,
    EncounterPrimary19 = 28,
    EncounterSecondary20 = 31,
    EncounterPrimary20 = 32,
    EncounterSecondary21 = 33,
    EncounterPrimary21 = 34,
    EncounterPrimary22 = 35,
    EncounterSecondary22 = 36,
    EncounterPrimary23 = 37,
    EncounterSecondary23 = 38,
    EncounterSecondary24 = 39,
    EncounterPrimary24 = 40,
    EncounterSecondary25 = 41,
    EncounterPrimary25 = 42,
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
    private const int FirstNativeRefusalAction = 69;
    private const int LastNativeRefusalAction = 74;
    private const int NativeRefusalAction76 = 76;
    private const int FirstLateNativeRefusalAction = 78;
    private const int LastLateNativeRefusalAction = 80;
    private const int NativeRefusalAction102 = 102;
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
            CampusGesture.EncounterPrimary19,
            CampusGesture.EncounterSecondary19
        },

        {
            CampusGesture.EncounterPrimary20,
            CampusGesture.EncounterSecondary20
        },

        {
            CampusGesture.EncounterPrimary21,
            CampusGesture.EncounterSecondary21
        },

        {
            CampusGesture.EncounterPrimary22,
            CampusGesture.EncounterSecondary22
        },

        {
            CampusGesture.EncounterPrimary23,
            CampusGesture.EncounterSecondary23
        },

        {
            CampusGesture.EncounterPrimary24,
            CampusGesture.EncounterSecondary24
        },

        {
            CampusGesture.EncounterPrimary25,
            CampusGesture.EncounterSecondary25
        },
    };

    // 56D5E0 maps H_Style's selector to two distinct native gesture IDs.
    internal static CampusGesture? EncounterGesture(int selector, bool first, int secondGender)
    {
        if (selector == TouchEncounterSelector)
        {
            return secondGender == 0
                ? first ? CampusGesture.TouchMaleGive : CampusGesture.TouchMaleReceive
                : first ? CampusGesture.TouchFemaleGive : CampusGesture.TouchFemaleReceive;
        }

        int row = selector - FirstPairedEncounterSelector;

        return (uint)row < EncounterGestures.GetLength(0) ? EncounterGestures[row, first ? 0 : 1] : null;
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
        float Start,
        float End,
        bool Loop)
    {
        internal bool IsStanding
        {
            get
            {
                return Start > 0 && Start == End;
            }
        }

        internal bool HasMotion
        {
            get
            {
                return Duration > 0 && End > Start;
            }
        }

        internal bool IsStatic
        {
            get
            {
                return Duration == 0 && Start > 0;
            }
        }
    }
    private readonly record struct Key(
        int Index,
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
            >= FirstNativeRefusalAction and <= LastNativeRefusalAction or NativeRefusalAction76 or
            >= FirstLateNativeRefusalAction and <= LastLateNativeRefusalAction or NativeRefusalAction102;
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
        int index = difference < 0 ? MaximumHeightDifference - difference : difference;

        var initiator = (CampusGesture)((int)CampusGesture.KissGiveEqual + PairedGestureStride * index);
        var recipient = (CampusGesture)((int)CampusGesture.KissReceiveEqual + PairedGestureStride * index);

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

        int field = RosterCard.PreviewLength(card) + FemaleHeightOffset;

        return (uint)field < card.Length ? card[field] : DefaultHeightCategory;
    }

    internal static AnimationLibrary Read(
        byte[] bytes,
        Skeleton3D rig,
        bool female,
        int personality,
        int height)
    {
        if (!CharacterPose.IsAnimationOnly(bytes))
        {
            throw new InvalidDataException("Unsupported campus avatar animation format.");
        }

        var (standingSlot, gaitOffset) = ReadPersonalityMotion(personality, female, height);
        var standing = ReadClip(bytes, standingSlot);
        if (!standing.IsStanding)
        {
            standing = ReadClip(bytes, DefaultStanding);
        }

        byte[] computedBytes = bytes;
        int computedIndex = WalkBase + gaitOffset;
        var walking = ReadClip(computedBytes, computedIndex);
        if (!walking.HasMotion)
        {
            walking = ReadClip(bytes, WalkBase);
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
        byte[] computedBytes2 = bytes;
        int computedIndex2 = RunBase + gaitOffset;
        var running = ReadClip(computedBytes2, computedIndex2);
        if (!running.HasMotion)
        {
            running = ReadClip(bytes, RunBase);
        }

        if (running.HasMotion)
        {
            var animation = MakeAnimation(running);
            var entry = (Name: "run", Clip: running, Animation: animation);
            clips.Add(entry);
        }

        foreach (var gesture in Enum.GetValues<CampusGesture>())
        {
            byte[] computedBytes3 = bytes;
            int computedIndex3 = (int)gesture;
            var clip = ReadClip(computedBytes3, computedIndex3);
            if (clip.HasMotion || clip.IsStatic)
            {
                string name = GestureName(gesture);
                var animation = MakeAnimation(clip);
                var entry = (Name: name, Clip: clip, Animation: animation);
                clips.Add(entry);
            }
        }

        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream);
        stream.Position = AnimationHeaderLength + CharacterPose.ClipCount * CharacterPose.ClipSize;
        int trackCount = reader.ReadInt32();
        if (trackCount is < 0 or > MaximumTrackCount)
        {
            throw new InvalidDataException("Invalid campus animation track count.");
        }

        for (int track = 0; track < trackCount; track++)
        {
            var (bone, count, mode) = CharacterPose.ReadTrackHeader(reader);
            if (count == 0 || rig.FindBone(bone) < 0)
            {
                stream.Position += (long)count * CharacterPose.KeySize;
                continue;
            }
            if (mode != 0)
            {
                string computedMessage4 = $"Unsupported campus animation track mode for '{bone}'.";
                throw new InvalidDataException(computedMessage4);
            }

            var keys = new Key[count];
            for (int index = 0; index < count; index++)
            {
                int frame = reader.ReadInt32();
                float computedX = reader.ReadSingle();
                float computedY = reader.ReadSingle();
                float computedZ = reader.ReadSingle();
                float computedW = reader.ReadSingle();
                var rotation = new Quaternion(
                    computedX,
                    computedY,
                    computedZ,
                    computedW);
                stream.Position += KeyPaddingLength;
                var targetKeys = keys;
                int keyIndex = index;
                int keyFrame = frame;
                var normalizedRotation = rotation.Normalized();
                var position = CharacterPose.ReadVector(reader);
                var scale = CharacterPose.ReadVector(reader);
                targetKeys[keyIndex] = new Key(
                    keyFrame,
                    normalizedRotation,
                    position,
                    scale);
            }
            foreach (var (_, clip, animation) in clips)
            {
                global::Godot.Animation computedAnimation = animation;
                string computedBone = bone;
                global::CampusMotion.Key[] computedKeys = keys;
                global::CampusMotion.Clip computedClip = clip;
                bool computedBreathing = clip.Slot == standing.Slot && clip.IsStanding && (bone is "LPA_N_spin" or "LPS_N_spin");
                AddTrack(
                    computedAnimation,
                    computedBone,
                    computedKeys,
                    computedClip,
                    breathing: computedBreathing);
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
        var fields = card.AsSpan(previewLength);
        int height = fields[member.Gender == 0 ? MaleHeightOffset : FemaleHeightOffset];
        var key = (member.Gender, member.Personality, height, running);
        if (!MovementCoefficients.TryGetValue(key, out float speed))
        {
            bool female = member.Gender != 0;
            var (_, gait) = ReadPersonalityMotion(member.Personality, female, height);
            int row = (running ? RunBase : WalkBase) + gait - 1;
            if (member.Gender == 0 && row is >= 5 and <= 7)
            {
                row -= 2;
            }
            // 56C460 loads female then male tables; 56CAA0 selects the height column after the ID.
            string name = member.Gender == 0 ? "jg2_00_00_01.lst" : "jg2_00_00_00.lst";
            var data = Assets.Instance.ReadMember("jg2p00_00_00", name);
            if (data is null)
            {
                string message = $"Missing campus movement table '{name}'.";
                throw new InvalidDataException(message);
            }
            var rows = Encoding.ASCII.GetString(data).Split('\n');
            float coefficient = 1;
            if ((uint)row < rows.Length)
            {
                var columns = rows[row].TrimEnd('\r', '\0').Split('\t');
                if (height + 1 < columns.Length && float.TryParse(
                    columns[height + 1],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float value))
                {
                    coefficient = value;
                }
            }
            MovementCoefficients[key] = speed = coefficient;
        }

        return speed;
    }

    internal static float PlayerAnimationRate(RosterMember member)
    {
        var card = member.NativeCard!;
        int previewLength = RosterCard.PreviewLength(card);
        var fields = card.AsSpan(previewLength);
        // 56C6A0: strength rank and Rainbow; the PC bypasses teacher/mood scaling.
        float rate = (1 + fields[StrengthGradeOffset] * StrengthRatePerGrade) * (fields[RainbowTraitOffset] != 0 ? RainbowRate : 1);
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
            byte[]? data,
            int idColumn,
            int standColumn,
            int gaitColumn)
        {
            if (data is null)
            {
                return null;
            }

            string text = ShiftJis.GetString(data);
            using var rows = new StringReader(text);
            while (rows.ReadLine() is { } row)
            {
                var columns = row.Split('\t');
                if (columns.Length <= standColumn || !int.TryParse(columns[idColumn], out int id) || id != personality)
                {
                    continue;
                }

                int pose = int.TryParse(columns[standColumn], out int poseId) && poseId >= DefaultStanding ? poseId : DefaultStanding;
                int offset = int.TryParse(columns[gaitColumn], out int gaitId) && gaitId is >= 0 and <= 4 ? gaitId : 0;

                return new(pose, offset);
            }

            return null;
        }
    }

    private static Clip ReadClip(byte[] bytes, int index)
    {
        int offset = AnimationHeaderLength + index * CharacterPose.ClipSize;
        var data = bytes.AsSpan(offset);
        var durationField = data[ClipDurationOffset..];
        float duration = BinaryPrimitives.ReadSingleLittleEndian(durationField);
        var startField = data[ClipStartOffset..];
        float start = BinaryPrimitives.ReadSingleLittleEndian(startField);
        var endField = data[ClipEndOffset..];
        float end = BinaryPrimitives.ReadSingleLittleEndian(endField);
        if (!float.IsFinite(duration) || !float.IsFinite(start) || !float.IsFinite(end))
        {
            throw new InvalidDataException("The campus animation has a non-finite clip boundary.");
        }

        int computedSlot = index;
        float computedDuration = duration;
        float computedStart4 = start;
        float computedEnd = end;
        bool computedLoop = data[ClipLoopOffset] != 0;

        return new Clip(
            computedSlot,
            computedDuration,
            computedStart4,
            computedEnd,
            computedLoop);
    }

    private static void AddTrack(
        Animation animation,
        string bone,
        Key[] keys,
        Clip clip,
        bool breathing)
    {
        string computedPath = $"Rig:{bone}";
        var path = new NodePath(computedPath);
        int position = animation.AddTrack(Animation.TrackType.Position3D);
        int rotation = animation.AddTrack(Animation.TrackType.Rotation3D);
        int scale = animation.AddTrack(Animation.TrackType.Scale3D);
        animation.TrackSetPath(position, path);
        animation.TrackSetPath(rotation, path);
        animation.TrackSetPath(scale, path);
        IEnumerable<float> fractions = breathing ? Enumerable.Range(0, BreathingSampleCount).Select(
            index => index / BreathingSampleIntervals)
            : clip.IsStatic || clip.IsStanding ? [0f]
            : keys.Where(
                key => key.Index > clip.Start && key.Index < clip.End)
                .Select(
                    key => (key.Index - clip.Start) / (clip.End - clip.Start))
                .Prepend(0)
                .Append(1);
        foreach (float fraction in fractions)
        {
            global::CampusMotion.Key[] computedKeys2 = keys;
            float computedFrame = Mathf.Lerp(clip.Start, clip.End, fraction);
            var key = Sample(computedKeys2, computedFrame);
            var offset = key.Position;
            if (breathing)
            {
                // Native activity 0x55d6e0 adds a 0.05-unit local Y cosine while standing.
                float angle = Mathf.Tau * fraction;
                offset += key.Rotation * (Vector3.Up * (key.Scale.Y * BreathingAmplitude * Mathf.Cos(angle)));
            }
            double time = fraction * animation.Length;
            animation.PositionTrackInsertKey(position, time, offset);
            animation.RotationTrackInsertKey(rotation, time, key.Rotation);
            animation.ScaleTrackInsertKey(scale, time, key.Scale);
        }
    }

    private static Key Sample(Key[] keys, float frame)
    {
        int upper = Array.FindIndex(
            keys,
            key => key.Index >= frame);
        if (upper < 0)
        {
            return keys[^1];
        }

        var after = keys[upper];
        int previousIndex = upper - 1;
        var before = keys[Math.Max(0, previousIndex)];
        if (before.Index == after.Index)
        {
            return after;
        }

        float computedValue = (frame - before.Index) / (after.Index - before.Index);
        float blend = Mathf.Clamp(computedValue, 0, 1);

        int computedIndex4 = after.Index;
        global::Godot.Quaternion computedRotation = before.Rotation.Slerp(after.Rotation, blend).Normalized();
        global::Godot.Vector3 computedPosition = before.Position.Lerp(after.Position, blend);
        global::Godot.Vector3 computedScale = before.Scale.Lerp(after.Scale, blend);

        return new Key(
            computedIndex4,
            computedRotation,
            computedPosition,
            computedScale);
    }
}
