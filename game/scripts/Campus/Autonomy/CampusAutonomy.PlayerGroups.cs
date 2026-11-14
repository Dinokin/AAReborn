internal sealed partial class CampusAutonomy
{
    private const int PlayerGroupProposalRowOffset = 14;
    private const double PlayerGroupTravelDeadlineSeconds = 30;
    internal Func<double>? PlayerGroupCall
    {
        get; set;
    }

    internal CampusGroupTask? PreparePlayerGroup(
        int action,
        int room,
        CampusPeriod period,
        int? subjectSeat = null)
    {
        int player = _class.PlayerSeat;
        var available = new List<NpcCandidate>();
        foreach (int seat in _actors.Seats)
        {
            if (_actors.TryGetLocation(seat, out var location) && (location.Room == room || action == (int)CampusAction.GatherAround) &&
                CanJoinPlayerGroup(seat))
            {
                var candidate = new NpcCandidate(seat, location.Room);
                available.Add(candidate);
            }
        }

        var group = _groupRules.Begin(
            action,
            player,
            room,
            _class,
            period,
            available,
            _social,
            Draw,
            _clock,
            subjectSeat,
            (from, to) => _rooms.GetRoute(from, to).Count > 0);
        if (group is { Action: EncounterGroupAction, Participants.Count: > 0 })
        {
            group = group with
            {
                Encounters = SelectPlayerGroupPairs(group, room)
            };
        }

        return group;
    }

    private IReadOnlyList<CampusEncounterRequest> SelectPlayerGroupPairs(CampusGroupTask group, int room)
    {
        var social = _social;
        var details = _class;
        Func<int> draw = Draw;
        var planner = _planner;
        int occupants = RoomOccupants(room);

        return social.SelectGroupEncounterPairs(
            group,
            details,
            draw,
            planner,
            occupants,
            CanSeeEncounterForGroup);
    }

    private bool CanJoinPlayerGroup(int seat)
    {
        var activity = ReadAiActivity(seat);
        if (activity.CanBeContacted == false || activity.F79 || activity.Flag14 || activity.Flag16 || activity.Flag32 ||
            activity.Action is NativeObserverAction102 or NativeObserverAction103 || _manualInteractionSeats.Contains(seat))
        {
            return false;
        }

        // 5A8F50 permits normal room movement. A scheduled interaction still reserves both its actors.
        if (_routines.TryGetValue(seat, out var routine) && routine.Plan.Action != (int)CampusAction.None)
        {
            return false;
        }

        return !_routines.Values.Any(
            other => other.Plan.TargetSeat == seat);
    }

    internal void StartPlayerGroup(CampusGroupTask group)
    {
        if (group.Action != EncounterGroupAction)
        {
            foreach (int seat in group.Participants)
            {
                InterruptForPlayer(seat);
            }
        }

        var gathering = new Gathering(
            group.Action,
            group.Initiator,
            group.Room,
            group.Participants,
            group);
        StartGathering(gathering);
    }

    private void BeginPlayerGroupProposal(Gathering gathering, CampusGroupTask group)
    {
        // 59DEA0 maps actions 53–60 to the caller's lines 39–46.
        gathering.WaitingForPlayerGroupProposal = true;
        global::CampusAutonomy.Gathering computedGathering = gathering;
        int computedSeat = group.Initiator;
        int computedRow = group.Action - PlayerGroupProposalRowOffset;
        PlayGroupSpeech(
            computedGathering,
            computedSeat,
            computedRow,
            null);
        // The actor variants call 56CDD0 mode 3 (low animation 51) before routing.
        double motionDuration = PlayerGroupCall?.Invoke() ?? 0;
        if (group.Participants.Count > 0)
        {
            var currentGathering = gathering;
            double previousUntil = gathering.GroupSpeechUntil;
            double motionUntil = _clock + motionDuration;
            currentGathering.GroupSpeechUntil = Math.Max(previousUntil, motionUntil);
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
        if (group.Participants.Count == 0 || MovePlayerForGroup?.Invoke(group.Room) != true)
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
