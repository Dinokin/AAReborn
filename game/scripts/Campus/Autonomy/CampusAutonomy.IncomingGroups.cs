internal sealed partial class CampusAutonomy
{
    private const double IncomingGroupDeadlineSeconds = 30;
    private const int FirstPassiveGatheringAction = 53;
    private const int LastPassiveGatheringAction = 57;

    internal Func<int, bool>? CanAskPlayerToJoinGroup
    {
        get; set;
    }
    internal Action<CampusGroupTask>? OpenIncomingGroup
    {
        get; set;
    }
    internal Func<int, bool>? MovePlayerForGroup
    {
        get; set;
    }
    internal event Action? PlayerGroupTravelExpired;

    internal bool AnswerIncomingGroup(CampusGroupTask invitation, int response)
    {
        if (invitation.Action == EncounterGroupAction)
        {
            return AnswerIncomingEncounterGroup(invitation, response);
        }

        // 5A0840 removes a declining observer from the task but leaves the other participants.
        int player = _class.PlayerSeat;
        bool joins = response == (int)CampusResponse.Accepted && MovePlayerForGroup?.Invoke(invitation.Room) == true;
        var participants = joins ? invitation.Participants : invitation.Participants.Where(
            seat => seat != player).ToArray();
        if (participants.Count == 0)
        {
            _ready[invitation.Initiator] = _clock + IdleDelay(invitation.Initiator);

            return false;
        }

        var group = invitation with
        {
            Participants = participants,
            PlayerResponded = true,
            Deadline = _clock + IncomingGroupDeadlineSeconds
        };
        // The passive training and break handlers commit group contact before sending the actors to the room.
        if (group.Action is >= FirstPassiveGatheringAction and <= LastPassiveGatheringAction)
        {
            _social.BeginSocialGathering(
                group,
                Draw);
        }

        var gathering = new Gathering(
            group.Action,
            group.Initiator,
            group.Room,
            group.Participants,
            group);
        StartGathering(gathering);

        return joins;
    }
}
