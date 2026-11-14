using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Godot;

internal enum CampusGesture
{
    KissReceiveEqual = 11, KissGiveEqual,
    KissReceiveTaller, KissGiveTaller,
    KissReceiveTallest, KissGiveTallest,
    KissReceiveShorter, KissGiveShorter,
    KissReceiveShortest, KissGiveShortest,
    HugReceive, HugGive,
    HeadPatReceive, HeadPatGive,
    TouchFemaleReceive, TouchFemaleGive,
    TouchMaleGive = 29, TouchMaleReceive,
    FightStance0 = 43, FightReceive0 = 44,
    FightStance1 = 45, FightReceive1 = 46,
    FightStance2 = 47, FightReceive2 = 48, FightFall = 49,
    CallGroup = 51,
    MassageReceive, MassageGive,
    RefusalFirst = 54,
    RefusalSecond = 55,
    KaraokeSeated = 56,
    KaraokeSinging = 57,
    DeskSleep = 58,
}

internal static class CampusMotion
{
    // 558C80 initializes the dynamic approach mover to ten model units.
    internal const float ConversationDistance = 10;
    // 5565C0/556CD0: delta(ms) * (1/17) * 90 * 0.003 * gait table * actor rate.
    private const float TranslationPerSecond = 1000f * 0.05882353f * 90f * 0.003f;
    private static readonly Dictionary<(int Gender, int Personality, int Height, bool Running), float> MovementCoefficients = [];
    private const int DefaultStanding = 59;
    private const int WalkBase = 1;
    private const int RunBase = 6;
    private const float StandingPeriod = 3.6f;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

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

    internal static (CampusGesture Initiator, CampusGesture Recipient) Affection(int action, int heightDifference,
        int recipientGender = 0)
    {
        // 56D010 supplies the paired slots; 56CCB0 adjusts the kiss for both figures.
        if (action == 44)
        {
            return (CampusGesture.HeadPatReceive, CampusGesture.HeadPatGive);
        }

        if (action == 45)
        {
            return (CampusGesture.HugGive, CampusGesture.HugReceive);
        }
        // 56D010 mode 15 selects both Touch slots using the recipient's gender.
        if (action == 47)
        {
            return recipientGender == 0
                ? (CampusGesture.TouchMaleGive, CampusGesture.TouchMaleReceive)
                : (CampusGesture.TouchFemaleGive, CampusGesture.TouchFemaleReceive);
        }

        int difference = Math.Clamp(heightDifference, -2, 2);
        int index = difference < 0 ? 2 - difference : difference;

        return ((CampusGesture)(12 + 2 * index), (CampusGesture)(11 + 2 * index));
    }

    internal static Basis AffectionFacing(int action, Basis initiator, Basis recipient)
    {
        return action == 44 ? initiator : recipient;
    }

