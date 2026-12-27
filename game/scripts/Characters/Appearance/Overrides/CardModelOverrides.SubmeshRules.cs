using AAReborn.Formats.AA2U.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters;

namespace AAReborn.Characters.Appearance.Overrides;

internal sealed partial class CardModelOverrides
{
    internal void ApplySubmeshRules(XxModel model)
    {
        if (_metadata.OutlineColor is null && _metadata.SubmeshOutlines.Count == 0 && _metadata.SubmeshShadows.Count == 0)
            return;

        string stem = Path.GetFileNameWithoutExtension(model.Name);
        IReadOnlyList<AauCardMetadata.SubmeshOutlineRule> outlines = _metadata.SubmeshOutlines;
        IReadOnlyList<AauCardMetadata.SubmeshShadowRule> shadows = _metadata.SubmeshShadows;

        if (outlines.Count > 0)
            outlines = outlines.Where(rule => MatchesModel(rule.Selector)).ToArray();

        if (shadows.Count > 0)
            shadows = shadows.Where(rule => MatchesModel(rule.Selector)).ToArray();

        if (_metadata.OutlineColor is null && outlines.Count == 0 && shadows.Count == 0)
            return;

        foreach (XxFrame frame in CharacterModel.Frames(model.Root))
        {
            for (var i = 0; i < frame.Surfaces.Length; i++)
            {
                XxSurface surface = frame.Surfaces[i];

                if (surface.MaterialIndex < 0)
                    continue;

                XxMaterial material = model.Materials[surface.MaterialIndex];
                string materialName = material.Name;

                if (surface.Outline is { } original)
                {
                    XxOutline outline = _metadata.OutlineColor is { } color
                        ? original with
                        {
                            Color = color,
                            Rate = AauCardMetadata.OutlineRateScale
                        }
                        : original;

                    foreach (AauCardMetadata.SubmeshOutlineRule rule in outlines)
                    {
                        if (!Matches(rule.Selector, frame.Name, materialName))
                            continue;

                        outline = original with
                        {
                            Color = rule.Color,
                            Rate = rule.Rate
                        };
                    }

                    if (outline != original)
                        surface = surface with
                        {
                            Outline = outline
                        };
                }

                foreach (AauCardMetadata.SubmeshShadowRule rule in shadows)
                {
                    if (!Matches(rule.Selector, frame.Name, materialName))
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

        bool MatchesModel(AauCardMetadata.SubmeshSelector selector) => selector.Model.Length == 0 || selector.Model == stem || selector.Model == model.Name;

        bool Matches(AauCardMetadata.SubmeshSelector selector, string frame, string material) =>
            // DEVIATION: original AAU compares model stems; now also accept full filenames. Reason: existing Reborn rules can use the .xx extension.
            selector.Matches(selector.Model == model.Name ? model.Name : stem, frame, material);
    }
}