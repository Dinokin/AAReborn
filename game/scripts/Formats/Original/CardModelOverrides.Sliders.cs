internal enum AauModelGroup
{
    Invalid = -1,
    Face = 0,
    Skeleton = 1,
    Body = 2,
    Legs = 3,
    FrontHair = 4,
    SideHair = 5,
    BackHair = 6,
    ExtraHair = 7,
    FaceSliders = 8,
    Skirt = 9
}

internal readonly record struct AauSliderId(AauModelGroup Group, int Index);
internal readonly record struct AauSliderValue(AauSliderId Id, float Amount);

internal sealed partial class CardModelOverrides
{
    private const int SliderRecordBytes = sizeof(int) * 2 + sizeof(float);
    private readonly record struct SliderBlock(int Style, int Start, int End);
    private readonly record struct SliderBlockEdit(SliderBlock Block, AauSliderValue[] Records);
    private readonly List<SliderBlock> _sliderBlocks = [];
    private AauSliderValue[] _sliderRecords = [];

    private void ReadSliders(BinaryReader reader, int style, bool active, int start)
    {
        int count = ReadCount(reader);
        if (active)
        {
            var records = new AauSliderValue[count];
            for (int index = 0; index < count; index++)
            {
                var id = new AauSliderId((AauModelGroup)reader.ReadInt32(), reader.ReadInt32());
                records[index] = new(id, reader.ReadSingle());
            }

            ApplySliderValues(records);
        }
        else
        {
            Skip(reader, count * SliderRecordBytes);
        }

        _sliderBlocks.Add(new(style, start, (int)reader.BaseStream.Position));
    }

    internal static AauSliderValue[]? ReadSliderValues(byte[] card, int style)
    {
        if (card.Length == 0)
            return [];

        int preview = RosterCard.PreviewLength(card);
        if (RosterCard.AauChunk(card.AsSpan(0, preview)).IsEmpty)
            return [];

        var parsed = ReadStyle(card, preview, style, loadAssets: false);

        return parsed?._assetVersion == SupportedVersion ? parsed._sliderRecords : null;
    }

    internal static byte[] WriteSliders(ReadOnlySpan<byte> originalChunk, IReadOnlyDictionary<int, AauSliderValue[]> styles)
    {
        byte[] metadata = originalChunk.IsEmpty ? NewMetadata() : originalChunk[TagPrefixBytes..^TagBytes].ToArray();
        var parsed = new CardModelOverrides();
        using var input = new MemoryStream(metadata, writable: false);
        using var reader = new BinaryReader(input);
        parsed.ReadTags(reader, -1);
        if (parsed._assetVersion != SupportedVersion)
            throw new InvalidDataException("Could not read this card's AA2U sliders.");

        var edits = new List<SliderBlockEdit>(styles.Count);
        foreach (var (style, records) in styles)
        {
            if ((uint)style >= parsed.Styles.Count || records.Length > MaximumRows)
                throw new InvalidDataException("Could not save this card's AA2U sliders.");

            int previousEditCount = edits.Count;
            foreach (var block in parsed._sliderBlocks)
            {
                if (block.Style == style)
                    edits.Add(new(block, []));
            }

            if (edits.Count > previousEditCount)
            {
                edits[^1] = edits[^1] with
                {
                    Records = records
                };
            }
            else
            {
                int insert = parsed._styleInsertionOffsets[style];
                edits.Add(new(new(style, insert, insert), records));
            }
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int position = 0;
        foreach (var edit in edits.OrderBy(edit => edit.Block.Start))
        {
            writer.Write(metadata.AsSpan(position, edit.Block.Start - position));
            if (edit.Records.Length > 0)
                WriteSliderBlock(writer, edit.Records);
            position = edit.Block.End;
        }

        writer.Write(metadata.AsSpan(position));
        int length = (int)stream.Length;
        byte[] chunk = new byte[length + PngChunkOverheadBytes];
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
