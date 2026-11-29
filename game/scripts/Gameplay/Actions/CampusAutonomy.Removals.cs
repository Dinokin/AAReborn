using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    internal void ForgetRemovedClassmate(int removedSeat)
    {
        ClearPlanning();
        foreach (var gathering in _gatherings.Where(
            task => task.Includes(removedSeat)).ToArray())
        {
            if (gathering.ManualPlayerFollowsInitiator ||
                (gathering.ActionId is EncounterGroupAction or (int)CampusAction.SpecialDoorEncounter or (int)CampusAction.FollowMe || CampusGroupRules.IsOuting(gathering.ActionId)) && HasManualPlayer(gathering))
            {
                CancelPlayerActivity();

                continue;
            }

            if (gathering.ActionId == (int)CampusAction.SpecialDoorEncounter)
                RestoreTemporaryVisitParticipants(gathering);

            foreach (var routine in _routines.Values.Where(
                gatheringRoutine => gatheringRoutine.Gathering == gathering).ToArray())
            {
                Finish(routine);
            }

            _gatherings.Remove(gathering);
            _npcOutings.Remove(gathering);
        }
        foreach (var routine in _routines.Values.Where(
            affectedRoutine => affectedRoutine.Seat == removedSeat ||
            affectedRoutine.Plan.TargetSeat == removedSeat || affectedRoutine.Plan.AboutSeat == removedSeat).ToArray())
        {
            Finish(routine);
        }

        _ready.Remove(removedSeat);
        ClearSpecialDoorPartner(removedSeat);
        _greetingStartled.Remove(removedSeat);
        if (_promisedDateActivity?.Companion == removedSeat || _class.PlayerSeat == removedSeat)
        {
            _promisedDateActivity = null;
        }
        _manualGreetingRoutines.Remove(removedSeat);
        _idleGreetingPoses.Remove(removedSeat);
        _commandDeferrals.Remove(removedSeat);
        _aggregatePerceivedSeats.Remove(removedSeat);
        foreach (int observer in _aggregatePerceivedSeats.Keys.ToArray())
        {
            _aggregatePerceivedSeats[observer] = _aggregatePerceivedSeats[observer].Where(
                perceivedSeat => perceivedSeat != removedSeat).ToArray();
        }
        _publicContactIdle.Remove(removedSeat);
        _encounterObservationTime.Remove(removedSeat);
        _encounterParticipantElapsed.Remove(removedSeat);
        _encounterRoleFlags.Remove(removedSeat);
        _encounterReactionActors.Remove(removedSeat);
        foreach (int continuationOwnerSeat in _encounterContinuations.Where(
            continuationEntry => continuationEntry.Key == removedSeat || continuationEntry.Value.WinnerSeat == removedSeat || continuationEntry.Value.OtherSeat == removedSeat)
            .Select(
                continuationEntry => continuationEntry.Key)
            .ToArray())
        {
            _encounterContinuations.Remove(continuationOwnerSeat);
        }

        _encounterParticipants.Remove(removedSeat);
    }
}
