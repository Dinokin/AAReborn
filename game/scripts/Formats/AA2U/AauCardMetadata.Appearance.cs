using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int PngChunkOverheadBytes = 12;
    internal const int TanComponentCount = 5;
    private readonly List<Redirect> _redirects = [];
    private List<TagRange>? _tanBlocks;
    private AauTanEdits _tanEdits;

    internal static byte[] WriteTan(ReadOnlyMemory<byte> chunk, AauTanEdits edits)
    {
        ReadOnlyMemory<byte> metadata = chunk.IsEmpty ? NewMetadata() : chunk[TagPrefixBytes..^TagBytes];

        var parsed = new AauCardMetadata
        {
            _tanEdits = edits,
            _tanBlocks = []
        };

        parsed.ReadMetadata(metadata);
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        var copied = 0;

        foreach (TagRange block in parsed._tanBlocks)
        {
            writer.Write(metadata.Span[copied..block.Start]);
            copied = block.End;
        }

        writer.Write(metadata.Span[copied..parsed._parsedEnd]);
        WriteNamedTexture(writer, "dRnT"u8, edits.Name);

        if (edits.Color is { } color)
        {
            writer.Write((uint)MetadataTag.TnCl);
            writer.Write(color & 0x00ffffffu);
        }

        writer.Write(metadata.Span[parsed._parsedEnd..]);

        return CreateMetadataChunk(output.GetBuffer().AsSpan(0, (int)output.Length));
    }

    internal sealed record Redirect(string Archive, string Member, string TargetArchive, string TargetMember);
}