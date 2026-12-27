using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;

namespace AAReborn.Rendering.Characters.HighDetail;

public partial class CharacterPreview
{
    private CardModelOverrides? _ruleOverrides;
    private IReadOnlyList<CreatorModelTargets> _ruleTargets = [];

    internal IReadOnlyList<CreatorModelTargets> ModelRuleTargets() => _ruleTargets;

    internal CreatorRuleTarget? ResolveRuleTarget(AauModelRule rule, List<CreatorRuleTarget>? matches = null)
    {
        if (rule.Kind is AauModelRuleKind.Outline or AauModelRuleKind.Shadow || rule.Frame.Length == 0)
            return null;

        foreach (CreatorModelTargets model in _ruleTargets)
        {
            if ((rule.Model.Length == 0 || rule.Model == model.Model) && model.Resolve(rule) is { IsValid: true } target && _ruleOverrides?.PreviewRule(model.Model, rule) is { } adjustment)
            {
                target.Adjustment = adjustment;

                if (matches is null)
                    return target;

                matches.Add(target);
            }
        }

        return matches is { Count: > 0 } ? matches[0] : null;
    }
}