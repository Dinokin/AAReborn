using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int CommandLastCheckExemptionTrait = 30;
    private const int FollowRoomGenderExemptionTrait = 28;
    private readonly Dictionary<int, byte> _commandDeferrals = [];

    private void CheckOrdinaryContact(Routine routine, int room)
    {
        if (!routine.Plan.OrdinaryGroup.HasValue || IsManualPlayer(routine.Seat) || _social.HasTrait(routine.Seat, CommandLastCheckExemptionTrait))
            return;

        int row = _social.ResponseAmbienceFactorRow() - 4;

        foreach (int occupant in _class.Roster.Keys)
        {
            if (occupant == routine.Seat || !TryTargetLocation(occupant, out CampusActorLocation other) || other.Room != room)
                continue;

            CampusAiActivity activity = ReadAiActivity(occupant);

            if (activity.AiState != (int)CampusAiState.Executing)
                continue;

            if (activity.ActionId is (int)CampusAction.ContestConversation or (int)CampusAction.ContestEncounter)
            {
                row = 0;

                break;
            }

            if (activity.ActionId == (int)CampusAction.Fight)
                row = 1;
        }

        var environment = new NpcPlanner.ContactEnvironment(row, _period, _class, _social);
        byte deferrals = _commandDeferrals.GetValueOrDefault(routine.Seat);
        routine.Plan = _planner.CheckOrdinaryContact(routine.Plan, routine.Seat, environment, ref deferrals);

        if (deferrals == 0)
            _commandDeferrals.Remove(routine.Seat);
        else
            _commandDeferrals[routine.Seat] = deferrals;
    }

    internal int? SelectFollowResponseRoom(int actor, int currentRoom)
    {
        bool allowPrivate = _social.HasTrait(actor, FollowRoomGenderExemptionTrait);

        return _planner.SelectFollowResponseRoom(currentRoom, _class.Roster[actor].Gender, allowPrivate, RoomOccupants);
    }
}