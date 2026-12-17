using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;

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
                    if (!AreOppositeNames(source, name))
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

    internal static bool AreOppositeNames(ReadOnlySpan<char> first, ReadOnlySpan<char> second)
    {
        int side = first.CommonPrefixLength(second);

        if (side == Math.Min(first.Length, second.Length))
            return false;

        ReadOnlySpan<char> left = first[side..];
        ReadOnlySpan<char> right = second[side..];

        if (left[0] is 'R' or 'r')
        {
            right = first[side..];
            left = second[side..];
        }

        if (left.Length == right.Length)
        {
            bool initials = (left[0], right[0]) switch
            {
                ('L', 'R') => true,
                ('l', 'r') => (side == 0 || !char.IsLetter(first[side - 1])) && (left.Length == 1 || !char.IsLetter(left[1])),
                _ => false
            };

            return initials && left[1..].SequenceEqual(right[1..]);
        }

        return left.StartsWith("Left", StringComparison.OrdinalIgnoreCase) && right.StartsWith("Right", StringComparison.OrdinalIgnoreCase) && left["Left".Length..].SequenceEqual(right["Right".Length..]);
    }
}