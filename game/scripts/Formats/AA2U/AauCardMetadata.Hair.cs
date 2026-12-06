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

    internal IReadOnlyList<AauExtraHair> ExtraHair(int kind)
    {
        return _extraHair.GetValueOrDefault(kind) ?? [];
    }

    internal void ApplyExtendedHairPieces(ImmutableDictionary<HairPieceIndex, int> selections)
    {
        foreach (var (piece, slot) in selections)
        {
            if (_extraHair.TryGetValue(piece.Part, out var layers) && (uint)piece.Index < layers.Length)
            {
                var native = layers[piece.Index];
                layers[piece.Index] = native with { Slot = slot, NativeFallback = (byte)native.Slot };
            }
        }
    }

    private void ReadExtraHair(BinaryReader reader, int kind, int start)
    {
        var count = ReadCount(reader);
        if (SkipAppearance || _extraHairEdits is not null)
        {
            Skip(reader, count * ExtraHairRecordBytes);
            if (!SkipAppearance && _extraHairEdits?.ContainsKey(kind) == true)
                _extraHairBlocks!.Add(new(start, (int)reader.BaseStream.Position));

            return;
        }

        var parts = new AauExtraHair[count];
        for (var index = 0; index < count; index++)
        {
            // AAUnlimited selects the hair kind from the enclosing tag.
            reader.ReadByte();
            var slot = reader.ReadByte();
            var flip = reader.ReadByte();
            var adjustment = reader.ReadByte();
            parts[index] = new AauExtraHair(slot, flip, adjustment);
        }

        _extraHair[kind] = parts;
    }

    internal static byte[] WriteExtraHair(ReadOnlyMemory<byte> chunk, ImmutableDictionary<int, ImmutableArray<AauExtraHair>> edits)
    {
        var metadata = chunk.IsEmpty ? NewMetadata() : chunk[TagPrefixBytes..^TagBytes];
        var parsed = new AauCardMetadata { _extraHairEdits = edits, _extraHairBlocks = [] };
        parsed.ReadMetadata(metadata);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        int copied = 0;
        foreach (var block in parsed._extraHairBlocks)
        {
            writer.Write(metadata.Span[copied..block.Start]);
            copied = block.End;
        }

        writer.Write(metadata.Span[copied..parsed._parsedEnd]);
        for (byte part = 0; part < ExtendedHairSlots.Count; part++)
        {
            if (!edits.TryGetValue(part, out var layers) || layers.IsEmpty)
                continue;
            if (layers.Length > MaximumRows)
                throw new InvalidDataException("Too many extra hair layers on this card.");

            writer.Write((uint)MetadataTag.HrA0 + part);
            writer.Write(layers.Length);
            foreach (var layer in layers)
            {
                writer.Write(part);
                // DEVIATION: AAU stores one byte; Reborn saves larger piece IDs in arAp. Reason: AAU still receives a usable native slot.
                writer.Write(layer.Slot > byte.MaxValue ? layer.NativeFallback : checked((byte)layer.Slot));
                writer.Write(layer.Flip);
                writer.Write(layer.Adjustment);
            }
        }
        writer.Write(metadata.Span[parsed._parsedEnd..]);

        return CreateMetadataChunk(stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }
}
