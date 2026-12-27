using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Rendering.Characters.Shared.Face;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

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
    internal const int Maximum = CharacterFaceAnimation.MaximumOpenness;
    private const int ConditionsPerRatio = 24;
    private readonly OriginalEncounterEyes _catalog = new();

    internal int? IntroLimit(int motionSlot, bool primary) => _catalog.Intro.TryGetValue(motionSlot, out OriginalEncounterEyes.EyeChoices eyes) ? eyes.ForRole(primary) : null;

    internal int? SelectLimit(EncounterFaceRole role, EncounterEyeTiming timing, EncounterEyeCondition condition, Random? random = null)
    {
        if (!_catalog.Positions.TryGetValue(new OriginalEncounterEyes.PositionTiming(role.Style.Stem, timing), out OriginalEncounterEyes.EyeChoices choices))
            return null;

        int ratioRow = choices.ForRole(role.Primary) * ConditionsPerRatio + (int)condition;

        if ((uint)ratioRow >= (uint)_catalog.Weights.Length)
            return null;

        // 0x4901D0 draws over positive weights and 0x490150 subtracts the selected closure from nine.
        int[] weights = _catalog.Weights[ratioRow];
        int total = weights.Sum(weight => Math.Max(weight, 0));

        if (total == 0)
            return Maximum;

        int draw = random?.Next(total) ?? CampusRandom.Draw() % total;

        for (var closure = 0; closure < weights.Length; closure++)
        {
            draw -= Math.Max(weights[closure], 0);

            if (draw < 0)
                return Maximum - closure;
        }

        return Maximum;
    }
}