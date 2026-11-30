using Godot;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const double ReactionMillisecondsPerSecond = 1000;
    private const float PublicReactionSpacingTolerance = .01f;
    private const int UnknownPublicReactionRoom = -1;
    private const int NativePublicContactMode = 0;
    private sealed record PublicReactionView(int Others, int[] Intruders, int[] Occupants);
    private readonly NpcReactionPlanner _publicReactions = new();
    private readonly Dictionary<int, PublicReactionView> _publicReactionViews = [];
    private sealed record PublicPerception(int[] OtherRoomSeats, int[] PerceivedSeats);
    private readonly Dictionary<int, int[]> _aggregatePerceivedSeats = [];
    private readonly record struct WitnessActivity(bool HasPartnerInAction, bool HasSoloGesture);
    private readonly record struct ObservationActor(int Seat, CampusActorLocation? Location, int Gender, WitnessActivity Activity);
    private sealed record ObservationView(PublicReactionView Reaction, int[] PerceivedSeats, int[] PairedSeats, int[] SoloSeats);
    private readonly ObservationActor[] _observationActors = new ObservationActor[GameSession.SeatCount];
    private readonly CampusAiActivity[] _observedActivities = new CampusAiActivity[GameSession.SeatCount];
    private ObservationFrame? _observationFrame;
    private Task? _observationPreparation;
    private uint _observingSeats;

    private PublicPerception ReadPublicPerception(int observer)
    {
        if (!TryTargetLocation(observer, out var actor))
            return new([], []);

        var sameRoom = new List<int>();
        var near = new List<int>();
        var seen = new List<int>();
        foreach (int otherSeat in _class.Roster.Keys)
        {
            if (otherSeat == observer || !TryTargetLocation(otherSeat, out var otherLocation) || otherLocation.Room != actor.Room)
                continue;

            sameRoom.Add(otherSeat);
            if (actor.Room is >= 0 and < PublicActivityRoomLimit)
                CollectVisibleSeat(EncounterVisibility(actor.Pose, otherLocation.Pose), otherSeat, near, seen);
        }
        near.AddRange(seen);

        return new(sameRoom.ToArray(), near.ToArray());
    }

    private static void CollectVisibleSeat(Visibility visibility, int seat, List<int> near, List<int> seen)
    {
        switch (visibility)
        {
            case Visibility.Outside:
                break;
            case Visibility.Near:
                near.Add(seat);
                break;
            case Visibility.Seen:
                seen.Add(seat);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(visibility));
        }
    }

    private sealed class ObservationFrame
    {
        private readonly ObservationActor[] _actors;
        private readonly Dictionary<int, List<int>> _rooms = [];
        private readonly ObservationView?[] _views;

        internal ObservationFrame(ReadOnlySpan<ObservationActor> actors)
        {
            _actors = actors.ToArray();
            _views = new ObservationView?[_actors.Length];
            for (int index = 0; index < _actors.Length; index++)
            {
                if (_actors[index].Location is not { } location)
                    continue;

                if (!_rooms.TryGetValue(location.Room, out var occupants))
                    _rooms.Add(location.Room, occupants = []);
                occupants.Add(index);
            }
        }

        internal bool Matches(ReadOnlySpan<ObservationActor> actors)
        {
            return actors.SequenceEqual(_actors);
        }

        internal void Prepare()
        {
            // The simulation consumes the roster forwards. Preparing from the other end lets it use each view as soon as it is available.
            for (int index = _actors.Length - 1; index >= 0; index--)
                if (_actors[index].Location is { } location)
                    Read(index, location);
        }

        internal ObservationView Read(int index, CampusActorLocation location)
        {
            if (Volatile.Read(ref _views[index]) is { } prepared)
                return prepared;

            var occupants = _rooms[location.Room];
            var near = new List<int>();
            var seen = new List<int>();
            if (location.Room is >= 0 and < PublicActivityRoomLimit)
                foreach (int other in occupants)
                    if (other != index)
                        CollectVisibleSeat(EncounterVisibility(location.Pose, _actors[other].Location!.Value.Pose), other, near, seen);

            near.AddRange(seen);
            int[] perceived = new int[near.Count];
            List<int>? pairs = null;
            List<int>? solo = null;
            List<int>? intruders = null;
            List<int>? properOccupants = null;
            bool misplaced = CampusIntrusionReactionRules.WrongGenderRoom(location.Room, _actors[index].Gender);
            for (int position = 0; position < near.Count; position++)
            {
                ref readonly var other = ref _actors[near[position]];
                perceived[position] = other.Seat;
                if (other.Activity.HasPartnerInAction)
                    (pairs ??= []).Add(other.Seat);
                if (other.Activity.HasSoloGesture)
                    (solo ??= []).Add(other.Seat);

                bool otherMisplaced = CampusIntrusionReactionRules.WrongGenderRoom(location.Room, other.Gender);
                if (!misplaced && otherMisplaced)
                    (intruders ??= []).Add(other.Seat);
                else if (misplaced && !otherMisplaced)
                    (properOccupants ??= []).Add(other.Seat);
            }

            var reaction = new PublicReactionView(occupants.Count - 1, intruders?.ToArray() ?? [], properOccupants?.ToArray() ?? []);
            var result = new ObservationView(reaction, perceived, pairs?.ToArray() ?? [], solo?.ToArray() ?? []);

            return Interlocked.CompareExchange(ref _views[index], result, null) ?? result;
        }
    }

    private readonly Dictionary<(int ReactionCategory, int OperationToken, string Reason), int> _blockedPublicReactions = [];
    private bool _publicReactionPromptOpened;
    internal IReadOnlyDictionary<(int ReactionCategory, int OperationToken, string Reason), int> BlockedPublicReactions
    {
        get
        {
            return _blockedPublicReactions;
        }
    }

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
        _blockedPublicReactions.Clear();
        _publicReactionPromptOpened = false;
        _publicSlaps.Clear();
        _publicSlapRecovery.Clear();
        _publicConversationReactions.Clear();
        foreach (var fightController in _publicFights.Values)
        {
            _social.CancelPublicFight(fightController.Outcome.Conversation);
        }

        _publicFights.Clear();
        _publicFightObservations.Clear();
    }

    //55BA10 refreshes physical near/seen and reaction views before the shuffled
    //56E430 task pass, whose task3 handler dispatches572A40 contact.
    private void ObservePublicReactions()
    {
        int count = 0;
        uint capturedSeats = 0;
        foreach (var (seat, member) in _class.Roster)
        {
            var activity = ReadAiActivity(seat);
            var witnessActivity = new WitnessActivity(activity.PartnerSeat.HasValue && (activity.IsEncounterActive || activity.AiState == (int)CampusAiState.Executing), activity.GestureId == (int)CampusGesture.SoloEncounter);
            _observationActors[count++] = new(seat, TryTargetLocation(seat, out var location) ? location : null, member.Gender, witnessActivity);
            _observedActivities[seat] = activity;
            capturedSeats |= 1u << seat;
        }

        var actors = _observationActors.AsSpan(0, count);
        if (_observationPreparation is { IsCompleted: true } finished)
        {
            finished.GetAwaiter().GetResult();
            _observationPreparation = null;
        }

        if (_observationFrame is null || !_observationFrame.Matches(actors))
        {
            _observationFrame = new(actors);
            if (count > 1 && _observationPreparation is null && _planning?.OutstandingScore is not { IsCompleted: false } && _discardedScore is not { IsCompleted: false })
                _observationPreparation = Task.Run(_observationFrame.Prepare);
        }

        _publicReactionViews.Clear();
        _conversationReactionViews.Clear();
        _affectionReactionViews.Clear();
        _fightReactionViews.Clear();

        // No controller or module runs during observation. The shuffled action pass and immediate UI reads use live state.
        _observingSeats = capturedSeats;
        try
        {
            for (int index = 0; index < count; index++)
            {
                ref readonly var actor = ref actors[index];
                if (actor.Location is { } location)
                    ApplyPublicObservation(actor.Seat, location.Room, _observationFrame.Read(index, location));
                else
                    _social.RefreshActivityOpinions(actor.Seat);
            }
        }
        finally
        {
            _observingSeats = 0;
        }
    }

    private void ApplyPublicObservation(int observer, int room, ObservationView view)
    {
        var perceived = view.PerceivedSeats;
        _aggregatePerceivedSeats[observer] = perceived;
        _social.ObservePrivateRoomIntrusions(observer, perceived, room);

        _publicReactions.Observe(observer, perceived);
        _social.RefreshActivityOpinions(observer);
        if (view.PairedSeats.Length != 0)
            ObserveEncounterWitnesses(observer, view.PairedSeats);
        if (view.SoloSeats.Length != 0)
            _social.ObserveSoloEncounterWitnesses(observer, view.SoloSeats);
        if (view.PairedSeats.Length != 0 || _publicSlaps.Count != 0 || _publicConversationReactions.Count != 0 || _manualInterventions.Count != 0)
            ObserveConversationReactions(observer, perceived, view.PairedSeats);
        if (view.PairedSeats.Length != 0)
        {
            ObserveFightReactions(observer, view.PairedSeats);
            ObserveAffectionReactions(observer, view.PairedSeats);
            ObserveMassageWitnesses(observer, view.PairedSeats);
        }
        _publicReactionViews[observer] = view.Reaction;
    }

    // Category1 encounter observation precedes this call. Category3 precedes7;
    // the other native situations are deliberately not aliased to these two.
    private bool TryPlanPublicReaction(int observerSeat, double delta, HashSet<int> busy)
    {
        _publicReactionPromptOpened = false;
        //517B60 excludes retained departure14 and active reaction16.
        var activity = ReadAiActivity(observerSeat);
        if (activity.PreserveActivity || activity.InteractionLocked)
        {
            return false;
        }

        if (!_publicReactionViews.TryGetValue(observerSeat, out var view) ||
            _world.Location(observerSeat) is not { } location || location.Room is < 0 or >= PublicActivityRoomLimit ||
            _encounterParticipants.Contains(observerSeat) || IsPublicSlapRecovering(observerSeat) || HasConversationPartner(observerSeat))
        {
            return false;
        }

        _routines.TryGetValue(observerSeat, out var previousRoutine);
        bool preparing = previousRoutine is { Plan.Action: PrepareForPeriodAction, Plan.TargetSeat: null, Stage: RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Local };
        if (previousRoutine is not null && !preparing && !OrdinaryLinkCanReact(previousRoutine) && !CanReactDuringContactPursuit(activity) &&
            (previousRoutine.Plan.Action != (int)CampusAction.None || previousRoutine.Plan.TargetSeat.HasValue ||
             previousRoutine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Local or RoutineStage.Acting)))
        {
            return false;
        }

        if (previousRoutine is null && busy.Contains(observerSeat))
        {
            return false;
        }

        int intrusionCategory = (int)NpcReactionCategory.Intrusion;
        int wrongRoomCategory = (int)NpcReactionCategory.WrongRoom;
        int observerClothingState = (int)_world.SchoolDay.ClothingState(observerSeat);
        double milliseconds = delta * ReactionMillisecondsPerSecond;
        NpcReactionChoice? reactionChoice = _publicReactions.Plan(
            observerSeat,
            intrusionCategory,
            milliseconds,
            view.Intruders,
            intruderSeat =>
            {
                int intruderClothingState = (int)_world.SchoolDay.ClothingState(intruderSeat);

                return _social.IntrusionReactionWeights(
                    intrusionCategory,
                    observerSeat,
                    intruderSeat,
                    view.Others,
                    observerClothingState,
                    intruderClothingState);
            },
            (operationToken, targetSeat) => PublicReactionOperationEnabled(observerSeat, operationToken, targetSeat),
            Draw);
        reactionChoice ??= _publicReactions.Plan(
            observerSeat,
            wrongRoomCategory,
            milliseconds,
            view.Occupants,
            occupantSeat =>
            {
                int occupantClothingState = (int)_world.SchoolDay.ClothingState(occupantSeat);

                return _social.IntrusionReactionWeights(
                    wrongRoomCategory,
                    observerSeat,
                    occupantSeat,
                    view.Others,
                    observerClothingState,
                    occupantClothingState);
            },
            (operationToken, targetSeat) => PublicReactionOperationEnabled(observerSeat, operationToken, targetSeat),
            Draw);
        reactionChoice ??= PlanFightReaction(observerSeat, delta);
        reactionChoice ??= PlanAffectionReaction(observerSeat, delta);
        reactionChoice ??= PlanConversationReaction(observerSeat, delta);
        if (reactionChoice is not { } selected)
        {
            return false;
        }

        if (selected.Category == (int)NpcReactionCategory.Fight)
        {
            return DispatchFightReaction(
                observerSeat,
                location.Room,
                selected,
                busy);
        }

        bool roomReaction = selected.Category == intrusionCategory || selected.Category == wrongRoomCategory;
        if (roomReaction && !_social.ApplyIntrusionReaction(
            selected.Category,
            selected.Token,
            observerSeat,
            selected.TargetSeat,
            Draw))
        {
            return BlockPublicReaction(selected, "original reaction effect tables unavailable");
        }

        _social.RecordIntrusionReaction(
            selected.Category,
            selected.Token,
            observerSeat,
            selected.TargetSeat,
            observerClothingState);
        if (selected.Token is (int)NpcReactionToken.None or (int)NpcReactionToken.Remember)
        {
            return true;
        }

        if (selected.Token == (int)NpcReactionToken.PublicSlap && IsManualPlayer(selected.TargetSeat) && PublicSlapPrompt is null)
        {
            return BlockPublicReaction(selected, "native PC action83 mode3 continuation");
        }

        if (selected.Token == (int)NpcReactionToken.Gather)
        {
            return BeginPublicReactionGather(
                observerSeat,
                location.Room,
                selected,
                busy);
        }

        bool observedPairReaction = selected.Category == (int)NpcReactionCategory.Conversation ||
            selected.Category == (int)NpcReactionCategory.Affection;
        if (observedPairReaction && selected.Token is (int)NpcReactionToken.ContestConversation or (int)NpcReactionToken.ConversationIntervention)
        {
            return BeginPublicConversationReactionApproach(
                observerSeat,
                location.Room,
                selected,
                busy);
        }

        if (selected.Action is { } reactionAction)
        {
            if (!IsAvailableOrdinaryTarget(selected.TargetSeat, busy) || (reactionAction == (int)CampusAction.PublicSlap
                ? !(IsManualPlayer(selected.TargetSeat) && PublicSlapPrompt is not null
                    ? _social.CanBeginManualPublicSlap(observerSeat, selected.TargetSeat)
                    : _social.CanResolvePublicSlap(observerSeat, selected.TargetSeat))
                : !_social.CanResolveConflict(reactionAction, observerSeat, selected.TargetSeat)))
            {
                return BlockPublicReaction(selected, "recipient or original conflict coefficients unavailable");
            }

            var plan = new NpcPlan(reactionAction, selected.TargetSeat, location.Room);
            var routine = new Routine(observerSeat, plan, running: true)
            {
                RoomReaction = roomReaction
            };
            if (!PrepareLeg(routine))
            {
                return BlockPublicReaction(selected, "recipient approach route unavailable");
            }

            _routines[observerSeat] = routine;
            busy.Add(observerSeat);
            busy.Add(selected.TargetSeat);

            return true;
        }
        if (selected.Token == (int)NpcReactionToken.Escape)
        {
            return BeginPublicReactionEscape(
                observerSeat,
                location.Room,
                selected,
                busy);
        }

        return BlockPublicReaction(selected, "unimplemented native operation");
    }

    private bool BeginPublicReactionEscape(
        int escapingSeat,
        int currentRoom,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        //4EAD00 loads MP_tousou;592D80 token2 indexes it by current room.
        int destination = _world.Routes.DismissalRoom(currentRoom);
        if (destination is < 0 or >= PublicActivityRoomLimit)
        {
            _encounterReactionActors.Remove(escapingSeat);
            return BlockPublicReaction(choice, "original escape destination unavailable");
        }

        QueueEscapeTravel(escapingSeat, destination);
        busy.Add(escapingSeat);
        if (choice.Category != (int)NpcReactionCategory.EncounterContinuation && currentRoom == _callbacks.PlayerLocation().Room)
            PlayPublicVoiceCue(escapingSeat, currentRoom, CampusLowTalk.PublicVoiceCue.Escape);

        return true;
    }

    private void QueueEscapeTravel(int escapingSeat, int destination)
    {
        var escapePlan = new NpcPlan((int)CampusAction.None, null, destination);
        var routine = new Routine(escapingSeat, escapePlan, running: true)
        {
            PublicReactionEscape = true
        };
        bool entering = false;
        if (_routines.TryGetValue(escapingSeat, out var previousRoutine) && previousRoutine.Stage == RoutineStage.RoomEntry)
        {
            // Doorway anchors can lie outside ordinary walkable floor; finish their authored entry leg before rerouting.
            var entryWaypoints = previousRoutine.Points.ToArray();
            entering = QueueLeg(routine, RoutineStage.RoomEntry, entryWaypoints);
        }
        if (!entering && !PrepareLeg(routine))
        {
            //573E20 leaves the accepted escape pending when no route is ready.
            routine.Stage = RoutineStage.PendingRoute;
            _world.SetMotion(escapingSeat, new(false));
        }
        _routines[escapingSeat] = routine;
    }

    private bool BlockPublicReaction(NpcReactionChoice choice, string reason)
    {
        var blockedReactionKey = (choice.Category, choice.Token, reason);
        _blockedPublicReactions[blockedReactionKey] = _blockedPublicReactions.GetValueOrDefault(blockedReactionKey) + 1;

        // A selected unsupported operation has already consumed its roll. It
        // must not be replaced by another operation or by ordinary planning.
        return true;
    }

    private bool BeginPublicReactionGather(
        int observerSeat,
        int gatheringRoom,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        var candidates = _class.Roster.Keys.Where(
            candidateSeat => candidateSeat != observerSeat && !busy.Contains(candidateSeat))
            .Where(
                candidateSeat => !IsManualPlayer(candidateSeat) || PlayerPrompt is not null)
            .Select(
                candidateSeat => TryTargetLocation(candidateSeat, out var location)
                ? new NpcCandidate(candidateSeat, location.Room) : new NpcCandidate(candidateSeat, UnknownPublicReactionRoom))
            .ToArray();
        int player = _class.PlayerSeat;
        bool canAskPlayer = OpenIncomingGroup is not null && CanAskPlayerToJoinGroup?.Invoke((int)CampusAction.GatherAround, gatheringRoom) == true &&
            !GameSession.EffectiveAutoPlayer &&
            !CampusSocialRules.AdditionalFlag("disable_npc_to_pc_action");

        bool Adjacent(int from, int to)
        {
            return _world.Routes.GetExits(from).Contains(to);
        }

        var gatherTask = canAskPlayer
            ? _groupRules.BeginIncoming(
                (int)CampusAction.GatherAround,
                observerSeat,
                gatheringRoom,
                _class,
                _period,
                candidates,
                _social,
                Draw,
                _clock,
                null,
                Adjacent)
            : _groupRules.Begin(
                (int)CampusAction.GatherAround,
                observerSeat,
                gatheringRoom,
                _class,
                _period,
                candidates,
                _social,
                Draw,
                _clock,
                null,
                Adjacent);
        if (gatherTask is null)
        {
            _encounterReactionActors.Remove(observerSeat);
            return BlockPublicReaction(choice, "native GatherAround task unavailable");
        }

        if (IsManualPlayer(player) && gatherTask.Participants.Contains(player) && OpenIncomingGroup is { } open)
        {
            _publicReactionPromptOpened = true;
            open(gatherTask);
        }
        else
        {
            // The native task still announces when there are no accepted invitees.
            var gathering = new Gathering(
                gatherTask.ActionId,
                gatherTask.Initiator,
                gatherTask.DestinationRoom,
                gatherTask.Participants,
                gatherTask);
            StartGathering(gathering);
            busy.UnionWith(gathering.Seats);
        }

        return true;
    }

    private bool PublicReactionOperationEnabled(int actor, int operationToken, int targetSeat)
    {
        bool AdditionalSettingEnabled(string settingKey)
        {
            return CampusSocialRules.AdditionalFlag(settingKey);
        }

        if (operationToken is (int)NpcReactionToken.GoAway or (int)NpcReactionToken.Insult or (int)NpcReactionToken.PublicSlap)
        {
            // 593CE0 calls595BC0 with CL=0: contact settings, not interruption settings.
            bool playerTarget = targetSeat == _class.PlayerSeat;
            bool automaticPlayer = actor == _class.PlayerSeat && GameSession.EffectiveAutoPlayer;
            if (!CampusIntrusionReactionRules.InteractionEnabled(
                NativePublicContactMode,
                playerTarget,
                automaticPlayer,
                AdditionalSettingEnabled))
            {
                return false;
            }
        }

        switch ((NpcReactionToken)operationToken)
        {
            case NpcReactionToken.GoAway:
                return !AdditionalSettingEnabled("disable_commands");
            case NpcReactionToken.Insult:
                return !AdditionalSettingEnabled("disable_insults_and_rumors");
            case NpcReactionToken.PublicSlap:
                return !AdditionalSettingEnabled("disable_violence");
            case NpcReactionToken.Gather:
                return !AdditionalSettingEnabled("disable_everyone_actions");
            case NpcReactionToken.Escape:
                return !AdditionalSettingEnabled("prevent_npc_escape");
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
        {
            return true;
        }

        return _world.Location(routine.Seat) is { } actor && actor.Room == routine.Plan.Room &&
            routine.Plan.TargetSeat is { } targetSeat && TryTargetLocation(targetSeat, out var partner) && partner.Room == routine.Plan.Room;
    }

    // Shared generic conflict controller for ordinary commands and public reactions.
    private bool BeginPublicReaction(Routine routine)
    {
        if (routine.Plan.Action == (int)CampusAction.PublicSlap)
        {
            return BeginPublicSlap(routine);
        }

        if (routine.Plan.Action is not ((int)CampusAction.Insult or (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear or (int)CampusAction.GoAway) || routine.Plan.TargetSeat is not { } targetSeat ||
            _world.Location(routine.Seat) is not { } actor || !TryTargetLocation(targetSeat, out var partner) ||
            HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat))
        {
            return false;
        }

        if (!HasReachedContactTarget(routine, actor, partner))
        {
            return PrepareLeg(routine);
        }

        if (IsManualPlayer(targetSeat))
        {
            if (PlayerPrompt?.Invoke(routine.Seat, routine.Plan) != true)
            {
                return false;
            }

            routine.Stage = RoutineStage.PlayerPrompt;
            _world.SetMotion(routine.Seat, new(false)
            {
                Action = routine.Plan.Action,
                Partner = targetSeat
            });

            return true;
        }
        if (!_social.CanResolveConflict(
            routine.Plan.Action,
            routine.Seat,
            targetSeat,
            routine.Plan.AboutSeat) ||
            _social.HasFightIgnoreHistory(targetSeat, routine.Seat) || !TryDetachContactTarget(targetSeat))
        {
            return false;
        }
        _social.CompletePublicMeetingContact(
            routine.Seat,
            targetSeat,
            actor.Room,
            Draw);
        global::AAReborn.Gameplay.Class.Social.CampusSocialState socialState = _social;
        int conflictAction = routine.Plan.Action;
        int initiatorSeat = routine.Seat;
        int recipientSeat = targetSeat;
        global::System.Func<int> drawRandom = Draw;
        int conversationRoom = actor.Room;
        int cycleDay = _class.CycleDay;
        int roomOccupantCount = RoomOccupants(actor.Room);
        var outcome = socialState.ResolvePublicConflict(
            conflictAction,
            initiatorSeat,
            recipientSeat,
            drawRandom,
            conversationRoom,
            cycleDay,
            roomOccupantCount,
            beforeEffects: resolvedOutcome =>
            {
                foreach (var line in _lowTalk.Select(resolvedOutcome, _class, _social))
                {
                    routine.Speech.Enqueue(line);
                }
            },
            subject: routine.Plan.AboutSeat);
        if (outcome is null)
        {
            return false;
        }

        routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;
        routine.RefusalGesture = outcome.Response == (int)CampusResponse.Refused && HasRefusal(routine.Plan.Action);
        routine.Stage = RoutineStage.Acting;
        int initiatorFacingSeat = routine.Seat;
        int initiatorRoom = actor.Room;
        global::Godot.Transform3D initiatorFacingPose = Face(actor.Pose, partner.Pose.Origin);
        _world.Move(initiatorFacingSeat, initiatorRoom, initiatorFacingPose);
        int recipientFacingSeat = targetSeat;
        int recipientRoom = partner.Room;
        global::Godot.Transform3D recipientFacingPose = Face(partner.Pose, actor.Pose.Origin);
        _world.Move(recipientFacingSeat, recipientRoom, recipientFacingPose);
        _world.SetMotion(routine.Seat, new(false)
        {
            Action = routine.Plan.Action,
            Partner = targetSeat
        });
        _world.SetMotion(targetSeat, new(false)
        {
            Action = routine.Plan.Action,
            Partner = routine.Seat
        });
        PlayNextLine(routine);

        return true;
    }

    private bool CompletePublicReaction(Routine routine)
    {
        if (routine.Plan.Action != (int)CampusAction.GoAway || !routine.Accepted || routine.Plan.TargetSeat is not { } dismissedSeat ||
            _world.Location(dismissedSeat) is not { } location)
        {
            return false;
        }

        int destination = _world.Routes.DismissalRoom(location.Room);
        Finish(routine);
        // Existing 50/GetOut travel uses the same MP_tousou destination path.
        if (destination >= 0 && destination != location.Room)
        {
            StartTravel(dismissedSeat, (int)CampusAction.GoAway, destination);
        }

        return true;
    }
}
