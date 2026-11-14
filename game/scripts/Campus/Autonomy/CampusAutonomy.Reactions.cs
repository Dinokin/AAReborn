using Godot;

internal sealed partial class CampusAutonomy
{
    private const double ReactionMillisecondsPerSecond = 1000;
    private sealed record PublicReactionView(int Others, int[] Intruders, int[] Occupants);
    private readonly NpcReactionPlanner _publicReactions = new();
    private readonly Dictionary<int, PublicReactionView> _publicReactionViews = [];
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

    // Call after every actor's movement update and before the shuffled planner
    // pass (55BA10 -> 552FF0). Perception/memory is independent of idle deadlines.
    private void ObservePublicReactions()
    {
        _publicReactionViews.Clear();
        _conversationReactionViews.Clear();
        _affectionReactionViews.Clear();
        _fightReactionViews.Clear();
        foreach (int observer in _actors.Seats)
        {
            if (!_actors.TryGetLocation(observer, out var actor) || !_class.Roster.TryGetValue(observer, out var member))
            {
                continue;
            }

            var sameRoom = new List<int>();
            var perceived = new List<int>();
            foreach (int target in _class.Roster.Keys)
            {
                if (target == observer || !TryTargetLocation(target, out var other) || other.Room != actor.Room)
                {
                    continue;
                }

                sameRoom.Add(target);
                // Public-room near/view-cone evidence is shared with encounter
                // observation. Private-room collector rules are outside this slice.
                if (actor.Room is >= 0 and < 40 && CanObserveEncounter(actor.Pose, other.Pose))
                {
                    perceived.Add(target);
                }
            }
            _publicReactions.Observe(observer, perceived);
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
            _publicReactionViews[observer] = new(sameRoom.Count, intruders, occupants);
        }
    }

