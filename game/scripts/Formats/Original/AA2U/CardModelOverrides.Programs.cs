internal sealed record AauCardPrograms
{
    internal IReadOnlyList<AauGlobal> Globals { get; set; } = [];
    internal IReadOnlyList<AauTrigger> Triggers { get; set; } = [];
    internal IReadOnlyList<AauModule> Modules { get; set; } = [];
    internal IReadOnlyDictionary<string, AauValue> Atoms { get; set; } = new Dictionary<string, AauValue>();
    internal string? Error
    {
        get; init;
    }
}

internal sealed partial class CardModelOverrides
{
    private const int LegacyProgramVersion = 2;

    private enum ProgramTag
    {
        Globals,
        Triggers,
        Modules,
        Atoms
    }

    private readonly record struct ProgramBlock(ProgramTag Tag, int Start, int End);
    private sealed record ProgramReplacement(ProgramTag Tag, Action<BinaryWriter>? WriteItems);
    private readonly List<ProgramBlock> _programBlocks = [];

    internal static AauCardPrograms ReadPrograms(byte[] card)
    {
        try
        {
            int preview = RosterCard.PreviewLength(card);
            var chunk = RosterCard.AauChunk(card.AsSpan(0, preview));
            if (chunk.IsEmpty)
                return new();

            return new CardModelOverrides().ReadProgramMetadata(chunk[TagPrefixBytes..^TagBytes]);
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
                new(ProgramTag.Globals, globals.Count == 0 ? null : writer => AauModuleFormat.WriteGlobals(writer, globals)),
                new(ProgramTag.Atoms, atoms.Count == 0 ? null : writer => AauModuleFormat.WriteAtoms(writer, atoms)));
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            // Keep opaque card data intact. The class save still carries the updated storage object.
            return card;
        }
    }

    internal static byte[] WriteAttachments(byte[] card, IReadOnlyList<AauGlobal> globals, IReadOnlyList<AauModule> modules)
    {
        return RewriteProgramTags(card,
            new(ProgramTag.Globals, globals.Count == 0 ? null : writer => AauModuleFormat.WriteGlobals(writer, globals)),
            new(ProgramTag.Modules, modules.Count == 0 ? null : writer => AauModuleFormat.WriteModules(writer, modules)));
    }

    private AauCardPrograms ReadProgramMetadata(ReadOnlySpan<byte> metadata)
    {
        var programs = new AauCardPrograms();
        if (!metadata.StartsWith("sreV"u8))
            return programs;

        using var stream = new MemoryStream(metadata.ToArray(), writable: false);
        using var reader = new BinaryReader(stream);
        ReadTags(reader, 0, programs);

        return programs;
    }

    private void ReadProgramTag(BinaryReader reader, string name, AauCardPrograms programs)
    {
        var tag = name switch
        {
            "TrGv" => ProgramTag.Globals,
            "Trgs" => ProgramTag.Triggers,
            "TrMd" => ProgramTag.Modules,
            "TrAt" => ProgramTag.Atoms,
            _ => throw new ArgumentOutOfRangeException(nameof(name))
        };
        int start = (int)reader.BaseStream.Position - TagBytes;
        switch (tag)
        {
            case ProgramTag.Globals:
                programs.Globals = AauModuleFormat.ReadGlobals(reader);
                break;
            case ProgramTag.Triggers:
                programs.Triggers = AauModuleFormat.ReadTriggers(reader);
                break;
            case ProgramTag.Modules:
                programs.Modules = AauModuleFormat.ReadModules(reader);
                break;
            case ProgramTag.Atoms:
                programs.Atoms = AauModuleFormat.ReadAtoms(reader);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(tag));
        }

        _programBlocks.Add(new(tag, start, (int)reader.BaseStream.Position));
    }

    private static byte[] RewriteProgramTags(byte[] card, params ProgramReplacement[] replacements)
    {
        // DEVIATION: original rebuilds the complete aaUd payload; now rewrites only the requested tags. Reason: preserve other tags and the opaque tail byte for byte.
        int preview = RosterCard.PreviewLength(card);
        ReadOnlySpan<byte> previewBytes = card.AsSpan(0, preview);
        var original = RosterCard.AauChunk(previewBytes);
        if (original.IsEmpty && replacements.All(replacement => replacement.WriteItems is null))
            return card;

        var parsed = new CardModelOverrides();
        ReadOnlySpan<byte> metadata = original.IsEmpty ? NewMetadata() : original[TagPrefixBytes..^TagBytes];
        int insertionOffset = metadata.Length;
        if (!original.IsEmpty)
        {
            previewBytes.Overlaps(original, out int chunkOffset);
            if (FindTags(card, preview) != chunkOffset + TagPrefixBytes)
                throw new InvalidDataException("The AA2U asset footer points outside the parsed metadata chunk.");

            parsed.ReadProgramMetadata(metadata);
            if (parsed._assetVersion is not (LegacyProgramVersion or SupportedVersion))
                throw new InvalidDataException("Could not read this card's AA2U program metadata version.");

            insertionOffset = parsed.ProgramInsertionOffset();
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var written = new HashSet<ProgramTag>();
        int copiedThrough = 0;
        foreach (ProgramBlock block in parsed._programBlocks)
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

        return rewritten.SequenceEqual(metadata) ? card : ReplaceMetadata(card, preview, rewritten);
    }

    private int ProgramInsertionOffset()
    {
        // The reader stops at an unknown tag without knowing its extent. Keep that opaque suffix intact.
        int styleEnd = _styleInsertionOffsets.Values.DefaultIfEmpty().Max();
        int programEnd = _programBlocks.Count == 0 ? 0 : _programBlocks[^1].End;

        return Math.Max(styleEnd, programEnd);
    }

    private static void WriteProgramTag(BinaryWriter writer, ProgramReplacement replacement)
    {
        if (replacement.WriteItems is null)
            return;

        ReadOnlySpan<byte> tag = replacement.Tag switch
        {
            ProgramTag.Globals => "vGrT"u8,
            ProgramTag.Triggers => "sgrT"u8,
            ProgramTag.Modules => "dMrT"u8,
            ProgramTag.Atoms => "tArT"u8,
            _ => throw new ArgumentOutOfRangeException(nameof(replacement))
        };
        writer.Write(tag);
        replacement.WriteItems(writer);
    }
}
