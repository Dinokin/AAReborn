using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int NpcOutingMinimumMilliseconds = 10000;
    private const int NpcPairOutingDelayChoices = 50001;
    private const int NpcGroupOutingDelayChoices = 5001;
    private const double NpcOutingMillisecondsPerSecond = 1000.0;
    private const double NpcGroupDepartureTimeoutSeconds = 30;
    private const int StationTransferVariant = 0;
    private readonly Dictionary<Gathering, NpcOutingState> _npcOutings = new(ReferenceEqualityComparer.Instance);

    private bool UsesNpcPairStationExit(Gathering gathering)
    {
        if (gathering.Group is not null || (HasManualPlayer(gathering) && !gathering.ManualPlayerFollowsInitiator))
            return false;

        return gathering.ActionId switch
        {
            (int)CampusAction.GoHome => gathering.ManualPlayerFollowsInitiator,
            >= (int)CampusAction.HaveFun and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward => true,
            _ => false
        };
    }

    private bool ContinueManualPairStationExit(Gathering gathering)
    {
        // 5A0530 first checks both station room IDs. The other paired outings latch only the initiator's exit readiness.
        if (gathering.ActionId == (int)CampusAction.GoHome && !gathering.Seats.All(IsAtStation))
            return false;

        NpcOutingState outingState = NpcOutingStateFor(gathering);

        if (gathering.ActionId == (int)CampusAction.GoHome && !outingState.HomeDeparted)
        {
            _social.ApplyPairedActivity(gathering.ActionId, gathering.Initiator, _class.PlayerSeat, _draw);
            outingState.HomeDeparted = true;
        }

        int exitRoom = PairStationExitRoom(gathering.ActionId, gathering.Initiator);

        if (!NpcPairStationExitReady(gathering, outingState, exitRoom))
            return false;

        _npcOutings.Remove(gathering);

        return true;

        bool IsAtStation(int seat) => _world.Location(seat) is { } location && location.Room == (int)CampusRoom.Station;
    }

    internal int PairStationExitRoom(int actionId, int initiator)
    {
        return actionId switch
        {
            >= (int)CampusAction.HaveFun and <= (int)CampusAction.GoToKaraoke => OutingVenueRoom(actionId),
            _ => (int)CampusRoom.MaleHome + _class.Roster[initiator].Gender
        };
    }

    private bool IsNpcOuting(Gathering gathering) => !HasManualPlayer(gathering) && ((gathering.Group is null && gathering.ActionId is >= (int)CampusAction.GoHome and <= (int)CampusAction.GoToKaraoke) || (gathering.Group is not null && gathering.ActionId is >= (int)CampusAction.GroupHaveFun and <= (int)CampusAction.GroupGoToKaraoke));

    private bool ContinueNpcOuting(Gathering gathering)
    {
        if (gathering.Failed && gathering.Group is null)
        {
            _npcOutings.Remove(gathering);

            return true;
        }

        NpcOutingState outingState = NpcOutingStateFor(gathering);

        if (gathering.ActionId == (int)CampusAction.GoHome)
            return ContinueNpcHome(gathering, outingState);

        int venueRoom = OutingVenueRoom(gathering.ActionId);

        return gathering.Group is null ? ContinueNpcPairOuting(gathering, outingState, venueRoom) : ContinueNpcGroupOuting(gathering, outingState, venueRoom);
    }

    internal static int OutingVenueRoom(int actionId)
    {
        return (CampusAction)actionId switch
        {
            CampusAction.HaveFun or CampusAction.GroupHaveFun => (int)CampusRoom.HaveFunVenue,
            CampusAction.GoEat or CampusAction.GroupGoEat => (int)CampusRoom.EatingVenue,
            CampusAction.GoToKaraoke or CampusAction.GroupGoToKaraoke => (int)CampusRoom.Karaoke,
            _ => throw new ArgumentOutOfRangeException(nameof(actionId))
        };
    }

    private NpcOutingState NpcOutingStateFor(Gathering gathering)
    {
        if (!_npcOutings.TryGetValue(gathering, out NpcOutingState? outingState))
        {
            outingState = new NpcOutingState(Clock);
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
                ResolveNpcOuting(gathering);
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
        outingState.Until = Clock + (NpcOutingMinimumMilliseconds + _draw() % NpcPairOutingDelayChoices) / NpcOutingMillisecondsPerSecond;
        outingState.Phase = _period == CampusPeriod.Evening ? NpcOutingPhase.Transition : NpcOutingPhase.Activity;
    }

    private void AdvanceNpcOutingAtDeadline(NpcOutingState outingState, NpcOutingPhase phase)
    {
        if (Clock >= outingState.Until)
            outingState.Phase = phase;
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
                ContinueNpcGroupDeparture(gathering, outingState, venue);

                return false;
            case NpcOutingPhase.Activity:
                // 574B80 still starts the station exit leg for NPCs who reach the station during the evening hold.
                QueueNpcOutingStationLegs(gathering, outingState, venue);
                AdvanceNpcOutingAtDeadline(outingState, NpcOutingPhase.Complete);

                return false;
            case NpcOutingPhase.Complete:
            default:
                // Unlike the paired task, group phase3 resolves and finalizes together.
                ResolveNpcOuting(gathering);
                _npcOutings.Remove(gathering);

                return true;
        }
    }

    private void ContinueNpcGroupDeparture(Gathering gathering, NpcOutingState outingState, int venue)
    {
        QueueNpcOutingStationLegs(gathering, outingState, venue);

        foreach (int participantSeat in gathering.Seats)
        {
            if (AtNpcOutingExit(participantSeat, outingState))
                TransferNpcOutingSeat(participantSeat, venue);
        }

        // AE0 starts accumulating in phase1, after the setup update.
        if (!gathering.Seats.All(seat => _world.Location(seat) is { } location && location.Room == venue) && Clock < outingState.StartedAt + NpcGroupDepartureTimeoutSeconds)
            return;

        outingState.Until = Clock + (NpcOutingMinimumMilliseconds + _draw() % NpcGroupOutingDelayChoices) / NpcOutingMillisecondsPerSecond;
        outingState.Phase = _period == CampusPeriod.Evening ? NpcOutingPhase.Activity : NpcOutingPhase.Complete;
    }

    private bool ContinueManualGroupOutingDeparture(Gathering gathering, CampusGroupTask group)
    {
        int venue = OutingVenueRoom(group.ActionId);
        NpcOutingState outingState = NpcOutingStateFor(gathering);

        QueueNpcOutingStationLegs(gathering, outingState, venue);

        // DEVIATION: original departs on PC readiness and can transfer NPCs individually. Wait together at the exit so late arrivals join the outing.
        double deadline = gathering.PlayerGroupTravelDeadline ?? group.Deadline;

        if (Clock < deadline)
        {
            if (ContinuePlayerGroupStationExit?.Invoke(venue) != true)
                return false;

            foreach (int seat in gathering.Seats)
            {
                if (seat != _class.PlayerSeat && !AtNpcOutingExit(seat, outingState))
                    return false;
            }
        }

        foreach (int seat in gathering.Seats)
        {
            if (_routines.TryGetValue(seat, out Routine? routine))
                WaitAtDestination(routine);
        }

        _npcOutings.Remove(gathering);

        return true;
    }

    private void QueueNpcOutingStationLegs(Gathering gathering, NpcOutingState outingState, int venue)
    {
        foreach (int participantSeat in gathering.Seats)
        {
            if (outingState.StationLegs.Contains(participantSeat) || _world.Location(participantSeat) is not { } location || location.Room != (int)CampusRoom.Station || !_routines.TryGetValue(participantSeat, out Routine? routine) || routine.FollowsActivityLeader || routine.Stage is not (RoutineStage.Gathering or RoutineStage.PendingRoute))
                continue;

            // 4E13B0 walks to a matching station exit before reporting departure readiness.
            IReadOnlyList<Vector3> path = _world.Routes.PathToActivityStationExit(location.Pose.Origin, venue, _draw);
            routine.Points.Clear();

            if (QueueLeg(routine, RoutineStage.Departing, path))
            {
                outingState.StationLegs.Add(participantSeat);
            }
            else
            {
                routine.Stage = RoutineStage.PendingRoute;

                _world.SetMotion(participantSeat, new CampusActorMotion(false)
                {
                    Action = gathering.ActionId
                });
            }
        }
    }

    private bool AtNpcOutingExit(int participantSeat, NpcOutingState outingState) => outingState.StationLegs.Contains(participantSeat) && _world.Location(participantSeat) is { } location && location.Room == (int)CampusRoom.Station && _routines.TryGetValue(participantSeat, out Routine? routine) && routine.Stage == RoutineStage.Gathering;

    private Transform3D TransferNpcPairOutingSeat(int participantSeat, int venue)
    {
        CampusActorLocation location = _world.Location(participantSeat).GetValueOrDefault();
        _world.Move(participantSeat, venue, location.Pose);
        Routine routine = _routines[participantSeat];
        routine.Points.Clear();
        WaitAtDestination(routine);

        return location.Pose;
    }

    private void TransferNpcOutingSeat(int participantSeat, int destination)
    {
        if (_world.Location(participantSeat) is { } location && location.Room == (int)CampusRoom.Station)
            _world.Move(participantSeat, destination, location.Pose);
    }

    private void ResolveNpcOuting(Gathering gathering)
    {
        // The daytime native result leaves actors off campus until the period reset.
        if (_period == CampusPeriod.Evening || _class.Weekday == DayOfWeek.Sunday)
            ReturnNpcOuting(gathering);

        if (gathering.Group is { PlayerResponded: true } group)
        {
            _social.ApplyGroup(group.ActionId, group.Initiator, group.Participants, _draw, absencePeriod: CampusSocialState.IsCampusTime(_class, _period) ? _period : null, contactsApplied: true);

            return;
        }

        _social.ApplyNpcOuting(gathering.ActionId, gathering.Initiator, gathering.Invitees, _class, _period, _draw);
    }

    private bool ContinueNpcHome(Gathering gathering, NpcOutingState outingState)
    {
        int home = (int)CampusRoom.MaleHome + _class.Roster[gathering.Initiator].Gender;

        if (!outingState.HomeDeparted)
        {
            if (!gathering.Seats.All(seat => _world.Location(seat) is { } location && location.Room == (int)CampusRoom.Station && _routines.TryGetValue(seat, out Routine? routine) && routine.Stage == RoutineStage.Gathering))
                return false;

            // 5A0530 releases the leader towards their own home. The follower shares
            // that destination even when their genders differ; 5A1050 runs once.
            int initiator = gathering.Initiator;
            int partner = gathering.Invitees[0];
            _social.ApplyPairedActivity((int)CampusAction.GoHome, initiator, partner, _draw);
            outingState.HomeDeparted = true;

            foreach (int participantSeat in gathering.Seats)
            {
                int? leader = participantSeat == gathering.Initiator ? null : gathering.Initiator;
                var homeTravelPlan = new NpcPlan((int)CampusAction.GoHome, leader, home);

                var routine = new Routine(participantSeat, homeTravelPlan, true)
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
                    int waitingPartnerSeat = gathering.Partner(participantSeat);

                    _world.SetMotion(participantSeat, new CampusActorMotion(false)
                    {
                        Action = (int)CampusAction.GoHome,
                        Partner = waitingPartnerSeat
                    });
                }
            }

            return false;
        }

        if (!gathering.Failed && !gathering.Seats.All(seat => _world.Location(seat) is { } location && location.Room == home))
            return false;

        _npcOutings.Remove(gathering);

        return true;
    }

    private void ReturnNpcOuting(Gathering gathering)
    {
        // 59EF20 transfers every task member, including anyone still en route when the deadline wins.
        _world.PlaceOutingStationReturn(new StationDeparture(gathering.ActionId, gathering.Initiator, gathering.Invitees), true, _draw);

        foreach (int returningSeat in gathering.Seats)
        {
            if (_routines.TryGetValue(returningSeat, out Routine? routine))
            {
                routine.Points.Clear();
                WaitAtDestination(routine);
            }
        }
    }

    internal void FollowPlayerToStationExit(int companionSeat, int actionId)
    {
        if (_world.Location(companionSeat) is not { } location || location.Room != (int)CampusRoom.Station)
            return;

        var plan = new NpcPlan(actionId, _class.PlayerSeat, (int)CampusRoom.Station);

        _routines[companionSeat] = new Routine(companionSeat, plan, true)
        {
            TravelOnly = true,
            Stage = RoutineStage.Following
        };
    }

    internal void ReleaseStationDeparture(StationDeparture departure)
    {
        if (departure.Initiator != _class.PlayerSeat)
            return;

        foreach (int seat in departure.Participants)
        {
            if (_routines.TryGetValue(seat, out Routine? routine) && routine is { TravelOnly: true, Gathering: null, Plan.Room: (int)CampusRoom.Station } && routine.Plan.Action == departure.ActionId && routine.Plan.TargetSeat == departure.Initiator)
                Finish(routine);
        }
    }

    internal enum NpcOutingPhase
    {
        Initial = 0,
        Transition = 1,
        Activity = 2,
        Complete = 3
    }

    private sealed class NpcOutingState(double startedAt)
    {
        internal readonly double StartedAt = startedAt;
        internal readonly HashSet<int> StationLegs = [];
        internal bool HomeDeparted;
        internal NpcOutingPhase Phase;
        internal bool ReadinessLatched;
        internal double Until;
    }
}