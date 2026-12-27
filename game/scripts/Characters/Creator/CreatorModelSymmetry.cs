using AAReborn.Characters.Appearance;
using AAReborn.Rendering.Characters.HighDetail;

namespace AAReborn.Characters.Creator;

internal static class CreatorModelSymmetry
{
    internal static string? FindCounterpart(AauModelRule rule, IReadOnlyList<CreatorModelTargets> models)
    {
        if (rule.Kind is not (AauModelRuleKind.Frame or AauModelRuleKind.Bone) || rule.Frame.Length == 0)
            return null;

        string? opposite = FindUnique(rule.Frame);

        return opposite is not null && FindUnique(opposite) == rule.Frame ? opposite : null;

        string? FindUnique(string source)
        {
            string? matched = null;

            foreach (CreatorModelTargets model in models)
            {
                if (rule.Model.Length != 0 && model.Model != rule.Model)
                    continue;

                string[] names = rule.Kind == AauModelRuleKind.Frame ? model.Frames : model.Bones;

                if (Array.IndexOf(names, source) < 0)
                    continue;

                string? inModel = null;

                foreach (string name in names)
                {
                    if (!ModelFrameNames.AreOppositeNames(source, name))
                        continue;

                    if (inModel is not null)
                        return null;

                    inModel = name;
                }

                if (inModel is null || (matched is not null && inModel != matched))
                    return null;

                matched = inModel;
            }

            return matched;
        }
    }
}