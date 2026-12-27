using AAReborn.Audio;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Rendering.Characters.LowDetail;
using Godot;

namespace AAReborn.Formats.Reborn.Campus;

internal static partial class CampusSnapshotFormat
{
    private const int MaximumAmbienceCategory = 7;
    private const int MaximumHairParts = 4;
    private const int MaximumHairChains = 64;
    private const int MaximumHairBones = 64;
    private const int MaximumHudCommands = 11;
    private const int MaximumVoiceNameLength = 512;
    private const int MaximumCaptionLength = 16384;

    internal static void WriteVisibleState(BinaryWriter writer, CampusPresentationCheckpoint checkpoint)
    {
        CampusAmbienceCheckpoint ambience = checkpoint.Ambience;
        writer.Write(ambience.Delay);
        writer.Write(ambience.Elapsed);
        writer.Write(ambience.SampleElapsed);
        writer.Write(ambience.LastWinningScore);
        writer.Write(ambience.Category);
        writer.Write(ambience.MillisecondFraction);
        writer.Write(ambience.ResampleAfterOverride);
        writer.Write(ambience.Initialized);

        CampusPopulationCheckpoint population = checkpoint.Population;
        writer.Write(population.AnimationRemainder);
        WriteMap(writer, population.Animations, WriteAvatar);
        WriteMap(writer, population.StandingPhases, WriteStandingPhase);
        WriteList(writer, population.ManualIdleSeats, WriteInt);
        WriteOptional(writer, checkpoint.Player, WriteAvatar);
        WriteSelection(writer, checkpoint.Selection);
        WriteList(writer, checkpoint.Voices, WriteVoiceCue);
        WriteList(writer, checkpoint.Captions, WriteCaption);
    }

    internal static CampusPresentationCheckpoint ReadVisibleState(BinaryReader reader)
    {
        var ambience = new CampusAmbienceCheckpoint(reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadUInt32(), reader.ReadInt32())
        {
            Category = ReadCount(reader, MaximumAmbienceCategory),
            MillisecondFraction = ReadFraction(reader),
            ResampleAfterOverride = reader.ReadBoolean(),
            Initialized = reader.ReadBoolean()
        };

        var population = new CampusPopulationCheckpoint(ReadFraction(reader), ReadMap(reader, ReadAvatar), ReadMap(reader, ReadNonnegativeSingle), ReadList(reader, ReadSeat, ClassData.SeatCount));

        return new CampusPresentationCheckpoint(ambience, population, ReadOptional(reader, ReadAvatar), ReadSelection(reader))
        {
            Voices = ReadList(reader, ReadVoiceCue, ClassData.SeatCount),
            Captions = ReadList(reader, ReadCaption, ClassData.SeatCount)
        };
    }

    private static void WriteStandingPhase(BinaryWriter writer, float phase)
    {
        writer.Write(phase);
    }

    private static void WriteAvatar(BinaryWriter writer, CampusAvatarCheckpoint checkpoint)
    {
        CampusMotionCheckpoint motion = checkpoint.Body;
        WritePlayback(writer, motion.Current);
        WriteNullable(writer, motion.Pending, WritePlayback);
        writer.Write(motion.FadeElapsedMilliseconds);
        writer.Write(motion.StandingPhaseDegrees);
        writer.Write((int)checkpoint.Gait);
        WriteNullable(writer, checkpoint.Gesture, WriteGesture);
        writer.Write(checkpoint.Rate);
        writer.Write((int)checkpoint.Eyes);
        WriteList(writer, checkpoint.Hair, WriteHair);
    }

    private static CampusAvatarCheckpoint ReadAvatar(BinaryReader reader)
    {
        var motion = new CampusMotionCheckpoint(ReadPlayback(reader), ReadNullable(reader, ReadPlayback), reader.ReadUInt32(), ReadNonnegativeSingle(reader));

        return new CampusAvatarCheckpoint(motion, ReadEnum<CampusAvatar.Gait>(reader), ReadNullable(reader, ReadEnum<CampusGesture>), ReadNonnegativeSingle(reader))
        {
            Eyes = ReadEnum<CampusEyeExpression>(reader),
            Hair = ReadList(reader, ReadHair, MaximumHairParts)
        };
    }

