using AAReborn.Characters.Appearance;
using Godot;

namespace AAReborn.Formats.AA2U.Cards;

internal sealed partial class AauCardMetadata
{
    private const int MinimumSubmeshRuleBytes = 3 * TextLengthBytes + sizeof(int);
    private const int OutlineWordCount = 4;
    private const int ShadowFacingWordCount = 5;
    private const int ShadowBlurWordCount = 6;
    internal const float OutlineRateScale = 0.5f;

    private readonly List<SubmeshOutlineRule> _submeshOutlines = [];
    private readonly List<SubmeshShadowRule> _submeshShadows = [];

    internal Color? OutlineColor { get; private set; }
    internal IReadOnlyList<SubmeshOutlineRule> SubmeshOutlines => _submeshOutlines;
    internal IReadOnlyList<SubmeshShadowRule> SubmeshShadows => _submeshShadows;

    private void ReadSubmeshRules(BinaryReader reader, bool shadow)
    {
        if (!SkipAppearance)
        {
            if (shadow)
                _submeshShadows.Clear();
            else
                _submeshOutlines.Clear();
        }

        int count = ReadCount(reader, MinimumSubmeshRuleBytes);
        ModelRuleBlock? block = BeginModelRules(shadow ? MetadataTag.SMSH : MetadataTag.SMOL, reader, count);

        for (int remaining = count; remaining > 0; remaining--)
        {
            int start = block is null ? 0 : (int)reader.BaseStream.Position;
            string model = ReadAppearanceText(reader);
            string frame = ReadAppearanceText(reader);
            string material = ReadAppearanceText(reader);
            int words = ReadCount(reader, sizeof(uint));

            if (SkipAppearance || words < OutlineWordCount)
            {
                int payloadBytes = words * sizeof(uint);
                BinaryFormat.Skip(reader, payloadBytes);

                continue;
            }

            float red = reader.ReadUInt32() / (float)byte.MaxValue;
            float green = reader.ReadUInt32() / (float)byte.MaxValue;
            float blue = reader.ReadUInt32() / (float)byte.MaxValue;
            float alphaOrThickness = reader.ReadSingle();
            var selector = new SubmeshSelector(model, frame, material);
            int usedWords = OutlineWordCount;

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

                    block?.AddSubmesh(new AauModelRule(AauModelRuleKind.Shadow, model, frame, material)
                    {
                        Color = color,
                        Displacement = facing,
                        Blur = blur
                    }, start, reader, words - usedWords);
                }
            }
            else if (float.IsFinite(alphaOrThickness))
            {
                var color = new Color(red, green, blue);
                float rate = alphaOrThickness * OutlineRateScale;
                var rule = new SubmeshOutlineRule(selector, color, rate);
                _submeshOutlines.Add(rule);

                block?.AddSubmesh(new AauModelRule(AauModelRuleKind.Outline, model, frame, material)
                {
                    Color = color,
                    Thickness = alphaOrThickness
                }, start, reader, words - usedWords);
            }

            int remainingBytes = (words - usedWords) * sizeof(uint);
            BinaryFormat.Skip(reader, remainingBytes);
        }

        if (block is not null)
            block.End = (int)reader.BaseStream.Position;
    }

    private void ReadOutlineColor(BinaryReader reader)
    {
        uint outline = reader.ReadUInt32();

        if (SkipAppearance)
            return;

        float outlineRed = (byte)outline / (float)byte.MaxValue;
        float outlineGreen = (byte)(outline >> 8) / (float)byte.MaxValue;
        float outlineBlue = (byte)(outline >> 16) / (float)byte.MaxValue;
        OutlineColor = new Color(outlineRed, outlineGreen, outlineBlue);
    }

    internal readonly record struct SubmeshSelector(string Model, string Frame, string Material)
    {
        public bool Matches(string model, string frame, string material) => (Model.Length == 0 || Model == model) && (Frame.Length == 0 || Frame == frame) && (Material.Length == 0 || Material == material);
    }

    internal readonly record struct SubmeshOutlineRule(SubmeshSelector Selector, Color Color, float Rate);

    internal readonly record struct SubmeshShadowRule(SubmeshSelector Selector, Color Color, float? Facing, float? Blur);
}