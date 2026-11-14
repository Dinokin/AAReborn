internal sealed record CampusThreeCharacterEncounter(
    int InitiatorSeat,
    int RecipientSeat,
    int ThirdSeat,
    int Room,
    int Action = (int)CampusAction.JoinThreeCharacterEncounter);

internal sealed partial class CampusSocialState
{
    private const int ThreeCharacterParticipantCount = 3;
    private const int ThreeCharacterCompatibilityGain = 700;
    private const int ThreeCharacterOutsideCompatibilityLoss = 350;
    private const int ThreeCharacterMaximumCompatibility = 999;
    private const int ThreeCharacterEncounterCountOffset = 0x204;
    private const int ThreeCharacterPairCountOffset = 0x2d0;
    private const int ThreeCharacterDailyPairCountOffset = 0x334;
    private const int ThreeCharacterMalePairCountOffset = 0x398;
    private const int ThreeCharacterClimaxCountOffset = 0x4c4;
    private const int ThreeCharacterSharedClimaxCountOffset = 0x528;
    private const int ThreeCharacterFinishCountOffset = 0x58c;
    private const int ThreeCharacterInternalCountOffset = 0x5f0;
    private const int ThreeCharacterCompatibilityEvent = 47;
    private const int ThreeCharacterEncounterEvent = 74;
    private const int ThreeCharacterLastPartnerIndex = 2;
    private const int ThreeCharacterPairClimaxes = 2;

    internal bool CompleteThreeCharacterEncounter(CampusThreeCharacterEncounter request)
    {
        if (!_actors.TryGetValue(request.InitiatorSeat, out var initiator) ||
            !_actors.TryGetValue(request.RecipientSeat, out var recipient) ||
            !_actors.TryGetValue(request.ThirdSeat, out var third))
        {
            return false;
        }

        Actor[] participants = [initiator, recipient, third];
        for (int index = 0; index < ThreeCharacterParticipantCount; index++)
        {
            var owner = participants[index];
            int nextIndex = (index + 1) % ThreeCharacterParticipantCount;
            var next = participants[nextIndex];
            owner.Status.IncrementEncounterWord(ThreeCharacterEncounterCountOffset, 1, capped: false);
            owner.Status.SetEncounterPartner(ThreeCharacterLastPartnerIndex, next.EncounterName);
            for (int partnerOffset = 1; partnerOffset < ThreeCharacterParticipantCount; partnerOffset++)
            {
                int partnerIndex = (index + partnerOffset) % ThreeCharacterParticipantCount;
                var partner = participants[partnerIndex];
                CompleteThreeCharacterPair(owner, partner);
            }

            foreach (var outsider in _actors.Values)
            {
                if (participants.Contains(outsider) || outsider.HasLover(owner.Seat))
                {
                    continue;
                }

                int previous = outsider.CompatibilityWith(owner.Seat);
                int minimum = previous > 0 ? 1 : 0;
                int reduced = previous - ThreeCharacterOutsideCompatibilityLoss;
                int compatibility = Math.Clamp(reduced, minimum, ThreeCharacterMaximumCompatibility);
                outsider.SetCompatibility(owner.Seat, compatibility);
                owner.SetCompatibility(outsider.Seat, compatibility);
            }
        }

        return true;
    }

    private static void CompleteThreeCharacterPair(Actor owner, Actor partner)
    {
        int pairOffset = partner.Seat * sizeof(int);
        int pairCountOffset = ThreeCharacterPairCountOffset + pairOffset;
        int dailyPairCountOffset = ThreeCharacterDailyPairCountOffset + pairOffset;
        owner.Status.IncrementEncounterWord(pairCountOffset, 1);
        owner.Status.IncrementEncounterWord(dailyPairCountOffset, 1);
        if (owner.Gender == 0 || partner.Gender == 0)
        {
            int malePairCountOffset = ThreeCharacterMalePairCountOffset + pairOffset;
            int internalCountOffset = ThreeCharacterInternalCountOffset + pairOffset;
            int finishCountOffset = ThreeCharacterFinishCountOffset + pairOffset;
            owner.Status.IncrementEncounterWord(malePairCountOffset, 1);
            owner.Status.IncrementEncounterWord(internalCountOffset, 1);
            owner.Status.IncrementEncounterWord(finishCountOffset, 1);
        }

        int climaxCountOffset = ThreeCharacterClimaxCountOffset + pairOffset;
        int sharedClimaxCountOffset = ThreeCharacterSharedClimaxCountOffset + pairOffset;
        owner.Status.IncrementEncounterWord(climaxCountOffset, ThreeCharacterPairClimaxes);
        owner.Status.IncrementEncounterWord(sharedClimaxCountOffset, 1);
        owner.RecordEvent(ThreeCharacterEncounterEvent, 0, partner.Seat);
        int previous = owner.CompatibilityWith(partner.Seat);
        int minimum = previous > 0 ? 1 : 0;
        int increased = previous + ThreeCharacterCompatibilityGain;
        int compatibility = Math.Clamp(increased, minimum, ThreeCharacterMaximumCompatibility);
        owner.SetCompatibility(partner.Seat, compatibility);
        bool crossedThreshold = false;
        foreach (int threshold in EncounterCompatibilityThresholds)
        {
            if (previous < threshold && compatibility >= threshold)
            {
                crossedThreshold = true;
                break;
            }
        }

        int runtimeValue = crossedThreshold ? 1 : 0;
        owner.Status.RecordRuntimeEvent(
            ThreeCharacterCompatibilityEvent,
            ThreeCharacterCompatibilityGain,
            runtimeValue,
            owner.Seat,
            partner.Seat);
    }
}