    // Category1 encounter observation precedes this call. Category3 precedes7;
    // the other native situations are deliberately not aliased to these two.
    private bool TryPlanPublicReaction(int seat, double delta, HashSet<int> busy)
    {
        _publicReactionPromptOpened = false;
        //517B60 rejects85's retained departure flag14 before5908F0.
        if (ReadAiActivity(seat).Flag14)
        {
            return false;
        }

        if (!_publicReactionViews.TryGetValue(seat, out var view) ||
            !_actors.TryGetLocation(seat, out var location) || location.Room is < 0 or >= 40 ||
            _encounterParticipants.Contains(seat) || IsPublicSlapRecovering(seat) || HasConversationPartner(seat))
        {
            return false;
        }

        if (_routines.TryGetValue(seat, out var previous) &&
            !OrdinaryLinkCanReact(previous) && (previous.Plan.Action != -1 || previous.Plan.TargetSeat.HasValue ||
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
        double milliseconds = delta * ReactionMillisecondsPerSecond;
        NpcReactionChoice? choice = _publicReactions.Plan(
            seat,
            intrusionCategory,
            milliseconds,
            view.Intruders,
            target => _social.IntrusionReactionWeights(
                intrusionCategory,
                seat,
                target,
                view.Others),
            (token, target) => PublicReactionOperationEnabled(seat, token, target),
            Draw);
        choice ??= _publicReactions.Plan(
            seat,
            wrongRoomCategory,
            milliseconds,
            view.Occupants,
            target => _social.IntrusionReactionWeights(
                wrongRoomCategory,
                seat,
                target,
                view.Others),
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
            selected.TargetSeat);
        if (selected.Token is 0 or 18)
        {
            return true;
        }

        if (selected.Token == 17 && IsManualPlayer(selected.TargetSeat) && PublicSlapPrompt is null)
        {
            return BlockPublicReaction(selected, "native PC action83 mode3 continuation");
        }

        if (selected.Token == 10)
        {
            return BeginPublicReactionGather(
                seat,
                location.Room,
                selected,
                busy);
        }

        bool pairedReaction = selected.Category == (int)NpcReactionCategory.Conversation ||
            selected.Category == (int)NpcReactionCategory.Affection;
        if (pairedReaction && selected.Token is 6 or 7)
        {
            return BeginPublicConversationReactionApproach(
                seat,
                location.Room,
                selected,
                busy);
        }

        if (selected.Action is { } action)
        {
            if (!IsAvailableOrdinaryTarget(selected.TargetSeat, busy) || (action == 83
                ? !(IsManualPlayer(selected.TargetSeat) && PublicSlapPrompt is not null
                    ? _social.CanBeginManualPublicSlap(seat, selected.TargetSeat)
                    : _social.CanResolvePublicSlap(seat, selected.TargetSeat))
                : !_social.CanResolveConflict(action, seat, selected.TargetSeat)))
            {
                return BlockPublicReaction(selected, "recipient or original conflict coefficients unavailable");
            }

            var routine = new Routine(seat, new NpcPlan(action, selected.TargetSeat, location.Room), running: true);
            if (!PrepareLeg(routine))
            {
                return BlockPublicReaction(selected, "recipient approach route unavailable");
            }

            _routines[seat] = routine;
            busy.Add(seat);
            busy.Add(selected.TargetSeat);

            return true;
        }
        if (selected.Token == 2)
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
        if (destination is < 0 or >= 40)
        {
            return BlockPublicReaction(choice, "original escape destination unavailable");
        }

        var plan = new NpcPlan(-1, null, destination);
        var routine = new Routine(seat, plan, ShouldRun(seat, room, plan));
        if (!PrepareLeg(routine))
        {
            //573E20 leaves the accepted escape pending when no route is ready.
            routine.Stage = Stage.PendingRoute;
            _actors.SetMotion(seat, false);
        }
        _routines[seat] = routine;
        busy.Add(seat);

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
                ? new NpcCandidate(target, location.Room) : new NpcCandidate(target, -1))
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
                62,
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
                62,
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

        if (token is 14 or 15 or 17)
        {
            // 593CE0 calls595BC0 with CL=0: contact settings, not interruption settings.
            if (!CampusIntrusionReactionRules.InteractionEnabled(
                0,
                target == _class.PlayerSeat,
                actor == _class.PlayerSeat && Flag("pc_auto_mode"),
                Flag))
            {
                return false;
            }
        }

        return !(token == 14 && Flag("disable_commands") ||
            token == 15 && Flag("disable_insults_and_rumors") || token == 17 && Flag("disable_violence") ||
            token == 10 && Flag("disable_everyone_actions") || token == 2 && Flag("prevent_npc_escape"));
    }

    // Shared generic conflict controller for ordinary commands and public reactions.
    private bool BeginPublicReaction(Routine routine)
    {
        if (routine.Plan.Action == 83)
        {
            return BeginPublicSlap(routine);
        }

        if (routine.Plan.Action is not (33 or 35 or 37 or 50) || routine.Plan.TargetSeat is not { } target ||
            !_actors.TryGetLocation(routine.Seat, out var actor) || !TryTargetLocation(target, out var partner) ||
            HasConversationPartner(routine.Seat) || HasConversationPartner(target))
        {
            return false;
        }

        if (actor.Room != partner.Room || FlatDistance(actor.Pose.Origin, partner.Pose.Origin) > ConversationSpacing + .01f)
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
        var outcome = _social.ResolvePublicConflict(
            routine.Plan.Action,
            routine.Seat,
            target,
            Draw,
            actor.Room,
            _class.CycleDay,
            RoomOccupants(actor.Room),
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

        routine.Accepted = outcome.Response == 1;
        routine.Stage = Stage.Acting;
        _actors.Move(routine.Seat, actor.Room, Face(actor.Pose, partner.Pose.Origin));
        _actors.Move(target, partner.Room, Face(partner.Pose, actor.Pose.Origin));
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
        if (routine.Plan.Action != 50 || !routine.Accepted || routine.Plan.TargetSeat is not { } target ||
            !_actors.TryGetLocation(target, out var location))
        {
            return false;
        }

        int destination = _rooms.DismissalRoom(location.Room);
        Finish(routine);
        // Existing 50/GetOut travel uses the same MP_tousou destination path.
        if (destination >= 0 && destination != location.Room)
        {
            StartTravel(target, 50, destination);
        }

        return true;
    }
}
