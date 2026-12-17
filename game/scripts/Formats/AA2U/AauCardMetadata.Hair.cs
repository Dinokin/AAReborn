using System.Collections.Immutable;
using AAReborn.Characters.Appearance;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int ExtraHairRecordBytes = 4;
    private readonly Dictionary<int, AauExtraHair[]> _extraHair = [];
    private List<TagRange>? _extraHairBlocks;
    private ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? _extraHairEdits;

    internal IReadOnlyDictionary<int, AauExtraHair[]> ExtraHairByPart => _extraHair;

    internal IReadOnlyList<AauExtraHair> ExtraHair(int kind) => _extraHair.GetValueOrDefault(kind) ?? [];

    private void ReadExtraHair(BinaryReader reader, int kind, int start)
    {
        int count = ReadCount(reader);

        if (SkipAppearance || _extraHairEdits is not null)
        {
            Skip(reader, count * ExtraHairRecordBytes);

            if (!SkipAppearance && _extraHairEdits?.ContainsKey(kind) == true)
                _extraHairBlocks!.Add(new TagRange(start, (int)reader.BaseStream.Position));

            return;
        }

        var parts = new AauExtraHair[count];

        for (var index = 0; index < count; index++)
        {
            // AAUnlimited selects the hair kind from the enclosing tag.
            reader.ReadByte();
            byte slot = reader.ReadByte();
            byte flip = reader.ReadByte();
            byte adjustment = reader.ReadByte();
            parts[index] = new AauExtraHair(slot, flip, adjustment);
        }

        _extraHair[kind] = parts;
    }

    internal static byte[] WriteExtraHair(ReadOnlyMemory<byte> chunk, ImmutableDictionary<int, ImmutableArray<AauExtraHair>> edits)
    {
        ReadOnlyMemory<byte> metadata = chunk.IsEmpty ? NewMetadata() : chunk[TagPrefixBytes..^TagBytes];
        var parsed = new AauCardMetadata { _extraHairEdits = edits, _extraHairBlocks = [] };
        parsed.ReadMetadata(metadata);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var copied = 0;

        foreach (TagRange block in parsed._extraHairBlocks)
        {
            writer.Write(metadata.Span[copied..block.Start]);
            copied = block.End;
        }

        writer.Write(metadata.Span[copied..parsed._parsedEnd]);

        for (byte part = 0; part < AauExtraHair.PartCount; part++)
        {
            if (!edits.TryGetValue(part, out ImmutableArray<AauExtraHair> layers) || layers.IsEmpty)
                continue;

            if (layers.Length > MaximumRows)
                throw new InvalidDataException("Too many extra hair layers on this card.");

            writer.Write((uint)MetadataTag.HrA0 + part);
            writer.Write(layers.Length);

            foreach (AauExtraHair layer in layers)
            {
                writer.Write(part);
                writer.Write(layer.Slot);
                writer.Write(layer.Flip);
                writer.Write(layer.Adjustment);
            }
        }

        writer.Write(metadata.Span[parsed._parsedEnd..]);

        return CreateMetadataChunk(stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }
}