    private static void WriteGesture(BinaryWriter writer, CampusGesture gesture)
    {
        writer.Write((int)gesture);
    }

    private static void WritePlayback(BinaryWriter writer, CampusMotion.Playback playback)
    {
        writer.Write(playback.Slot);
        writer.Write(playback.Frame);
        writer.Write(playback.Loops);
    }

    private static CampusMotion.Playback ReadPlayback(BinaryReader reader) => new(ReadCount(reader, XaAnimation.ClipCount - 1), ReadNonnegativeSingle(reader), ReadCount(reader, int.MaxValue));

    private static void WriteHair(BinaryWriter writer, CampusHairCheckpoint checkpoint)
    {
        WriteList(writer, checkpoint.Chains, WriteHairChain);
    }

    private static CampusHairCheckpoint ReadHair(BinaryReader reader) => new(ReadList(reader, ReadHairChain, MaximumHairChains));

    private static void WriteHairChain(BinaryWriter writer, CampusHairBoneCheckpoint[] chain)
    {
        WriteList(writer, chain, WriteHairBone);
    }

    private static CampusHairBoneCheckpoint[] ReadHairChain(BinaryReader reader) => ReadList(reader, ReadHairBone, MaximumHairBones);

    private static void WriteHairBone(BinaryWriter writer, CampusHairBoneCheckpoint bone)
    {
        WriteVector(writer, bone.Position);
        WriteVector(writer, bone.PreviousPosition);
        WriteVector(writer, bone.Displacement);
        WriteNullable(writer, bone.LocalPose, WritePose);

        for (var index = 0; index < CampusHairPhysics.HistoryLength; index++)
        {
            WriteVector(writer, bone.SamplePositions[index]);
            writer.Write(bone.SampleDurations[index]);
        }
    }

    private static CampusHairBoneCheckpoint ReadHairBone(BinaryReader reader)
    {
        Vector3 position = ReadVector(reader);
        Vector3 previousPosition = ReadVector(reader);
        Vector3 displacement = ReadVector(reader);
        Transform3D? pose = ReadNullable(reader, ReadPose);
        var positions = new Vector3[CampusHairPhysics.HistoryLength];
        var durations = new uint[CampusHairPhysics.HistoryLength];

        for (var index = 0; index < positions.Length; index++)
        {
            positions[index] = ReadVector(reader);
            durations[index] = reader.ReadUInt32();
        }

        return new CampusHairBoneCheckpoint(position, previousPosition, displacement, pose)
        {
            SamplePositions = positions,
            SampleDurations = durations
        };
    }

    private static void WriteSelection(BinaryWriter writer, CampusSelectionCheckpoint selection)
    {
        WriteNullable(writer, selection.Seat, WriteInt);
        writer.Write(selection.Index);
        writer.Write(selection.Hud.TargetShown);
        writer.Write(selection.Hud.CommandMenuOpen);
        writer.Write((int)selection.Hud.Focus);

        if (selection.Hud.Focus == CampusHudFocus.CommandChoice)
            writer.Write(selection.Hud.CommandIndex);

        writer.Write(selection.Hud.FocusHidden);
    }

    private static CampusSelectionCheckpoint ReadSelection(BinaryReader reader)
    {
        int? seat = ReadNullable(reader, ReadSeat);
        int index = reader.ReadInt32();

        if (index is < -1 or >= ClassData.SeatCount)
            throw new InvalidDataException("Invalid room selection index.");

        bool targetShown = reader.ReadBoolean();
        bool commandsOpen = reader.ReadBoolean();
        CampusHudFocus focus = ReadEnum<CampusHudFocus>(reader);
        int commandIndex = focus == CampusHudFocus.CommandChoice ? ReadCount(reader, MaximumHudCommands - 1) : -1;

        return new CampusSelectionCheckpoint(seat, index, new CampusHudCheckpoint(targetShown, commandsOpen, focus, commandIndex)
        {
            FocusHidden = reader.ReadBoolean()
        });
    }

