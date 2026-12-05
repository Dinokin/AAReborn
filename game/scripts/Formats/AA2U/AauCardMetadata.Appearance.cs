using AAReborn.Characters.Appearance;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int PngChunkOverheadBytes = 12;
    internal const int TanComponentCount = 5;
    internal sealed record Redirect(string Archive, string Member, string TargetArchive, string TargetMember);
    private readonly List<Redirect> _redirects = [];
    private string _tan = "";
    private bool _hasTanColor;
    private uint _tanColor;
    private AauTanEdits _tanEdits;
    private List<TagRange>? _tanBlocks;

    private static uint SwapRedBlue(uint color)
    {
        return ((color & 0xff) << 16) | (color & 0xff00) | ((color >> 16) & 0xff);
    }

    internal static byte[] WriteTan(ReadOnlyMemory<byte> chunk, AauTanEdits edits)
    {
        var metadata = chunk.IsEmpty ? NewMetadata() : chunk[TagPrefixBytes..^TagBytes];
        var parsed = new AauCardMetadata { _tanEdits = edits, _tanBlocks = [] };
        parsed.ReadMetadata(metadata);
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        int copied = 0;
        foreach (var block in parsed._tanBlocks)
        {
            writer.Write(metadata.Span[copied..block.Start]);
            copied = block.End;
        }

        writer.Write(metadata.Span[copied..parsed._parsedEnd]);
        WriteNamedTexture(writer, "dRnT"u8, edits.Name);
        if (edits.Color is { } color)
        {
            writer.Write((uint)MetadataTag.TnCl);
            writer.Write(SwapRedBlue(color));
        }
        writer.Write(metadata.Span[parsed._parsedEnd..]);

        return CreateMetadataChunk(output.GetBuffer().AsSpan(0, (int)output.Length));
    }
}
