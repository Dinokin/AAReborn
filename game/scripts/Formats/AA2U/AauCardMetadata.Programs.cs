using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private readonly record struct ProgramTag(int Start, int End);

    private readonly List<ProgramTag> _programTags = [];

    private void TrackProgramTag(int start, Stream stream)
    {
        _programTags.Add(new(start, (int)stream.Position));
    }

    internal static AauModuleCardData ReadEditablePrograms(byte[] card)
    {
        if (card.Length == 0)
            return AauModuleCardData.Empty;

        var chunk = RosterCard.AauChunk(card.AsSpan(0, RosterCard.PreviewLength(card)));
        if (chunk.IsEmpty)
            return AauModuleCardData.Empty;

        var parsed = ReadProgramMetadata(chunk[TagPrefixBytes..^TagBytes]);
        if (parsed._assetVersion is not (LegacyModuleVersion or SupportedVersion))
            throw new InvalidDataException("This card's AA2U metadata version cannot be edited.");

        return parsed._moduleData ?? AauModuleCardData.Empty;
    }

    internal static byte[] WritePrograms(ReadOnlySpan<byte> chunk, AauModuleCardData programs)
    {
        var metadata = chunk.IsEmpty ? NewMetadata() : chunk[TagPrefixBytes..^TagBytes];
        var parsed = ReadProgramMetadata(metadata);
        if (parsed._assetVersion is not (LegacyModuleVersion or SupportedVersion))
            throw new InvalidDataException("This card's AA2U metadata version cannot be edited.");
        if (programs.Globals.Count > MaximumRows || programs.Modules.Count > MaximumRows)
            throw new InvalidDataException("The card has too many AA2U modules or variables.");

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int position = 0;
        foreach (var tag in parsed._programTags)
        {
            writer.Write(metadata[position..tag.Start]);
            position = tag.End;
        }

        writer.Write(metadata[position..parsed._parsedEnd]);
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
        writer.Write(metadata[parsed._parsedEnd..]);

        return CreateMetadataChunk(stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }

    private static AauCardMetadata ReadProgramMetadata(ReadOnlySpan<byte> metadata)
    {
        var parsed = new AauCardMetadata();
        if (!metadata.StartsWith("sreV"u8))
            return parsed;

        using var reader = new BinaryReader(new MemoryStream(metadata.ToArray(), false));
        parsed._moduleReader = new AauModuleReader(reader);
        parsed.ReadTags(reader);

        return parsed;
    }
}
