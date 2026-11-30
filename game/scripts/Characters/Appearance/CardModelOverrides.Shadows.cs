using AAReborn.Characters.Rendering;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.AA2U;

namespace AAReborn.Characters.Appearance;

internal sealed partial class CardModelOverrides
{
    internal void ApplySubmeshRules(XxModel model)
    {
        if (_metadata.OutlineColor is null && _metadata.SubmeshOutlines.Count == 0 && _metadata.SubmeshShadows.Count == 0)
            return;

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
                    var outline = _metadata.OutlineColor is { } color ? original with { Color = color, Rate = AauCardMetadata.OutlineRateScale } : original;
                    foreach (var rule in _metadata.SubmeshOutlines)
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

                foreach (var rule in _metadata.SubmeshShadows)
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
    }
}
