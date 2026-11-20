using Godot;

internal sealed partial class CampusAutonomy
{
    private const int NpcOutingMinimumMilliseconds = 10000;
    private const int NpcPairOutingDelayChoices = 50001;
    private const int NpcGroupOutingDelayChoices = 5001;
    private const double NpcOutingMillisecondsPerSecond = 1000.0;
    private const double NpcGroupDepartureTimeoutSeconds = 30;
    private const int FirstGroupOutingAction = 58;
    private const int GroupGoEatAction = 59;
    private const int LastGroupOutingAction = 60;
    private const int KaraokeVenueRoom = 40;
    private const int HaveFunVenueRoom = 41;
    private const int EatingVenueRoom = 42;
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
        (gathering.Group is null && gathering.ActionId is >= (int)CampusAction.GoHome and <= (int)CampusAction.GoToKaraoke ||
            gathering.Group is not null && gathering.ActionId is >= FirstGroupOutingAction and <= LastGroupOutingAction);
    }

    private bool ContinueNpcOuting(Gathering gathering)
    {
        if (gathering.Failed && gathering.Group is null)
        {
            _npcOutings.Remove(gathering);

            return true;
        }
        if (!_npcOutings.TryGetValue(gathering, out var outingState))
        {
            global::System.Collections.Generic.Dictionary<global::CampusAutonomy.Gathering, global::CampusAutonomy.NpcOutingState> outingStates = _npcOutings;
            global::CampusAutonomy.Gathering outingGathering = gathering;
            outingState = new NpcOutingState(_clock);
            global::CampusAutonomy.NpcOutingState newOutingState = outingState;
            outingStates.Add(outingGathering, newOutingState);
        }

        if (gathering.ActionId == (int)CampusAction.GoHome)
        {
            return ContinueNpcHome(gathering, outingState);
        }

        int venueRoom = gathering.ActionId switch
        {
            (int)CampusAction.HaveFun or FirstGroupOutingAction => HaveFunVenueRoom,
            (int)CampusAction.GoEat or GroupGoEatAction => EatingVenueRoom,
            _ => KaraokeVenueRoom
        };

        return gathering.Group is null
            ? ContinueNpcPairOuting(gathering, outingState, venueRoom)
            : ContinueNpcGroupOuting(gathering, outingState, venueRoom);
    }

    private bool ContinueNpcPairOuting(Gathering gathering, NpcOutingState outingState, int venue)
    {
        // 5AD0F0 latches A.26 and returns before entering phase0, even on readiness.
        if (!outingState.ReadinessLatched)
        {
            QueueNpcOutingStationLegs(gathering, outingState, venue);
            outingState.ReadinessLatched = gathering.Seats.All(
                seat => AtNpcOutingExit(seat, outingState));

            return false;
        }
        switch (outingState.Phase)
        {
            case NpcOutingPhase.Initial:
                InitializeNpcPairOuting(gathering, outingState, venue);

                return false;
            case NpcOutingPhase.Transition:
                AdvanceNpcOutingAtDeadline(outingState, NpcOutingPhase.Activity);

                return false;
            case NpcOutingPhase.Activity:
                ResolveNpcOuting(gathering, venue);
                outingState.Phase = NpcOutingPhase.Complete;

                return false;
            case NpcOutingPhase.Complete:
                break;
        }
        // 5AD0F0 phase3 finalizes on the update after its result effects.
        _npcOutings.Remove(gathering);

        return true;
    }

    private void InitializeNpcPairOuting(Gathering gathering, NpcOutingState outingState, int venue)
    {
        foreach (int participantSeat in gathering.Seats)
        {
            TransferNpcOutingSeat(participantSeat, (int)CampusRoom.Station, venue);
        }
        // Always consumed, including the daytime path that skips phase1.
        outingState.Until = _clock + (NpcOutingMinimumMilliseconds + Draw() % NpcPairOutingDelayChoices) / NpcOutingMillisecondsPerSecond;
        outingState.Phase = _period == CampusPeriod.Evening ? NpcOutingPhase.Transition : NpcOutingPhase.Activity;
    }

    private void AdvanceNpcOutingAtDeadline(NpcOutingState outingState, NpcOutingPhase phase)
    {
        if (_clock >= outingState.Until)
        {
            outingState.Phase = phase;
        }
    }

    private bool ContinueNpcGroupOuting(Gathering gathering, NpcOutingState outingState, int venue)
    {
        switch (outingState.Phase)
        {
            case NpcOutingPhase.Initial:
                // 5A95D0 phase0 sets up movement; it never transfers a venue yet.
                QueueNpcOutingStationLegs(gathering, outingState, venue);
                outingState.Phase = NpcOutingPhase.Transition;

                return false;
            case NpcOutingPhase.Transition:
                return ContinueNpcGroupDeparture(gathering, outingState, venue);
            case NpcOutingPhase.Activity:
                AdvanceNpcOutingAtDeadline(outingState, NpcOutingPhase.Complete);

                return false;
            case NpcOutingPhase.Complete:
            default:
                // Unlike the paired task, group phase3 resolves and finalizes together.
                ResolveNpcOuting(gathering, venue);
                _npcOutings.Remove(gathering);

                return true;
        }
    }

    private bool ContinueNpcGroupDeparture(Gathering gathering, NpcOutingState outingState, int venue)
    {
        QueueNpcOutingStationLegs(gathering, outingState, venue);
        foreach (int participantSeat in gathering.Seats)
        {
            if (AtNpcOutingExit(participantSeat, outingState))
            {
                TransferNpcOutingSeat(participantSeat, (int)CampusRoom.Station, venue);
            }
        }
        // AE0 starts accumulating in phase1, after the setup update.
        if (!gathering.Seats.All(
            seat => _actors.TryGetLocation(seat, out var location) && location.Room == venue) &&
            _clock < outingState.StartedAt + NpcGroupDepartureTimeoutSeconds)
        {
            return false;
        }

        outingState.Until = _clock + (NpcOutingMinimumMilliseconds + Draw() % NpcGroupOutingDelayChoices) / NpcOutingMillisecondsPerSecond;
        outingState.Phase = _period == CampusPeriod.Evening ? NpcOutingPhase.Activity : NpcOutingPhase.Complete;

        return false;
    }

    private void QueueNpcOutingStationLegs(Gathering gathering, NpcOutingState outingState, int venue)
    {
        foreach (int participantSeat in gathering.Seats)
        {
            if (outingState.StationLegs.Contains(participantSeat) || !_actors.TryGetLocation(participantSeat, out var location) || location.Room != (int)CampusRoom.Station ||
                !_routines.TryGetValue(participantSeat, out var routine) || routine.Stage is not (RoutineStage.Gathering or RoutineStage.PendingRoute))
            {
                continue;
            }
            // 4E13B0 first walks the matching MP39_TO_MPxx_00 anchor. Keeping the
            // plan at MP39 lets Stage.Departing signal readiness without teleporting.
            var path = _rooms.PathToStationExit(location.Pose.Origin, venue, NpcOutingDepartureVariant);
            routine.Points.Clear();
            if (QueueLeg(routine, RoutineStage.Departing, path))
            {
                outingState.StationLegs.Add(participantSeat);
            }
            else
            {
                routine.Stage = RoutineStage.PendingRoute;
                _actors.SetMotion(participantSeat, false, actionId: gathering.ActionId);
            }
        }
    }

    private bool AtNpcOutingExit(int participantSeat, NpcOutingState outingState)
    {
        return outingState.StationLegs.Contains(participantSeat) &&
        _actors.TryGetLocation(participantSeat, out var location) && location.Room == (int)CampusRoom.Station &&
        _routines.TryGetValue(participantSeat, out var routine) && routine.Stage == RoutineStage.Gathering;
    }

    private void TransferNpcOutingSeat(int participantSeat, int from, int destination)
    {
        if (_actors.TryGetLocation(participantSeat, out var location) && location.Room == from)
        {
            _actors.Move(participantSeat, destination, location.Pose);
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
            gathering.ActionId,
            gathering.Initiator,
            gathering.Invitees,
            _class,
            _period,
            Draw);
    }

    private bool ContinueNpcHome(Gathering gathering, NpcOutingState outingState)
    {
        int home = AutomaticMaleHomeRoom + _class.Roster[gathering.Initiator].Gender;
        if (!outingState.HomeDeparted)
        {
            if (!gathering.Seats.All(
                seat => _actors.TryGetLocation(seat, out var location) && location.Room == (int)CampusRoom.Station &&
                _routines.TryGetValue(seat, out var routine) && routine.Stage == RoutineStage.Gathering))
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
            outingState.HomeDeparted = true;
            foreach (int participantSeat in gathering.Seats)
            {
                int? leader = participantSeat == gathering.Initiator ? null : gathering.Initiator;
                var homeTravelPlan = new NpcPlan((int)CampusAction.GoHome, leader, home);
                var routine = new Routine(participantSeat, homeTravelPlan, running: true)
                {
                    Gathering = gathering
                };
                _routines[participantSeat] = routine;
                if (routine.FollowsHomeLeader)
                {
                    routine.Stage = RoutineStage.Following;
                }
                else if (!PrepareLeg(routine))
                {
                    // 573E20 retains the home destination when geometry is unavailable.
                    routine.Stage = RoutineStage.PendingRoute;
                    global::CampusPopulation waitingPopulation = _actors;
                    int waitingParticipantSeat = participantSeat;
                    int waitingPartnerSeat = gathering.Partner(participantSeat);
                    waitingPopulation.SetMotion(
                        waitingParticipantSeat,
                        false,
                        actionId: (int)CampusAction.GoHome,
                        partner: waitingPartnerSeat);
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
        foreach (int returningSeat in gathering.Seats)
        {
            if (_actors.TryGetLocation(returningSeat, out var location) && location.Room == venue)
            {
                global::CampusPopulation returnPopulation = _actors;
                int returningParticipantSeat = returningSeat;
                global::Godot.Transform3D stationArrivalPose = anchor ?? location.Pose;
                returnPopulation.Move(returningParticipantSeat, (int)CampusRoom.Station, stationArrivalPose);
            }
        }
    }
}
