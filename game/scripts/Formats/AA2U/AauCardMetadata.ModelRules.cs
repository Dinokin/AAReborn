using System.Buffers.Binary;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Cards;
using Godot;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private static readonly MetadataTag[] ModelRuleTags = [MetadataTag.BnT2, MetadataTag.SMOL, MetadataTag.SMSH];
    private Dictionary<MetadataTag, ModelRuleBlock>? _modelRuleBlocks;

    private ModelRuleBlock? BeginModelRules(MetadataTag tag, BinaryReader reader, int count)
    {
        if (_modelRuleBlocks is null || SkipAppearance)
            return null;

        return _modelRuleBlocks[tag] = new ModelRuleBlock((int)reader.BaseStream.Position - sizeof(int), count);
    }

    internal static IReadOnlyList<AauModelRule> ReadModelRules(byte[] card)
    {
        var parsed = new AauCardMetadata
        {
            _modelRuleBlocks = []
        };

        if (card.Length == 0 || ReadCard(card, RosterCard.PreviewLength(card), AssetLoadingMode.Skip, parsed) is null)
            return [];

        var rules = new List<AauModelRule>();

        foreach (MetadataTag tag in ModelRuleTags)
        {
            if (parsed._modelRuleBlocks.TryGetValue(tag, out ModelRuleBlock? block))
                foreach (ModelRuleRow row in block.Rows)
                    rules.Add(row.Rule);
        }

        return rules;
    }

    internal static ModelRuleEdit EditModelRule(byte[] card, int index, AauModelRule? rule)
    {
        int preview = RosterCard.PreviewLength(card);
        ReadOnlyMemory<byte> chunk = RosterCard.AauChunkMemory(card, preview);
        ReadOnlyMemory<byte> metadata = chunk.IsEmpty ? NewMetadata() : chunk[TagPrefixBytes..^TagBytes];

        var parsed = new AauCardMetadata
        {
            _modelRuleBlocks = []
        };

        parsed.ReadMetadata(metadata);
        MetadataTag ruleTag = rule is null ? default : ModelRuleTag(rule.Kind);
        var total = 0;
        int selection = -1;
        ModelRuleBlock? selectedBlock = null;
        ModelRuleRow? selectedRow = null;

        foreach (MetadataTag tag in ModelRuleTags)
        {
            parsed._modelRuleBlocks.TryGetValue(tag, out ModelRuleBlock? block);
            int end = total + (block?.Rows.Count ?? 0);

            if (index >= total && index < end)
            {
                if (rule is not null && ruleTag != tag)
                    throw new InvalidDataException("The rule belongs to a different AA2U rule list.");

                selectedRow = block!.Rows[index - total];
                selectedBlock = block;
                selection = index;
            }
            else if (index == -1 && ruleTag == tag)
            {
                selectedBlock = block;
                selection = end;
            }

            total = end;
        }

        if (selection < 0)
            throw new ArgumentOutOfRangeException(nameof(index));

        if (selectedRow?.Rule == rule)
            return new ModelRuleEdit(card, selection);

        int start = selectedRow?.Bytes.Start ?? selectedBlock?.End ?? parsed._parsedEnd;
        using var stream = new MemoryStream(metadata.Length);
        using var writer = new BinaryWriter(stream);
        writer.Write(metadata.Span[..start]);

        if (selectedBlock is null)
        {
            writer.Write((uint)ruleTag);
            writer.Write(1);
        }

        if (rule is not null)
        {
            ReadOnlySpan<byte> original = selectedRow is null ? default : metadata.Span[selectedRow.Bytes.Start..selectedRow.Bytes.End];
            WriteModelRule(writer, rule, selectedRow, original);
        }

        writer.Write(metadata.Span[(selectedRow?.Bytes.End ?? start)..]);

        if (selectedBlock is not null && (selectedRow is null || rule is null))
        {
            stream.Position = selectedBlock.CountOffset;
            writer.Write(selectedBlock.Count + (rule is null ? -1 : 1));
        }

        byte[] edited = ReplaceMetadata(card, preview, stream.GetBuffer().AsSpan(0, (int)stream.Length));

        return new ModelRuleEdit(edited, rule is null ? Math.Min(index, total - 2) : selection);
    }

    private static MetadataTag ModelRuleTag(AauModelRuleKind kind)
    {
        return kind switch
        {
            AauModelRuleKind.Frame or AauModelRuleKind.Bone => MetadataTag.BnT2,
            AauModelRuleKind.Outline => MetadataTag.SMOL,
            AauModelRuleKind.Shadow => MetadataTag.SMSH,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    internal static PairedTransformEdit EditPairedModelTransform(byte[] card, int index, AauSrt transform, string counterpart)
    {
        int preview = RosterCard.PreviewLength(card);
        ReadOnlyMemory<byte> metadata = RosterCard.AauChunkMemory(card, preview)[TagPrefixBytes..^TagBytes];

        var parsed = new AauCardMetadata
        {
            _modelRuleBlocks = []
        };

        parsed.ReadMetadata(metadata);
        ModelRuleBlock block = parsed._modelRuleBlocks[MetadataTag.BnT2];
        ModelRuleRow source = block.Rows[index];

        if (source.Rule.Transform == transform)
            return new PairedTransformEdit(card, null);

        var occurrence = 0;

        for (var preceding = 0; preceding < index; preceding++)
        {
            if (Matches(block.Rows[preceding].Rule, source.Rule.Frame))
                occurrence++;
        }

        ModelRuleRow? opposite = null;

        int counterpartIndex = block.Rows.Count;

        for (var rowIndex = 0; rowIndex < block.Rows.Count; rowIndex++)
        {
            ModelRuleRow row = block.Rows[rowIndex];

            if (!Matches(row.Rule, counterpart))
                continue;

            counterpartIndex = rowIndex;
            opposite = row;

            if (occurrence-- == 0)
                break;
        }

        AauSrt mirrored = (opposite?.Rule.Transform ?? default).ApplyMirroredChange(source.Rule.Transform, transform);
        int addedBytes = opposite is null ? 3 * sizeof(int) + (source.Rule.Model.Length + counterpart.Length) * sizeof(char) + BoneTransformBytes : 0;
        using var stream = new MemoryStream(metadata.Length + addedBytes);
        using var writer = new BinaryWriter(stream);
        writer.Write(metadata.Span[..block.End]);

        AauModelRule mirroredRule = (opposite?.Rule ?? source.Rule) with
        {
            Frame = counterpart,
            Transform = mirrored
        };

        if (opposite is null)
            WriteModelRule(writer, mirroredRule, null, default);

        writer.Write(metadata.Span[block.End..]);

        if (opposite is null)
        {
            stream.Position = block.CountOffset;
            writer.Write(block.Count + 1);
        }
        else
        {
            stream.Position = opposite.Bytes.End - BoneTransformBytes;
            WriteTransform(writer, mirrored);
        }

        stream.Position = source.Bytes.End - BoneTransformBytes;
        WriteTransform(writer, transform);

        byte[] edited = ReplaceMetadata(card, preview, stream.GetBuffer().AsSpan(0, (int)stream.Length));

        return new PairedTransformEdit(edited, new CounterpartChange(counterpartIndex, mirroredRule, opposite is null));

        bool Matches(AauModelRule rule, string frame) => rule.Kind == source.Rule.Kind && rule.Model == source.Rule.Model && rule.Frame == frame;
    }

    private static void WriteModelRule(BinaryWriter writer, AauModelRule rule, ModelRuleRow? previous, ReadOnlySpan<byte> original)
    {
        MetadataTag tag = ModelRuleTag(rule.Kind);

        if (tag == MetadataTag.BnT2)
        {
            AauTransformTarget flags = original.IsEmpty ? 0 : (AauTransformTarget)BinaryPrimitives.ReadInt32LittleEndian(original);
            flags &= ~(AauTransformTarget.Frame | AauTransformTarget.Bone);

            flags |= rule.Kind switch
            {
                AauModelRuleKind.Frame => AauTransformTarget.Frame,
                AauModelRuleKind.Bone => AauTransformTarget.Bone,
                _ => throw new ArgumentOutOfRangeException(nameof(rule))
            };

            writer.Write((int)flags);

            if (!original.IsEmpty)
                original = original[sizeof(int)..];
        }

        WriteRuleName(writer, rule.Model, previous?.Rule.Model, ref original);
        WriteRuleName(writer, rule.Frame, previous?.Rule.Frame, ref original);

        if (tag == MetadataTag.BnT2)
        {
            WriteTransform(writer, rule.Transform);

            return;
        }

        WriteRuleName(writer, rule.Material, previous?.Rule.Material, ref original);
        int extraWords = previous?.ExtraWords ?? 0;
        bool shadow = tag == MetadataTag.SMSH;
        int words = OutlineWordCount;

        if (shadow)
        {
            if (rule.Displacement.HasValue)
                words++;

            if (rule.Blur.HasValue)
            {
                if (!rule.Displacement.HasValue)
                    throw new InvalidDataException("A shadow blur requires a displacement.");

                words++;
            }

            if (extraWords != 0 && words < ShadowBlurWordCount)
                throw new InvalidDataException("Keep both shadow fields to retain this rule's additional AA2U settings.");
        }

        writer.Write(words + extraWords);

        if (!original.IsEmpty)
            original = original[sizeof(int)..];

        WriteRuleColor(writer, rule.Color.R, previous?.Rule.Color.R, ref original);
        WriteRuleColor(writer, rule.Color.G, previous?.Rule.Color.G, ref original);
        WriteRuleColor(writer, rule.Color.B, previous?.Rule.Color.B, ref original);
        writer.Write(shadow ? rule.Color.A : rule.Thickness);

        if (shadow && rule.Displacement is { } displacement)
            writer.Write(displacement);

        if (shadow && rule.Blur is { } blur)
            writer.Write(blur);

        if (extraWords > 0)
            writer.Write(original[^(extraWords * sizeof(uint))..]);
    }

    private static void WriteRuleName(BinaryWriter writer, string name, string? previous, ref ReadOnlySpan<byte> original)
    {
        int length = original.IsEmpty ? 0 : sizeof(int) + BinaryPrimitives.ReadInt32LittleEndian(original) * sizeof(char);

        if (name == previous)
            writer.Write(original[..length]);
        else
            WriteAauText(writer, name);

        original = original[length..];
    }

    private static void WriteRuleColor(BinaryWriter writer, float channel, float? previous, ref ReadOnlySpan<byte> original)
    {
        if (channel == previous)
            writer.Write(original[..sizeof(uint)]);
        else
            writer.Write((uint)Mathf.RoundToInt(Math.Clamp(channel, 0, 1) * byte.MaxValue));

        if (!original.IsEmpty)
            original = original[sizeof(uint)..];
    }

    private static void WriteTransformVector(BinaryWriter writer, Vector3 vector)
    {
        writer.Write(vector.X);
        writer.Write(vector.Y);
        writer.Write(vector.Z);
    }

    private static void WriteTransform(BinaryWriter writer, AauSrt transform)
    {
        WriteTransformVector(writer, transform.Scale);
        WriteTransformVector(writer, transform.Rotation);
        WriteTransformVector(writer, transform.Translation);
    }

    internal readonly record struct CounterpartChange(int Index, AauModelRule Rule, bool Inserted);
    internal readonly record struct PairedTransformEdit(byte[] Card, CounterpartChange? Counterpart);

    private sealed record ModelRuleRow(AauModelRule Rule, TagRange Bytes, int ExtraWords = 0);
    internal readonly record struct ModelRuleEdit(byte[] Card, int Index);

    private sealed class ModelRuleBlock(int countOffset, int count)
    {
        internal int CountOffset { get; } = countOffset;
        internal int Count { get; } = count;
        internal int End { get; set; }
        internal List<ModelRuleRow> Rows { get; } = new(count);

        internal void AddSubmesh(AauModelRule rule, int start, BinaryReader reader, int extraWords)
        {
            int end = (int)reader.BaseStream.Position + extraWords * sizeof(uint);
            Rows.Add(new ModelRuleRow(rule, new TagRange(start, end), extraWords));
        }
    }
}