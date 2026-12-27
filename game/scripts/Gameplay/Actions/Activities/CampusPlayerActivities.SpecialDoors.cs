using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions.Activities;

internal sealed record SpecialDoorTrip(int Destination, int Follower, CampusSocialOutcome Outcome);

internal sealed partial class CampusPlayerActivities
{
    internal static CampusEncounterRequest ArriveAtSpecialDoor(SpecialDoorTrip trip, int player, CampusPeriodClock clock, bool timed)
    {
        clock.ChargeConversation(trip.Outcome, timed);

        return new CampusEncounterRequest((int)CampusAction.SpecialDoorEncounter, player, trip.Follower, trip.Destination, CampusEncounterRoute.Invitation)
        {
            ModuleRoute = trip.Outcome.ModuleRoute
        };
    }

    internal static CampusEncounterRequest SpecialDoorInvitation(CampusWorld world, int initiator, int player, int currentRoom)
    {
        int stagingRoom = world.Location(initiator)?.Room ?? currentRoom;
        var privateRoom = (int)CampusRoomRules.PrivateRoom((CampusRoom)stagingRoom);

        return new CampusEncounterRequest((int)CampusAction.SpecialDoorEncounter, initiator, player, privateRoom, CampusEncounterRoute.Invitation);
    }
}