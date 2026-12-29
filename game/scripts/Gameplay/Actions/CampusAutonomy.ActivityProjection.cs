using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<int, CampusAiActivity> _manualAiActivities = [];

    internal CampusAiActivity ReadAiActivity(int actorSeat)
    {
        if ((uint)actorSeat < _observedActivities.Length && (_observingSeats & (1u << actorSeat)) != 0)
            return _observedActivities[actorSeat];

        return ProjectActivity(actorSeat, null);
    }

    private CampusAiActivity ProjectActivity(int actorSeat, ObservationParticipants? participants)
    {
        CampusAiActivity activity = ReadControllerActivity(actorSeat, participants);
        EncounterRoleFlags roles = _encounterRoleFlags.GetValueOrDefault(actorSeat);
        EncounterContinuation? continuation = _encounterContinuations.GetValueOrDefault(actorSeat);
        bool gatheringHeld = participants is not null ? (participants.GatheringSeats & (1u << actorSeat)) != 0 : HeldByGathering(actorSeat);

        int? activityRoom = actorSeat == _class.PlayerSeat ? _callbacks.PlayerLocation().Room : _world.Location(actorSeat) is { } location ? location.Room : null;
        PromisedDateActivity? date = _promisedDateActivity;
        bool dateParticipant = date is not null && (actorSeat == _class.PlayerSeat || actorSeat == date.Companion);
        bool dateDeparture = dateParticipant && !date!.Returning;
        CampusSocialState.Actor? actor = _social.ActorAt(actorSeat);
        bool interactionLocked = actor?.IsNpcInteractionLocked == true;
        int? datePartner = dateParticipant ? actorSeat == _class.PlayerSeat ? date!.Companion : _class.PlayerSeat : activity.PartnerSeat;

        return activity with
        {
            AiState = (int?)actor?.NpcStatusOverride ?? (dateDeparture ? (int)CampusAiState.Idle : activity.AiState),
            ActionId = dateParticipant ? (int)CampusAction.PromisedDate : activity.ActionId,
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
            ObservationPoseActive = _routines.TryGetValue(actorSeat, out Routine? observationRoutine) && _publicFightObservations.TryGetValue(observationRoutine, out PublicFightObservation? observation) && observation.PoseActive,
            IdlePosePhase = _idleGreetingPoses.TryGetValue(actorSeat, out IdleGreetingPose? idlePose) ? idlePose.Phase : IdleGreetingPhase.None,
            Startled = _greetingStartled.Contains(actorSeat),
            IsReturningFromPromisedDate = dateParticipant && date!.Returning,
            PromisedDateOutcome = dateParticipant ? date!.ActivityOutcomeTier : NoActivitySeat
        };
    }

    private bool HeldByGathering(int seat)
    {
        foreach (Gathering gathering in _gatherings)
        {
            if (gathering.EncounterGroup is null && gathering.Includes(seat))
                return true;
        }

        return false;
    }

    private NpcEncounterState? EncounterFor(int seat)
    {
        foreach (NpcEncounterState encounter in _npcEncounters.Values)
        {
            CampusEncounterRequest request = encounter.Session.Request;

            if (seat == request.InitiatorSeat || seat == request.RecipientSeat)
                return encounter;
        }

        return null;
    }

    private CampusAiActivity ReadControllerActivity(int actorSeat, ObservationParticipants? participants = null)
    {
        if (IsThreeCharacterParticipant(actorSeat) && _threeCharacterEncounter is { } three)
        {
            int threePartner = actorSeat == three.RecipientSeat ? three.InitiatorSeat : three.RecipientSeat;

            int? threeEncounterMotion = _world.NativeGesture(actorSeat);

            return new CampusAiActivity((int)CampusAiState.Executing, (int)CampusAction.ThreeCharacterEncounter, threePartner, threePartner, threeEncounterMotion, IsEncounterActive: true, CanBeContacted: false);
        }

        if (_activeEncounterInterruption is { } task && (actorSeat == task.ObserverSeat || actorSeat == task.TargetSeat || actorSeat == task.OtherSeat))
        {
            int interruptionPartner = actorSeat == task.TargetSeat ? task.ObserverSeat : task.TargetSeat;

            int interruptionAction = task.ActionId;
            int? interruptionMotion = _world.NativeGesture(actorSeat);

            return new CampusAiActivity((int)CampusAiState.Executing, interruptionAction, interruptionPartner, interruptionPartner, interruptionMotion, CanBeContacted: false);
        }

        if (_observedEncounter is { } encounter && encounter.Includes(actorSeat) && _encounterParticipants.Contains(actorSeat))
        {
            bool actorIsInitiator = actorSeat == encounter.InitiatorSeat;
            int encounterPartner = actorIsInitiator ? encounter.RecipientSeat : encounter.InitiatorSeat;
            CampusEncounterForcedParticipants forcedParticipants = encounter.GetForcedParticipants(_class.PlayerSeat);

            int observedEncounterAction = encounter.ActionId;
            int? observedEncounterMotion = _world.NativeGesture(actorSeat);
            bool hasGroupEncounterPairContext = encounter.GroupActionId == (int)CampusAction.GroupEncounter;

            return new CampusAiActivity((int)CampusAiState.Executing, observedEncounterAction, encounterPartner, encounterPartner, observedEncounterMotion, ForcedEncounterAggressor: actorIsInitiator ? forcedParticipants.Recipient : forcedParticipants.Initiator, ForcedEncounterRecipient: actorIsInitiator ? forcedParticipants.Initiator : forcedParticipants.Recipient, IsEncounterActive: true, CanBeContacted: false, HasGroupEncounterPairContext: hasGroupEncounterPairContext);
        }

        if ((participants is null ? EncounterFor(actorSeat) : participants.Encounters[actorSeat]) is { } encounterState)
        {
            CampusEncounterRequest request = encounterState.Session.Request;
            bool actorIsInitiator = actorSeat == request.InitiatorSeat;
            int npcPartner = actorIsInitiator ? request.RecipientSeat : request.InitiatorSeat;
            CampusEncounterForcedParticipants forcedParticipants = request.GetForcedParticipants(_class.PlayerSeat);

            int npcEncounterAction = request.ActionId;
            int? npcEncounterMotion = _world.NativeGesture(actorSeat);
            bool hasGroupEncounterPairContext = request.GroupActionId == (int)CampusAction.GroupEncounter;
            bool activeEncounter = !encounterState.Ending;

            return new CampusAiActivity((int)CampusAiState.Executing, npcEncounterAction, npcPartner, npcPartner, npcEncounterMotion, ForcedEncounterAggressor: actorIsInitiator ? forcedParticipants.Recipient : forcedParticipants.Initiator, ForcedEncounterRecipient: actorIsInitiator ? forcedParticipants.Initiator : forcedParticipants.Recipient, IsEncounterActive: activeEncounter, CanBeContacted: false, HasGroupEncounterPairContext: hasGroupEncounterPairContext);
        }

        if (ReadEncounterGatheringActivity(actorSeat) is { } groupActivity)
            return groupActivity;

        if (_manualAiActivities.TryGetValue(actorSeat, out CampusAiActivity manual))
            return manual;

        if (!_class.Roster.ContainsKey(actorSeat) || !TryTargetLocation(actorSeat, out CampusActorLocation location))
            return CampusAiActivity.Initial;

        if (IsPublicContactIdlePending(actorSeat))
            return new CampusAiActivity((int)CampusAiState.Idle, CanBeContacted: false);

        if (ContactForSeat(actorSeat) is { } contact)
            return ReadContactActivity(contact, actorSeat, contact.Initiator.Plan.Action, false);

        //439510 clears the operation;5775D0 enters idle0 with byte1F set.
        //The retained recovery routine is a remake timer owner, not native talk7.
        if (IsRecoveringFromFall(actorSeat))
        {
            int? slapRecoveryMotion = _world.NativeGesture(actorSeat);

            return new CampusAiActivity((int)CampusAiState.Idle, GestureId: slapRecoveryMotion, CanBeContacted: false);
        }

        if (_routines.TryGetValue(actorSeat, out Routine? routine) && routine.ObservingFight)
        {
            int? observationPartnerSeat = routine.Plan.TargetSeat;
            int? observationMotion = _world.NativeGesture(actorSeat);
            CampusObservationMode observationMode = EncounterObservationMode(actorSeat);

            return new CampusAiActivity((int)CampusAiState.TargetTracking, (int)CampusAction.None, observationPartnerSeat, observationPartnerSeat, observationMotion, CanBeContacted: false, InteractionLocked: true, ObservationMode: observationMode);
        }

        if ((participants is null ? ActiveConversation(actorSeat) : participants.Conversations[actorSeat]) is { } conversation && conversation.Plan.TargetSeat is { } partner)
        {
            // Triple role3 keeps the original selected-partner pointer.
            int linked = actorSeat == partner ? conversation.Seat : partner;

            int conversationAction = conversation.Plan.Action;
            int? conversationMotion = _world.NativeGesture(actorSeat);

            return new CampusAiActivity((int)CampusAiState.Executing, conversationAction, linked, linked, conversationMotion, CanBeContacted: false);
        }

        if (routine is not null)
        {
            if (routine.GroupProposalTurn is not null)
                return new CampusAiActivity((int)CampusAiState.LookOnly, routine.Plan.Action, ControllerTargetSeat: routine.Gathering!.Initiator, GestureId: _world.NativeGesture(actorSeat), CanBeContacted: false, PreserveActivity: true);

            if (routine.AutomaticPartingDeparture)
            {
                int? partingDepartureMotion = _world.NativeGesture(actorSeat);

                return new CampusAiActivity((int)CampusAiState.RoomTravel, GestureId: partingDepartureMotion, CanBeContacted: false, PreserveActivity: true);
            }

            if (IsOrdinaryLink(routine) && routine.OrdinaryLink is { } link)
            {
                int linkedAiState = link.ActualTask;
                int linkedAction = routine.Plan.Action;
                int? linkedControllerTargetSeat = link.ControllerTarget;
                int? stalkFromAfarTargetSeat = routine.Plan.Action == (int)CampusAction.StalkFromAfar ? routine.Plan.TargetSeat : null;
                int? linkedMotion = _world.NativeGesture(actorSeat);
                bool? linkedContactEligibility = location.Room is >= 0 and < CampusRoomId.PublicRoomCount && !_manualInteractionSeats.Contains(actorSeat) && !_encounterParticipants.Contains(actorSeat);

                return new CampusAiActivity(linkedAiState, linkedAction, ControllerTargetSeat: linkedControllerTargetSeat, StalkFromAfarTargetSeat: stalkFromAfarTargetSeat, GestureId: linkedMotion, CanBeContacted: linkedContactEligibility);
            }

            // 439510 and 59D010 keep these followers in state4 across room legs.
            int projectedAiState = routine.TracksLeader ? (int)CampusAiState.TargetTracking :
                UsesPublicContactPursuit(routine) && routine.Stage is RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Approach or RoutineStage.PendingRoute ? (int)CampusAiState.ContactPursuit : routine.Stage switch
                {
                    RoutineStage.Local => (int)CampusAiState.LocalRoute,
                    RoutineStage.Door or RoutineStage.RoomEntry => (int)CampusAiState.RoomTravel,
                    RoutineStage.Approach => (int)CampusAiState.TargetTracking,
                    RoutineStage.Acting => (int)CampusAiState.Executing,
                    RoutineStage.Gathering or RoutineStage.PlayerPrompt or RoutineStage.Following or RoutineStage.Departing or RoutineStage.PendingRoute or RoutineStage.PendingIdle or RoutineStage.ContactWaiting or RoutineStage.LinkedFacing => (int)CampusAiState.Unknown,
                    _ => (int)CampusAiState.Unknown
                };

            //56E590/573E20 use physical mover1 and desired9999 for solo
            //wandering, independently of task1/2. Both pass4E1DC0's gates.
            bool contactableWander = routine.Plan is { Action: (int)CampusAction.None, TargetSeat: null, AboutSeat: null } && routine.Stage is RoutineStage.Local or RoutineStage.Door or RoutineStage.RoomEntry && routine.Gathering is null && !routine.TravelOnly && !routine.FollowingPlayer && location.Room is >= 0 and < CampusRoomId.PublicRoomCount && !_encounterParticipants.Contains(actorSeat) && !_manualInteractionSeats.Contains(actorSeat);

            int routineAction = routine.Plan.Action;
            int? routinePartnerSeat = routine.Plan.TargetSeat;
            int? routineMotion = _world.NativeGesture(actorSeat);
            bool? routineContactEligibility = routine.PublicReactionEscape ? false : contactableWander ? true : null;

            return new CampusAiActivity(projectedAiState, routineAction, routinePartnerSeat, routinePartnerSeat, routineMotion, InteractionLocked: routine.PublicReactionEscape, CanBeContacted: routineContactEligibility);
        }

        // 561160 initializes68 to-1. Its coupled scene-specific writers are not
        // inferred from a conversation partner, outfit or generic reservation.
        bool eligibleIdle = location.Room is >= 0 and < CampusRoomId.PublicRoomCount && !_encounterParticipants.Contains(actorSeat) && !_manualInteractionSeats.Contains(actorSeat);

        int? idleMotion = _world.NativeGesture(actorSeat);

        return new CampusAiActivity((int)CampusAiState.Idle, GestureId: idleMotion, CanBeContacted: eligibleIdle);
    }

    internal void SetManualFightContext(int initiatorSeat, int recipientSeat, int initiatorMotion, int recipientMotion)
    {
        _manualAiActivities.Clear();
        _manualAiActivities[initiatorSeat] = new CampusAiActivity((int)CampusAiState.Executing, (int)CampusAction.Fight, recipientSeat, recipientSeat, initiatorMotion, CanBeContacted: false);
        _manualAiActivities[recipientSeat] = new CampusAiActivity((int)CampusAiState.Executing, (int)CampusAction.Fight, initiatorSeat, initiatorSeat, recipientMotion, CanBeContacted: false);
    }

    internal void SetManualConversationContext(int player, int partner, int action, int? otherSeat)
    {
        _manualAiActivities.Clear();
        // 553550 reads the reciprocal low-detail motion during the manual reply.
        _manualAiActivities[player] = new CampusAiActivity((int)CampusAiState.Executing, action, partner, partner, _world.NativePairedGesture(player, partner, action), CanBeContacted: false);
        _manualAiActivities[partner] = new CampusAiActivity((int)CampusAiState.Executing, action, player, player, _world.NativePairedGesture(partner, player, action), CanBeContacted: false);

        if (otherSeat is { } thirdSeat)
            _manualAiActivities[thirdSeat] = new CampusAiActivity((int)CampusAiState.Executing, action, partner, partner, CanBeContacted: false);
    }

    internal void SetManualDismissalContext(int player)
    {
        _manualAiActivities.Clear();
        _manualAiActivities[player] = new CampusAiActivity((int)CampusAiState.RoomTravel, PreserveActivity: true, CanBeContacted: false);
    }

    internal void ClearManualAiContext()
    {
        _manualAiActivities.Clear();
    }
}