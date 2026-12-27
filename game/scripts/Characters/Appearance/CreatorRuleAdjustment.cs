using AAReborn.Rendering.Characters.Shared;

namespace AAReborn.Characters.Appearance;

internal sealed record CreatorRuleAdjustment(AauSrt Baseline, AauSrt Factors, AauSliderTransform? ModelBinding, AauSliderTransform? FigureBinding)
{
    internal required AauModelRuleKind Kind { get; init; }
    internal required string ScopedModel { get; init; }
}