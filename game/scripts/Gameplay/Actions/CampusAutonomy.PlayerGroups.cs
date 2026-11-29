using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int PlayerGroupProposalRowOffset = 14;
    private const double PlayerGroupTravelDeadlineSeconds = 30;
    internal Func<double>? PlayerGroupCall
    {
        get; set;
    }

    internal CampusGroupTask? PreparePlayerGroup(
        int groupActionId,
        int proposalRoom,
        CampusPeriod period,
        int? aboutSeat = null)
    {
        int player = _class.PlayerSeat;
        var available = new List<NpcCandidate>();
        foreach (int candidateSeat in _world.Locations.Keys)
        {
            if (_world.Location(candidateSeat) is { } location && (location.Room == proposalRoom || groupActionId == (int)CampusAction.GatherAround) &&
                CanJoinPlayerGroup(candidateSeat))
            {
                var candidate = new NpcCandidate(candidateSeat, location.Room);
                available.Add(candidate);
            }
        }

        var group = _groupRules.Begin(
            groupActionId,
            player,
            proposalRoom,
            _class,
            period,
            available,
            _social,
            Draw,
            _clock,
            aboutSeat,
            HasDirectExit);
        if (group is { ActionId: EncounterGroupAction, Participants.Count: > 0 })
        {
            group = group with
            {
                Encounters = SelectPlayerGroupPairs(group, proposalRoom)
            };
        }

        return group;

        bool HasDirectExit(int origin, int destination)
        {
            return _world.Routes.GetExits(origin).Contains(destination);
        }
    }

    private IReadOnlyList<CampusEncounterRequest> SelectPlayerGroupPairs(CampusGroupTask group, int proposalRoom)
    {
        var social = _social;
        var details = _class;
        Func<int> draw = Draw;
        var planner = _planner;
        int occupants = RoomOccupants(proposalRoom);

        return social.SelectGroupEncounterPairs(
            group,
            details,
            draw,
            planner,
            occupants,
            CanSeeEncounterForGroup);
    }

    private bool CanJoinPlayerGroup(int candidateSeat)
    {
        var activity = ReadAiActivity(candidateSeat);
        if (activity.CanBeContacted == false || activity.IsEncounterActive || activity.PreserveActivity || activity.InteractionLocked || activity.HasGroupEncounterPairContext ||
            activity.ActionId is GroupExcludedSpecialDoorEncounterAction or GroupExcludedPromisedDateAction || _manualInteractionSeats.Contains(candidateSeat))
        {
            return false;
        }

        // 5A8F50 permits normal room movement. A scheduled interaction still reserves both its actors.
        if (_routines.TryGetValue(candidateSeat, out var routine) && routine.Plan.Action != (int)CampusAction.None)
        {
            return false;
        }

        return !_routines.Values.Any(
            otherRoutine => otherRoutine.Plan.TargetSeat == candidateSeat);
    }

    internal void StartPlayerGroup(CampusGroupTask group)
    {
        if (group.ActionId != EncounterGroupAction)
        {
            foreach (int participantSeat in group.Participants)
            {
                InterruptForPlayer(participantSeat);
            }
        }

        var gathering = new Gathering(
            group.ActionId,
            group.Initiator,
            group.DestinationRoom,
            group.Participants,
            group);
        StartGathering(gathering);
    }

    private void BeginPlayerGroupProposal(Gathering gathering, CampusGroupTask group)
    {
        // 59DEA0 maps actions 53–60 to the caller's lines 39–46.
        gathering.WaitingForPlayerGroupProposal = true;
        global::AAReborn.Gameplay.Actions.CampusAutonomy.Gathering proposalGathering = gathering;
        int proposalSpeakerSeat = group.Initiator;
        int proposalDialogueRow = group.ActionId - PlayerGroupProposalRowOffset;
        PlayGroupSpeech(
            proposalGathering,
            proposalSpeakerSeat,
            proposalDialogueRow,
            null);
        if (gathering.PendingVoice is { } voice)
            voice.WhenStarted(StartCall);
        else
            StartCall();

        void StartCall()
        {
            // The actor variants call 56CDD0 mode 3 (low animation 51) before routing.
            double motionDuration = PlayerGroupCall?.Invoke() ?? 0;
            if (group.Participants.Count > 0)
            {
                gathering.PlayerGroupCallUntil = _clock + motionDuration;
                gathering.GroupSpeechUntil = Math.Max(gathering.GroupSpeechUntil, gathering.PlayerGroupCallUntil.Value);
            }
        }
    }

    private void BeginPlayerGroupListening(Gathering gathering, CampusGroupTask group)
    {
        // 59FAF0 links the stationary invitees to the caller when the call gesture finishes.
        gathering.PlayerGroupCallUntil = null;
        if (!TryTargetLocation(group.Initiator, out var caller))
            return;

        foreach (int seat in group.Participants)
        {
            if (_routines.TryGetValue(seat, out var attendee) && _world.Location(seat) is { } location && location.Room == caller.Room)
                attendee.GroupProposalTurn = BeginLookOnlyTurn(seat, location.Pose, caller.Pose.Origin);
        }
    }

    private bool AdvancePlayerGroupProposal(Gathering gathering, CampusGroupTask group)
    {
        // EveryOnePcActor waits for the caller, then one accepted attendee, before assigning routes.
        if (BeginGroupReply(gathering, group))
        {
            return false;
        }

        gathering.WaitingForPlayerGroupProposal = false;
        foreach (int participant in group.Participants)
        {
            if (_routines.TryGetValue(participant, out var attendee))
                attendee.GroupProposalTurn = null;
        }

        if (group.Participants.Count == 0 || MovePlayerForGroup?.Invoke(group.DestinationRoom, UsesGroupRoomPlacement(gathering)) != true)
        {
            return true;
        }

        gathering.PlayerGroupTravelDeadline = _clock + PlayerGroupTravelDeadlineSeconds;
        foreach (int participant in group.Participants)
        {
            var routine = _routines[participant];
            PrepareGatheringLeg(routine, gathering);
        }

        return true;
    }
}
