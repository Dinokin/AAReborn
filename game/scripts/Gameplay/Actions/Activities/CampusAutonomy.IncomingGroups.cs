using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const double IncomingGroupDeadlineSeconds = 30;

    internal Func<int, int, bool>? CanAskPlayerToJoinGroup { get; set; }
    internal Action<CampusGroupTask>? OpenIncomingGroup { get; set; }
    internal Func<int, bool, bool>? MovePlayerForGroup { get; set; }
    internal Func<int, bool>? ContinuePlayerGroupStationExit { get; set; }

    private bool CanInvitePlayerToGroup(int action, int room) => OpenIncomingGroup is not null && CanAskPlayerToJoinGroup?.Invoke(action, room) == true && !GameSession.EffectiveAutoPlayer && !CampusSocialRules.AdditionalFlag("disable_npc_to_pc_action");

    internal bool AnswerIncomingGroup(CampusGroupTask invitation, int responseCode)
    {
        if (invitation.ActionId == (int)CampusAction.GroupEncounter)
            return AnswerIncomingEncounterGroup(invitation, responseCode);

        // 5A0840 removes a declining observer from the task but leaves the other participants.
        if (!_class.Roster.ContainsKey(invitation.Initiator))
            return false;

        int player = _class.PlayerSeat;
        bool playerJoined = responseCode == (int)CampusResponse.Accepted && MovePlayerForGroup?.Invoke(invitation.DestinationRoom, invitation.ActionId == (int)CampusAction.GatherAround) == true;
        int[] participants = invitation.Participants.Where(seat => _class.Roster.ContainsKey(seat) && (playerJoined || seat != player)).ToArray();

        if (participants.Length == 0)
        {
            _ready[invitation.Initiator] = Clock + IdleDelay(invitation.Initiator);

            return false;
        }

        CampusGroupTask group = invitation with
        {
            Participants = participants,
            PlayerResponded = true,
            Deadline = Clock + IncomingGroupDeadlineSeconds
        };

        // The passive handlers commit group contact before releasing the actors for travel.
        if (group.ActionId is >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupGoToKaraoke)
            _social.BeginSocialGathering(group, _draw);

        StartGathering(new Gathering(group));

        return playerJoined;
    }
}