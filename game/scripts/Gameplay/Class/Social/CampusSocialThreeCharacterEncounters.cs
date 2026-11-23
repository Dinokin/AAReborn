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
            participantActor.Status.AddEncounterCounter(EncounterCounterKind.EncounterTotal, 1, capped: false);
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
        ownerActor.Status.IncrementContactActivity(partner.Seat);
        ownerActor.Status.AddEncounterCounter(EncounterCounterKind.PairEncounters, 1, partner.Seat);
        if (ownerActor.Gender == 0 || partner.Gender == 0)
        {
            ownerActor.Status.AddEncounterCounter(EncounterCounterKind.VaginalContacts, 1, partner.Seat);
            ownerActor.Status.AddEncounterCounter(EncounterCounterKind.InternalFinishes, 1, partner.Seat);
            ownerActor.Status.AddEncounterCounter(EncounterCounterKind.WeightedFinishes, 1, partner.Seat);
        }

        ownerActor.Status.AddEncounterCounter(EncounterCounterKind.CombinedClimaxes, ThreeCharacterPairClimaxes, partner.Seat);
        ownerActor.Status.AddEncounterCounter(EncounterCounterKind.SharedClimaxes, 1, partner.Seat);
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
