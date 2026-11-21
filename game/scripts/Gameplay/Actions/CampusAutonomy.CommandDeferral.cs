internal sealed partial class CampusAutonomy
{
    private const int CommandLastCheckExemptionTrait = 30;
    private const int FollowRoomGenderExemptionTrait = 28;
    private readonly Dictionary<int, byte> _commandDeferrals = [];

    private void CheckOrdinaryContact(Routine routine, int room)
    {
        if (!routine.Plan.OrdinaryGroup.HasValue || IsManualPlayer(routine.Seat) ||
            _social.HasTrait(routine.Seat, CommandLastCheckExemptionTrait))
            return;

        int row = _social.ResponseAmbienceFactorRow() - 4;
        foreach (int occupant in _class.Roster.Keys)
        {
            if (occupant == routine.Seat || !TryTargetLocation(occupant, out var other) || other.Room != room)
                continue;

            var activity = ReadAiActivity(occupant);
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
        int gender = _class.Roster[actor].Gender;
        var choices = new List<int>();
        for (int room = 0; room < PublicActivityRoomLimit; room++)
        {
            if (room == currentRoom || (CampusRoom)room is CampusRoom.Infirmary or CampusRoom.CampusRoute or CampusRoom.Station || RoomOccupants(room) != 0)
                continue;
            bool privateRoom = (CampusRoom)room is >= CampusRoom.MaleLockerRoom and <= CampusRoom.FemaleShower or CampusRoom.MaleRestroom or CampusRoom.FemaleRestroom;
            if (privateRoom && (!allowPrivate || CampusIntrusionReactionRules.WrongGenderRoom(room, gender)))
                continue;

            const int privateRoomWeight = 5;
            int copies = privateRoom ? privateRoomWeight : 1;
            for (int copy = 0; copy < copies; copy++)
                choices.Add(room);
        }

        // 4452D0 takes the front of 595FC0's forward shuffle.
        CampusSocialState.Shuffle(choices, Draw);

        return choices.Count > 0 ? choices[0] : null;
    }
}
