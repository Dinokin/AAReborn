namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    // 44D210 uses the same 588410 / jg2_01_00_14 evaluator as ordinary
    // three-way contests. Its first role is the NPC intervenor, not always PC.
    internal int EncounterInterruptionContestResult(int intervenor, int approached, int originalPartner)
    {
        return ContestResult(intervenor, approached, originalPartner);
    }
}