    private static void WriteVoiceCue(BinaryWriter writer, CampusVoiceCueCheckpoint checkpoint)
    {
        CampusSpeechCue cue = checkpoint.Cue;
        writer.Write(cue.SpeakerSeat);
        writer.Write(cue.Room);
        writer.Write(cue.Clip.Personality);
        WriteVoiceAddress(writer, cue.Clip.Address);
        WriteNullable(writer, cue.Clip.Fallback, WriteVoiceAddress);
        WriteNullable(writer, cue.AboutSeat, WriteInt);
        WriteNullable(writer, cue.ExchangeItemNames, WriteExchangeItemNames);
        WriteNullable(writer, cue.MeetingRoom, WriteMeetingRoom);
        writer.Write(checkpoint.Background);
        writer.Write(checkpoint.Offset);
    }

    private static CampusVoiceCueCheckpoint ReadVoiceCue(BinaryReader reader)
    {
        int speaker = ReadSeat(reader);
        int room = ReadRoom(reader);
        var clip = new CharacterVoiceClip(reader.ReadInt32(), ReadVoiceAddress(reader), ReadNullable(reader, ReadVoiceAddress));

        var cue = new CampusSpeechCue(speaker, room, clip, ReadNullable(reader, ReadSeat))
        {
            ExchangeItemNames = ReadNullable(reader, ReadExchangeItemNames),
            MeetingRoom = ReadNullable(reader, ReadEnum<CampusRoom>)
        };

        return new CampusVoiceCueCheckpoint(cue, reader.ReadBoolean(), ReadNonnegativeSingle(reader));
    }

    private static void WriteVoiceAddress(BinaryWriter writer, CharacterVoiceAddress address)
    {
        writer.Write(address.Source switch
        {
            CharacterVoiceSource.Member => false,
            CharacterVoiceSource.Suffix => true,
            _ => throw new ArgumentOutOfRangeException(nameof(address))
        });

        writer.Write(address.Name);
    }

    private static CharacterVoiceAddress ReadVoiceAddress(BinaryReader reader)
    {
        CharacterVoiceSource source = reader.ReadBoolean() ? CharacterVoiceSource.Suffix : CharacterVoiceSource.Member;

        return new CharacterVoiceAddress(ReadPresentationText(reader, MaximumVoiceNameLength), source);
    }

    private static void WriteExchangeItemNames(BinaryWriter writer, CampusExchangeItemNames names)
    {
        writer.Write(names.InitiatorItem);
        writer.Write(names.RecipientItem);
    }

    private static CampusExchangeItemNames ReadExchangeItemNames(BinaryReader reader) => new(ReadPresentationText(reader, MaximumCaptionLength), ReadPresentationText(reader, MaximumCaptionLength));

    private static void WriteMeetingRoom(BinaryWriter writer, CampusRoom room)
    {
        writer.Write((int)room);
    }

    private static void WriteCaption(BinaryWriter writer, CampusStandaloneBubbleCheckpoint caption)
    {
        writer.Write(caption.Seat);
        writer.Write(caption.Text);
        WriteNullable(writer, caption.Remaining, static (output, duration) => output.Write(duration));
    }

    private static CampusStandaloneBubbleCheckpoint ReadCaption(BinaryReader reader) => new(ReadSeat(reader), ReadPresentationText(reader, MaximumCaptionLength), ReadNullable(reader, ReadCaptionTime));

    private static double ReadCaptionTime(BinaryReader reader)
    {
        double duration = reader.ReadDouble();

        return double.IsFinite(duration) && duration >= 0 ? duration : throw new InvalidDataException("Invalid caption duration.");
    }

    private static string ReadPresentationText(BinaryReader reader, int maximum)
    {
        string caption = reader.ReadString();

        return caption.Length <= maximum ? caption : throw new InvalidDataException("Invalid campus presentation text length.");
    }

    private static double ReadFraction(BinaryReader reader)
    {
        double fraction = reader.ReadDouble();

        return fraction is >= 0 and < 1 ? fraction : throw new InvalidDataException("Invalid campus clock fraction.");
    }

    private static float ReadNonnegativeSingle(BinaryReader reader)
    {
        float number = reader.ReadSingle();

        return float.IsFinite(number) && number >= 0 ? number : throw new InvalidDataException("Invalid campus presentation number.");
    }
}