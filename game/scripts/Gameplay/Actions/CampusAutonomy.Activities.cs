using Godot;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed record SkipClassContinuation(CampusEncounterRequest? ImmediateEncounter = null, CampusEncounterRequest? DeferredEncounter = null);

internal sealed partial class CampusAutonomy
{
    internal SkipClassContinuation CompleteSkipClass(CampusSocialOutcome outcome, int room, CampusPeriodClock clock)
    {
        if (outcome.Action == (int)CampusAction.SkipClassWithEncounter)
            return new(ImmediateEncounter: new(outcome.Action, outcome.InitiatorSeat, outcome.RecipientSeat, room, CampusEncounterRoute.SkipClass));

        clock.SkipClass();
        int partner = outcome.InitiatorSeat == _class.PlayerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
        PreserveSkipClassPose(partner);
        _world.PreservePlayerPositionForPeriod();

        return outcome.Action == (int)CampusAction.SkipClassSurpriseEncounter
            ? new(DeferredEncounter: new(outcome.Action, outcome.InitiatorSeat, outcome.RecipientSeat, room, CampusEncounterRoute.SkipClassSurprise))
            : new();
    }

    internal bool CanChangePlayerClothes(int room)
    {
        return _world.SchoolDay.IsOwnLockerRoom(_class.PlayerSeat, room) && !IsPlayerSlapRecovering;
    }

    private const int NoActivitySeat = -1;
    private const int StalkFromAfarAction = 107;
    private const int ThreeCharacterEncounterAction = (int)CampusAction.ThreeCharacterEncounter;
    private const int PublicActivityRoomLimit = 40;
    private readonly Dictionary<int, CampusAiActivity> _manualAiActivities = [];
    private readonly HashSet<int> _greetingStartled = [];
    private sealed record ManualGreetingContact(Routine? Routine, bool RetainDeparture);
    private readonly Dictionary<int, ManualGreetingContact> _manualGreetingRoutines = [];

    internal CampusGreetingContext CaptureGreetingContext(int speaker, int listener)
    {
        var view = ReadPublicPerception(speaker);
        var activity = ReadAiActivity(speaker);
        bool wasFollowing = activity.ActionId == (int)CampusAction.FollowMe;
        var perceived = _aggregatePerceivedSeats.GetValueOrDefault(speaker, []);

        return new(
            activity.RoomId ?? NoRoutineRoom,
            view.OtherRoomSeats,
            perceived,
            wasFollowing,
            activity.Startled,
            activity.ObservationPoseActive,
            activity.IdlePosePhase);
    }

    internal CampusGreetingContext BeginManualGreetingContact(int partner)
    {
        ProduceGreetingStartled(partner);
        var greetingContext = CaptureGreetingContext(partner, _class.PlayerSeat);
        var routine = _routines.GetValueOrDefault(partner);
        var activity = ReadAiActivity(partner);
        bool retainDeparture = activity.PreserveActivity || routine is { FollowingPlayer: true } && _doorFollower == partner;
        if (activity.AiState == (int)CampusAiState.ContactPursuit && !retainDeparture)
        {
            _routines.Remove(partner);
            _world.SetMotion(partner, new(false));
            routine = null;
        }

        _manualGreetingRoutines[partner] = new(routine, retainDeparture);
        ClearIdleGreetingPose(partner);

        return greetingContext;
    }

    private void ProduceGreetingStartled(int actorSeat)
    {
        var perceived = _aggregatePerceivedSeats.GetValueOrDefault(actorSeat, []);
        if (perceived.Length == 0)
        {
            _greetingStartled.Add(actorSeat);
        }
    }

    internal void ConsumeGreetingStartled(int actorSeat)
    {
        _greetingStartled.Remove(actorSeat);
    }

    internal void CompleteManualGreeting(int actorSeat)
    {
        if (!_manualGreetingRoutines.Remove(actorSeat, out var contact))
        {
            return;
        }

        var currentRoutine = _routines.GetValueOrDefault(actorSeat);
        if (currentRoutine != contact.Routine || contact.RetainDeparture || IsEncounterParticipant(actorSeat))
        {
            return;
        }

        ClearIdleGreetingPose(actorSeat);
        if (currentRoutine is not null)
        {
            FinishRoutine(currentRoutine, ordinaryManualClose: true);
        }
        else
        {
            _world.SetMotion(actorSeat, new(false));
            _ready[actorSeat] = _clock + IdleDelay(actorSeat, suppressTurn: true);
        }
    }

