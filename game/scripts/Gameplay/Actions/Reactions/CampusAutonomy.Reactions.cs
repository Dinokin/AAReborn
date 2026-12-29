using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int PublicReactionLoveAxis = 0;
    private const int NativeContactAndInterruptionMode = 2;
    private const double ReactionMillisecondsPerSecond = 1000;
    private const float PublicReactionSpacingTolerance = .01f;
    private const int UnknownPublicReactionRoom = -1;
    private const int NativePublicContactMode = 0;
    private readonly NpcReactionPlanner _publicReactions = new();
    private bool _publicReactionPromptOpened;

    private void ResetPublicReactions()
    {
        ResetManualInterventions();
        // 519D30/519FD0 do not clear the status+50 reaction-memory vector.
        // A period/UI reset must retain it and the existing planner's timers.
        _publicReactionViews.Clear();
        _aggregatePerceivedSeats.Clear();
        _observationFrame = null;
        _conversationReactionViews.Clear();
        _affectionReactionViews.Clear();
        _publicAffections.Clear();
        _fightReactionViews.Clear();
        _publicReactionPromptOpened = false;
        _publicSlaps.Clear();
        _fallRecovery.Clear();
        _publicConversationReactions.Clear();

        foreach (PublicFight fightController in _publicFights.Values)
            _social.CancelPendingFight(fightController.Outcome.Conversation);

        _publicFights.Clear();
        _publicFightObservations.Clear();
    }

    private NpcReactionChoice? PlanRoomReaction(int observerSeat, NpcReactionCategory category, PublicReactionView view, int observerClothingState)
    {
        int[] candidates = category == NpcReactionCategory.Intrusion ? view.Intruders : view.Occupants;

        return _publicReactions.Plan(observerSeat, (int)category, candidates, Evaluate, (operationToken, targetSeat) => PublicReactionOperationEnabled(observerSeat, operationToken, targetSeat), _draw);

        int[] Evaluate(int targetSeat)
        {
            var targetClothingState = (int)_world.SchoolDay.ClothingState(targetSeat);

            return _social.IntrusionReactionWeights((int)category, observerSeat, targetSeat, view.Others, observerClothingState, targetClothingState);
        }
    }

    // Category1 encounter observation precedes this call. Category3 precedes7;
    // the other native situations are deliberately not aliased to these two.
    private bool TryPlanPublicReaction(int observerSeat, double delta, HashSet<int> busy)
    {
        _publicReactionPromptOpened = false;
        //517B60 excludes retained departure14 and active reaction16.
        CampusAiActivity activity = ReadAiActivity(observerSeat);

        if (activity.PreserveActivity || activity.InteractionLocked)
            return false;

        if (!_publicReactionViews.TryGetValue(observerSeat, out PublicReactionView? view) || _world.Location(observerSeat) is not { } location || location.Room is < 0 or >= CampusRoomId.PublicRoomCount || _encounterParticipants.Contains(observerSeat) || IsRecoveringFromFall(observerSeat) || HasConversationPartner(observerSeat))
            return false;

        _routines.TryGetValue(observerSeat, out Routine? previousRoutine);
        bool preparing = previousRoutine is { Plan.Action: (int)CampusAction.ChangeClothes, Plan.TargetSeat: null, Stage: RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Local };

        if (previousRoutine is not null && !preparing && !OrdinaryLinkCanReact(previousRoutine) && !CanReactDuringContactPursuit(activity) && (previousRoutine.Plan.Action != (int)CampusAction.None || previousRoutine.Plan.TargetSeat.HasValue || previousRoutine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Local or RoutineStage.Acting)))
            return false;

        if (previousRoutine is null && busy.Contains(observerSeat))
            return false;

        var observerClothingState = (int)_world.SchoolDay.ClothingState(observerSeat);
        double milliseconds = delta * ReactionMillisecondsPerSecond;
        NpcReactionChoice? reactionChoice = null;

        // 593CE0/5948D0 advance each reached timer even without candidates. Only bind callbacks for eligible reactions.
        if (_publicReactions.AdvanceCooldown(observerSeat, NpcReactionCategory.Intrusion, milliseconds) && view.Intruders.Length != 0)
            reactionChoice = PlanRoomReaction(observerSeat, NpcReactionCategory.Intrusion, view, observerClothingState);

        if (reactionChoice is null && _publicReactions.AdvanceCooldown(observerSeat, NpcReactionCategory.WrongRoom, milliseconds) && view.Occupants.Length != 0)
            reactionChoice = PlanRoomReaction(observerSeat, NpcReactionCategory.WrongRoom, view, observerClothingState);

        if (reactionChoice is null && _publicReactions.AdvanceCooldown(observerSeat, NpcReactionCategory.Fight, milliseconds) && _fightReactionViews.TryGetValue(observerSeat, out (int FirstSeat, int SecondSeat)[]? fights))
            reactionChoice = PlanFightReaction(observerSeat, fights);

        if (reactionChoice is null && _publicReactions.AdvanceCooldown(observerSeat, NpcReactionCategory.Affection, milliseconds) && _affectionReactionViews.TryGetValue(observerSeat, out (int FirstSeat, int SecondSeat)[]? affections))
            reactionChoice = PlanAffectionReaction(observerSeat, affections);

        if (reactionChoice is null && _publicReactions.AdvanceCooldown(observerSeat, NpcReactionCategory.Conversation, milliseconds) && _conversationReactionViews.TryGetValue(observerSeat, out (int FirstSeat, int SecondSeat)[]? conversations))
            reactionChoice = PlanConversationReaction(observerSeat, conversations, observerClothingState);

        if (reactionChoice is not { } selected)
            return false;

        if (selected.Category == (int)NpcReactionCategory.Fight)
            return DispatchFightReaction(observerSeat, location.Room, selected, busy);

        bool roomReaction = selected.Category is (int)NpcReactionCategory.Intrusion or (int)NpcReactionCategory.WrongRoom;

        if (roomReaction && !_social.ApplyIntrusionReaction(selected.Category, selected.Token, observerSeat, selected.TargetSeat, _draw))
            return true; // Original reaction effect tables unavailable.

        _social.RecordIntrusionReaction(selected.Category, selected.Token, observerSeat, selected.TargetSeat, observerClothingState);

        if (selected.Token is (int)NpcReactionToken.None or (int)NpcReactionToken.Remember)
            return true;

        if (selected.Token == (int)NpcReactionToken.PublicSlap && IsManualPlayer(selected.TargetSeat) && PublicSlapPrompt is null)
            return true; // Native PC action83 mode3 continuation.

        if (selected.Token == (int)NpcReactionToken.Gather)
        {
            BeginPublicReactionGather(observerSeat, location.Room, busy);

            return true;
        }

        bool observedPairReaction = selected.Category == (int)NpcReactionCategory.Conversation || selected.Category == (int)NpcReactionCategory.Affection;

        if (observedPairReaction && selected.Token is (int)NpcReactionToken.ContestConversation or (int)NpcReactionToken.ConversationIntervention)
        {
            BeginPublicConversationReactionApproach(observerSeat, location.Room, selected, busy);

            return true;
        }

        if (selected.Action is { } reactionAction)
        {
            if (ClassifyOrdinaryTarget(selected.TargetSeat, busy) != OrdinaryTargetAvailability.Ordinary || (reactionAction == (int)CampusAction.PublicSlap ? !(IsManualPlayer(selected.TargetSeat) && PublicSlapPrompt is not null ? _social.CanBeginManualPublicSlap(observerSeat, selected.TargetSeat) : _social.CanResolvePublicSlap(observerSeat, selected.TargetSeat)) : !_social.CanResolveConflict(reactionAction, observerSeat, selected.TargetSeat)))
                return true; // Recipient or original conflict coefficients unavailable.

            var plan = new NpcPlan(reactionAction, selected.TargetSeat, location.Room);

            var routine = new Routine(observerSeat, plan, true)
            {
                RoomReaction = roomReaction
            };

            if (!PrepareLeg(routine))
                return true; // Recipient approach route unavailable.

            _routines[observerSeat] = routine;
            busy.Add(observerSeat);
            busy.Add(selected.TargetSeat);

            return true;
        }

        if (selected.Token == (int)NpcReactionToken.Escape)
        {
            BeginPublicReactionEscape(observerSeat, location.Room, selected, busy);

            return true;
        }

        return true; // Unimplemented native operation.
    }

    private void BeginPublicReactionEscape(int escapingSeat, int currentRoom, NpcReactionChoice choice, HashSet<int> busy)
    {
        //4EAD00 loads MP_tousou;592D80 token2 indexes it by current room.
        int destination = _world.Routes.DismissalRoom(currentRoom);

        if (destination is < 0 or >= CampusRoomId.PublicRoomCount)
        {
            _encounterReactionActors.Remove(escapingSeat);

            return; // Original escape destination unavailable.
        }

        QueueEscapeTravel(escapingSeat, destination);
        busy.Add(escapingSeat);

        if (choice.Category != (int)NpcReactionCategory.EncounterContinuation && currentRoom == _callbacks.PlayerLocation().Room)
            PlayPublicVoiceCue(escapingSeat, currentRoom, CampusLowTalk.PublicVoiceCue.Escape);
    }

    private void QueueEscapeTravel(int escapingSeat, int destination)
    {
        var escapePlan = new NpcPlan((int)CampusAction.None, null, destination);

        var routine = new Routine(escapingSeat, escapePlan, true)
        {
            PublicReactionEscape = true
        };

        var entering = false;

        if (_routines.TryGetValue(escapingSeat, out Routine? previousRoutine) && previousRoutine.Stage == RoutineStage.RoomEntry)
        {
            // Doorway anchors can lie outside ordinary walkable floor; finish their authored entry leg before rerouting.
            Vector3[] entryWaypoints = previousRoutine.Points.ToArray();
            entering = QueueLeg(routine, RoutineStage.RoomEntry, entryWaypoints);
        }

        if (!entering && !PrepareLeg(routine))
        {
            //573E20 leaves the accepted escape pending when no route is ready.
            routine.Stage = RoutineStage.PendingRoute;
            _world.SetMotion(escapingSeat, new CampusActorMotion(false));
        }

        _routines[escapingSeat] = routine;
    }

    private void BeginPublicReactionGather(int observerSeat, int gatheringRoom, HashSet<int> busy)
    {
        NpcCandidate[] candidates = _class.Roster.Keys.Where(candidateSeat => candidateSeat != observerSeat && !busy.Contains(candidateSeat)).Where(candidateSeat => !IsManualPlayer(candidateSeat) || PlayerPrompt is not null).Select(candidateSeat => TryTargetLocation(candidateSeat, out CampusActorLocation location) ? new NpcCandidate(candidateSeat, location.Room) : new NpcCandidate(candidateSeat, UnknownPublicReactionRoom)).ToArray();
        int player = _class.PlayerSeat;
        bool canAskPlayer = CanInvitePlayerToGroup((int)CampusAction.GatherAround, gatheringRoom);

        CampusGroupTask? gatherTask = CampusGroupRules.Begin(new CampusGroupProposal((int)CampusAction.GatherAround, new NpcCandidate(observerSeat, gatheringRoom), _period), candidates, GroupContext, canAskPlayer);

        if (gatherTask is null)
        {
            _encounterReactionActors.Remove(observerSeat);

            return; // Native GatherAround task unavailable.
        }

        if (IsManualPlayer(player) && gatherTask.Participants.Contains(player) && OpenIncomingGroup is { } open)
        {
            _publicReactionPromptOpened = true;
            open(gatherTask);
        }
        else
        {
            // The native task still announces when there are no accepted invitees.
            var gathering = new Gathering(gatherTask);
            StartGathering(gathering);
            busy.UnionWith(gathering.Seats);
        }
    }

    private bool PublicReactionOperationEnabled(int actor, int operationToken, int targetSeat)
    {
        if (operationToken is (int)NpcReactionToken.GoAway or (int)NpcReactionToken.Insult or (int)NpcReactionToken.PublicSlap)
        {
            // 593CE0 calls595BC0 with CL=0: contact settings, not interruption settings.
            bool playerTarget = targetSeat == _class.PlayerSeat;
            bool automaticPlayer = actor == _class.PlayerSeat && GameSession.EffectiveAutoPlayer;

            if (!CampusInteractionRules.InteractionEnabled(NativePublicContactMode, playerTarget, automaticPlayer, CampusSocialRules.AdditionalFlag))
                return false;
        }

        switch ((NpcReactionToken)operationToken)
        {
            case NpcReactionToken.GoAway:
                return !CampusSocialRules.AdditionalFlag("disable_commands");
            case NpcReactionToken.Insult:
                return !CampusSocialRules.AdditionalFlag("disable_insults_and_rumors");
            case NpcReactionToken.PublicSlap:
                return !CampusSocialRules.AdditionalFlag("disable_violence");
            case NpcReactionToken.Gather:
                return !CampusSocialRules.AdditionalFlag("disable_everyone_actions");
            case NpcReactionToken.Escape:
                return !CampusSocialRules.AdditionalFlag("prevent_npc_escape");
            case NpcReactionToken.None:
            case NpcReactionToken.FightIntervention:
            case NpcReactionToken.ContestConversation:
            case NpcReactionToken.ConversationIntervention:
            case NpcReactionToken.Observe:
            case NpcReactionToken.ObserveAlternate:
            case NpcReactionToken.OutgoingSummons:
            case NpcReactionToken.IncomingSummons:
            case NpcReactionToken.SummonTeacher:
            case NpcReactionToken.Fight:
            case NpcReactionToken.Remember:
            case NpcReactionToken.NoneAlternate:
            case NpcReactionToken.ContestEncounter:
            case NpcReactionToken.StopEncounter:
            case NpcReactionToken.JoinThreeCharacter:
            case NpcReactionToken.AlternatePartner:
            case NpcReactionToken.EncounterGroup:
            default:

                return true;
        }
    }

    private bool IsRoomReactionCurrent(Routine routine)
    {
        if (!routine.RoomReaction || routine.Stage is RoutineStage.Acting or RoutineStage.PlayerPrompt)
            return true;

        return _world.Location(routine.Seat) is { } actor && actor.Room == routine.Plan.Room && routine.Plan.TargetSeat is { } targetSeat && TryTargetLocation(targetSeat, out CampusActorLocation partner) && partner.Room == routine.Plan.Room;
    }
}