using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const double IncomingGroupDeadlineSeconds = 30;
    private const int FirstPassiveGatheringAction = 53;
    private const int LastPassiveGatheringAction = 57;

    internal Func<int, int, bool>? CanAskPlayerToJoinGroup
    {
        get; set;
    }
    internal Action<CampusGroupTask>? OpenIncomingGroup
    {
        get; set;
    }
    internal Func<int, bool, bool>? MovePlayerForGroup
    {
        get; set;
    }
    internal Func<int, bool>? ContinuePlayerGroupStationExit
    {
        get; set;
    }

    internal bool AnswerIncomingGroup(CampusGroupTask invitation, int responseCode)
    {
        if (invitation.ActionId == EncounterGroupAction)
        {
            return AnswerIncomingEncounterGroup(invitation, responseCode);
        }

        // 5A0840 removes a declining observer from the task but leaves the other participants.
        if (!_class.Roster.ContainsKey(invitation.Initiator))
            return false;

        int player = _class.PlayerSeat;
        bool playerJoined = responseCode == (int)CampusResponse.Accepted &&
            MovePlayerForGroup?.Invoke(invitation.DestinationRoom, invitation.ActionId == (int)CampusAction.GatherAround) == true;
        var participants = invitation.Participants.Where(
            seat => _class.Roster.ContainsKey(seat) && (playerJoined || seat != player)).ToArray();
        if (participants.Length == 0)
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
        // The passive handlers commit group contact before releasing the actors for travel.
        if (group.ActionId is >= FirstPassiveGatheringAction and <= (int)CampusAction.GroupGoToKaraoke)
        {
            _social.BeginSocialGathering(
                group,
                _draw);
        }

        var gathering = new Gathering(
            group.ActionId,
            group.Initiator,
            group.DestinationRoom,
            group.Participants,
            group);
        StartGathering(gathering);

        return playerJoined;
    }
}
