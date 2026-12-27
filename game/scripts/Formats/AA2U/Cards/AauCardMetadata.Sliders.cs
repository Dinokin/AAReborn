using AAReborn.Characters.Appearance;
using AAReborn.Formats.Images;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U.Cards;

internal sealed partial class AauCardMetadata
{
    private const int SliderRecordBytes = 2 * sizeof(int) + sizeof(float);

    private List<TagRange>? _sliderBlocks;

    internal AauSliderValue[] SliderRecords { get; private set; } = [];

    private void ReadSliders(BinaryReader reader, int start)
    {
        int count = ReadCount(reader, SliderRecordBytes);

        if (SkipAppearance)
        {
            BinaryFormat.Skip(reader, count * SliderRecordBytes);

            return;
        }

        var records = new AauSliderValue[count];

        for (var index = 0; index < count; index++)
        {
            var id = new AauSliderId((AauModelGroup)reader.ReadInt32(), reader.ReadInt32());
            records[index] = new AauSliderValue(id, reader.ReadSingle());
        }

        SliderRecords = records;
        _sliderBlocks?.Add(new TagRange(start, (int)reader.BaseStream.Position));
    }

    internal static AauSliderValue[]? ReadSliderValues(byte[] card)
    {
        if (card.Length == 0)
            return [];

        int preview = RosterCard.PreviewLength(card);

        if (AauCardEnvelope.AauChunk(card.AsSpan(0, preview)).IsEmpty)
            return [];

        AauCardMetadata? parsed = Read(card, preview, false);

        return parsed?._metadataVersion is LegacyModuleVersion or SupportedVersion ? parsed.SliderRecords : null;
    }

    internal static byte[] WriteSliders(ReadOnlyMemory<byte> originalChunk, AauSliderValue[] records)
    {
        ReadOnlyMemory<byte> metadata = originalChunk.IsEmpty ? NewMetadata() : originalChunk[TagPrefixBytes..^TagBytes];

        var parsed = new AauCardMetadata
        {
            _sliderBlocks = []
        };

        parsed.ReadMetadata(metadata);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var position = 0;

        foreach (TagRange block in parsed._sliderBlocks)
        {
            writer.Write(metadata.Span.Slice(position, block.Start - position));
            position = block.End;
        }

        int insertion = parsed._sliderBlocks.Count == 0 ? parsed._parsedEnd : position;
        writer.Write(metadata.Span.Slice(position, insertion - position));

        if (records.Length > 0)
            WriteSliderBlock(writer, records);

        writer.Write(metadata.Span.Slice(insertion));
        var length = (int)stream.Length;
        var chunk = new byte[length + PngFormat.ChunkOverheadBytes];
        WriteMetadataChunk(chunk, stream.GetBuffer().AsSpan(0, length));

        return chunk;
    }

    private static void WriteSliderBlock(BinaryWriter writer, AauSliderValue[] records)
    {
        writer.Write("sdlS"u8);
        writer.Write(records.Length);

        foreach (AauSliderValue record in records)
        {
            writer.Write((int)record.Id.Group);
            writer.Write(record.Id.Index);
            writer.Write(record.Amount);
        }
    }
}