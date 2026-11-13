internal sealed partial class CampusAutonomy
{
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
            if (_actors.TryGetLocation(seat, out var location) && (location.Room == room || action == 62) &&
                CanJoinPlayerGroup(seat))
            {
                available.Add(new(seat, location.Room));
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
        if (group is { Action: 117, Participants.Count: > 0 })
        {
            group = group with
            {
                Encounters = _social.SelectGroupEncounterPairs(
                    group,
                    _class,
                    Draw,
                    _planner,
                    RoomOccupants(room))
            };
        }

        return group;
    }

    private bool CanJoinPlayerGroup(int seat)
    {
        // 5A8F50 permits normal room movement. A scheduled interaction still reserves both its actors.
        if (_routines.TryGetValue(seat, out var routine) && routine.Plan.Action != -1)
        {
            return false;
        }

        return !_routines.Values.Any(
            other => other.Plan.TargetSeat == seat);
    }

    internal void StartPlayerGroup(CampusGroupTask group)
    {
        foreach (int seat in group.Participants)
        {
            InterruptForPlayer(seat);
        }

        StartGathering(new Gathering(
            group.Action,
            group.Initiator,
            group.Room,
            group.Participants,
            group));
    }

    private void BeginPlayerGroupProposal(Gathering gathering, CampusGroupTask group)
    {
        // 59DEA0 maps actions 53–60 to the caller's lines 39–46.
        gathering.WaitingForPlayerGroupProposal = true;
        PlayGroupSpeech(
            gathering,
            group.Initiator,
            group.Action - 14,
            null);
        // The actor variants call 56CDD0 mode 3 (low animation 51) before routing.
        double motionDuration = PlayerGroupCall?.Invoke() ?? 0;
        if (group.Participants.Count > 0)
        {
            gathering.GroupSpeechUntil = Math.Max(gathering.GroupSpeechUntil, _clock + motionDuration);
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

        gathering.PlayerGroupTravelDeadline = _clock + 30;
        foreach (int participant in group.Participants)
        {
            PrepareGatheringLeg(_routines[participant], gathering);
        }

        return true;
    }
}
