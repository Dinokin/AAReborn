using System.Text;

namespace AAReborn.Formats.Original.Models;

internal sealed record TtyChestPreset(string[,][] Names, Dictionary<int, TtyChestPreset.Preset> Presets)
{
    private const int SideCount = 2;
    private const int ChainCount = 4;
    private const uint PresetVersion = 6;
    private const int MaximumChainBones = 64;
    private const int MaximumPresets = 64;
    private const int MaximumGroups = 5;
    private const int GroupValueCount = 36;
    internal enum PoseMode : byte
    {
        Spring = 0,
        Anchor = 1,
        Rest = 2
    }

    internal enum SpringResponse : byte
    {
        Combined = 0,
        RotationOnly = 1,
        TranslationOnly = 2
    }

    internal sealed record Group(
        float[] Parameters,
        PoseMode Mode,
        SpringResponse Response,
        float Translation,
        float UpwardTranslation,
        float Rotation,
        byte Anchor,
        byte OutputHelperSlot,
        bool CorrectRotation,
        float CorrectionGain,
        bool SuppressPositiveCorrection);

    internal sealed record Preset(bool PerChain, Group[] Groups);

    internal static TtyChestPreset? Decode(byte[] presetBytes)
    {
        using var stream = new MemoryStream(presetBytes, writable: false);
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != PresetVersion || reader.ReadByte() != ChainCount)
        {
            return null;
        }

        var chainCounts = reader.ReadBytes(ChainCount);
        if (chainCounts.Length != ChainCount || chainCounts.Any(
            chainBoneCount => chainBoneCount is 0 or > MaximumChainBones))
        {
            return null;
        }

        var names = new string[SideCount, ChainCount][];
        for (int side = 0; side < SideCount; side++)
        {
            for (int chain = 0; chain < ChainCount; chain++)
            {
                var frames = new string[chainCounts[chain]];
                for (int frameNameIndex = 0; frameNameIndex < frames.Length; frameNameIndex++)
                {
                    frames[frameNameIndex] = ReadName(reader);
                }

                names[side, chain] = frames;
            }
        }

        var presets = new Dictionary<int, Preset>();
        int presetCount = reader.ReadUInt16();
        if (presetCount > MaximumPresets)
        {
            return null;
        }

        for (int preset = 0; preset < presetCount; preset++)
        {
            int presetId = reader.ReadUInt16();
            SkipName(reader);
            reader.ReadUInt32();
            // Native 0x5B47A0 uses the per-chain solver when this mode byte is zero.
            bool perChain = reader.ReadByte() == 0;
            int groupCount = reader.ReadByte();
            reader.ReadUInt32();
            if (groupCount is < ChainCount or > MaximumGroups)
            {
                return null;
            }

            var groups = new Group[groupCount];
            for (int group = 0; group < groupCount; group++)
            {
                groups[group] = ReadGroup(reader);
            }

            reader.ReadByte();
            var parsedPreset = new Preset(perChain, groups);
            presets.TryAdd(presetId, parsedPreset);
        }

        return new(names, presets);
    }

    private static string ReadName(BinaryReader reader)
    {
        var nameByteCount = reader.ReadByte();
        var nameBytes = reader.ReadBytes(nameByteCount);
        if (nameBytes.Length != nameByteCount)
        {
            throw new EndOfStreamException();
        }

        for (int byteIndex = 0; byteIndex < nameBytes.Length; byteIndex++)
        {
            nameBytes[byteIndex] ^= byte.MaxValue;
        }

        return Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
    }

    private static void SkipName(BinaryReader reader)
    {
        global::System.IO.Stream presetStream = reader.BaseStream;
        long nameByteCount = reader.ReadByte();
        presetStream.Seek(nameByteCount, SeekOrigin.Current);
    }

    private static Group ReadGroup(BinaryReader reader)
    {
        var parameters = new float[GroupValueCount];
        for (int parameterIndex = 0; parameterIndex < parameters.Length; parameterIndex++)
        {
            parameters[parameterIndex] = reader.ReadSingle();
        }

        bool correctRotation = reader.ReadByte() != 0;
        float correctionGain = reader.ReadSingle();
        bool suppressPositive = reader.ReadByte() != 0;
        var poseMode = (PoseMode)reader.ReadByte();
        byte anchor = reader.ReadByte();
        byte outputHelperSlot = reader.ReadByte();
        var response = (SpringResponse)reader.ReadByte();
        float translation = reader.ReadSingle();
        float rotation = reader.ReadSingle();
        float upward = reader.ReadSingle();
        if (parameters.Any(
            parameter => !float.IsFinite(parameter)) || !float.IsFinite(translation) ||
            !float.IsFinite(upward) || !float.IsFinite(rotation) || !float.IsFinite(correctionGain) ||
            parameters[0] < parameters[3] || parameters[1] < parameters[4] || parameters[2] < parameters[5])
        {
            throw new InvalidDataException("Invalid values in the TTY preset.");
        }

        return new Group(
            parameters,
            poseMode,
            response,
            translation,
            upward,
            rotation,
            anchor,
            outputHelperSlot,
            correctRotation,
            correctionGain,
            suppressPositive);
    }
}
