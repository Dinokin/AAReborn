using Godot;

internal sealed partial class CardModelOverrides
{
    private const int OutlineWordCount = 4;
    private const int ShadowFacingWordCount = 5;
    private const int ShadowBlurWordCount = 6;

    private readonly record struct SubmeshSelector(string Model, string Frame, string Material)
    {
        public bool Matches(string model, string frame, string material)
        {
            return (Model.Length == 0 || Model == model) &&
                (Frame.Length == 0 || Frame == frame) &&
                (Material.Length == 0 || Material == material);
        }
    }

    private readonly record struct SubmeshOutlineRule(SubmeshSelector Selector, Color Color, float Rate);
    private readonly record struct SubmeshShadowRule(SubmeshSelector Selector, Color Color, float? Facing, float? Blur);

    private readonly List<SubmeshOutlineRule> _submeshOutlines = [];
    private readonly List<SubmeshShadowRule> _submeshShadows = [];

    private void ReadSubmeshRules(BinaryReader reader, bool selectedStyle, bool shadow)
    {
        if (selectedStyle)
        {
            if (shadow)
                _submeshShadows.Clear();
            else
                _submeshOutlines.Clear();
        }

        foreach (int _ in Rows(reader))
        {
            string model = ReadText(reader);
            string frame = ReadText(reader);
            string material = ReadText(reader);
            int words = ReadCount(reader);
            if (!selectedStyle || words < OutlineWordCount)
            {
                int payloadBytes = words * sizeof(uint);
                Skip(reader, payloadBytes);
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
                    var color = new Color(
                        red,
                        green,
                        blue,
                        alphaOrThickness);
                    var rule = new SubmeshShadowRule(
                        selector,
                        color,
                        facing,
                        blur);
                    _submeshShadows.Add(rule);
                }
            }
            else if (float.IsFinite(alphaOrThickness))
            {
                var color = new Color(red, green, blue);
                float rate = alphaOrThickness * OutlineRateScale;
                var rule = new SubmeshOutlineRule(selector, color, rate);
                _submeshOutlines.Add(rule);
            }

            int remainingBytes = (words - usedWords) * sizeof(uint);
            Skip(reader, remainingBytes);
        }
    }

    internal XxModel ApplySubmeshRules(XxModel model)
    {
        if (_outlines.Count == 0 && _submeshOutlines.Count == 0 && _submeshShadows.Count == 0)
            return model;

        foreach (var frame in CharacterModel.Frames(model.Root))
        {
            for (int i = 0; i < frame.Surfaces.Length; i++)
            {
                var surface = frame.Surfaces[i];
                if (surface.MaterialIndex < 0)
                    continue;

                var material = model.Materials[surface.MaterialIndex];
                string materialName = material.Name;
                if (surface.Outline is { } original)
                {
                    var outline = Outline(
                        model.Name,
                        frame.Name,
                        materialName,
                        original);
                    foreach (var rule in _submeshOutlines)
                    {
                        if (!rule.Selector.Matches(model.Name, frame.Name, materialName))
                            continue;

                        outline = original with
                        {
                            Color = rule.Color,
                            Rate = rule.Rate
                        };
                    }

                    if (outline != original)
                    {
                        surface = surface with
                        {
                            Outline = outline
                        };
                    }
                }

                foreach (var rule in _submeshShadows)
                {
                    if (!rule.Selector.Matches(model.Name, frame.Name, materialName))
                        continue;

                    surface = surface with
                    {
                        ShadowColor = rule.Color,
                        ShadowFacing = rule.Facing ?? surface.ShadowFacing,
                        ShadowBlur = rule.Blur ?? surface.ShadowBlur,
                        HasShadowOverride = true
                    };
                }

                frame.Surfaces[i] = surface;
            }
        }

        return model;
    }
}
