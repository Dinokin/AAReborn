using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal readonly record struct CampusPlayerActivityRoute(int Destination, bool FollowsInitiator, bool WalkInside);

internal sealed partial class CampusAutonomy
{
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
}