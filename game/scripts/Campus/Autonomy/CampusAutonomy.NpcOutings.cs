using Godot;

internal sealed partial class CampusAutonomy
{
    private sealed class NpcOutingState(double startedAt)
    {
        internal readonly double StartedAt = startedAt;
        internal readonly HashSet<int> StationLegs = [];
        internal int Phase;
        internal bool ReadinessLatched;
        internal bool HomeDeparted;
        internal double Until;
    }

    private readonly Dictionary<Gathering, NpcOutingState> _npcOutings = [];

    private bool IsNpcOuting(Gathering gathering)
    {
        return !HasManualPlayer(gathering) &&
        (gathering.Group is null && gathering.Action is >= 27 and <= 30 ||
            gathering.Group is not null && gathering.Action is >= 58 and <= 60);
    }

    private bool ContinueNpcOuting(Gathering gathering)
    {
        if (gathering.Failed && gathering.Group is null)
        {
            _npcOutings.Remove(gathering);

            return true;
        }
        if (!_npcOutings.TryGetValue(gathering, out var state))
        {
            _npcOutings.Add(gathering, state = new NpcOutingState(_clock));
        }

        if (gathering.Action == 27)
        {
            return ContinueNpcHome(gathering, state);
        }

        int venue = gathering.Action switch
        {
            28 or 58 => 41,
            29 or 59 => 42,
            _ => 40
        };

        return gathering.Group is null
            ? ContinueNpcPairOuting(gathering, state, venue)
            : ContinueNpcGroupOuting(gathering, state, venue);
    }

    private bool ContinueNpcPairOuting(Gathering gathering, NpcOutingState state, int venue)
    {
        // 5AD0F0 latches A.26 and returns before entering phase0, even on readiness.
        if (!state.ReadinessLatched)
        {
            QueueNpcOutingStationLegs(gathering, state, venue);
            state.ReadinessLatched = gathering.Seats.All(
                seat => AtNpcOutingExit(seat, state));

            return false;
        }
        switch (state.Phase)
        {
            case 0:
                foreach (int seat in gathering.Seats)
                {
                    TransferNpcOutingSeat(seat, 39, venue);
                }
                // Always consumed, including the daytime path that skips phase1.
                state.Until = _clock + (10000 + Draw() % 50001) / 1000.0;
                state.Phase = _period == CampusPeriod.Evening ? 1 : 2;

                return false;
            case 1:
                if (_clock >= state.Until)
                {
                    state.Phase = 2;
                }

                return false;
            case 2:
                ResolveNpcOuting(gathering, venue);
                state.Phase = 3;

                return false;
        }
        // 5AD0F0 phase3 finalizes on the update after its result effects.
        _npcOutings.Remove(gathering);

        return true;
    }

    private bool ContinueNpcGroupOuting(Gathering gathering, NpcOutingState state, int venue)
    {
        switch (state.Phase)
        {
            case 0:
                // 5A95D0 phase0 sets up movement; it never transfers a venue yet.
                QueueNpcOutingStationLegs(gathering, state, venue);
                state.Phase = 1;

                return false;
            case 1:
                QueueNpcOutingStationLegs(gathering, state, venue);
                foreach (int seat in gathering.Seats)
                {
                    if (AtNpcOutingExit(seat, state))
                    {
                        TransferNpcOutingSeat(seat, 39, venue);
                    }
                }
                // AE0 starts accumulating in phase1, after the setup update.
                if (!gathering.Seats.All(
                    seat => _actors.TryGetLocation(seat, out var location) && location.Room == venue) &&
                    _clock < state.StartedAt + 30)
                {
                    return false;
                }

                state.Until = _clock + (10000 + Draw() % 5001) / 1000.0;
                state.Phase = _period == CampusPeriod.Evening ? 2 : 3;

                return false;
            case 2:
                if (_clock >= state.Until)
                {
                    state.Phase = 3;
                }

                return false;
            default:
                // Unlike the paired task, group phase3 resolves and finalizes together.
                ResolveNpcOuting(gathering, venue);
                _npcOutings.Remove(gathering);

                return true;
        }
    }

