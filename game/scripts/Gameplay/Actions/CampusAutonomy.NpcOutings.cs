using Godot;

internal sealed partial class CampusAutonomy
{
    private const int NpcOutingMinimumMilliseconds = 10000;
    private const int NpcPairOutingDelayChoices = 50001;
    private const int NpcGroupOutingDelayChoices = 5001;
    private const double NpcOutingMillisecondsPerSecond = 1000.0;
    private const double NpcGroupDepartureTimeoutSeconds = 30;
    private const int FirstGroupOutingAction = 58;
    private const int LastGroupOutingAction = 60;
    private const int KaraokeVenueRoom = 40;
    private const int HaveFunVenueRoom = 41;
    private const int EatingVenueRoom = 42;
    private const int StationTransferVariant = 0;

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

    private bool UsesNpcPairStationExit(Gathering gathering)
    {
        if (gathering.Group is not null || HasManualPlayer(gathering) && !gathering.ManualPlayerFollowsInitiator)
            return false;

        return gathering.ActionId switch
        {
            (int)CampusAction.GoHome => gathering.ManualPlayerFollowsInitiator,
            >= (int)CampusAction.HaveFun and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward => true,
            _ => false,
        };
    }

    private bool ContinueManualPairStationExit(Gathering gathering)
    {
        // 5A0530 first checks both station room IDs. The other paired outings latch only the initiator's exit readiness.
        if (gathering.ActionId == (int)CampusAction.GoHome && !gathering.Seats.All(IsAtStation))
            return false;

        var outingState = NpcOutingStateFor(gathering);
        if (gathering.ActionId == (int)CampusAction.GoHome && !outingState.HomeDeparted)
        {
            _social.ApplyPairedActivity(gathering.ActionId, gathering.Initiator, _class.PlayerSeat, Draw);
            outingState.HomeDeparted = true;
        }

        int exitRoom = PairStationExitRoom(gathering.ActionId, gathering.Initiator);
        if (!NpcPairStationExitReady(gathering, outingState, exitRoom))
            return false;

        _npcOutings.Remove(gathering);

        return true;

        bool IsAtStation(int seat)
        {
            return _actors.TryGetLocation(seat, out var location) && location.Room == (int)CampusRoom.Station;
        }
    }

    internal int PairStationExitRoom(int actionId, int initiator)
    {
        return actionId switch
        {
            >= (int)CampusAction.HaveFun and <= (int)CampusAction.GoToKaraoke => OutingVenueRoom(actionId),
            _ => AutomaticMaleHomeRoom + _class.Roster[initiator].Gender,
        };
    }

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
        var outingState = NpcOutingStateFor(gathering);

        if (gathering.ActionId == (int)CampusAction.GoHome)
        {
            return ContinueNpcHome(gathering, outingState);
        }

        int venueRoom = OutingVenueRoom(gathering.ActionId);

        return gathering.Group is null
            ? ContinueNpcPairOuting(gathering, outingState, venueRoom)
            : ContinueNpcGroupOuting(gathering, outingState, venueRoom);
    }

    internal static int OutingVenueRoom(int actionId)
    {
        return (CampusAction)actionId switch
        {
            CampusAction.HaveFun or CampusAction.GroupHaveFun => HaveFunVenueRoom,
            CampusAction.GoEat or CampusAction.GroupGoEat => EatingVenueRoom,
            CampusAction.GoToKaraoke or CampusAction.GroupGoToKaraoke => KaraokeVenueRoom,
            _ => throw new ArgumentOutOfRangeException(nameof(actionId)),
        };
    }

    private NpcOutingState NpcOutingStateFor(Gathering gathering)
    {
        if (!_npcOutings.TryGetValue(gathering, out var outingState))
        {
            outingState = new NpcOutingState(_clock);
            _npcOutings.Add(gathering, outingState);
        }

        return outingState;
    }

    private bool NpcPairStationExitReady(Gathering gathering, NpcOutingState outingState, int venue)
    {
        // 5AD0F0 latches A.26 and returns before entering phase0, even on readiness.
        if (outingState.ReadinessLatched)
            return true;

        QueueNpcOutingStationLegs(gathering, outingState, venue);
        outingState.ReadinessLatched = AtNpcOutingExit(gathering.Initiator, outingState);

        return false;
    }

    private bool ContinueNpcPairOuting(Gathering gathering, NpcOutingState outingState, int venue)
    {
        if (!NpcPairStationExitReady(gathering, outingState, venue))
            return false;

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
            TransferNpcPairOutingSeat(participantSeat, venue);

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

    private bool ContinueManualGroupOutingDeparture(Gathering gathering, CampusGroupTask group)
    {
        int venue = OutingVenueRoom(group.ActionId);
        var outingState = NpcOutingStateFor(gathering);
        if (IsManualPlayer(group.Initiator))
            RegroupAtDestination(gathering);

        QueueNpcOutingStationLegs(gathering, outingState, venue);
        if (!IsManualPlayer(group.Initiator))
        {
            // 5A08E0 moves NPCs off campus as each completes their exit while the manual invitee is still walking.
            foreach (int seat in gathering.Seats)
            {
                if (AtNpcOutingExit(seat, outingState))
                    TransferNpcOutingSeat(seat, (int)CampusRoom.Station, venue);
            }
        }

        // The PC-actor variants use the caller's exit-ready flag. The passive
        // variants use the manual invitee's flag. Both time the entire trip.
        double deadline = gathering.PlayerGroupTravelDeadline ?? group.Deadline;
        if (ContinuePlayerGroupStationExit?.Invoke(venue) != true && _clock < deadline)
            return false;

        foreach (int seat in gathering.Seats)
        {
            if (_routines.TryGetValue(seat, out var routine))
                WaitAtDestination(routine);
        }

        _npcOutings.Remove(gathering);

        return true;
    }

    private void QueueNpcOutingStationLegs(Gathering gathering, NpcOutingState outingState, int venue)
    {
        foreach (int participantSeat in gathering.Seats)
        {
            if (outingState.StationLegs.Contains(participantSeat) || !_actors.TryGetLocation(participantSeat, out var location) || location.Room != (int)CampusRoom.Station ||
                !_routines.TryGetValue(participantSeat, out var routine) || routine.FollowsActivityLeader ||
                routine.Stage is not (RoutineStage.Gathering or RoutineStage.PendingRoute))
            {
                continue;
            }
            // 4E13B0 first walks the matching MP39_TO_MPxx_00 anchor. Keeping the
            // plan at MP39 lets Stage.Departing signal readiness without teleporting.
            var path = _rooms.PathToStationExit(location.Pose.Origin, venue, StationTransferVariant);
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

    private Transform3D TransferNpcPairOutingSeat(int participantSeat, int venue)
    {
        _actors.TryGetLocation(participantSeat, out var location);
        _actors.Move(participantSeat, venue, location.Pose);
        var routine = _routines[participantSeat];
        routine.Points.Clear();
        WaitAtDestination(routine);

        return location.Pose;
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

        if (gathering.Group is { PlayerResponded: true } group)
        {
            _social.ApplyGroup(
                group.ActionId,
                group.Initiator,
                group.Participants,
                Draw,
                absencePeriod: CampusSocialState.IsCampusTime(_class, _period) ? _period : null,
                contactsApplied: true);

            return;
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
                if (routine.FollowsActivityLeader)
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
        // 59F8A0 uses the exit's ordinal 0 for the whole group on return.
        Transform3D? anchor = _rooms.TryStationAnchor(venue, StationTransferVariant, out var arrival) ? arrival : null;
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