    internal CampusAiActivity ReadAiActivity(int actorSeat)
    {
        if ((uint)actorSeat < _observedActivities.Length && (_observingSeats & (1u << actorSeat)) != 0)
            return _observedActivities[actorSeat];

        var activity = ReadControllerActivity(actorSeat);
        var roles = _encounterRoleFlags.GetValueOrDefault(actorSeat);
        var continuation = _encounterContinuations.GetValueOrDefault(actorSeat);
        bool gatheringHeld = false;
        foreach (var gathering in _gatherings)
        {
            if (gathering.EncounterGroup is not null || !gathering.Includes(actorSeat))
                continue;

            gatheringHeld = true;
            break;
        }

        int? activityRoom = actorSeat == _class.PlayerSeat ? _callbacks.PlayerLocation().Room : _world.Location(actorSeat) is { } location ? location.Room : null;
        var date = _promisedDateActivity;
        bool dateParticipant = date is not null && (actorSeat == _class.PlayerSeat || actorSeat == date.Companion);
        bool dateDeparture = dateParticipant && !date!.Returning;
        var actor = _social.ActorAt(actorSeat);
        bool interactionLocked = actor?.IsNpcInteractionLocked == true;
        int? datePartner = dateParticipant ? actorSeat == _class.PlayerSeat ? date!.Companion : _class.PlayerSeat : activity.PartnerSeat;

        return activity with
        {
            AiState = (int?)actor?.NpcStatusOverride ?? (dateDeparture ? (int)CampusAiState.Idle : activity.AiState),
            ActionId = dateParticipant ? PromisedDateAction : activity.ActionId,
            PartnerSeat = datePartner,
            ControllerTargetSeat = dateParticipant ? datePartner : activity.ControllerTargetSeat,
            LinkedPartnerSeat = _specialDoorPartners.GetValueOrDefault(actorSeat, activity.LinkedPartnerSeat),
            CanBeContacted = dateParticipant || interactionLocked ? false : activity.CanBeContacted,
            ForcedEncounterAggressor = activity.ForcedEncounterAggressor || roles.Aggressor,
            ForcedEncounterRecipient = activity.ForcedEncounterRecipient || roles.Reluctant,
            PreserveActivity = activity.PreserveActivity || gatheringHeld || dateDeparture,
            InteractionLocked = activity.InteractionLocked || interactionLocked || _encounterReactionActors.Contains(actorSeat),
            HasEncounterContinuation = continuation is not null,
            ContinuationWinnerSeat = continuation?.WinnerSeat ?? NoActivitySeat,
            ContinuationOtherSeat = continuation?.OtherSeat ?? NoActivitySeat,
            RoomId = activityRoom,
            IsLunchWithdrawn = _lunchWithdrawn.Contains(actorSeat),
            ObservationPoseActive = _routines.TryGetValue(actorSeat, out var observationRoutine) &&
                _publicFightObservations.TryGetValue(observationRoutine, out var observation) && observation.PoseActive,
            IdlePosePhase = _idleGreetingPoses.TryGetValue(actorSeat, out var idlePose) ? idlePose.Phase : IdleGreetingPhase.None,
            Startled = _greetingStartled.Contains(actorSeat),
            IsReturningFromPromisedDate = dateParticipant && date!.Returning,
            PromisedDateOutcome = dateParticipant ? date!.ActivityOutcomeTier : NoActivitySeat,
        };
    }

