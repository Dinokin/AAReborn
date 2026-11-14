using Godot;

internal sealed partial class CampusAutonomy
{
    private const int NpcOutingMinimumMilliseconds = 10000;
    private const int NpcPairOutingDelayChoices = 50001;
    private const int NpcGroupOutingDelayChoices = 5001;
    private const double NpcOutingMillisecondsPerSecond = 1000.0;
    private const double NpcGroupDepartureTimeoutSeconds = 30;
    private const int FirstNativeGroupOutingAction = 58;
    private const int NativeGroupEatingAction = 59;
    private const int LastNativeGroupOutingAction = 60;
    private const int NativeOutingVenue40 = 40;
    private const int NativeOutingVenue41 = 41;
    private const int NativeOutingVenue42 = 42;
    private const int NpcOutingDepartureVariant = 0;
    private const int NpcOutingArrivalVariant = 1;

    private enum NpcOutingPhase
    {
        Initial = 0,
        Transition = 1,
        Activity = 2,
        Complete = 3,
    }

    private sealed class NpcOutingState(double startedAt)
    {
        internal readonly double StartedAt = startedAt;
        internal readonly HashSet<int> StationLegs = [];
        internal NpcOutingPhase Phase;
        internal bool ReadinessLatched;
        internal bool HomeDeparted;
        internal double Until;
    }

    private readonly Dictionary<Gathering, NpcOutingState> _npcOutings = [];

    private bool IsNpcOuting(Gathering gathering)
    {
        return !HasManualPlayer(gathering) &&
        (gathering.Group is null && gathering.Action is >= (int)CampusAction.GoHome and <= (int)CampusAction.GoToKaraoke ||
            gathering.Group is not null && gathering.Action is >= FirstNativeGroupOutingAction and <= LastNativeGroupOutingAction);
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
            global::System.Collections.Generic.Dictionary<global::CampusAutonomy.Gathering, global::CampusAutonomy.NpcOutingState> receiverNpcOutings = _npcOutings;
            global::CampusAutonomy.Gathering computedKey = gathering;
            state = new NpcOutingState(_clock);
            global::CampusAutonomy.NpcOutingState computedValue = state;
            receiverNpcOutings.Add(computedKey, computedValue);
        }

        if (gathering.Action == (int)CampusAction.GoHome)
        {
            return ContinueNpcHome(gathering, state);
        }

        int venue = gathering.Action switch
        {
            (int)CampusAction.HaveFun or FirstNativeGroupOutingAction => NativeOutingVenue41,
            (int)CampusAction.GoEat or NativeGroupEatingAction => NativeOutingVenue42,
            _ => NativeOutingVenue40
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
            case NpcOutingPhase.Initial:
                InitializeNpcPairOuting(gathering, state, venue);

                return false;
            case NpcOutingPhase.Transition:
                AdvanceNpcOutingAtDeadline(state, NpcOutingPhase.Activity);

                return false;
            case NpcOutingPhase.Activity:
                ResolveNpcOuting(gathering, venue);
                state.Phase = NpcOutingPhase.Complete;

                return false;
            case NpcOutingPhase.Complete:
                break;
        }
        // 5AD0F0 phase3 finalizes on the update after its result effects.
        _npcOutings.Remove(gathering);

