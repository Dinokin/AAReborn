using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int SliderRecordBytes = 2 * sizeof(int) + sizeof(float);

    private readonly record struct SliderBlock(int Start, int End);

    private readonly List<SliderBlock> _sliderBlocks = [];
    private AauSliderValue[] _sliderRecords = [];

    private void ReadSliders(BinaryReader reader, int start)
    {
        var count = ReadCount(reader);
        if (SkipAppearance)
        {
            Skip(reader, count * SliderRecordBytes);
            return;
        }

        var records = new AauSliderValue[count];
        for (var index = 0; index < count; index++)
        {
            var id = new AauSliderId((AauModelGroup)reader.ReadInt32(), reader.ReadInt32());
            records[index] = new AauSliderValue(id, reader.ReadSingle());
        }

        _sliderRecords = records;
        _sliderBlocks.Add(new SliderBlock(start, (int)reader.BaseStream.Position));
    }

    internal static AauSliderValue[]? ReadSliderValues(byte[] card)
    {
        if (card.Length == 0)
            return [];

        var preview = RosterCard.PreviewLength(card);
        if (RosterCard.AauChunk(card.AsSpan(0, preview)).IsEmpty)
            return [];

        var parsed = Read(card, preview, false);

        return parsed?._assetVersion is LegacyModuleVersion or SupportedVersion ? parsed._sliderRecords : null;
    }

    internal static byte[] WriteSliders(ReadOnlySpan<byte> originalChunk, AauSliderValue[] records)
    {
        if (records.Length > MaximumRows)
            throw new InvalidDataException("Could not save this card's AA2U sliders.");

        var metadata = originalChunk.IsEmpty ? NewMetadata() : originalChunk[TagPrefixBytes..^TagBytes].ToArray();
        var parsed = ReadMetadata(metadata);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var position = 0;
        foreach (var block in parsed._sliderBlocks)
        {
            writer.Write(metadata.AsSpan(position, block.Start - position));
            position = block.End;
        }

        var insertion = parsed._sliderBlocks.Count == 0 ? parsed._parsedEnd : position;
        writer.Write(metadata.AsSpan(position, insertion - position));
        if (records.Length > 0)
            WriteSliderBlock(writer, records);

        writer.Write(metadata.AsSpan(insertion));
        var length = (int)stream.Length;
        var chunk = new byte[length + PngChunkOverheadBytes];
        WriteMetadataChunk(chunk, stream.GetBuffer().AsSpan(0, length));

        return chunk;
    }

    private static void WriteSliderBlock(BinaryWriter writer, AauSliderValue[] records)
    {
        writer.Write("sdlS"u8);
        writer.Write(records.Length);
        foreach (var record in records)
        {
            writer.Write((int)record.Id.Group);
            writer.Write(record.Id.Index);
            writer.Write(record.Amount);
        }
    }
}