    private CampusAiActivity ReadControllerActivity(int actorSeat)
    {
        if (IsThreeCharacterParticipant(actorSeat) && _threeCharacterEncounter is { } three)
        {
            int threePartner = actorSeat == three.RecipientSeat ? three.InitiatorSeat : three.RecipientSeat;

            int? threePartnerSeat = threePartner;
            int? threeControllerTargetSeat = threePartner;
            int? threeEncounterMotion = _world.NativeGesture(actorSeat);

            return new(
                AiState: (int)CampusAiState.Executing,
                ActionId: ThreeCharacterEncounterAction,
                PartnerSeat: threePartnerSeat,
                ControllerTargetSeat: threeControllerTargetSeat,
                GestureId: threeEncounterMotion,
                IsEncounterActive: true,
                CanBeContacted: false);
        }

        if (_activeEncounterInterruption is { } task &&
            (actorSeat == task.ObserverSeat || actorSeat == task.TargetSeat || actorSeat == task.OtherSeat))
        {
            int interruptionPartner = actorSeat == task.TargetSeat ? task.ObserverSeat : task.TargetSeat;

            int interruptionAction = task.ActionId;
            int? interruptionPartnerSeat = interruptionPartner;
            int? interruptionControllerTargetSeat = interruptionPartner;
            int? interruptionMotion = _world.NativeGesture(actorSeat);

            return new(
                AiState: (int)CampusAiState.Executing,
                ActionId: interruptionAction,
                PartnerSeat: interruptionPartnerSeat,
                ControllerTargetSeat: interruptionControllerTargetSeat,
                GestureId: interruptionMotion,
                CanBeContacted: false);
        }

        if (_observedEncounter is { } encounter && _encounterParticipants.Contains(actorSeat))
        {
            int encounterPartner = actorSeat == encounter.InitiatorSeat ? encounter.RecipientSeat : encounter.InitiatorSeat;

            int observedEncounterAction = encounter.ActionId;
            int? observedEncounterPartnerSeat = encounterPartner;
            int? observedEncounterTargetSeat = encounterPartner;
            int? observedEncounterMotion = _world.NativeGesture(actorSeat);
            bool forcedEncounterAggressor = encounter.ActionId == (int)CampusAction.ForceEncounter && actorSeat == encounter.InitiatorSeat;
            bool forcedEncounterRecipient = encounter.ActionId == (int)CampusAction.ForceEncounter && actorSeat == encounter.RecipientSeat;
            bool hasGroupEncounterPairContext = encounter.GroupActionId == EncounterGroupAction;

            return new(
                AiState: (int)CampusAiState.Executing,
                ActionId: observedEncounterAction,
                PartnerSeat: observedEncounterPartnerSeat,
                ControllerTargetSeat: observedEncounterTargetSeat,
                GestureId: observedEncounterMotion,
                ForcedEncounterAggressor: forcedEncounterAggressor,
                ForcedEncounterRecipient: forcedEncounterRecipient,
                IsEncounterActive: true,
                CanBeContacted: false,
                HasGroupEncounterPairContext: hasGroupEncounterPairContext);
        }

        foreach (var encounterState in _npcEncounters.Values)
        {
            var request = encounterState.Session.Request;
            if (actorSeat != request.InitiatorSeat && actorSeat != request.RecipientSeat)
            {
                continue;
            }

            int npcPartner = actorSeat == request.InitiatorSeat ? request.RecipientSeat : request.InitiatorSeat;

            int npcEncounterAction = request.ActionId;
            int? npcEncounterPartnerSeat = npcPartner;
            int? npcEncounterTargetSeat = npcPartner;
            int? npcEncounterMotion = _world.NativeGesture(actorSeat);
            bool forcedEncounterAggressor = request.ActionId == (int)CampusAction.ForceEncounter && actorSeat == request.InitiatorSeat;
            bool forcedEncounterRecipient = request.ActionId == (int)CampusAction.ForceEncounter && actorSeat == request.RecipientSeat;
            bool hasGroupEncounterPairContext = request.GroupActionId == EncounterGroupAction;
            bool activeEncounter = !encounterState.Ending;

            return new(
                AiState: (int)CampusAiState.Executing,
                ActionId: npcEncounterAction,
                PartnerSeat: npcEncounterPartnerSeat,
                ControllerTargetSeat: npcEncounterTargetSeat,
                GestureId: npcEncounterMotion,
                ForcedEncounterAggressor: forcedEncounterAggressor,
                ForcedEncounterRecipient: forcedEncounterRecipient,
                IsEncounterActive: activeEncounter,
                CanBeContacted: false,
                HasGroupEncounterPairContext: hasGroupEncounterPairContext);
        }

        if (ReadEncounterGatheringActivity(actorSeat) is { } groupActivity)
        {
            return groupActivity;
        }

        if (_manualAiActivities.TryGetValue(actorSeat, out var manual))
        {
            return manual;
        }

        if (!_class.Roster.ContainsKey(actorSeat) || !TryTargetLocation(actorSeat, out var location))
        {
            return CampusAiActivity.Initial;
        }

        if (IsPublicContactIdlePending(actorSeat))
        {
            return new(AiState: (int)CampusAiState.Idle, ActionId: (int)CampusAction.None, CanBeContacted: false);
        }

        if (ContactForSeat(actorSeat) is { } contact)
        {
            bool receiver = actorSeat == contact.Recipient;
            int contactPartner = receiver ? contact.Initiator.Seat : contact.Recipient;

            int contactAiState = contact.ControllerStarting ? (int)CampusAiState.Executing : receiver ? contact.RecipientInitialized ? (int)CampusAiState.ContactRecipient : contact.RecipientPreviousAiState : (int)CampusAiState.ContactInitiator;
            int contactAction = receiver && !contact.ControllerStarting ? contact.RecipientPreviousActionId : contact.Initiator.Plan.Action;
            int? contactPartnerSeat = contactPartner;
            int? contactControllerTargetSeat = contactPartner;
            int? contactMotion = _world.NativeGesture(actorSeat);

            return new(
                AiState: contactAiState,
                ActionId: contactAction,
                PartnerSeat: contactPartnerSeat,
                ControllerTargetSeat: contactControllerTargetSeat,
                GestureId: contactMotion,
                CanBeContacted: false);
        }
        //439510 clears the operation;5775D0 enters idle0 with byte1F set.
        //The retained recovery routine is a remake timer owner, not native talk7.
        if (IsPublicSlapRecovering(actorSeat))
        {
            int? slapRecoveryMotion = _world.NativeGesture(actorSeat);

            return new(
                AiState: (int)CampusAiState.Idle,
                ActionId: (int)CampusAction.None,
                GestureId: slapRecoveryMotion,
                CanBeContacted: false);
        }

        if (_routines.TryGetValue(actorSeat, out var observation) && observation.ObservingFight)
        {
            int? observationPartnerSeat = observation.Plan.TargetSeat;
            int? observationControllerTargetSeat = observation.Plan.TargetSeat;
            int? observationMotion = _world.NativeGesture(actorSeat);
            CampusObservationMode observationMode = EncounterObservationMode(actorSeat);

            return new(
                AiState: (int)CampusAiState.TargetTracking,
                ActionId: (int)CampusAction.None,
                PartnerSeat: observationPartnerSeat,
                ControllerTargetSeat: observationControllerTargetSeat,
                GestureId: observationMotion,
                CanBeContacted: false,
                InteractionLocked: true,
                ObservationMode: observationMode);
        }

        if (ActiveConversation(actorSeat) is { } conversation && conversation.Plan.TargetSeat is { } partner)
        {
            // Triple role3 keeps the original selected-partner pointer.
            int linked = actorSeat == partner ? conversation.Seat : partner;

            int conversationAction = conversation.Plan.Action;
            int? conversationPartnerSeat = linked;
            int? conversationControllerTargetSeat = linked;
            int? conversationMotion = _world.NativeGesture(actorSeat);

            return new(
                AiState: (int)CampusAiState.Executing,
                ActionId: conversationAction,
                PartnerSeat: conversationPartnerSeat,
                ControllerTargetSeat: conversationControllerTargetSeat,
                GestureId: conversationMotion,
                CanBeContacted: false);
        }
        if (_routines.TryGetValue(actorSeat, out var routine))
        {
            if (routine.GroupProposalTurn is not null)
            {
                return new(
                    AiState: (int)CampusAiState.LookOnly,
                    ActionId: routine.Plan.Action,
                    ControllerTargetSeat: routine.Gathering!.Initiator,
                    GestureId: _world.NativeGesture(actorSeat),
                    CanBeContacted: false,
                    PreserveActivity: true);
            }

            if (routine.AutomaticPartingDeparture)
            {
                int? partingDepartureMotion = _world.NativeGesture(actorSeat);

                return new(
                    AiState: (int)CampusAiState.RoomTravel,
                    ActionId: (int)CampusAction.None,
                    GestureId: partingDepartureMotion,
                    CanBeContacted: false,
                    PreserveActivity: true);
            }
            if (IsOrdinaryLink(routine) && routine.OrdinaryLink is { } link)
            {
                int linkedAiState = link.ActualTask;
                int linkedAction = routine.Plan.Action;
                int? linkedControllerTargetSeat = link.ControllerTarget;
                int? stalkFromAfarTargetSeat = routine.Plan.Action == StalkFromAfarAction ? routine.Plan.TargetSeat : null;
                int? linkedMotion = _world.NativeGesture(actorSeat);
                bool? linkedContactEligibility = location.Room is >= 0 and < PublicActivityRoomLimit &&
                        !_manualInteractionSeats.Contains(actorSeat) && !_encounterParticipants.Contains(actorSeat);

                return new(
                    AiState: linkedAiState,
                    ActionId: linkedAction,
                    ControllerTargetSeat: linkedControllerTargetSeat,
                    StalkFromAfarTargetSeat: stalkFromAfarTargetSeat,
                    GestureId: linkedMotion,
                    CanBeContacted: linkedContactEligibility);
            }
            // 439510 and 59D010 keep these followers in state4 across room legs.
            int projectedAiState = routine.TracksLeader ? (int)CampusAiState.TargetTracking : UsesPublicContactPursuit(routine) &&
                routine.Stage is RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach or RoutineStage.PendingRoute ? (int)CampusAiState.ContactPursuit : routine.Stage switch
                {
                    RoutineStage.Local => (int)CampusAiState.LocalRoute,
                    RoutineStage.Door or RoutineStage.RoomEntry => (int)CampusAiState.RoomTravel,
                    RoutineStage.Approach => (int)CampusAiState.TargetTracking,
                    RoutineStage.Acting => (int)CampusAiState.Executing,
                    RoutineStage.Gathering or RoutineStage.PlayerPrompt or RoutineStage.Following or RoutineStage.Departing or RoutineStage.PendingRoute or RoutineStage.PendingIdle or
                        RoutineStage.ContactWaiting or RoutineStage.LinkedFacing => (int)CampusAiState.Unknown,
                    _ => (int)CampusAiState.Unknown,
                };
            //56E590/573E20 use physical mover1 and desired9999 for solo
            //wandering, independently of task1/2. Both pass4E1DC0's gates.
            bool contactableWander = routine.Plan is { Action: (int)CampusAction.None, TargetSeat: null, AboutSeat: null } &&
                routine.Stage is RoutineStage.Local or RoutineStage.Door or RoutineStage.RoomEntry && routine.Gathering is null &&
                !routine.TravelOnly && !routine.FollowingPlayer && !routine.ObservingFight &&
                location.Room is >= 0 and < PublicActivityRoomLimit && !_encounterParticipants.Contains(actorSeat) &&
                !_manualInteractionSeats.Contains(actorSeat);

            int routineAiState = projectedAiState;
            int routineAction = routine.Plan.Action;
            int? routinePartnerSeat = routine.Plan.TargetSeat;
            int? routineControllerTargetSeat = routine.Plan.TargetSeat;
            int? routineMotion = _world.NativeGesture(actorSeat);
            bool? routineContactEligibility = routine.PublicReactionEscape ? false : contactableWander ? true : null;

            return new(
                AiState: routineAiState,
                ActionId: routineAction,
                PartnerSeat: routinePartnerSeat,
                ControllerTargetSeat: routineControllerTargetSeat,
                GestureId: routineMotion,
                InteractionLocked: routine.PublicReactionEscape,
                CanBeContacted: routineContactEligibility);
        }
        // 561160 initializes68 to-1. Its coupled scene-specific writers are not
        // inferred from a conversation partner, outfit or generic reservation.
        bool eligibleIdle = location.Room is >= 0 and < PublicActivityRoomLimit &&
            !IsPublicSlapRecovering(actorSeat) && !_encounterParticipants.Contains(actorSeat) &&
            !_manualInteractionSeats.Contains(actorSeat);

        int? idleMotion = _world.NativeGesture(actorSeat);

        return new(
            AiState: (int)CampusAiState.Idle,
            ActionId: (int)CampusAction.None,
            GestureId: idleMotion,
            CanBeContacted: eligibleIdle);
    }

