using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Audio.Encounter;
using AAReborn.Content.Original;
using AAReborn.Gameplay.AI;

namespace AAReborn.Characters.Rendering.HighDetail;

internal enum EncounterEyeCondition
{
    Neutral = 0,
    Pain = 1,
    Embarrassed = 2,
    Aroused = 3,
    PartnerReceiving = 4,
    Receiving = 5,
    PreferredExpression = 6
}

internal sealed class EncounterEyeOpenness
{
    internal const int Maximum = 9;
    private const int ConditionsPerRatio = 24;
    private readonly OriginalEncounterEyes _catalog = new();

    internal int? IntroLimit(int motionSlot, bool primary)
    {
        return _catalog.Intro.TryGetValue(motionSlot, out var eyes) ? eyes.ForRole(primary) : null;
    }

    internal int? SelectLimit(string motion, EncounterEyeTiming timing, bool primary, EncounterEyeCondition condition)
    {
        if (!_catalog.Positions.TryGetValue(new(motion, timing), out var choices))
            return null;

        int ratioRow = choices.ForRole(primary) * ConditionsPerRatio + (int)condition;
        if ((uint)ratioRow >= (uint)_catalog.Weights.Length)
            return null;

        // 0x4901D0 draws over positive weights and 0x490150 subtracts the selected closure from nine.
        var weights = _catalog.Weights[ratioRow];
        int total = weights.Sum(weight => Math.Max(weight, 0));
        if (total == 0)
            return Maximum;

        int draw = CampusRandom.DrawPresentation() % total;
        for (int closure = 0; closure < weights.Length; closure++)
        {
            draw -= Math.Max(weights[closure], 0);
            if (draw < 0)
                return Maximum - closure;
        }

        return Maximum;
    }

}