        return true;
    }

    private void InitializeNpcPairOuting(Gathering gathering, NpcOutingState state, int venue)
    {
        foreach (int seat in gathering.Seats)
        {
            TransferNpcOutingSeat(seat, (int)CampusRoom.Station, venue);
        }
        // Always consumed, including the daytime path that skips phase1.
        state.Until = _clock + (NpcOutingMinimumMilliseconds + Draw() % NpcPairOutingDelayChoices) / NpcOutingMillisecondsPerSecond;
        state.Phase = _period == CampusPeriod.Evening ? NpcOutingPhase.Transition : NpcOutingPhase.Activity;
    }

    private void AdvanceNpcOutingAtDeadline(NpcOutingState state, NpcOutingPhase phase)
    {
        if (_clock >= state.Until)
        {
            state.Phase = phase;
        }
    }

    private bool ContinueNpcGroupOuting(Gathering gathering, NpcOutingState state, int venue)
    {
        switch (state.Phase)
        {
            case NpcOutingPhase.Initial:
                // 5A95D0 phase0 sets up movement; it never transfers a venue yet.
                QueueNpcOutingStationLegs(gathering, state, venue);
                state.Phase = NpcOutingPhase.Transition;

                return false;
            case NpcOutingPhase.Transition:
                return ContinueNpcGroupDeparture(gathering, state, venue);
            case NpcOutingPhase.Activity:
                AdvanceNpcOutingAtDeadline(state, NpcOutingPhase.Complete);

                return false;
            case NpcOutingPhase.Complete:
            default:
                // Unlike the paired task, group phase3 resolves and finalizes together.
                ResolveNpcOuting(gathering, venue);
                _npcOutings.Remove(gathering);

                return true;
        }
    }

    private bool ContinueNpcGroupDeparture(Gathering gathering, NpcOutingState state, int venue)
    {
        QueueNpcOutingStationLegs(gathering, state, venue);
        foreach (int seat in gathering.Seats)
        {
            if (AtNpcOutingExit(seat, state))
            {
                TransferNpcOutingSeat(seat, (int)CampusRoom.Station, venue);
            }
        }
        // AE0 starts accumulating in phase1, after the setup update.
        if (!gathering.Seats.All(
            seat => _actors.TryGetLocation(seat, out var location) && location.Room == venue) &&
            _clock < state.StartedAt + NpcGroupDepartureTimeoutSeconds)
        {
            return false;
        }

        state.Until = _clock + (NpcOutingMinimumMilliseconds + Draw() % NpcGroupOutingDelayChoices) / NpcOutingMillisecondsPerSecond;
        state.Phase = _period == CampusPeriod.Evening ? NpcOutingPhase.Activity : NpcOutingPhase.Complete;

        return false;
    }

    private void QueueNpcOutingStationLegs(Gathering gathering, NpcOutingState state, int venue)
    {
        foreach (int seat in gathering.Seats)
        {
            if (state.StationLegs.Contains(seat) || !_actors.TryGetLocation(seat, out var location) || location.Room != (int)CampusRoom.Station ||
                !_routines.TryGetValue(seat, out var routine) || routine.Stage is not (Stage.Gathering or Stage.PendingRoute))
            {
                continue;
            }
            // 4E13B0 first walks the matching MP39_TO_MPxx_00 anchor. Keeping the
            // plan at MP39 lets Stage.Departing signal readiness without teleporting.
            var path = _rooms.PathToStationExit(location.Pose.Origin, venue, NpcOutingDepartureVariant);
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
        _actors.TryGetLocation(seat, out var location) && location.Room == (int)CampusRoom.Station &&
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
        int home = AutomaticFirstHomeRoom + _class.Roster[gathering.Initiator].Gender;
        if (!state.HomeDeparted)
        {
            if (!gathering.Seats.All(
                seat => _actors.TryGetLocation(seat, out var location) && location.Room == (int)CampusRoom.Station &&
                _routines.TryGetValue(seat, out var routine) && routine.Stage == Stage.Gathering))
            {
                return false;
            }
            // 5A0530 releases the leader towards their own home. The follower shares
            // that destination even when their genders differ; 5A1050 runs once.
            var social = _social;
            int initiator = gathering.Initiator;
            int partner = gathering.Invitees[0];
            social.ApplyPairedActivity(
                (int)CampusAction.GoHome,
                initiator,
                partner,
                Draw);
            state.HomeDeparted = true;
            foreach (int seat in gathering.Seats)
            {
                var plan = new NpcPlan((int)CampusAction.GoHome, null, home);
                int computedSeat = seat;
                global::NpcPlan computedPlan = plan;
                bool computedRunning = ShouldRun(seat, (int)CampusRoom.Station, plan);
                var routine = new Routine(computedSeat, computedPlan, computedRunning)
                {
                    Gathering = gathering
                };
                _routines[seat] = routine;
                if (!PrepareLeg(routine))
                {
                    // 573E20 retains the home destination when geometry is unavailable.
                    routine.Stage = Stage.PendingRoute;
                    global::CampusPopulation receiverActors = _actors;
                    int computedSeat2 = seat;
                    int computedPartner = gathering.Partner(seat);
                    receiverActors.SetMotion(
                        computedSeat2,
                        false,
                        action: (int)CampusAction.GoHome,
                        partner: computedPartner);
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
        Transform3D? anchor = _rooms.TryStationAnchor(venue, NpcOutingArrivalVariant, out var arrival) ? arrival : null;
        foreach (int seat in gathering.Seats)
        {
            if (_actors.TryGetLocation(seat, out var location) && location.Room == venue)
            {
                global::CampusPopulation receiverActors2 = _actors;
                int computedSeat3 = seat;
                global::Godot.Transform3D computedPose = anchor ?? location.Pose;
                receiverActors2.Move(computedSeat3, (int)CampusRoom.Station, computedPose);
            }
        }
    }
}
