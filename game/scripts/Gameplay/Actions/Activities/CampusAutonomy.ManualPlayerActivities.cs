using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed record SkipClassContinuation(CampusEncounterRequest? ImmediateEncounter = null, CampusEncounterRequest? DeferredEncounter = null);
internal readonly record struct CampusPlayerActivityRoute(int Destination, bool FollowsInitiator, bool WalkInside);

internal sealed partial class CampusAutonomy
{
    internal event Action<CampusActivityResult>? PlayerActivityFinished;
    internal event Action<int, int, Func<int?>, Action>? PlayerActivityResultRequested;
    internal event Action<int, Func<int?>, Action>? AutomaticDateReturnRequested;
    internal event Action<int, int, int>? PlayerEffortRequested;

    internal bool CanStartPlayerActivity(int partner)
    {
        return _social.ActorAt(partner)?.IsNpcInteractionLocked != true && !IsLunchWithdrawn(partner) && !ReadAiActivity(partner).HasGroupEncounterPairContext && !IsRecoveringFromFall(partner) && ContactForSeat(partner) is null && !IsPublicContactIdlePending(partner) && !_gatherings.Any(gathering => gathering.Includes(partner) || gathering.Includes(_class.PlayerSeat));
    }

    internal CampusPlayerActivityRoute? PlanManualPlayerActivity(CampusSocialOutcome outcome, int currentRoom, bool autoPlayer)
    {
        if (outcome.Action == (int)CampusAction.SpecialDoorEncounter && autoPlayer)
            return null;

        int partner = outcome.InitiatorSeat == _class.PlayerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;

        int destination = (CampusAction)outcome.Action switch
        {
            CampusAction.SkipClass => (int)CampusRoom.Rooftop,
            CampusAction.SkipClassWithEncounter or CampusAction.SkipClassSurpriseEncounter => (int)CampusRoom.Infirmary,
            _ => PairDestination(outcome.Action, outcome.InitiatorSeat, currentRoom)
        };

        bool followsInitiator = ManualPlayerFollowsInvitation(outcome);

        return destination >= 0 && CanStartPlayerActivity(partner) ? new CampusPlayerActivityRoute(destination, followsInitiator, UsesPairedRoomPlacement(outcome.Action)) : null;
    }

    internal void StartPlayerActivity(CampusSocialOutcome outcome, int destination, CampusDeferredCommand? deferredFollowCommand = null)
    {
        int player = _class.PlayerSeat;
        int partner = outcome.InitiatorSeat == player ? outcome.RecipientSeat : outcome.InitiatorSeat;
        InterruptForPlayer(partner);
        int[] invitees = [outcome.RecipientSeat];

        var gathering = new Gathering(outcome.Action, outcome.InitiatorSeat, destination, invitees, null)
        {
            ManualSpecialDoorTrip = outcome.Action == (int)CampusAction.SpecialDoorEncounter,
            DeferredFollowCommand = deferredFollowCommand
        };

        if (ManualPlayerFollowsInvitation(outcome))
            RegisterManualFollower(gathering);

        StartGathering(gathering);
    }

    private void RegisterManualFollower(Gathering gathering)
    {
        CampusActorLocation location = _callbacks.PlayerLocation();
        _world.SetAutoPlayer(true, location);
        gathering.ManualPlayerFollowsInitiator = true;
    }

    internal void ChooseEffort(int choice)
    {
        Gathering? gathering = _gatherings.FirstOrDefault(task => task.Includes(_class.PlayerSeat) && task.WaitingForChoice);

        if (gathering is not null)
            gathering.PlayerChoice = choice;
    }

    internal void CancelPlayerActivity()
    {
        Gathering? gathering = _gatherings.FirstOrDefault(task => task.Includes(_class.PlayerSeat));

        if (gathering is null)
            return;

        foreach (int participantSeat in gathering.Seats)
        {
            if (_routines.TryGetValue(participantSeat, out Routine? routine))
                Finish(routine);
        }

        RemoveCancelledGathering(gathering);
        PlayerActivityFinished?.Invoke(new CampusActivityResult(gathering.ActionId, gathering.Initiator, gathering.Invitees, false));
    }

    internal SkipClassContinuation CompleteSkipClass(CampusSocialOutcome outcome, int room, CampusPeriodClock clock)
    {
        if (outcome.Action == (int)CampusAction.SkipClassWithEncounter)
            return new SkipClassContinuation(new CampusEncounterRequest(outcome.Action, outcome.InitiatorSeat, outcome.RecipientSeat, room, CampusEncounterRoute.SkipClass)
            {
                ModuleRoute = outcome.ModuleRoute
            });

        clock.SkipClass();
        int partner = outcome.InitiatorSeat == _class.PlayerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
        PreserveSkipClassPose(partner);
        _world.PreservePlayerPositionForPeriod();

        return outcome.Action == (int)CampusAction.SkipClassSurpriseEncounter
            ? new SkipClassContinuation(DeferredEncounter: new CampusEncounterRequest(outcome.Action, outcome.InitiatorSeat, outcome.RecipientSeat, room, CampusEncounterRoute.SkipClassSurprise)
            {
                ModuleRoute = outcome.ModuleRoute
            })
            : new SkipClassContinuation();
    }

    internal bool CanChangePlayerClothes(int room) => _world.SchoolDay.IsOwnLockerRoom(_class.PlayerSeat, room) && !IsPlayerRecoveringFromFall;
}