    internal void SetManualFightContext(
        int initiatorSeat,
        int recipientSeat,
        int? initiatorMotion,
        int? recipientMotion)
    {
        _manualAiActivities.Clear();
        _manualAiActivities[initiatorSeat] = new(
            AiState: (int)CampusAiState.Executing,
            ActionId: (int)CampusAction.Fight,
            PartnerSeat: recipientSeat,
            ControllerTargetSeat: recipientSeat,
            GestureId: initiatorMotion,
            CanBeContacted: false);
        _manualAiActivities[recipientSeat] = new(
            AiState: (int)CampusAiState.Executing,
            ActionId: (int)CampusAction.Fight,
            PartnerSeat: initiatorSeat,
            ControllerTargetSeat: initiatorSeat,
            GestureId: recipientMotion,
            CanBeContacted: false);
    }

    internal void SetManualConversationContext(
        int player,
        int partner,
        int action,
        int? otherSeat)
    {
        _manualAiActivities.Clear();
        // 553550 reads the reciprocal low-detail motion during the manual reply.
        _manualAiActivities[player] = new(
            AiState: (int)CampusAiState.Executing,
            ActionId: action,
            PartnerSeat: partner,
            ControllerTargetSeat: partner,
            GestureId: _world.NativePairedGesture(player, partner, action),
            CanBeContacted: false);
        _manualAiActivities[partner] = new(
            AiState: (int)CampusAiState.Executing,
            ActionId: action,
            PartnerSeat: player,
            ControllerTargetSeat: player,
            GestureId: _world.NativePairedGesture(partner, player, action),
            CanBeContacted: false);
        if (otherSeat is { } thirdSeat)
        {
            _manualAiActivities[thirdSeat] = new(
                AiState: (int)CampusAiState.Executing,
                ActionId: action,
                PartnerSeat: partner,
                ControllerTargetSeat: partner,
                CanBeContacted: false);
        }
    }

