using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private CampusThreeCharacterEncounter? _threeCharacterEncounter;

    private bool IsThreeCharacterParticipant(int participantSeat) => _threeCharacterEncounter is { } encounter && (participantSeat == encounter.InitiatorSeat || participantSeat == encounter.RecipientSeat || participantSeat == encounter.ThirdSeat);

    internal void BeginThreeCharacterEncounter(CampusThreeCharacterEncounter encounter)
    {
        foreach (int participantSeat in new[]
        {
            encounter.InitiatorSeat,
            encounter.RecipientSeat,
            encounter.ThirdSeat
        })
        {
            CampusAiActivity activity = ReadAiActivity(participantSeat);
            _encounterRoleFlags[participantSeat] = new EncounterRoleFlags(activity.ForcedEncounterAggressor, activity.ForcedEncounterRecipient);
            _encounterContinuations.Remove(participantSeat);
            _encounterReactionActors.Remove(participantSeat);
            _encounterParticipants.Add(participantSeat);
            int partner = participantSeat == encounter.RecipientSeat ? encounter.InitiatorSeat : encounter.RecipientSeat;

            _world.SetMotion(participantSeat, new CampusActorMotion(false)
            {
                Action = (int)CampusAction.ThreeCharacterEncounter,
                Partner = partner
            });
        }

        _threeCharacterEncounter = encounter;
    }

    internal void EndThreeCharacterEncounter(bool assignIdle = true)
    {
        if (_threeCharacterEncounter is not { } encounter)
            return;

        _threeCharacterEncounter = null;

        foreach (int participantSeat in new[]
        {
            encounter.InitiatorSeat,
            encounter.RecipientSeat,
            encounter.ThirdSeat
        })
        {
            _encounterParticipants.Remove(participantSeat);
            _encounterRoleFlags.Remove(participantSeat);
            _encounterReactionActors.Remove(participantSeat);
            _world.SetMotion(participantSeat, new CampusActorMotion(false));

            if (assignIdle && !IsManualPlayer(participantSeat))
                _ready[participantSeat] = Clock + IdleDelay(participantSeat, suppressTurn: true);
        }
    }
}