using System.Numerics;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Vector3 = Godot.Vector3;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const double ReactionMillisecondsPerSecond = 1000;
    private const float PublicReactionSpacingTolerance = .01f;
    private const int UnknownPublicReactionRoom = -1;
    private const int NativePublicContactMode = 0;
    private readonly Dictionary<int, int[]> _aggregatePerceivedSeats = [];
    private readonly ObservationActor[] _observationActors = new ObservationActor[GameSession.SeatCount];

    private readonly ObservationParticipants _observationParticipants = new();
    private readonly CampusAiActivity[] _observedActivities = new CampusAiActivity[GameSession.SeatCount];
    private readonly Dictionary<int, PublicReactionView> _publicReactionViews = [];
    private readonly NpcReactionPlanner _publicReactions = new();
    private ObservationFrame? _observationFrame;
    private uint _observingSeats;

    private bool _publicReactionPromptOpened;

    private PublicPerception ReadPublicPerception(int observer)
    {
        var near = new List<int>();
        var seen = new List<int>();
        int[] occupants = OtherRoomSeats(observer, CollectVisible).ToArray();
        near.AddRange(seen);

        return new PublicPerception(occupants, near.ToArray());

        void CollectVisible(int seat, Visibility visibility)
        {
            CollectVisibleSeat(visibility, seat, near, seen);
        }
    }

    private IEnumerable<int> OtherRoomSeats(int observer, Action<int, Visibility>? observe = null)
    {
        if (!TryTargetLocation(observer, out CampusActorLocation actor))
            yield break;

        foreach (int otherSeat in _class.Roster.Keys)
        {
            if (otherSeat == observer || !TryTargetLocation(otherSeat, out CampusActorLocation other) || other.Room != actor.Room)
                continue;

            if (observe is not null && actor.Room is >= 0 and < PublicActivityRoomLimit)
                observe(otherSeat, EncounterVisibility(actor.Pose, other.Pose));

            yield return otherSeat;
        }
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
        _publicSlapRecovery.Clear();
        _publicConversationReactions.Clear();

        foreach (PublicFight fightController in _publicFights.Values)
            _social.CancelPendingFight(fightController.Outcome.Conversation);

        _publicFights.Clear();
        _publicFightObservations.Clear();
    }

    //55BA10 refreshes physical near/seen and reaction views before the shuffled
    //56E430 task pass, whose task3 handler dispatches572A40 contact.
    private void ObservePublicReactions()
    {
        var count = 0;
        uint capturedSeats = 0;
        _observationParticipants.GatheringSeats = 0;
        Array.Clear(_observationParticipants.Encounters);

        foreach (NpcEncounterState encounter in _npcEncounters.Values)
        {
            CampusEncounterRequest request = encounter.Session.Request;
            _observationParticipants.Encounters[request.InitiatorSeat] ??= encounter;
            _observationParticipants.Encounters[request.RecipientSeat] ??= encounter;
        }

        foreach (Gathering gathering in _gatherings)
        {
            if (gathering.EncounterGroup is not null)
                continue;

            _observationParticipants.GatheringSeats |= 1u << gathering.Initiator;

            foreach (int seat in gathering.Invitees)
                _observationParticipants.GatheringSeats |= 1u << seat;
        }

        foreach ((int seat, RosterMember member) in _class.Roster)
        {
            CampusAiActivity activity = ProjectActivity(seat, _observationParticipants);
            var witnessActivity = new WitnessActivity(activity.PartnerSeat.HasValue && (activity.IsEncounterActive || activity.AiState == (int)CampusAiState.Executing), activity.GestureId == (int)CampusGesture.SoloEncounter);
            _observationActors[count++] = new ObservationActor(seat, TryTargetLocation(seat, out CampusActorLocation location) ? location : null, member.Gender, witnessActivity);
            _observedActivities[seat] = activity;
            capturedSeats |= 1u << seat;
        }

        Span<ObservationActor> actors = _observationActors.AsSpan(0, count);

        _observationFrame ??= new ObservationFrame();
        _observationFrame.Update(actors);

        _publicReactionViews.Clear();
        _conversationReactionViews.Clear();
        _affectionReactionViews.Clear();
        _fightReactionViews.Clear();

        // No controller or module runs during observation. The shuffled action pass and immediate UI reads use live state.
        _observingSeats = capturedSeats;

        try
        {
            for (var index = 0; index < count; index++)
            {
                ref readonly ObservationActor actor = ref actors[index];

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
        int[] perceived = view.PerceivedSeats;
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
        CampusAiActivity activity = ReadAiActivity(observerSeat);

        if (activity.PreserveActivity || activity.InteractionLocked)
            return false;

        if (!_publicReactionViews.TryGetValue(observerSeat, out PublicReactionView? view) || _world.Location(observerSeat) is not { } location || location.Room is < 0 or >= PublicActivityRoomLimit || _encounterParticipants.Contains(observerSeat) || IsPublicSlapRecovering(observerSeat) || HasConversationPartner(observerSeat))
            return false;

        _routines.TryGetValue(observerSeat, out Routine? previousRoutine);
        bool preparing = previousRoutine is { Plan.Action: PrepareForPeriodAction, Plan.TargetSeat: null, Stage: RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Local };

        if (previousRoutine is not null && !preparing && !OrdinaryLinkCanReact(previousRoutine) && !CanReactDuringContactPursuit(activity) && (previousRoutine.Plan.Action != (int)CampusAction.None || previousRoutine.Plan.TargetSeat.HasValue || previousRoutine.Stage is not (RoutineStage.Door or RoutineStage.RoomEntry or RoutineStage.Local or RoutineStage.Acting)))
            return false;

        if (previousRoutine is null && busy.Contains(observerSeat))
            return false;

        var intrusionCategory = (int)NpcReactionCategory.Intrusion;
        var wrongRoomCategory = (int)NpcReactionCategory.WrongRoom;
        var observerClothingState = (int)_world.SchoolDay.ClothingState(observerSeat);
        double milliseconds = delta * ReactionMillisecondsPerSecond;

        NpcReactionChoice? reactionChoice = _publicReactions.Plan(observerSeat, intrusionCategory, milliseconds, view.Intruders, intruderSeat =>
        {
            var intruderClothingState = (int)_world.SchoolDay.ClothingState(intruderSeat);

            return _social.IntrusionReactionWeights(intrusionCategory, observerSeat, intruderSeat, view.Others, observerClothingState, intruderClothingState);
        }, (operationToken, targetSeat) => PublicReactionOperationEnabled(observerSeat, operationToken, targetSeat), _draw);

        reactionChoice ??= _publicReactions.Plan(observerSeat, wrongRoomCategory, milliseconds, view.Occupants, occupantSeat =>
        {
            var occupantClothingState = (int)_world.SchoolDay.ClothingState(occupantSeat);

            return _social.IntrusionReactionWeights(wrongRoomCategory, observerSeat, occupantSeat, view.Others, observerClothingState, occupantClothingState);
        }, (operationToken, targetSeat) => PublicReactionOperationEnabled(observerSeat, operationToken, targetSeat), _draw);

        reactionChoice ??= PlanFightReaction(observerSeat, delta);
        reactionChoice ??= PlanAffectionReaction(observerSeat, delta);
        reactionChoice ??= PlanConversationReaction(observerSeat, delta);

        if (reactionChoice is not { } selected)
            return false;

        if (selected.Category == (int)NpcReactionCategory.Fight)
            return DispatchFightReaction(observerSeat, location.Room, selected, busy);

        bool roomReaction = selected.Category == intrusionCategory || selected.Category == wrongRoomCategory;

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

        if (destination is < 0 or >= PublicActivityRoomLimit)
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
        bool canAskPlayer = OpenIncomingGroup is not null && CanAskPlayerToJoinGroup?.Invoke((int)CampusAction.GatherAround, gatheringRoom) == true && !GameSession.EffectiveAutoPlayer && !CampusSocialRules.AdditionalFlag("disable_npc_to_pc_action");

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

            if (!CampusIntrusionReactionRules.InteractionEnabled(NativePublicContactMode, playerTarget, automaticPlayer, CampusSocialRules.AdditionalFlag))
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

    // Shared generic conflict controller for ordinary commands and public reactions.
    private bool BeginPublicReaction(Routine routine)
    {
        if (routine.Plan.Action == (int)CampusAction.PublicSlap)
            return BeginPublicSlap(routine);

        if (routine.Plan.Action is not ((int)CampusAction.Insult or (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear or (int)CampusAction.GoAway) || routine.Plan.TargetSeat is not { } targetSeat || _world.Location(routine.Seat) is not { } actor || !TryTargetLocation(targetSeat, out CampusActorLocation partner) || HasConversationPartner(routine.Seat) || HasConversationPartner(targetSeat))
            return false;

        if (!HasReachedContactTarget(routine, actor, partner))
            return PrepareLeg(routine);

        if (IsManualPlayer(targetSeat))
        {
            if (PlayerPrompt?.Invoke(routine.Seat, routine.Plan) != true)
                return false;

            routine.Stage = RoutineStage.PlayerPrompt;

            _world.SetMotion(routine.Seat, new CampusActorMotion(false)
            {
                Action = routine.Plan.Action,
                Partner = targetSeat
            });

            return true;
        }

        if (!_social.CanResolveConflict(routine.Plan.Action, routine.Seat, targetSeat, routine.Plan.AboutSeat) || _social.HasFightIgnoreHistory(targetSeat, routine.Seat) || !TryDetachContactTarget(targetSeat))
            return false;

        _social.CompletePublicMeetingContact(routine.Seat, targetSeat, actor.Room, _draw);
        int conflictAction = routine.Plan.Action;
        int initiatorSeat = routine.Seat;
        int conversationRoom = actor.Room;
        int cycleDay = _class.CycleDay;
        int roomOccupantCount = RoomOccupants(actor.Room);

        CampusSocialOutcome? outcome = _social.ResolvePublicConflict(conflictAction, initiatorSeat, targetSeat, _draw, conversationRoom, cycleDay, roomOccupantCount, resolvedOutcome =>
        {
            foreach (CampusSpeechLine line in _lowTalk.Select(resolvedOutcome, _class, _social))
                routine.Speech.Enqueue(line);
        }, routine.Plan.AboutSeat);

        if (outcome is null)
            return false;

        routine.Accepted = outcome.Response == (int)CampusResponse.Accepted;
        routine.RefusalGesture = outcome.Response == (int)CampusResponse.Refused && HasRefusal(routine.Plan.Action);
        routine.Stage = RoutineStage.Acting;
        FacePublicPair(routine, targetSeat, actor, partner);
        PlayNextLine(routine);

        return true;
    }

    private bool CompletePublicReaction(Routine routine)
    {
        if (routine.Plan.Action != (int)CampusAction.GoAway || !routine.Accepted || routine.Plan.TargetSeat is not { } dismissedSeat || _world.Location(dismissedSeat) is not { } location)
            return false;

        int destination = _world.Routes.DismissalRoom(location.Room);
        Finish(routine);

        // Existing 50/GetOut travel uses the same MP_tousou destination path.
        if (destination >= 0 && destination != location.Room)
            StartTravel(dismissedSeat, (int)CampusAction.GoAway, destination);

        return true;
    }

    private static bool RememberPair(Span<uint> partners, int first, int second)
    {
        if ((partners[first] & (1u << second)) != 0)
            return false;

        partners[first] |= 1u << second;
        partners[second] |= 1u << first;

        return true;
    }

    private sealed class ObservationParticipants
    {
        internal readonly NpcEncounterState?[] Encounters = new NpcEncounterState?[GameSession.SeatCount];
        internal uint GatheringSeats;
    }

    private sealed record PublicReactionView(int Others, int[] Intruders, int[] Occupants);
    private sealed record PublicPerception(int[] OtherRoomSeats, int[] PerceivedSeats);
    private readonly record struct WitnessActivity(bool HasPartnerInAction, bool HasSoloGesture);
    private readonly record struct ObservationActor(int Seat, CampusActorLocation? Location, int Gender, WitnessActivity Activity);
    private sealed record ObservationView(PublicReactionView Reaction, int[] PerceivedSeats, int[] PairedSeats, int[] SoloSeats);

    private sealed class ObservationFrame
    {
        private readonly ObservationActor[] _actors = new ObservationActor[GameSession.SeatCount];
        private readonly Dictionary<int, uint> _rooms = [];
        private readonly ObservationView?[] _views = new ObservationView?[GameSession.SeatCount];
        private int _count;

        internal void Update(ReadOnlySpan<ObservationActor> actors)
        {
            if (actors.SequenceEqual(_actors.AsSpan(0, _count)))
                return;

            uint changed = 0;

            for (var index = 0; index < _count; index++)
            {
                if (index < actors.Length && actors[index].Equals(_actors[index]))
                    continue;

                if (_actors[index].Location is { } previous)
                    changed |= _rooms[previous.Room];
            }

            _rooms.Clear();

            for (var index = 0; index < actors.Length; index++)
            {
                if (actors[index].Location is { } location)
                    _rooms[location.Room] = _rooms.GetValueOrDefault(location.Room) | (1u << index);
            }

            for (var index = 0; index < actors.Length; index++)
            {
                if ((index >= _count || !actors[index].Equals(_actors[index])) && actors[index].Location is { } current)
                    changed |= _rooms[current.Room];
            }

            while (changed != 0)
            {
                _views[BitOperations.TrailingZeroCount(changed)] = null;
                changed &= changed - 1;
            }

            actors.CopyTo(_actors);
            _count = actors.Length;
        }

        internal ObservationView Read(int index, CampusActorLocation location)
        {
            if (_views[index] is { } prepared)
                return prepared;

            uint others = _rooms[location.Room] & ~(1u << index);
            uint near = 0;
            uint seen = 0;

            if (location.Room is >= 0 and < PublicActivityRoomLimit)
                for (uint remaining = others; remaining != 0; remaining &= remaining - 1)
                {
                    int other = BitOperations.TrailingZeroCount(remaining);

                    switch (EncounterVisibility(location.Pose, _actors[other].Location!.Value.Pose))
                    {
                        case Visibility.Near:
                            near |= 1u << other;

                            break;
                        case Visibility.Seen:
                            seen |= 1u << other;

                            break;
                        case Visibility.Outside:
                            break;
                        default:
                            throw new InvalidOperationException();
                    }
                }

            uint pairs = 0;
            uint solo = 0;
            uint intruders = 0;
            uint properOccupants = 0;
            bool misplaced = CampusIntrusionReactionRules.WrongGenderRoom(location.Room, _actors[index].Gender);

            for (uint remaining = near | seen; remaining != 0; remaining &= remaining - 1)
            {
                int position = BitOperations.TrailingZeroCount(remaining);
                ref readonly ObservationActor other = ref _actors[position];
                uint bit = 1u << position;

                if (other.Activity.HasPartnerInAction)
                    pairs |= bit;

                if (other.Activity.HasSoloGesture)
                    solo |= bit;

                bool otherMisplaced = CampusIntrusionReactionRules.WrongGenderRoom(location.Room, other.Gender);

                if (!misplaced && otherMisplaced)
                    intruders |= bit;
                else if (misplaced && !otherMisplaced)
                    properOccupants |= bit;
            }

            var reaction = new PublicReactionView(BitOperations.PopCount(others), Seats(intruders), Seats(properOccupants));

            return _views[index] = new ObservationView(reaction, Seats(near | seen), Seats(pairs), Seats(solo));

            int[] Seats(uint members)
            {
                if (members == 0)
                    return [];

                var seats = new int[BitOperations.PopCount(members)];
                var cursor = 0;

                for (uint remaining = members & near; remaining != 0; remaining &= remaining - 1)
                    seats[cursor++] = _actors[BitOperations.TrailingZeroCount(remaining)].Seat;

                for (uint remaining = members & seen; remaining != 0; remaining &= remaining - 1)
                    seats[cursor++] = _actors[BitOperations.TrailingZeroCount(remaining)].Seat;

                return seats;
            }
        }
    }
}