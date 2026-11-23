namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    internal const int LegacyProgramVersion = 2;

    private readonly List<AauCardProgramBlock> _programBlocks = [];

    internal int Version => _assetVersion;
    internal IReadOnlyList<AauCardProgramBlock> ProgramBlocks => _programBlocks;

    internal AauCardPrograms ReadProgramMetadata(ReadOnlySpan<byte> metadata)
    {
        var programs = new AauCardPrograms();
        if (!metadata.StartsWith("sreV"u8))
            return programs;

        using var stream = new MemoryStream(metadata.ToArray(), writable: false);
        using var reader = new BinaryReader(stream);
        ReadTags(reader, 0, programs);

        return programs;
    }

    internal int ProgramInsertionOffset()
    {
        // The reader stops at an unknown tag without knowing its extent. Keep that opaque suffix intact.
        int styleEnd = _styleInsertionOffsets.Values.DefaultIfEmpty().Max();
        int programEnd = _programBlocks.Count == 0 ? 0 : _programBlocks[^1].End;

        return Math.Max(styleEnd, programEnd);
    }
}
