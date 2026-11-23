using AAReborn.Formats.Original.Cards;

namespace AAReborn.Formats.AA2U;

internal sealed record AauCardPrograms
{
    internal IReadOnlyList<AauGlobal> Globals { get; set; } = [];
    internal IReadOnlyList<AauTrigger> Triggers { get; set; } = [];
    internal IReadOnlyList<AauModule> Modules { get; set; } = [];
    internal IReadOnlyDictionary<string, AauValue> Atoms { get; set; } = new Dictionary<string, AauValue>();
    internal string? Error { get; init; }
}

internal enum AauCardProgramTag
{
    Globals,
    Triggers,
    Modules,
    Atoms
}

internal readonly record struct AauCardProgramBlock(AauCardProgramTag Tag, int Start, int End);

internal static partial class AauModuleFormat
{
    private sealed record ProgramReplacement(AauCardProgramTag Tag, Action<BinaryWriter>? WriteItems);

    internal static AauCardPrograms ReadPrograms(byte[] card)
    {
        try
        {
            int preview = RosterCard.PreviewLength(card);
            var chunk = RosterCard.AauChunk(card.AsSpan(0, preview));
            if (chunk.IsEmpty)
                return new();

            return new AauCardMetadata().ReadProgramMetadata(chunk[AauCardMetadata.TagPrefixBytes..^AauCardMetadata.TagBytes]);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return new()
            {
                Error = error.Message
            };
        }
    }

    internal static byte[] WriteProgramState(byte[] card, IReadOnlyList<AauGlobal> globals, IReadOnlyDictionary<string, AauValue> atoms)
    {
        try
        {
            return RewriteProgramTags(card,
                new(AauCardProgramTag.Globals, globals.Count == 0 ? null : writer => WriteGlobals(writer, globals)),
                new(AauCardProgramTag.Atoms, atoms.Count == 0 ? null : writer => WriteAtoms(writer, atoms)));
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            // Keep opaque card data intact. The class save still carries the updated storage object.
            return card;
        }
    }

    internal static byte[] WriteCardGlobals(byte[] card, IReadOnlyList<AauGlobal> globals)
    {
        return RewriteProgramTags(card, new ProgramReplacement(AauCardProgramTag.Globals, writer => WriteGlobals(writer, globals)));
    }

    internal static byte[] WriteAttachments(byte[] card, IReadOnlyList<AauGlobal> globals, IReadOnlyList<AauModule> modules)
    {
        return RewriteProgramTags(card,
            new(AauCardProgramTag.Globals, globals.Count == 0 ? null : writer => WriteGlobals(writer, globals)),
            new(AauCardProgramTag.Modules, modules.Count == 0 ? null : writer => WriteModules(writer, modules)));
    }

    internal static AauCardProgramBlock ReadCardProgramTag(BinaryReader reader, string name, AauCardPrograms programs)
    {
        AauCardProgramTag tag = name switch
        {
            "TrGv" => AauCardProgramTag.Globals,
            "Trgs" => AauCardProgramTag.Triggers,
            "TrMd" => AauCardProgramTag.Modules,
            "TrAt" => AauCardProgramTag.Atoms,
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };

        int start = (int)reader.BaseStream.Position - AauCardMetadata.TagBytes;
        switch (tag)
        {
            case AauCardProgramTag.Globals:
                programs.Globals = ReadGlobals(reader);
                break;
            case AauCardProgramTag.Triggers:
                programs.Triggers = ReadTriggers(reader);
                break;
            case AauCardProgramTag.Modules:
                programs.Modules = ReadModules(reader);
                break;
            case AauCardProgramTag.Atoms:
                programs.Atoms = ReadAtoms(reader);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(tag));
        }

        return new(tag, start, (int)reader.BaseStream.Position);
    }

    private static byte[] RewriteProgramTags(byte[] card, params ProgramReplacement[] replacements)
    {
        // DEVIATION: original rebuilds the complete aaUd payload; now rewrites only the requested tags. Reason: preserve other tags and the opaque tail byte for byte.
        int preview = RosterCard.PreviewLength(card);
        ReadOnlySpan<byte> previewBytes = card.AsSpan(0, preview);
        var original = RosterCard.AauChunk(previewBytes);
        if (original.IsEmpty && replacements.All(replacement => replacement.WriteItems is null))
            return card;

        var parsed = new AauCardMetadata();
        ReadOnlySpan<byte> metadata = original.IsEmpty ? AauCardMetadata.NewMetadata() : original[AauCardMetadata.TagPrefixBytes..^AauCardMetadata.TagBytes];
        int insertionOffset = metadata.Length;
        if (!original.IsEmpty)
        {
            previewBytes.Overlaps(original, out int chunkOffset);
            if (RosterCard.FindAauTags(card, preview) != chunkOffset + AauCardMetadata.TagPrefixBytes)
                throw new InvalidDataException("The AA2U asset footer points outside the parsed metadata chunk.");

            parsed.ReadProgramMetadata(metadata);
            if (parsed.Version is not (AauCardMetadata.LegacyProgramVersion or AauCardMetadata.SupportedVersion))
                throw new InvalidDataException("Could not read this card's AA2U program metadata version.");

            insertionOffset = parsed.ProgramInsertionOffset();
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var written = new HashSet<AauCardProgramTag>();
        int copiedThrough = 0;
        foreach (AauCardProgramBlock block in parsed.ProgramBlocks)
        {
            ProgramReplacement? replace = Array.Find(replacements, replacement => replacement.Tag == block.Tag);
            if (replace is null)
                continue;

            writer.Write(metadata[copiedThrough..block.Start]);
            if (written.Add(block.Tag))
                WriteProgramTag(writer, replace);

            copiedThrough = block.End;
        }

        writer.Write(metadata[copiedThrough..insertionOffset]);
        foreach (ProgramReplacement replacement in replacements)
        {
            if (!written.Contains(replacement.Tag))
                WriteProgramTag(writer, replacement);
        }
        writer.Write(metadata[insertionOffset..]);
        ReadOnlySpan<byte> rewritten = stream.GetBuffer().AsSpan(0, (int)stream.Length);

        return rewritten.SequenceEqual(metadata) ? card : AauCardMetadata.ReplaceMetadata(card, preview, rewritten);
    }

    private static void WriteProgramTag(BinaryWriter writer, ProgramReplacement replacement)
    {
        if (replacement.WriteItems is null)
            return;

        ReadOnlySpan<byte> tag = replacement.Tag switch
        {
            AauCardProgramTag.Globals => "vGrT"u8,
            AauCardProgramTag.Triggers => "sgrT"u8,
            AauCardProgramTag.Modules => "dMrT"u8,
            AauCardProgramTag.Atoms => "tArT"u8,
            _ => throw new ArgumentOutOfRangeException(nameof(replacement))
        };
        writer.Write(tag);
        replacement.WriteItems(writer);
    }
}