    internal static int HeightCategory(RosterMember member)
    {
        if (member.NativeCard is not { } card)
        {
            return 1;
        }

        int field = RosterCard.PreviewLength(card) + 0x42a;

        return (uint)field < card.Length ? card[field] : 1;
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

        var walking = ReadClip(bytes, WalkBase + gaitOffset);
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
        var running = ReadClip(bytes, RunBase + gaitOffset);
        if (!running.HasMotion)
        {
            running = ReadClip(bytes, RunBase);
        }

        if (running.HasMotion)
        {
            clips.Add(("run", running, MakeAnimation(running)));
        }

        foreach (var gesture in Enum.GetValues<CampusGesture>())
        {
            var clip = ReadClip(bytes, (int)gesture);
            if (clip.HasMotion)
            {
                clips.Add((GestureName(gesture), clip, MakeAnimation(clip)));
            }
        }

        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream);
        stream.Position = 10 + CharacterPose.ClipCount * CharacterPose.ClipSize;
        int trackCount = reader.ReadInt32();
        if (trackCount is < 0 or > 8192)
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
                throw new InvalidDataException($"Unsupported campus animation track mode for '{bone}'.");
            }

            var keys = new Key[count];
            for (int index = 0; index < count; index++)
            {
                int frame = reader.ReadInt32();
                var rotation = new Quaternion(
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle(),
                    reader.ReadSingle());
                stream.Position += 8;
                keys[index] = new Key(
                    frame,
                    rotation.Normalized(),
                    CharacterPose.ReadVector(reader),
                    CharacterPose.ReadVector(reader));
            }
            foreach (var (_, clip, animation) in clips)
            {
                AddTrack(
                    animation,
                    bone,
                    keys,
                    clip,
                    breathing: clip.IsStanding && (bone is "LPA_N_spin" or "LPS_N_spin"));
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
            Length = standing ? StandingPeriod : clip.Duration,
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
        var fields = card.AsSpan(RosterCard.PreviewLength(card));
        int height = fields[member.Gender == 0 ? 0x429 : 0x42a];
        var key = (member.Gender, member.Personality, height, running);
        if (!MovementCoefficients.TryGetValue(key, out float speed))
        {
            var (_, gait) = ReadPersonalityMotion(member.Personality, member.Gender != 0, height);
            int row = (running ? RunBase : WalkBase) + gait - 1;
            if (member.Gender == 0 && row is >= 5 and <= 7)
            {
                row -= 2;
            }
            // 56C460 loads female then male tables; 56CAA0 selects the height column after the ID.
            string name = member.Gender == 0 ? "jg2_00_00_01.lst" : "jg2_00_00_00.lst";
            var data = Assets.Instance.ReadMember("jg2p00_00_00", name)
                ?? throw new InvalidDataException($"Missing campus movement table '{name}'.");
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
        var fields = member.NativeCard!.AsSpan(RosterCard.PreviewLength(member.NativeCard));
        // 56C6A0: strength rank and Rainbow; the PC bypasses teacher/mood scaling.
        float rate = (1 + fields[0x691] * 0.2f) * (fields[0x6c8] != 0 ? 3 : 1);
        if (CampusSocialRules.AdditionalFlag("pc_speed_enabled"))
        {
            rate *= GameSettings.Instance.GetValue("additional", "pc_speed").AsSingle();
        }

        return rate;
    }

    private static (int Standing, int GaitOffset) ReadPersonalityMotion(int personality, bool female, int height)
    {
        var (standing, gait) = ReadPersonalityMotion(personality) ?? (DefaultStanding, 0);
        // Native selectors 0x56CBF0 and 0x56CC50 give the explicit male gait priority over height.
        if (!female && gait is not (1 or 2))
        {
            gait = height == 3 ? 2 : 0;
        }

        return (standing <= (female ? 80 : 63) ? standing : DefaultStanding, gait);
    }

    private static (int Standing, int Group)? ReadPersonalityMotion(int personality)
    {
        var assets = Assets.Instance;
        const string registry = "jg2p_00_00_00_00.lst";
        // The registry copy at 0x534CAC / 0x534EBC supplies properties 2 and 9 for add-on personalities.
        foreach (string pack in assets.MemberPacks("jg2p05_", registry))
        {
            if (FindMotion(
                assets.ReadMember(pack, registry),
                1,
                14,
                8) is { } motion)
            {
                return motion;
            }
        }

        return FindMotion(
            assets.ReadMember("jg2e00_00_00", "jg2e_00_01_00_00.lst"),
            0,
            15,
            3);

        (int Standing, int Gait)? FindMotion(
            byte[]? data,
            int idColumn,
            int standColumn,
            int gaitColumn)
        {
            if (data is null)
            {
                return null;
            }

            using var rows = new StringReader(ShiftJis.GetString(data));
            while (rows.ReadLine() is { } row)
            {
                var columns = row.Split('\t');
                if (columns.Length <= standColumn || !int.TryParse(columns[idColumn], out int id) || id != personality)
                {
                    continue;
                }

                int pose = int.TryParse(columns[standColumn], out int poseId) && poseId >= DefaultStanding ? poseId : DefaultStanding;
                int offset = int.TryParse(columns[gaitColumn], out int gaitId) && gaitId is >= 0 and <= 4 ? gaitId : 0;

                return (pose, offset);
            }

            return null;
        }
    }

    private static Clip ReadClip(byte[] bytes, int index)
    {
        var data = bytes.AsSpan(10 + index * CharacterPose.ClipSize);
        float duration = BinaryPrimitives.ReadSingleLittleEndian(data[64..]);
        float start = BinaryPrimitives.ReadSingleLittleEndian(data[72..]);
        float end = BinaryPrimitives.ReadSingleLittleEndian(data[76..]);
        if (!float.IsFinite(duration) || !float.IsFinite(start) || !float.IsFinite(end))
        {
            throw new InvalidDataException("The campus animation has a non-finite clip boundary.");
        }

        return new Clip(
            index,
            duration,
            start,
            end,
            data[80] != 0);
    }

    private static void AddTrack(
        Animation animation,
        string bone,
        Key[] keys,
        Clip clip,
        bool breathing)
    {
        var path = new NodePath($"Rig:{bone}");
        int position = animation.AddTrack(Animation.TrackType.Position3D);
        int rotation = animation.AddTrack(Animation.TrackType.Rotation3D);
        int scale = animation.AddTrack(Animation.TrackType.Scale3D);
        animation.TrackSetPath(position, path);
        animation.TrackSetPath(rotation, path);
        animation.TrackSetPath(scale, path);
        IEnumerable<float> fractions = breathing ? Enumerable.Range(0, 73).Select(
            index => index / 72f)
            : clip.IsStanding ? [0f]
            : keys.Where(
                key => key.Index > clip.Start && key.Index < clip.End)
                .Select(
                    key => (key.Index - clip.Start) / (clip.End - clip.Start))
                .Prepend(0)
                .Append(1);
        foreach (float fraction in fractions)
        {
            var key = Sample(keys, Mathf.Lerp(clip.Start, clip.End, fraction));
            var offset = key.Position;
            if (breathing)
            {
                // Native activity 0x55d6e0 adds a 0.05-unit local Y cosine while standing.
                offset += key.Rotation * (Vector3.Up * (key.Scale.Y * 0.05f * Mathf.Cos(Mathf.Tau * fraction)));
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
        var before = keys[Math.Max(0, upper - 1)];
        if (before.Index == after.Index)
        {
            return after;
        }

        float blend = Mathf.Clamp((frame - before.Index) / (after.Index - before.Index), 0, 1);

        return new Key(
            after.Index,
            before.Rotation.Slerp(after.Rotation, blend).Normalized(),
            before.Position.Lerp(after.Position, blend),
            before.Scale.Lerp(after.Scale, blend));
    }
}