    private void QueueNpcOutingStationLegs(Gathering gathering, NpcOutingState state, int venue)
    {
        foreach (int seat in gathering.Seats)
        {
            if (state.StationLegs.Contains(seat) || !_actors.TryGetLocation(seat, out var location) || location.Room != 39 ||
                !_routines.TryGetValue(seat, out var routine) || routine.Stage is not (Stage.Gathering or Stage.PendingRoute))
            {
                continue;
            }
            // 4E13B0 first walks the matching MP39_TO_MPxx_00 anchor. Keeping the
            // plan at MP39 lets Stage.Departing signal readiness without teleporting.
            var path = _rooms.PathToStationExit(location.Pose.Origin, venue, 0);
            routine.Points.Clear();
            if (QueueLeg(routine, Stage.Departing, path))
            {
                state.StationLegs.Add(seat);
            }
            else
            {
                routine.Stage = Stage.PendingRoute;
                _actors.SetMotion(seat, false, action: gathering.Action);
            }
        }
    }

    private bool AtNpcOutingExit(int seat, NpcOutingState state)
    {
        return state.StationLegs.Contains(seat) &&
        _actors.TryGetLocation(seat, out var location) && location.Room == 39 &&
        _routines.TryGetValue(seat, out var routine) && routine.Stage == Stage.Gathering;
    }

    private void TransferNpcOutingSeat(int seat, int from, int destination)
    {
        if (_actors.TryGetLocation(seat, out var location) && location.Room == from)
        {
            _actors.Move(seat, destination, location.Pose);
        }
    }

    private void ResolveNpcOuting(Gathering gathering, int venue)
    {
        // The daytime native result leaves actors off campus until the period reset.
        if (_period == CampusPeriod.Evening || _class.Weekday == DayOfWeek.Sunday)
        {
            ReturnNpcOuting(gathering, venue);
        }

        _social.ApplyNpcOuting(
            gathering.Action,
            gathering.Initiator,
            gathering.Invitees,
            _class,
            _period,
            Draw);
    }

    private bool ContinueNpcHome(Gathering gathering, NpcOutingState state)
    {
        int home = 43 + _class.Roster[gathering.Initiator].Gender;
        if (!state.HomeDeparted)
        {
            if (!gathering.Seats.All(
                seat => _actors.TryGetLocation(seat, out var location) && location.Room == 39 &&
                _routines.TryGetValue(seat, out var routine) && routine.Stage == Stage.Gathering))
            {
                return false;
            }
            // 5A0530 releases the leader towards their own home. The follower shares
            // that destination even when their genders differ; 5A1050 runs once.
            _social.ApplyPairedActivity(
                27,
                gathering.Initiator,
                gathering.Invitees[0],
                Draw);
            state.HomeDeparted = true;
            foreach (int seat in gathering.Seats)
            {
                var plan = new NpcPlan(27, null, home);
                var routine = new Routine(seat, plan, ShouldRun(seat, 39, plan))
                {
                    Gathering = gathering
                };
                _routines[seat] = routine;
                if (!PrepareLeg(routine))
                {
                    // 573E20 retains the home destination when geometry is unavailable.
                    routine.Stage = Stage.PendingRoute;
                    _actors.SetMotion(
                        seat,
                        false,
                        action: 27,
                        partner: gathering.Partner(seat));
                }
            }

            return false;
        }
        if (!gathering.Failed && !gathering.Seats.All(
            seat => _actors.TryGetLocation(seat, out var location) && location.Room == home))
        {
            return false;
        }

        _npcOutings.Remove(gathering);

        return true;
    }

    private void ReturnNpcOuting(Gathering gathering, int venue)
    {
        Transform3D? anchor = _rooms.TryStationAnchor(venue, 1, out var arrival) ? arrival : null;
        foreach (int seat in gathering.Seats)
        {
            if (_actors.TryGetLocation(seat, out var location) && location.Room == venue)
            {
                _actors.Move(seat, 39, anchor ?? location.Pose);
            }
        }
    }
}
