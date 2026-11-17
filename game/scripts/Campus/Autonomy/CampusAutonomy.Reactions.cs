using Godot;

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

    private PublicPerception ReadPublicPerception(int observer)
    {
        if (!TryTargetLocation(observer, out var actor))
        {
            return new([], []);
        }

        var sameRoom = new List<int>();
        var near = new List<int>();
        var seen = new List<int>();
        foreach (int target in _class.Roster.Keys)
        {
            if (target == observer || !TryTargetLocation(target, out var other) || other.Room != actor.Room)
            {
                continue;
            }

            sameRoom.Add(target);
            if (actor.Room is < 0 or >= PublicActivityRoomLimit)
            {
                continue;
            }

            float distance = actor.Pose.Origin.DistanceTo(other.Pose.Origin);
            if (distance <= PublicEncounterNearDistance)
            {
                near.Add(target);
            }
            else if (CanObserveEncounter(actor.Pose, other.Pose))
            {
                seen.Add(target);
            }
        }
        near.AddRange(seen);

        return new(sameRoom.ToArray(), near.ToArray());
    }
    private readonly Dictionary<(int Category, int Token, string Reason), int> _blockedPublicReactions = [];
    private bool _publicReactionPromptOpened;
    internal IReadOnlyDictionary<(int Category, int Token, string Reason), int> BlockedPublicReactions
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
        _conversationReactionViews.Clear();
        _affectionReactionViews.Clear();
        _publicAffections.Clear();
        _fightReactionViews.Clear();
        _blockedPublicReactions.Clear();
        _publicReactionPromptOpened = false;
        _publicSlaps.Clear();
        _publicSlapRecovery.Clear();
        _publicConversationReactions.Clear();
        foreach (var state in _publicFights.Values)
        {
            _social.CancelPublicFight(state.Outcome.Conversation);
        }

        _publicFights.Clear();
        _publicFightObservations.Clear();
    }

    //55BA10 refreshes physical near/seen and reaction views before the shuffled
    //56E430 task pass, whose task3 handler dispatches572A40 contact.
    private void ObservePublicReactions()
    {
        _publicReactionViews.Clear();
        _conversationReactionViews.Clear();
        _affectionReactionViews.Clear();
        _fightReactionViews.Clear();
        foreach (int observer in _class.Roster.Keys)
        {
            if (!TryTargetLocation(observer, out var actor) || !_class.Roster.TryGetValue(observer, out var member))
            {
                _social.RefreshActivityOpinions(observer);
                continue;
            }

            var view = ReadPublicPerception(observer);
            var sameRoom = view.OtherRoomSeats;
            var perceived = view.PerceivedSeats;
            _aggregatePerceivedSeats[observer] = perceived;
            foreach (int target in perceived)
            {
                _social.ObservePrivateRoomIntrusion(observer, target, actor.Room);
            }
            _publicReactions.Observe(observer, perceived);
            _social.RefreshActivityOpinions(observer);
            ObserveEncounterWitnesses(observer, perceived);
            _social.ObserveSoloEncounterWitnesses(observer, perceived);
            ObserveConversationReactions(observer, perceived);
            ObserveFightReactions(observer, perceived);
            ObserveAffectionReactions(observer, perceived);
            bool misplaced = CampusIntrusionReactionRules.WrongGenderRoom(actor.Room, member.Gender);
            int[] intruders = !misplaced ? perceived.Where(
                target =>
                CampusIntrusionReactionRules.WrongGenderRoom(actor.Room, _class.Roster[target].Gender)).ToArray() : [];
            int[] occupants = misplaced ? perceived.Where(
                target =>
                !CampusIntrusionReactionRules.WrongGenderRoom(actor.Room, _class.Roster[target].Gender)).ToArray() : [];
            // 590F75 collects55CC60's whole-room list separately from511240.
            // 5925DA..592601 uses that list minus self for rows105/106, so an
            // unseen classmate elsewhere in the same room still counts.
            _publicReactionViews[observer] = new(sameRoom.Length, intruders, occupants);
        }
    }

    // Category1 encounter observation precedes this call. Category3 precedes7;
    // the other native situations are deliberately not aliased to these two.
    private bool TryPlanPublicReaction(int seat, double delta, HashSet<int> busy)
    {
        _publicReactionPromptOpened = false;
        //517B60 excludes retained departure14 and active reaction16.
        var activity = ReadAiActivity(seat);
        if (activity.Flag14 || activity.Flag16)
        {
            return false;
        }

        if (!_publicReactionViews.TryGetValue(seat, out var view) ||
            !_actors.TryGetLocation(seat, out var location) || location.Room is < 0 or >= PublicActivityRoomLimit ||
            _encounterParticipants.Contains(seat) || IsPublicSlapRecovering(seat) || HasConversationPartner(seat))
        {
            return false;
        }

        _routines.TryGetValue(seat, out var previous);
        bool preparing = previous is { Plan.Action: NativePreparePeriodAction105, Plan.TargetSeat: null, Stage: Stage.Door or Stage.Entry or Stage.Local };
        if (previous is not null && !preparing &&
            !OrdinaryLinkCanReact(previous) && (previous.Plan.Action != (int)CampusAction.None || previous.Plan.TargetSeat.HasValue ||
             previous.Stage is not (Stage.Door or Stage.Entry or Stage.Local or Stage.Acting)))
        {
            return false;
        }

        if (previous is null && busy.Contains(seat))
        {
            return false;
        }

        int intrusionCategory = (int)NpcReactionCategory.Intrusion;
        int wrongRoomCategory = (int)NpcReactionCategory.WrongRoom;
        int observerClothingState = (int)_actors.SchoolDay.ClothingState(seat);
        double milliseconds = delta * ReactionMillisecondsPerSecond;
        NpcReactionChoice? choice = _publicReactions.Plan(
            seat,
            intrusionCategory,
            milliseconds,
            view.Intruders,
            target =>
            {
                int targetClothingState = (int)_actors.SchoolDay.ClothingState(target);

                return _social.IntrusionReactionWeights(
                    intrusionCategory,
                    seat,
                    target,
                    view.Others,
                    observerClothingState,
                    targetClothingState);
            },
            (token, target) => PublicReactionOperationEnabled(seat, token, target),
            Draw);
        choice ??= _publicReactions.Plan(
            seat,
            wrongRoomCategory,
            milliseconds,
            view.Occupants,
            target =>
            {
                int targetClothingState = (int)_actors.SchoolDay.ClothingState(target);

                return _social.IntrusionReactionWeights(
                    wrongRoomCategory,
                    seat,
                    target,
                    view.Others,
                    observerClothingState,
                    targetClothingState);
            },
            (token, target) => PublicReactionOperationEnabled(seat, token, target),
            Draw);
        choice ??= PlanFightReaction(seat, delta);
        choice ??= PlanAffectionReaction(seat, delta);
        choice ??= PlanConversationReaction(seat, delta);
        if (choice is not { } selected)
        {
            return false;
        }

        if (selected.Category == (int)NpcReactionCategory.Fight)
        {
            return DispatchFightReaction(
                seat,
                location.Room,
                selected,
                busy);
        }

        bool roomReaction = selected.Category == intrusionCategory || selected.Category == wrongRoomCategory;
        if (roomReaction && !_social.ApplyIntrusionReaction(
            selected.Category,
            selected.Token,
            seat,
            selected.TargetSeat,
            Draw))
        {
            return BlockPublicReaction(selected, "original reaction effect tables unavailable");
        }

        _social.RecordIntrusionReaction(
            selected.Category,
            selected.Token,
            seat,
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
                seat,
                location.Room,
                selected,
                busy);
        }

        bool pairedReaction = selected.Category == (int)NpcReactionCategory.Conversation ||
            selected.Category == (int)NpcReactionCategory.Affection;
        if (pairedReaction && selected.Token is (int)NpcReactionToken.Action63 or (int)NpcReactionToken.Action64)
        {
            return BeginPublicConversationReactionApproach(
                seat,
                location.Room,
                selected,
                busy);
        }

        if (selected.Action is { } action)
        {
            if (!IsAvailableOrdinaryTarget(selected.TargetSeat, busy) || (action == (int)CampusAction.PublicSlap
                ? !(IsManualPlayer(selected.TargetSeat) && PublicSlapPrompt is not null
                    ? _social.CanBeginManualPublicSlap(seat, selected.TargetSeat)
                    : _social.CanResolvePublicSlap(seat, selected.TargetSeat))
                : !_social.CanResolveConflict(action, seat, selected.TargetSeat)))
            {
                return BlockPublicReaction(selected, "recipient or original conflict coefficients unavailable");
            }

            var plan = new NpcPlan(action, selected.TargetSeat, location.Room);
            var routine = new Routine(seat, plan, running: true)
            {
                RoomReaction = roomReaction
            };
            if (!PrepareLeg(routine))
            {
                return BlockPublicReaction(selected, "recipient approach route unavailable");
            }

            _routines[seat] = routine;
            busy.Add(seat);
            busy.Add(selected.TargetSeat);

            return true;
        }
        if (selected.Token == (int)NpcReactionToken.Escape)
        {
            return BeginPublicReactionEscape(
                seat,
                location.Room,
                selected,
                busy);
        }

        return BlockPublicReaction(selected, "unimplemented native operation");
    }

    private bool BeginPublicReactionEscape(
        int seat,
        int room,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        //4EAD00 loads MP_tousou;592D80 token2 indexes it by current room.
        int destination = _rooms.DismissalRoom(room);
        if (destination is < 0 or >= PublicActivityRoomLimit)
        {
            return BlockPublicReaction(choice, "original escape destination unavailable");
        }

        var plan = new NpcPlan((int)CampusAction.None, null, destination);
        var routine = new Routine(seat, plan, running: true)
        {
            PublicReactionEscape = true
        };
        bool entering = false;
        if (_routines.TryGetValue(seat, out var previous) && previous.Stage == Stage.Entry)
        {
            // Doorway anchors can lie outside ordinary walkable floor; finish their authored entry leg before rerouting.
            var entry = previous.Points.ToArray();
            entering = QueueLeg(routine, Stage.Entry, entry);
        }
        if (!entering && !PrepareLeg(routine))
        {
            //573E20 leaves the accepted escape pending when no route is ready.
            routine.Stage = Stage.PendingRoute;
            _actors.SetMotion(seat, false);
        }
        _routines[seat] = routine;
        busy.Add(seat);
        int personality = _class.Roster[seat].Personality;
        // 592D80 requests background voice row0 through 4E1610 when escape starts.
        if (choice.Category != (int)NpcReactionCategory.EncounterContinuation &&
            room == _playerLocation().Room && CampusLowTalk.EscapeVoice(personality) is { } voice)
        {
            EscapeVoiceStarted?.Invoke(seat, room, voice);
        }

        return true;
    }

    private bool BlockPublicReaction(NpcReactionChoice choice, string reason)
    {
        var key = (choice.Category, choice.Token, reason);
        _blockedPublicReactions[key] = _blockedPublicReactions.GetValueOrDefault(key) + 1;

        // A selected unsupported operation has already consumed its roll. It
        // must not be replaced by another operation or by ordinary planning.
        return true;
    }

    private bool BeginPublicReactionGather(
        int seat,
        int room,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        var candidates = _class.Roster.Keys.Where(
            target => target != seat && !busy.Contains(target))
            .Where(
                target => !IsManualPlayer(target) || PlayerPrompt is not null)
            .Select(
                target => TryTargetLocation(target, out var location)
                ? new NpcCandidate(target, location.Room) : new NpcCandidate(target, UnknownPublicReactionRoom))
            .ToArray();
        int player = _class.PlayerSeat;
        bool canAskPlayer = OpenIncomingGroup is not null && CanAskPlayerToJoinGroup?.Invoke(room) == true &&
            !CampusSocialRules.AdditionalFlag("pc_auto_mode") &&
            !CampusSocialRules.AdditionalFlag("disable_npc_to_pc_action");

        bool Adjacent(int from, int to)
        {
            return _rooms.GetExits(from).Contains(to);
        }

        var group = canAskPlayer
            ? _groupRules.BeginIncoming(
                (int)CampusAction.GatherAround,
                seat,
                room,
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
                seat,
                room,
                _class,
                _period,
                candidates,
                _social,
                Draw,
                _clock,
                null,
                Adjacent);
        if (group is null)
        {
            return BlockPublicReaction(choice, "native GatherAround task unavailable");
        }

        if (IsManualPlayer(player) && group.Participants.Contains(player) && OpenIncomingGroup is { } open)
        {
            _publicReactionPromptOpened = true;
            open(group);
        }
        else
        {
            // The native task still announces when there are no accepted invitees.
            var gathering = new Gathering(
                group.Action,
                group.Initiator,
                group.Room,
                group.Participants,
                group);
            StartGathering(gathering);
            busy.UnionWith(gathering.Seats);
        }

        return true;
    }

    private bool PublicReactionOperationEnabled(int actor, int token, int target)
    {
        bool Flag(string key)
        {
            return CampusSocialRules.AdditionalFlag(key);
        }

        if (token is (int)NpcReactionToken.GoAway or (int)NpcReactionToken.Insult or (int)NpcReactionToken.PublicSlap)
        {
            // 593CE0 calls595BC0 with CL=0: contact settings, not interruption settings.
            bool playerTarget = target == _class.PlayerSeat;
            bool automaticPlayer = actor == _class.PlayerSeat && Flag("pc_auto_mode");
            if (!CampusIntrusionReactionRules.InteractionEnabled(
                NativePublicContactMode,
                playerTarget,
                automaticPlayer,
                Flag))
            {
                return false;
            }
        }

        switch ((NpcReactionToken)token)
        {
            case NpcReactionToken.GoAway:
                return !Flag("disable_commands");
            case NpcReactionToken.Insult:
                return !Flag("disable_insults_and_rumors");
            case NpcReactionToken.PublicSlap:
                return !Flag("disable_violence");
            case NpcReactionToken.Gather:
                return !Flag("disable_everyone_actions");
            case NpcReactionToken.Escape:
                return !Flag("prevent_npc_escape");
            case NpcReactionToken.None:
            case NpcReactionToken.Action65:
            case NpcReactionToken.Action63:
            case NpcReactionToken.Action64:
            case NpcReactionToken.Observe:
            case NpcReactionToken.ObserveAlternate:
            case NpcReactionToken.OutgoingSummons:
            case NpcReactionToken.IncomingSummons:
            case NpcReactionToken.SummonTeacher:
            case NpcReactionToken.Fight:
            case NpcReactionToken.Remember:
            case NpcReactionToken.NoneAlternate:
            case NpcReactionToken.Action66:
            case NpcReactionToken.Action67:
            case NpcReactionToken.JoinThreeCharacter:
            case NpcReactionToken.AlternatePartner:
            case NpcReactionToken.EncounterGroup:
            default:

                return true;
        }
    }

    private bool IsRoomReactionCurrent(Routine routine)
    {
        if (!routine.RoomReaction || routine.Stage is Stage.Acting or Stage.PlayerPrompt)
        {
            return true;
        }

        return _actors.TryGetLocation(routine.Seat, out var actor) && actor.Room == routine.Plan.Room &&
            routine.Plan.TargetSeat is { } target && TryTargetLocation(target, out var partner) && partner.Room == routine.Plan.Room;
    }

    // Shared generic conflict controller for ordinary commands and public reactions.
    private bool BeginPublicReaction(Routine routine)
    {
        if (routine.Plan.Action == (int)CampusAction.PublicSlap)
        {
            return BeginPublicSlap(routine);
        }

        if (routine.Plan.Action is not ((int)CampusAction.Insult or (int)CampusAction.AskToIgnore or (int)CampusAction.AskToWear or (int)CampusAction.GoAway) || routine.Plan.TargetSeat is not { } target ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(target, out var partner) ||
            HasConversationPartner(routine.Seat) || HasConversationPartner(target))
        {
            return false;
        }

        if (!HasReachedContactTarget(routine, actor, partner))
        {
            return PrepareLeg(routine);
        }

        if (IsManualPlayer(target))
        {
            if (PlayerPrompt?.Invoke(routine.Seat, routine.Plan) != true)
            {
                return false;
            }

            routine.Stage = Stage.PlayerPrompt;
            _actors.SetMotion(
                routine.Seat,
                false,
                action: routine.Plan.Action,
                partner: target);

            return true;
        }
        if (!_social.CanResolveConflict(
            routine.Plan.Action,
            routine.Seat,
            target,
            routine.Plan.AboutSeat) ||
            _social.HasFightIgnoreHistory(target, routine.Seat) || !TryDetachContactTarget(target))
        {
            return false;
        }
        _social.CompletePublicMeetingContact(
            routine.Seat,
            target,
            actor.Room,
            Draw);
        global::CampusSocialState receiverSocial = _social;
        int computedAction = routine.Plan.Action;
        int computedInitiator = routine.Seat;
        int computedRecipient = target;
        global::System.Func<int> computedDraw = Draw;
        int computedRoom = actor.Room;
        int computedCycleDay = _class.CycleDay;
        int computedRoomOccupants = RoomOccupants(actor.Room);
        var outcome = receiverSocial.ResolvePublicConflict(
            computedAction,
            computedInitiator,
            computedRecipient,
            computedDraw,
            computedRoom,
            computedCycleDay,
            computedRoomOccupants,
            beforeEffects: result =>
            {
                foreach (var line in _lowTalk.Select(result, _class, _social))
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
        routine.RefusalGesture = outcome.Response == (int)CampusResponse.Refused && CampusMotion.HasRefusal(routine.Plan.Action);
        routine.Stage = Stage.Acting;
        global::CampusPopulation receiverActors = _actors;
        int computedSeat2 = routine.Seat;
        int computedRoom2 = actor.Room;
        global::Godot.Transform3D computedPose = Face(actor.Pose, partner.Pose.Origin);
        receiverActors.Move(computedSeat2, computedRoom2, computedPose);
        global::CampusPopulation receiverActors2 = _actors;
        int computedSeat3 = target;
        int computedRoom3 = partner.Room;
        global::Godot.Transform3D computedPose2 = Face(partner.Pose, actor.Pose.Origin);
        receiverActors2.Move(computedSeat3, computedRoom3, computedPose2);
        _actors.SetMotion(
            routine.Seat,
            false,
            action: routine.Plan.Action,
            partner: target);
        _actors.SetMotion(
            target,
            false,
            action: routine.Plan.Action,
            partner: routine.Seat);
        PlayNextLine(routine);

        return true;
    }

    private bool CompletePublicReaction(Routine routine)
    {
        if (routine.Plan.Action != (int)CampusAction.GoAway || !routine.Accepted || routine.Plan.TargetSeat is not { } target ||
            !_actors.TryGetLocation(target, out var location))
        {
            return false;
        }

        int destination = _rooms.DismissalRoom(location.Room);
        Finish(routine);
        // Existing 50/GetOut travel uses the same MP_tousou destination path.
        if (destination >= 0 && destination != location.Room)
        {
            StartTravel(target, (int)CampusAction.GoAway, destination);
        }

        return true;
    }
}
