using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private CampusGroupContext GroupContext => new(_class, _social, _draw, Clock)
    {
        Reachable = _world.Routes.HasExit
    };

    private static bool IsPairedActivity(int action) => action is >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.RequestMassage or >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter or (int)CampusAction.LewdReward or (int)CampusAction.SpecialDoorEncounter or (int)CampusAction.PromisedDate;

    // Destinations for the original With and WithNonChat tasks (59CCE0).
    internal int PairDestination(int action, int initiator, int currentRoom)
    {
        return action switch
        {
            >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.ChatLewdTopics => currentRoom,
            (int)CampusAction.StudyTogether => (int)CampusRoom.Library,
            (int)CampusAction.DoSports => (int)CampusRoom.AthleticField,
            (int)CampusAction.DoClubActivity => CampusSchedule.ClubRoomId(initiator, _class),
            (int)CampusAction.Massage or (int)CampusAction.RequestMassage => currentRoom,
            (int)CampusAction.GoToClass => (int)CampusRoom.Classroom,
            (int)CampusAction.HaveLunch => (int)CampusRoom.Rooftop,
            (int)CampusAction.TakeRest => (int)CampusRoom.Courtyard,
            (int)CampusAction.GoHome => (int)CampusRoom.Station,
            >= (int)CampusAction.HaveFun and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward => (int)CampusRoom.Station,
            (int)CampusAction.SpecialDoorEncounter => (int)CampusRoomRules.StagingRoom((CampusRoom)currentRoom, initiator, _class.Roster[initiator].Gender),
            (int)CampusAction.PromisedDate => (int)CampusRoom.MaleHome + _class.Roster[initiator].Gender,
            >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter => NoRoutineRoom,
            _ => NoRoutineRoom
        };
    }

    private bool StartPairedActivity(Routine routine)
    {
        NpcPlan plan = routine.Plan;

        if (!IsPairedActivity(plan.Action) || plan.TargetSeat is not { } partnerSeat || _world.Location(routine.Seat) is not { } actor)
            return false;

        // NPC-only WithNonChat actions use 59CCE0 for the destination and 5ACF80 for arrival.
        int destination = PairDestination(plan.Action, routine.Seat, actor.Room);
        int[] invitees = [partnerSeat];
        var gathering = new Gathering(plan.Action, routine.Seat, destination, invitees, null);
        StartGathering(gathering);

        return true;
    }

    private void RemoveCancelledGathering(Gathering gathering)
    {
        _gatherings.Remove(gathering);
        _npcOutings.Remove(gathering);
        _npcGathers.Remove(gathering);
    }

    private bool IsUnavailableForGroup(int candidateSeat)
    {
        CampusAiActivity activity = ReadAiActivity(candidateSeat);

        return activity.CanBeContacted == false || activity.IsEncounterActive || activity.PreserveActivity || activity.InteractionLocked || activity.HasGroupEncounterPairContext || activity.ActionId is (int)CampusAction.SpecialDoorEncounter or (int)CampusAction.PromisedDate || _manualInteractionSeats.Contains(candidateSeat);
    }

    private void StartGathering(Gathering gathering)
    {
        if (gathering.ActionId == (int)CampusAction.GroupEncounter)
        {
            StartEncounterGathering(gathering);

            return;
        }

        _gatherings.Add(gathering);

        if (gathering.Group is { ActionId: >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupGoToKaraoke } proposal && IsManualPlayer(proposal.Initiator))
            BeginPlayerGroupProposal(gathering, proposal);

        if (gathering.Group is { ActionId: (int)CampusAction.GroupBefriend or (int)CampusAction.GatherAround } group)
        {
            if (HasManualPlayer(gathering) && !group.PlayerResponded)
            {
                int announcementSpeakerSeat = group.Initiator;
                int announcementRow = group.ActionId == (int)CampusAction.GroupBefriend ? CampusConversationLines.GroupInvitationRow(group.ActionId) : NpcGatherAnnouncementRow;
                PlayGroupSpeech(gathering, announcementSpeakerSeat, announcementRow, group.SubjectSeat);
            }

            if (IsManualPlayer(group.Initiator) && (group.ActionId == (int)CampusAction.GatherAround || group.SubjectSeat.HasValue))
            {
                // 5A5440 calls immediately. 5A4F80 calls once the subject has been selected.
                if (gathering.PendingVoice is { } voice)
                    voice.WhenStarted(CallGroup);
                else
                    CallGroup();

                void CallGroup()
                {
                    PlayerGroupCall?.Invoke();
                }
            }

            if (!IsNpcGather(gathering))
                _social.BeginSocialGathering(group, _draw);

            gathering.WaitingToGather = group.ActionId == (int)CampusAction.GatherAround;
        }

        var plan = new NpcPlan(gathering.ActionId, null, gathering.DestinationRoom);

        foreach (int participantSeat in gathering.Seats)
        {
            if (UsesManualRoute(gathering, participantSeat))
                continue;

            // 59CCE0 assigns the group's action and destination before 575E10
            // selects locomotion. Group travel must use that same gait rule.
            int participantRoom = _world.Location(participantSeat) is { } location ? location.Room : gathering.DestinationRoom;

            // With and WithNonChat (5AA6C0, 5ACBF0) assign their traveling invitee to 59D010.
            NpcPlan participantPlan = gathering.Group is null && UsesPairedFollower(gathering.ActionId) && participantSeat != gathering.Initiator
                ? plan with
                {
                    TargetSeat = gathering.Initiator
                }
                : plan;

            bool startsAtStationExit = participantRoom == (int)CampusRoom.Station && (UsesNpcPairStationExit(gathering) || CampusGroupRules.IsOuting(gathering.ActionId));
            bool participantRuns = !startsAtStationExit && ShouldRun(participantSeat, participantRoom, participantPlan);

            var routine = new Routine(participantSeat, participantPlan, participantRuns)
            {
                Gathering = gathering
            };

            _routines[participantSeat] = routine;

            if (routine.FollowsActivityLeader)
                routine.Stage = RoutineStage.Following;
            else if (gathering.WaitingToGather || gathering.WaitingForPlayerGroupProposal)
                WaitAtDestination(routine);
            else
                PrepareGatheringLeg(routine, gathering);
        }
    }

    private static bool UsesPairedFollower(int actionId) => actionId is >= (int)CampusAction.StudyTogether and <= (int)CampusAction.DoClubActivity or >= (int)CampusAction.GoToClass and <= (int)CampusAction.StudyAtHomeWithEncounter or >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter or (int)CampusAction.FollowMe or (int)CampusAction.LewdReward or (int)CampusAction.SpecialDoorEncounter or (int)CampusAction.PromisedDate;

    internal bool ManualPlayerFollowsInvitation(CampusSocialOutcome outcome) =>
        // 5AA8AE falls through from dialogue setup to 59CCE0 and 59D010; a manual promised date uses its own fade.
        IsManualPlayer(outcome.RecipientSeat) && outcome.Action != (int)CampusAction.PromisedDate && UsesPairedFollower(outcome.Action);

    private bool UsesManualRoute(Gathering gathering, int participantSeat) => participantSeat == _class.PlayerSeat && HasManualPlayer(gathering) && !gathering.ManualPlayerFollowsInitiator;

    private void PrepareGatheringLeg(Routine routine, Gathering gathering)
    {
        if (PrepareLeg(routine))
            return;

        if (IsNpcGather(gathering) || IsNpcOuting(gathering))
        {
            routine.Stage = RoutineStage.PendingRoute;

            _world.SetMotion(routine.Seat, new CampusActorMotion(false)
            {
                Action = routine.Plan.Action
            });

            return;
        }

        gathering.Failed = true;
        WaitAtDestination(routine);
    }

    private void CompleteGatherings()
    {
        foreach (Gathering gathering in _gatherings.ToArray())
        {
            if (gathering.PresentingResult)
                continue;

            if (!StartPreparedGroupVoice(gathering))
                continue;

            if (gathering.ActionId == (int)CampusAction.GroupEncounter)
            {
                ContinueEncounterGathering(gathering);

                continue;
            }

            int? activityOutcomeTier = null;

            if (IsNpcOuting(gathering))
            {
                if (!ContinueNpcOuting(gathering))
                    continue;
            }
            else if (IsNpcGather(gathering))
            {
                if (!ContinueNpcGather(gathering))
                    continue;
            }
            else if (gathering.ActionId == (int)CampusAction.SpecialDoorEncounter && !gathering.Failed)
            {
                // 5ABE90 and 5AD0F0 latch the initiator's completed special exit.
                if (gathering.VisitReturnPoses is null && !Arrived(gathering.Initiator))
                    continue;

                if (!HasManualPlayer(gathering) && !CompleteNpcSpecialDoor(gathering))
                    continue;
            }
            else if (gathering.ManualPlayerFollowsInitiator && UsesNpcPairStationExit(gathering) && !gathering.Failed)
            {
                if (!ContinueManualPairStationExit(gathering))
                    continue;
            }
            else if (gathering.Group is { } group)
            {
                if (gathering.PlayerGroupCallUntil is { } callUntil && Clock >= callUntil)
                    BeginPlayerGroupListening(gathering, group);

                if (Clock < gathering.GroupSpeechUntil)
                    continue;

                if (gathering.WaitingForPlayerGroupProposal && !AdvancePlayerGroupProposal(gathering, group))
                    continue;

                bool playerGroupEnded = IsManualPlayer(group.Initiator) && group.ActionId is >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupGoToKaraoke && !gathering.PlayerGroupTravelDeadline.HasValue;

                if (!playerGroupEnded && CampusGroupRules.IsOuting(group.ActionId) && !ContinueManualGroupOutingDeparture(gathering, group))
                    continue;

                if (!playerGroupEnded && !gathering.GroupTravelComplete && UsesGroupRoomPlacement(gathering))
                {
                    // 5A5EB0 and 5A6350 update local movement and following before the room-readiness check.
                    RegroupAtDestination(gathering);

                    if (!group.IsComplete(Clock, Arrived, gathering.PlayerGroupTravelDeadline))
                        continue;

                    gathering.GroupTravelComplete = true;
                }

                if (gathering.WaitingToGather)
                {
                    // 5A5440 assigns the group room through 59CCE0 after the second voice line.
                    if (BeginGroupReply(gathering, group))
                        continue;

                    gathering.WaitingToGather = false;

                    foreach (int participant in gathering.Invitees)
                    {
                        if (_routines.TryGetValue(participant, out Routine? invitee))
                            PrepareGatheringLeg(invitee, gathering);
                    }
                }

                // Gather Around releases the invitation when routes are assigned; introduction stays local.
                if (!playerGroupEnded)
                {
                    if (WaitForPlayerEffort())
                        continue;

                    if (UsesGroupRoomPlacement(gathering) && HasManualPlayer(gathering) && PlayerActivityResultRequested is { } presentGroupResult)
                    {
                        gathering.PresentingResult = true;
                        presentGroupResult(gathering.ActionId, gathering.Initiator, ResolvePresentedResult, ReleasePresentedResult);

                        continue;
                    }

                    if (group.ActionId == (int)CampusAction.GroupBefriend && BeginGroupReply(gathering, group))
                        continue;

                    if (group.ActionId == (int)CampusAction.GroupBefriend)
                        _social.CompleteFriendIntroduction(group, _draw);
                    else if (group.ActionId <= (int)CampusAction.GroupTakeRest)
                        activityOutcomeTier = ResolveGroupResult(group);
                }
            }
            else if (!gathering.Failed)
            {
                bool npcOnlyHomeStudy = gathering.ActionId is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward && !HasManualPlayer(gathering);

                if (!npcOnlyHomeStudy && !gathering.Seats.All(Arrived))
                    continue;

                if (npcOnlyHomeStudy && !CompleteNpcHomeStudy(gathering))
                    continue;

                if (gathering.ActionId == (int)CampusAction.FollowMe && !ContinueFollowRoomWalk(gathering))
                    continue;

                if (WaitForPlayerEffort())
                    continue;

                if (HasManualPlayer(gathering) && PlayerActivityResultRequested is { } presentResult && gathering.ActionId is >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.ChatLewdTopics or (int)CampusAction.HaveLunch or (int)CampusAction.TakeRest)
                {
                    // 5AACC0 waits for full black before the result and holds the pair until the reveal ends.
                    gathering.PresentingResult = true;
                    presentResult(gathering.ActionId, gathering.Initiator, ResolvePresentedResult, ReleasePresentedResult);

                    continue;
                }

                if (gathering.ActionId == (int)CampusAction.PromisedDate)
                {
                    // 5AD600 uses the covered station return only when the pair includes Auto-PC.
                    if (AutoPlayerActive && gathering.Includes(_class.PlayerSeat) && AutomaticDateReturnRequested is { } returnDate)
                    {
                        gathering.PresentingResult = true;
                        returnDate(gathering.Partner(_class.PlayerSeat), ResolveDateResult, ReleasePresentedResult);

                        continue;
                    }

                    activityOutcomeTier = ResolveDateResult();
                }
                else if (npcOnlyHomeStudy && gathering.ActionId is (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)
                {
                    int partner = gathering.Invitees[0];
                    var homeStudyEncounterRequest = new CampusEncounterRequest(gathering.ActionId, gathering.Initiator, partner, (int)CampusRoom.Station, CampusEncounterRoute.Invitation);
                    IReadOnlyList<EncounterStyle> styles = OriginalEncounterCatalog.LoadStyles(_callbacks.ReadMember);
                    _social.SimulateEncounterSession(homeStudyEncounterRequest, _class.CycleDay, styles, _draw);
                }
                else if (gathering.ActionId != (int)CampusAction.FollowMe && (npcOnlyHomeStudy || gathering.ActionId is not (>= (int)CampusAction.HaveFun and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)) && !(HasManualPlayer(gathering) && gathering.ActionId is >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter))
                {
                    int completedAction = gathering.ActionId;
                    int initiator = gathering.Initiator;
                    int invitee = gathering.Invitees[0];
                    activityOutcomeTier = _social.ApplyPairedActivity(completedAction, initiator, invitee, _draw, gathering.PlayerChoice);
                }
            }

            ReleaseGathering(gathering);

            if (HasManualPlayer(gathering))
                if (PlayerActivityFinished is { } finished)
                {
                    int completedAction = gathering.ActionId;
                    int initiator = gathering.Initiator;
                    IReadOnlyList<int> invitees = gathering.Invitees;

                    bool activityAccepted = gathering.Group?.ActionId switch
                    {
                        (int)CampusAction.GroupBefriend or (int)CampusAction.GatherAround => gathering.Invitees.Count > 0,
                        (int)CampusAction.GroupEncounter => gathering.Group.Encounters.Count > 0,
                        >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupGoToKaraoke when IsManualPlayer(gathering.Initiator) => gathering.PlayerGroupTravelDeadline.HasValue,
                        _ => gathering.Group is not null || !gathering.Failed
                    };

                    finished(new CampusActivityResult(completedAction, initiator, invitees, activityAccepted)
                    {
                        Outcome = activityOutcomeTier
                    });
                }

            if (!gathering.Failed && gathering.DeferredFollowCommand is { } command)
                ResumeFollowCommand(gathering, command);

            if (gathering.Group is { ActionId: (int)CampusAction.GroupEncounter, Encounters.Count: > 0 } encounterGroup)
                EncountersReady?.Invoke(encounterGroup.Encounters);

            int? ResolvePresentedResult()
            {
                if (!_gatherings.Contains(gathering))
                    return null;

                return gathering.Group is { } group ? ResolveGroupResult(group) : _social.ApplyPairedActivity(gathering.ActionId, gathering.Initiator, gathering.Invitees[0], _draw);
            }

            int? ResolveGroupResult(CampusGroupTask group) => _social.ApplyGroup(group.ActionId, group.Initiator, group.Participants, _draw, gathering.PlayerChoice, contactsApplied: group.PlayerResponded);

            int? ResolveDateResult() => _gatherings.Contains(gathering) ? _social.CompletePromisedDate(gathering.Initiator, gathering.Invitees[0], _draw) : null;

            void ReleasePresentedResult()
            {
                if (_gatherings.Contains(gathering))
                    ReleaseGathering(gathering);
            }

            bool Arrived(int participantSeat)
            {
                if (UsesGroupRoomPlacement(gathering))
                    return TryTargetLocation(participantSeat, out CampusActorLocation participant) && participant.Room == gathering.DestinationRoom;

                if (UsesManualRoute(gathering, participantSeat))
                    return _callbacks.PlayerArrived(gathering.DestinationRoom);

                return _world.Location(participantSeat) is { } location && location.Room == gathering.DestinationRoom && ((participantSeat != gathering.Initiator && !HasManualPlayer(gathering)) || _routines[participantSeat].Stage == RoutineStage.Gathering);
            }

            bool WaitForPlayerEffort()
            {
                if (!HasManualPlayer(gathering) || gathering.PlayerChoice.HasValue || gathering.ActionId is not (>= (int)CampusAction.StudyTogether and <= (int)CampusAction.Massage or (int)CampusAction.RequestMassage or >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupDoClubActivity) || PlayerEffortRequested is null)
                    return false;

                if (!gathering.WaitingForChoice)
                {
                    gathering.WaitingForChoice = true;
                    Action<int, int, int> requested = PlayerEffortRequested!;
                    int effortAction = gathering.ActionId;
                    int initiator = gathering.Initiator;
                    int invitee = gathering.Invitees[0];
                    requested.Invoke(effortAction, initiator, invitee);
                }

                return true;
            }
        }
    }

    internal void StopGroupArrival()
    {
        foreach (Gathering gathering in _gatherings)
        {
            if (!gathering.GroupTravelComplete || !UsesGroupRoomPlacement(gathering) || !HasManualPlayer(gathering))
                continue;

            // 59D810 issues idle commands and turns the caller once the fade is black.
            foreach (int seat in gathering.Seats)
            {
                if (!_routines.TryGetValue(seat, out Routine? routine) || !ReferenceEquals(routine.Gathering, gathering))
                    continue;

                routine.Points.Clear();

                routine.Plan = routine.Plan with
                {
                    TargetSeat = null
                };

                WaitAtDestination(routine);
            }

            TurnActorInPlace(gathering.Initiator, _draw() % CampusIdleRules.TurnStepChoices);

            return;
        }
    }

    private void ReleaseGathering(Gathering gathering)
    {
        foreach (int participantSeat in gathering.Seats)
        {
            if (!_routines.TryGetValue(participantSeat, out Routine? routine) || !ReferenceEquals(routine.Gathering, gathering))
                continue;

            bool trackingGroupLeader = UsesGroupRoomPlacement(gathering) && routine.Plan.TargetSeat.HasValue;
            routine.Gathering = null;

            if (routine.Stage == RoutineStage.Gathering || trackingGroupLeader || (participantSeat == _class.PlayerSeat && gathering.ManualPlayerFollowsInitiator))
            {
                Finish(routine);
            }
            else
            {
                // 59EB90 clears the action even when a participant keeps walking.
                routine.Plan = routine.Plan with
                {
                    Action = (int)CampusAction.None,
                    TargetSeat = null,
                    AboutSeat = null
                };

                routine.MotionActionId = (int)CampusAction.None;

                _world.SetMotion(participantSeat, new CampusActorMotion(routine.Stage != RoutineStage.PendingRoute, routine.Running)
                {
                    Rate = routine.AnimationRate * MovementScaleFor(participantSeat)
                });
            }
        }

        _gatherings.Remove(gathering);
    }

    private void RegroupAtDestination(Gathering gathering)
    {
        if (!TryTargetLocation(gathering.Initiator, out CampusActorLocation leader))
            return;

        bool manualLeader = IsManualPlayer(gathering.Initiator);
        bool leaderReady = leader.Room == gathering.DestinationRoom && (manualLeader || _routines[gathering.Initiator].Stage is RoutineStage.Local or RoutineStage.Gathering);
        bool npcRoomArrival = !manualLeader && UsesGroupRoomPlacement(gathering);

        if (!leaderReady && !npcRoomArrival)
            return;

        foreach (int inviteeSeat in gathering.Invitees)
        {
            if (!TryTargetLocation(inviteeSeat, out CampusActorLocation location) || location.Room != gathering.DestinationRoom)
                continue;

            bool startingManualArrival = IsManualPlayer(inviteeSeat) && !gathering.ManualPlayerFollowsInitiator;

            if (startingManualArrival)
            {
                RegisterManualFollower(gathering);
                var plan = new NpcPlan(gathering.ActionId, null, gathering.DestinationRoom);

                _routines[inviteeSeat] = new Routine(inviteeSeat, plan, !leaderReady && ShouldRun(inviteeSeat, location.Room, plan))
                {
                    Gathering = gathering,
                    Stage = RoutineStage.Gathering
                };
            }

            Routine invitee = _routines[inviteeSeat];

            if (invitee.Plan.TargetSeat.HasValue || invitee.Stage is not (RoutineStage.Local or RoutineStage.Gathering or RoutineStage.Departing))
                continue;

            // 59D0E0 leaves an active local walk in progress. When ready for a new
            // command, invitees pick a local point or follow the caller.
            if (npcRoomArrival && invitee is { Stage: RoutineStage.Local, MotionPending: true })
                continue;

            if (!leaderReady)
            {
                if (invitee.Stage == RoutineStage.Gathering)
                {
                    // 574B80 carries the travel gait through the door. 59D0B0 requests walking for subsequent local legs.
                    invitee.Running = startingManualArrival && invitee.Running;
                    PrepareLocalLeg(invitee, location.Room, location.Pose.Origin);
                }

                continue;
            }

            invitee.Plan = invitee.Plan with
            {
                TargetSeat = gathering.Initiator
            };

            invitee.Stage = RoutineStage.Following;
            invitee.Points.Clear();
        }
    }

    private void WaitAtDestination(Routine routine)
    {
        routine.Stage = RoutineStage.Gathering;
        int waitingSeat = routine.Seat;
        int waitingAction = routine.Plan.Action;
        int waitingPartnerSeat = routine.Gathering?.Partner(routine.Seat) ?? NoActivitySeat;
        CampusGesture? gesture = null;

        if (routine.Gathering is { ActionId: (int)CampusAction.Massage or (int)CampusAction.RequestMassage } massage)
        {
            bool givesMassage = routine.Seat == massage.Initiator != (massage.ActionId == (int)CampusAction.RequestMassage);
            gesture = givesMassage ? CampusGesture.MassageGive : CampusGesture.MassageReceive;
        }

        _world.SetMotion(waitingSeat, new CampusActorMotion(false)
        {
            Action = waitingAction,
            Partner = waitingPartnerSeat,
            Gesture = gesture,
            EyeExpression = gesture == CampusGesture.MassageReceive ? CampusEyeExpression.Closed : CampusEyeExpression.Neutral
        });
    }

    private sealed record Gathering(int ActionId, int Initiator, int DestinationRoom, IReadOnlyList<int> Invitees, CampusGroupTask? Group)
    {
        internal CampusDeferredCommand? DeferredFollowCommand;
        internal EncounterGroupState? EncounterGroup;

        internal bool Failed;
        internal bool FollowRoomWalkStarted;
        internal double GroupDialogueUntil;
        internal int? GroupReplySeat;
        internal bool GroupReplyStarted;
        internal double GroupSpeechUntil;
        internal bool GroupTravelComplete;
        internal bool ManualPlayerFollowsInitiator;
        internal bool ManualSpecialDoorTrip;
        internal CampusVoicePlayback? PendingVoice;
        internal int? PlayerChoice;
        internal double? PlayerGroupCallUntil;
        internal double? PlayerGroupTravelDeadline;
        internal bool PresentingResult;
        internal Action<double>? StartVoice;
        internal TemporaryVisitPose[]? VisitReturnPoses;
        internal double VisitUntil;
        internal bool WaitingForChoice;
        internal bool WaitingForPlayerGroupProposal;
        internal bool WaitingToGather;

        internal Gathering(CampusGroupTask group) : this(group.ActionId, group.Initiator, group.DestinationRoom, group.Participants, group)
        {
        }

        internal IEnumerable<int> Seats => Invitees.Prepend(Initiator);

        internal int Partner(int participantSeat) => Group is not null ? NoActivitySeat : participantSeat == Initiator ? Invitees[0] : Initiator;

        internal bool Includes(int participantSeat) => participantSeat == Initiator || Invitees.Contains(participantSeat);
    }
}