    internal void SetManualDismissalContext(int player)
    {
        _manualAiActivities.Clear();
        _manualAiActivities[player] = new(
            AiState: (int)CampusAiState.RoomTravel,
            ActionId: (int)CampusAction.None,
            PreserveActivity: true,
            CanBeContacted: false);
    }

    internal void ClearManualAiContext()
    {
        _manualAiActivities.Clear();
    }

    internal void DetachCampusSources()
    {
        ClearPlanning();
        FinalizePendingEncounters();
        if (_social.ActiveAutonomy == this)
        {
            _social.ActiveAutonomy = null;
            _social.AiActivitySource = null;
            _world.DetachSchoolDay(_social);
        }

        if (_callbacks.Ambience is { } ambience)
            _social.DetachAmbience(ambience);
    }

    private void StartGathering(Gathering gathering)
    {
        if (gathering.ActionId == EncounterGroupAction)
        {
            StartEncounterGathering(gathering);

            return;
        }

        _gatherings.Add(gathering);
        if (gathering.Group is { ActionId: >= NativeFirstGroupAction and <= NativeLastGroupAction } proposal && IsManualPlayer(proposal.Initiator))
        {
            BeginPlayerGroupProposal(gathering, proposal);
        }

        if (gathering.Group is { ActionId: NativeFriendIntroductionAction or (int)CampusAction.GatherAround } group)
        {
            if (HasManualPlayer(gathering) && !group.PlayerResponded)
            {
                global::AAReborn.Gameplay.Actions.CampusAutonomy.Gathering announcementGathering = gathering;
                int announcementSpeakerSeat = group.Initiator;
                int announcementRow = group.ActionId == NativeFriendIntroductionAction ? FriendIntroductionAnnouncementRow : NpcGatherAnnouncementRow;
                PlayGroupSpeech(
                    announcementGathering,
                    announcementSpeakerSeat,
                    announcementRow,
                    group.SubjectSeat);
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
            {
                _social.BeginSocialGathering(
                    group,
                    Draw);
            }

            gathering.WaitingToGather = group.ActionId == (int)CampusAction.GatherAround;
        }
        var plan = new NpcPlan(gathering.ActionId, null, gathering.DestinationRoom);
        foreach (int participantSeat in gathering.Seats)
        {
            if (UsesManualRoute(gathering, participantSeat))
            {
                continue;
            }
            // 59CCE0 assigns the group's action and destination before 575E10
            // selects locomotion. Group travel must use that same gait rule.
            int participantRoom = _world.Location(participantSeat) is { } location ? location.Room : gathering.DestinationRoom;
            // With and WithNonChat (5AA6C0, 5ACBF0) assign their traveling invitee to 59D010.
            var participantPlan = gathering.Group is null && UsesPairedFollower(gathering.ActionId) && participantSeat != gathering.Initiator
                ? plan with
                {
                    TargetSeat = gathering.Initiator
                } : plan;
            bool startsAtStationExit = participantRoom == (int)CampusRoom.Station &&
                (UsesNpcPairStationExit(gathering) || CampusGroupRules.IsOuting(gathering.ActionId));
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

    private static bool UsesPairedFollower(int actionId)
    {
        return actionId is >= (int)CampusAction.StudyTogether and <= (int)CampusAction.DoClubActivity or
            >= (int)CampusAction.GoToClass and <= (int)CampusAction.StudyAtHomeWithEncounter or
            >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter or
            (int)CampusAction.FollowMe or (int)CampusAction.LewdReward or (int)CampusAction.SpecialDoorEncounter or PromisedDateAction;
    }

    internal bool ManualPlayerFollowsInvitation(CampusSocialOutcome outcome)
    {
        // 5AA8AE falls through from dialogue setup to 59CCE0 and 59D010; a manual promised date uses its own fade.
        return IsManualPlayer(outcome.RecipientSeat) && outcome.Action != PromisedDateAction && UsesPairedFollower(outcome.Action);
    }

    private bool UsesManualRoute(Gathering gathering, int participantSeat)
    {
        return participantSeat == _class.PlayerSeat && HasManualPlayer(gathering) && !gathering.ManualPlayerFollowsInitiator;
    }

    private void PrepareGatheringLeg(Routine routine, Gathering gathering)
    {
        if (PrepareLeg(routine))
        {
            return;
        }

        if (IsNpcGather(gathering) || IsNpcOuting(gathering))
        {
            routine.Stage = RoutineStage.PendingRoute;
            _world.SetMotion(routine.Seat, new(false)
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
        foreach (var gathering in _gatherings.ToArray())
        {
            if (gathering.PresentingResult)
                continue;

            if (!StartPreparedGroupVoice(gathering))
                continue;

            if (gathering.ActionId == EncounterGroupAction)
            {
                ContinueEncounterGathering(gathering);
                continue;
            }

            int? activityOutcomeTier = null;
            if (IsNpcOuting(gathering))
            {
                if (!ContinueNpcOuting(gathering))
                {
                    continue;
                }
            }
            else if (IsNpcGather(gathering))
            {
                if (!ContinueNpcGather(gathering))
                {
                    continue;
                }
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
                if (gathering.PlayerGroupCallUntil is { } callUntil && _clock >= callUntil)
                    BeginPlayerGroupListening(gathering, group);

                if (_clock < gathering.GroupSpeechUntil)
                {
                    continue;
                }

                if (gathering.WaitingForPlayerGroupProposal && !AdvancePlayerGroupProposal(gathering, group))
                {
                    continue;
                }

                bool playerGroupEnded = IsManualPlayer(group.Initiator) &&
                    group.ActionId is >= NativeFirstGroupAction and <= NativeLastGroupAction && !gathering.PlayerGroupTravelDeadline.HasValue;
                if (!playerGroupEnded && CampusGroupRules.IsOuting(group.ActionId) && !ContinueManualGroupOutingDeparture(gathering, group))
                    continue;

                if (!playerGroupEnded && !gathering.GroupTravelComplete && UsesGroupRoomPlacement(gathering))
                {
                    // 5A5EB0 and 5A6350 update local movement and following before the room-readiness check.
                    RegroupAtDestination(gathering);
                    if (!group.IsComplete(_clock, Arrived, gathering.PlayerGroupTravelDeadline))
                        continue;

                    gathering.GroupTravelComplete = true;
                }
                if (gathering.WaitingToGather)
                {
                    // 5A5440 assigns the group room through 59CCE0 after the second voice line.
                    if (BeginGroupReply(gathering, group))
                    {
                        continue;
                    }

                    gathering.WaitingToGather = false;
                    foreach (int participant in gathering.Invitees)
                    {
                        if (_routines.TryGetValue(participant, out var invitee))
                        {
                            PrepareGatheringLeg(invitee, gathering);
                        }
                    }
                }
                // Gather Around releases the invitation when routes are assigned; introduction stays local.
                if (!playerGroupEnded)
                {
                    if (WaitForPlayerEffort())
                    {
                        continue;
                    }

                    if (UsesGroupRoomPlacement(gathering) && HasManualPlayer(gathering) && PlayerActivityResultRequested is { } presentGroupResult)
                    {
                        gathering.PresentingResult = true;
                        presentGroupResult(gathering.ActionId, gathering.Initiator, ResolvePresentedResult, ReleasePresentedResult);
                        continue;
                    }
                    if (group.ActionId == NativeFriendIntroductionAction && BeginGroupReply(gathering, group))
                    {
                        continue;
                    }

                    if (group.ActionId == NativeFriendIntroductionAction)
                    {
                        _social.CompleteFriendIntroduction(
                            group,
                            Draw);
                    }
                    else if (group.ActionId <= LastPassiveGatheringAction)
                    {
                        activityOutcomeTier = ResolveGroupResult(group);
                    }
                }
            }
            else if (!gathering.Failed)
            {
                bool npcOnlyHomeStudy = gathering.ActionId is (int)CampusAction.StudyAtHome or (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward && !HasManualPlayer(gathering);
                if (!npcOnlyHomeStudy && !gathering.Seats.All(
                    Arrived))
                {
                    continue;
                }

                if (npcOnlyHomeStudy && !CompleteNpcHomeStudy(gathering))
                {
                    continue;
                }

                if (gathering.ActionId == (int)CampusAction.FollowMe && !ContinueFollowRoomWalk(gathering))
                    continue;

                if (WaitForPlayerEffort())
                {
                    continue;
                }

                if (HasManualPlayer(gathering) && PlayerActivityResultRequested is { } presentResult &&
                    gathering.ActionId is >= (int)CampusAction.ChatDailyLife and <= (int)CampusAction.ChatLewdTopics or (int)CampusAction.HaveLunch or (int)CampusAction.TakeRest)
                {
                    // 5AACC0 waits for full black before the result and holds the pair until the reveal ends.
                    gathering.PresentingResult = true;
                    presentResult(gathering.ActionId, gathering.Initiator, ResolvePresentedResult, ReleasePresentedResult);
                    continue;
                }

                if (gathering.ActionId == PromisedDateAction)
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
                    var homeStudyEncounterRequest = new CampusEncounterRequest(
                        gathering.ActionId,
                        gathering.Initiator,
                        partner,
                        (int)CampusRoom.Station,
                        CampusEncounterRoute.Invitation);
                    var styles = OriginalEncounterCatalog.LoadStyles(_callbacks.ReadMember);
                    _social.SimulateEncounter(
                        homeStudyEncounterRequest,
                        _class.CycleDay,
                        styles,
                        Draw);
                }
                else if (gathering.ActionId != (int)CampusAction.FollowMe && (npcOnlyHomeStudy || gathering.ActionId is not (>= (int)CampusAction.HaveFun and <= (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)) &&
                    !(HasManualPlayer(gathering) && gathering.ActionId is >= (int)CampusAction.SkipClass and <= (int)CampusAction.SkipClassSurpriseEncounter))
                {
                    var social = _social;
                    int completedAction = gathering.ActionId;
                    int initiator = gathering.Initiator;
                    int invitee = gathering.Invitees[0];
                    activityOutcomeTier = social.ApplyPairedActivity(
                        completedAction,
                        initiator,
                        invitee,
                        Draw,
                        gathering.PlayerChoice);
                }
            }
            ReleaseGathering(gathering);
            if (HasManualPlayer(gathering))
            {
                if (PlayerActivityFinished is { } finished)
                {
                    int completedAction = gathering.ActionId;
                    int initiator = gathering.Initiator;
                    var invitees = gathering.Invitees;
                    bool activityAccepted = gathering.Group?.ActionId switch
                    {
                        NativeFriendIntroductionAction or (int)CampusAction.GatherAround => gathering.Invitees.Count > 0,
                        EncounterGroupAction => gathering.Group.Encounters.Count > 0,
                        >= NativeFirstGroupAction and <= NativeLastGroupAction when IsManualPlayer(gathering.Initiator) => gathering.PlayerGroupTravelDeadline.HasValue,
                        _ => gathering.Group is not null || !gathering.Failed,
                    };
                    finished(
                        completedAction,
                        initiator,
                        invitees,
                        activityAccepted,
                        activityOutcomeTier);
                }
            }
            if (!gathering.Failed && gathering.DeferredFollowCommand is { } command)
                ResumeFollowCommand(gathering, command);

            if (gathering.Group is { ActionId: EncounterGroupAction, Encounters.Count: > 0 } encounterGroup)
            {
                EncountersReady?.Invoke(encounterGroup.Encounters);
            }

            int? ResolvePresentedResult()
            {
                if (!_gatherings.Contains(gathering))
                    return null;

                return gathering.Group is { } group
                    ? ResolveGroupResult(group)
                    : _social.ApplyPairedActivity(gathering.ActionId, gathering.Initiator, gathering.Invitees[0], Draw);
            }

            int? ResolveGroupResult(CampusGroupTask group)
            {
                return _social.ApplyGroup(group.ActionId, group.Initiator, group.Participants, Draw, gathering.PlayerChoice, contactsApplied: group.PlayerResponded);
            }

            int? ResolveDateResult()
            {
                return _gatherings.Contains(gathering)
                    ? _social.CompletePromisedDate(gathering.Initiator, gathering.Invitees[0], null, Draw)
                    : null;
            }

            void ReleasePresentedResult()
            {
                if (_gatherings.Contains(gathering))
                    ReleaseGathering(gathering);
            }

            bool Arrived(int participantSeat)
            {
                if (UsesGroupRoomPlacement(gathering))
                    return TryTargetLocation(participantSeat, out var participant) && participant.Room == gathering.DestinationRoom;

                if (UsesManualRoute(gathering, participantSeat))
                    return _callbacks.PlayerArrived(gathering.DestinationRoom);

                return _world.Location(participantSeat) is { } location && location.Room == gathering.DestinationRoom &&
                    (participantSeat != gathering.Initiator && !HasManualPlayer(gathering) ||
                        _routines[participantSeat].Stage == RoutineStage.Gathering);
            }

            bool WaitForPlayerEffort()
            {
                if (!HasManualPlayer(gathering) || gathering.PlayerChoice.HasValue ||
                    gathering.ActionId is not (>= (int)CampusAction.StudyTogether and <= (int)CampusAction.Massage or (int)CampusAction.RequestMassage or >= NativeFirstGroupAction and <= NativeLastGroupTrainingAction) || PlayerEffortRequested is null)
                {
                    return false;
                }

                if (!gathering.WaitingForChoice)
                {
                    gathering.WaitingForChoice = true;
                    var requested = PlayerEffortRequested!;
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
        foreach (var gathering in _gatherings)
        {
            if (!gathering.GroupTravelComplete || !UsesGroupRoomPlacement(gathering) || !HasManualPlayer(gathering))
                continue;

            // 59D810 issues idle commands and turns the caller once the fade is black.
            foreach (int seat in gathering.Seats)
            {
                if (!_routines.TryGetValue(seat, out var routine) || !ReferenceEquals(routine.Gathering, gathering))
                    continue;

                routine.Points.Clear();
                routine.Plan = routine.Plan with { TargetSeat = null };
                WaitAtDestination(routine);
            }
            TurnActorInPlace(gathering.Initiator, Draw() % CampusIdleRules.TurnStepChoices);

            return;
        }
    }

    private void ReleaseGathering(Gathering gathering)
    {
        foreach (int participantSeat in gathering.Seats)
        {
            if (!_routines.TryGetValue(participantSeat, out var routine) || !ReferenceEquals(routine.Gathering, gathering))
                continue;

            bool trackingGroupLeader = UsesGroupRoomPlacement(gathering) && routine.Plan.TargetSeat.HasValue;
            routine.Gathering = null;
            if (routine.Stage == RoutineStage.Gathering || trackingGroupLeader || participantSeat == _class.PlayerSeat && gathering.ManualPlayerFollowsInitiator)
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
                _world.SetMotion(participantSeat, new(routine.Stage != RoutineStage.PendingRoute, routine.Running)
                {
                    Rate = routine.AnimationRate * MovementScaleFor(participantSeat)
                });
            }
        }

        _gatherings.Remove(gathering);
    }

    private void RegroupAtDestination(Gathering gathering)
    {
        if (!TryTargetLocation(gathering.Initiator, out var leader))
            return;

        bool manualLeader = IsManualPlayer(gathering.Initiator);
        bool leaderReady = leader.Room == gathering.DestinationRoom &&
            (manualLeader || _routines[gathering.Initiator].Stage is RoutineStage.Local or RoutineStage.Gathering);
        bool npcRoomArrival = !manualLeader && UsesGroupRoomPlacement(gathering);
        if (!leaderReady && !npcRoomArrival)
            return;

        foreach (int inviteeSeat in gathering.Invitees)
        {
            if (!TryTargetLocation(inviteeSeat, out var location) || location.Room != gathering.DestinationRoom)
                continue;

            bool startingManualArrival = IsManualPlayer(inviteeSeat) && !gathering.ManualPlayerFollowsInitiator;
            if (startingManualArrival)
            {
                RegisterManualFollower(gathering);
                var plan = new NpcPlan(gathering.ActionId, null, gathering.DestinationRoom);
                _routines[inviteeSeat] = new Routine(inviteeSeat, plan, running: !leaderReady && ShouldRun(inviteeSeat, location.Room, plan))
                {
                    Gathering = gathering,
                    Stage = RoutineStage.Gathering
                };
            }

            var invitee = _routines[inviteeSeat];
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

    private bool CompleteNpcHomeStudy(Gathering gathering)
    {
        int home = AutomaticMaleHomeRoom + _class.Roster[gathering.Initiator].Gender;
        if (gathering.VisitReturnPoses is null)
        {
            // 5AD0F0 uses the leader's station exit before a temporary visit.
            if (!NpcPairStationExitReady(gathering, NpcOutingStateFor(gathering), home))
                return false;

            _npcOutings.Remove(gathering);
            StartTemporaryVisit(gathering, home);

            return false;
        }
        if (_clock < gathering.VisitUntil)
        {
            return false;
        }

        RestoreTemporaryVisitParticipants(gathering, _world.Routes.DoorExitAnchor((int)CampusRoom.Station, home, StationTransferVariant));

        return true;
    }

    private void StartTemporaryVisit(Gathering gathering, int destination)
    {
        gathering.VisitReturnPoses = gathering.Seats.Select(TransferParticipant).ToArray();
        gathering.VisitUntil = _clock + (TemporaryVisitMinimumMilliseconds + Draw() % TemporaryVisitDelayChoices) / CampusMillisecondsPerSecond;

        TemporaryVisitPose TransferParticipant(int seat)
        {
            return new(seat, TransferNpcPairOutingSeat(seat, destination));
        }
    }

    private void RestoreTemporaryVisitParticipants(Gathering gathering, Transform3D? anchor = null)
    {
        if (gathering.VisitReturnPoses is not { } returnPoses)
            return;

        foreach (var (seat, pose) in returnPoses)
        {
            if (_class.Roster.ContainsKey(seat))
                _world.Move(seat, gathering.DestinationRoom, anchor ?? pose);
        }

        gathering.VisitReturnPoses = null;
    }

    private bool CompleteNpcSpecialDoor(Gathering gathering)
    {
        int privateRoom = (int)CampusSpecialDoorRules.PrivateRoom((CampusRoom)gathering.DestinationRoom);
        if (gathering.VisitReturnPoses is null)
        {
            StartTemporaryVisit(gathering, privateRoom);

            return false;
        }
        if (_clock < gathering.VisitUntil)
            return false;

        // 5AD0F0 places both actors at the public room's exit anchor before offscreen resolution.
        RestoreTemporaryVisitParticipants(gathering, _world.Routes.DoorExitAnchor(gathering.DestinationRoom, privateRoom, 0));
        int recipient = gathering.Invitees[0];
        var request = new CampusEncounterRequest(gathering.ActionId, gathering.Initiator, recipient, gathering.DestinationRoom, CampusEncounterRoute.Invitation);
        _social.SimulateEncounter(request, _class.CycleDay, OriginalEncounterCatalog.LoadStyles(_callbacks.ReadMember), Draw);
        ClearSpecialDoorPartner(gathering.Initiator);
        ClearSpecialDoorPartner(recipient);
        _specialDoorPartners[gathering.Initiator] = recipient;
        _specialDoorPartners[recipient] = gathering.Initiator;

        return true;
    }

    private void ClearSpecialDoorPartner(int seat)
    {
        if (_specialDoorPartners.Remove(seat, out int partner))
            _specialDoorPartners.Remove(partner);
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
            bool givesMassage = (routine.Seat == massage.Initiator) != (massage.ActionId == (int)CampusAction.RequestMassage);
            gesture = givesMassage ? CampusGesture.MassageGive : CampusGesture.MassageReceive;
        }
        _world.SetMotion(waitingSeat, new(false)
        {
            Action = waitingAction,
            Partner = waitingPartnerSeat,
            Gesture = gesture,
            EyeExpression = gesture == CampusGesture.MassageReceive ? CampusEyeExpression.Closed : CampusEyeExpression.Neutral,
        });
    }
}
