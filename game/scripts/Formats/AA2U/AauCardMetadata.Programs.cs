using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private List<TagRange>? _programTags;

    private void TrackProgramTag(int start, Stream stream)
    {
        _programTags?.Add(new TagRange(start, (int)stream.Position));
    }

    internal static AauModuleCardData ReadEditablePrograms(byte[] card)
    {
        if (card.Length == 0)
            return AauModuleCardData.Empty;

        ReadOnlyMemory<byte> chunk = RosterCard.AauChunkMemory(card, RosterCard.PreviewLength(card));

        if (chunk.IsEmpty)
            return AauModuleCardData.Empty;

        AauCardMetadata parsed = ReadProgramMetadata(chunk[TagPrefixBytes..^TagBytes]);

        if (parsed._assetVersion is not (LegacyModuleVersion or SupportedVersion))
            throw new InvalidDataException("This card's AA2U metadata version cannot be edited.");

        return parsed._moduleData ?? AauModuleCardData.Empty;
    }

    internal static byte[] WritePrograms(ReadOnlyMemory<byte> chunk, AauModuleCardData programs)
    {
        ReadOnlyMemory<byte> metadata = chunk.IsEmpty ? NewMetadata() : chunk[TagPrefixBytes..^TagBytes];
        AauCardMetadata parsed = ReadProgramMetadata(metadata, true);

        if (parsed._assetVersion is not (LegacyModuleVersion or SupportedVersion))
            throw new InvalidDataException("This card's AA2U metadata version cannot be edited.");

        if (programs.Globals.Count > MaximumRows || programs.Modules.Count > MaximumRows)
            throw new InvalidDataException("The card has too many AA2U modules or variables.");

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var position = 0;

        foreach (TagRange tag in parsed._programTags!)
        {
            writer.Write(metadata.Span[position..tag.Start]);
            position = tag.End;
        }

        writer.Write(metadata.Span[position..parsed._parsedEnd]);
        var programWriter = new AauModuleWriter(writer);

        if (programs.Globals.Count > 0)
        {
            writer.Write("vGrT"u8);
            programWriter.WriteGlobals(programs.Globals);
        }

        if (programs.Modules.Count > 0)
        {
            writer.Write("dMrT"u8);
            programWriter.WriteModules(programs.Modules);
        }

        writer.Write(metadata.Span[parsed._parsedEnd..]);

        return CreateMetadataChunk(stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }

    private static AauCardMetadata ReadProgramMetadata(ReadOnlyMemory<byte> metadata, bool rewriting = false)
    {
        var parsed = new AauCardMetadata { _programTags = rewriting ? [] : null };

        if (!metadata.Span.StartsWith("sreV"u8))
            return parsed;

        using var reader = new BinaryReader(BinaryFormat.Open(metadata));
        parsed._moduleReader = new AauModuleReader(reader, rewriting);
        parsed.ReadTags(reader);

        return parsed;
    }
}