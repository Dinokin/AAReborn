using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed record CampusThreeCharacterEncounter(
    int InitiatorSeat,
    int RecipientSeat,
    int ThirdSeat,
    int EncounterRoom,
    int ActionId = (int)CampusAction.JoinThreeCharacterEncounter);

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
            !_actors.TryGetValue(request.ThirdSeat, out var thirdActor))
        {
            return false;
        }

        Actor[] participants = [initiator, recipient, thirdActor];
        for (int participantIndex = 0; participantIndex < ThreeCharacterParticipantCount; participantIndex++)
        {
            var participantActor = participants[participantIndex];
            int nextIndex = (participantIndex + 1) % ThreeCharacterParticipantCount;
            var nextParticipant = participants[nextIndex];
            participantActor.Status.IncrementEncounterWord(ThreeCharacterEncounterCountOffset, 1, capped: false);
            participantActor.Status.SetEncounterPartner(ThreeCharacterLastPartnerIndex, nextParticipant.EncounterName);
            for (int partnerOffset = 1; partnerOffset < ThreeCharacterParticipantCount; partnerOffset++)
            {
                int partnerIndex = (participantIndex + partnerOffset) % ThreeCharacterParticipantCount;
                var partner = participants[partnerIndex];
                CompleteThreeCharacterPair(participantActor, partner);
            }

            foreach (var outsider in _actors.Values)
            {
                if (participants.Contains(outsider) || outsider.HasLover(participantActor.Seat))
                {
                    continue;
                }

                int previousCompatibility = outsider.CompatibilityWith(participantActor.Seat);
                int minimumCompatibility = previousCompatibility > 0 ? 1 : 0;
                int reduced = previousCompatibility - ThreeCharacterOutsideCompatibilityLoss;
                int compatibility = Math.Clamp(reduced, minimumCompatibility, ThreeCharacterMaximumCompatibility);
                outsider.SetCompatibility(participantActor.Seat, compatibility);
                participantActor.SetCompatibility(outsider.Seat, compatibility);
            }
        }

        return true;
    }

    private static void CompleteThreeCharacterPair(Actor ownerActor, Actor partner)
    {
        int pairOffset = partner.Seat * sizeof(int);
        int pairCountOffset = ThreeCharacterPairCountOffset + pairOffset;
        int dailyPairCountOffset = ThreeCharacterDailyPairCountOffset + pairOffset;
        ownerActor.Status.IncrementEncounterWord(pairCountOffset, 1);
        ownerActor.Status.IncrementEncounterWord(dailyPairCountOffset, 1);
        if (ownerActor.Gender == 0 || partner.Gender == 0)
        {
            int malePairCountOffset = ThreeCharacterMalePairCountOffset + pairOffset;
            int internalCountOffset = ThreeCharacterInternalCountOffset + pairOffset;
            int finishCountOffset = ThreeCharacterFinishCountOffset + pairOffset;
            ownerActor.Status.IncrementEncounterWord(malePairCountOffset, 1);
            ownerActor.Status.IncrementEncounterWord(internalCountOffset, 1);
            ownerActor.Status.IncrementEncounterWord(finishCountOffset, 1);
        }

        int climaxCountOffset = ThreeCharacterClimaxCountOffset + pairOffset;
        int sharedClimaxCountOffset = ThreeCharacterSharedClimaxCountOffset + pairOffset;
        ownerActor.Status.IncrementEncounterWord(climaxCountOffset, ThreeCharacterPairClimaxes);
        ownerActor.Status.IncrementEncounterWord(sharedClimaxCountOffset, 1);
        ownerActor.RecordEvent(ThreeCharacterEncounterEvent, 0, partner.Seat);
        int previousCompatibility = ownerActor.CompatibilityWith(partner.Seat);
        int minimumCompatibility = previousCompatibility > 0 ? 1 : 0;
        int increased = previousCompatibility + ThreeCharacterCompatibilityGain;
        int compatibility = Math.Clamp(increased, minimumCompatibility, ThreeCharacterMaximumCompatibility);
        ownerActor.SetCompatibility(partner.Seat, compatibility);
        bool crossedThreshold = false;
        foreach (int compatibilityThreshold in EncounterCompatibilityThresholds)
        {
            if (previousCompatibility < compatibilityThreshold && compatibility >= compatibilityThreshold)
            {
                crossedThreshold = true;
                break;
            }
        }

        int runtimeValue = crossedThreshold ? 1 : 0;
        ownerActor.Status.RecordRuntimeEvent(
            ThreeCharacterCompatibilityEvent,
            ThreeCharacterCompatibilityGain,
            runtimeValue,
            ownerActor.Seat,
            partner.Seat);
    }
}
