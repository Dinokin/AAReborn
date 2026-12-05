using Godot;
using AAReborn.Characters.Appearance;

namespace AAReborn.Formats.AA2U;

internal sealed partial class AauCardMetadata
{
    private const int OutlineWordCount = 4;
    private const int ShadowFacingWordCount = 5;
    private const int ShadowBlurWordCount = 6;

    internal readonly record struct SubmeshSelector(string Model, string Frame, string Material)
    {
        public bool Matches(string model, string frame, string material)
        {
            return (Model.Length == 0 || Model == model) && (Frame.Length == 0 || Frame == frame) && (Material.Length == 0 || Material == material);
        }
    }

    internal readonly record struct SubmeshOutlineRule(SubmeshSelector Selector, Color Color, float Rate);

    internal readonly record struct SubmeshShadowRule(SubmeshSelector Selector, Color Color, float? Facing, float? Blur);

    private readonly List<SubmeshOutlineRule> _submeshOutlines = [];
    private readonly List<SubmeshShadowRule> _submeshShadows = [];

    private void ReadSubmeshRules(BinaryReader reader, bool shadow)
    {
        if (!SkipAppearance)
        {
            if (shadow)
                _submeshShadows.Clear();
            else
                _submeshOutlines.Clear();
        }

        int count = ReadCount(reader);
        var block = BeginModelRules(shadow ? MetadataTag.SMSH : MetadataTag.SMOL, reader, count);
        for (int remaining = count; remaining > 0; remaining--)
        {
            int start = block is null ? 0 : (int)reader.BaseStream.Position;
            var model = ReadAppearanceText(reader);
            var frame = ReadAppearanceText(reader);
            var material = ReadAppearanceText(reader);
            var words = ReadCount(reader);
            if (SkipAppearance || words < OutlineWordCount)
            {
                var payloadBytes = words * sizeof(uint);
                Skip(reader, payloadBytes);
                continue;
            }

            var red = reader.ReadUInt32() / (float)byte.MaxValue;
            var green = reader.ReadUInt32() / (float)byte.MaxValue;
            var blue = reader.ReadUInt32() / (float)byte.MaxValue;
            var alphaOrThickness = reader.ReadSingle();
            var selector = new SubmeshSelector(model, frame, material);
            var usedWords = OutlineWordCount;
            if (shadow)
            {
                float? facing = words >= ShadowFacingWordCount ? reader.ReadSingle() : null;
                float? blur = words >= ShadowBlurWordCount ? reader.ReadSingle() : null;
                usedWords = Math.Min(words, ShadowBlurWordCount);
                if (float.IsFinite(alphaOrThickness) && (facing is null || float.IsFinite(facing.Value)) && (blur is null || float.IsFinite(blur.Value)))
                {
                    var color = new Color(red, green, blue, alphaOrThickness);
                    var rule = new SubmeshShadowRule(selector, color, facing, blur);
                    _submeshShadows.Add(rule);
                    block?.AddSubmesh(new(AauModelRuleKind.Shadow, model, frame, material) { Color = color, Displacement = facing, Blur = blur }, start, reader, words - usedWords);
                }
            }
            else if (float.IsFinite(alphaOrThickness))
            {
                var color = new Color(red, green, blue);
                var rate = alphaOrThickness * OutlineRateScale;
                var rule = new SubmeshOutlineRule(selector, color, rate);
                _submeshOutlines.Add(rule);
                block?.AddSubmesh(new(AauModelRuleKind.Outline, model, frame, material) { Color = color, Thickness = alphaOrThickness }, start, reader, words - usedWords);
            }

            var remainingBytes = (words - usedWords) * sizeof(uint);
            Skip(reader, remainingBytes);
        }
        if (block is not null)
            block.End = (int)reader.BaseStream.Position;
    }
}
