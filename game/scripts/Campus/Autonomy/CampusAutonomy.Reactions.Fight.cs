internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<int, (int First, int Second)[]> _fightReactionViews = [];

    private void ObserveFightReactions(int observer, IReadOnlyCollection<int> perceived)
    {
        var owner = ReadAiActivity(observer);
        if (owner.State == 7 || owner.F79)
        {
            return;
        }

        var pairs = new List<(int First, int Second)>();
        foreach (int visible in perceived)
        {
            var fighter = ReadAiActivity(visible);
            if (fighter is not { State: 7, Action: 34, PartnerSeat: { } partner, Motion: >= 43 and <= 48 } ||
                partner == observer)
            {
                continue;
            }

            var other = ReadAiActivity(partner);
            if (other.State != 7 || other.Action != 34 || other.PartnerSeat != visible)
            {
                continue;
            }
            //5537A0 emits15 for EACH visible fighter, even though the context
            //vector deduplicates the unordered pair independently afterwards.
            _social.RecordPublicFightWitness(observer, visible, partner);
            if (!pairs.Any(
                pair => pair.First == visible && pair.Second == partner ||
                pair.First == partner && pair.Second == visible))
            {
                pairs.Add((visible, partner));
            }
        }
        if (pairs.Count != 0)
        {
            _fightReactionViews[observer] = pairs.ToArray();
        }
    }

    private bool IsFightRoomTarget(int observer, int target, bool resolving)
    {
        if (target == observer || !_actors.TryGetLocation(observer, out var actor) ||
            !TryTargetLocation(target, out var other) || actor.Room != other.Room ||
            _social.RelationshipLevel(observer, target, 3) == 2)
        {
            return false;
        }

        var activity = ReadAiActivity(target);

        return activity.CanBeContacted == true && !activity.F79 && activity.Action != 34 &&
            !(activity.PartnerSeat.HasValue && activity.State is 5 or 6 or 7) &&
            (!resolving || !_social.HasFightIgnoreHistory(observer, target));
    }

    private NpcReactionChoice? PlanFightReaction(int seat, double delta)
    {
        var pairs = _fightReactionViews.GetValueOrDefault(seat) ?? [];
        bool targetAvailable = _class.Roster.Keys.Any(
            target => IsFightRoomTarget(seat, target, resolving: false));
        int category = (int)NpcReactionCategory.Fight;
        double milliseconds = delta * ReactionMillisecondsPerSecond;

        return _publicReactions.PlanPair(
            seat,
            category,
            milliseconds,
            pairs,
            pair => _social.FightReactionWeights(
                seat,
                pair.First,
                pair.Second,
                targetAvailable),
            (token, pair) => FightReactionOperationEnabled(seat, token, pair),
            (owner, target) => _social.RelationshipLevel(owner, target, 0),
            Draw);
    }

    private bool FightReactionOperationEnabled(int observer, int token, (int First, int Second) pair)
    {
        bool Flag(string key)
        {
            return CampusSocialRules.AdditionalFlag(key);
        }

        if (token == 5 && !CampusIntrusionReactionRules.InteractionEnabled(
            2,
            pair.First == _class.PlayerSeat || pair.Second == _class.PlayerSeat,
            observer == _class.PlayerSeat && Flag("pc_auto_mode"),
            Flag))
        {
            return false;
        }

        return !(token == 16 && Flag("disable_violence") || token == 10 && Flag("disable_everyone_actions") ||
            token is 13 or 2 && Flag("prevent_npc_escape"));
    }

    private bool DispatchFightReaction(
        int observer,
        int room,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        //16 replaces the first effect target with594DB0's whole-room candidate,
        //retaining the second originally selected fighter in the common tail.
        if (choice.Token == 16)
        {
            var candidates = _class.Roster.Keys.Where(
                target => IsFightRoomTarget(observer, target, resolving: true)).ToArray();
            for (int index = 1; index < candidates.Length; index++)
            {
                int swap = Draw() % (index + 1);
                (candidates[index], candidates[swap]) = (candidates[swap], candidates[index]);
            }
            //Actual592D80 failure: no effects, no timer reset, no lower category.
            if (candidates.Length == 0)
            {
                return false;
            }

            int target = candidates[0];

            bool Flag(string key)
            {
                return CampusSocialRules.AdditionalFlag(key);
            }

            if (!CampusIntrusionReactionRules.InteractionEnabled(
                0,
                target == _class.PlayerSeat,
                observer == _class.PlayerSeat && Flag("pc_auto_mode"),
                Flag))
            {
                return false;
            }

            choice = choice with
            {
                TargetSeat = target
            };
            if (IsManualPlayer(target) || !_social.CanResolvePublicFight(observer, target))
            {
                return BlockPublicReaction(choice, "native manual-PC fight34 or Ignore888 stream");
            }

            var routine = new Routine(observer, new NpcPlan(34, target, room), running: true);
            if (!FinalizeFightReaction())
            {
                return BlockPublicReaction(choice, "original fight reaction effect tables unavailable");
            }

            if (!PrepareLeg(routine))
            {
                return BlockPublicReaction(choice, "fight target approach route unavailable");
            }

            _routines[observer] = routine;
            busy.UnionWith([observer, target]);

            return true;
        }
        if (choice.Token == 5)
        {
            if (choice.OtherSeat is not { } other || !(IsManualPlayer(choice.TargetSeat) || IsManualPlayer(other)
                ? _social.CanBeginManualIntervention(
                    65,
                    observer,
                    choice.TargetSeat,
                    other)
                : _social.CanResolveFightInterruption(observer, choice.TargetSeat, other)))
            {
                return BlockPublicReaction(choice, "native65 selected triple or Ignore888 stream");
            }

            if (!FinalizeFightReaction())
            {
                return BlockPublicReaction(choice, "original fight reaction effect tables unavailable");
            }

            return BeginPublicConversationReactionApproach(
                observer,
                room,
                choice,
                busy);
        }
        if (choice.Token == 13)
        {
            if (!PrepareFightTeacherSummons(
                observer,
                room,
                choice,
                out var teacher))
            {
                return BlockPublicReaction(choice, "native595310 moving teacher eligibility unresolved");
            }

            if (!FinalizeFightReaction())
            {
                return BlockPublicReaction(choice, "original fight reaction effect tables unavailable");
            }

            if (teacher is not null)
            {
                //The native teacher command is written before the common
                //tail, but its task's route initialization runs afterwards.
                if (!PrepareLeg(teacher))
                {
                    teacher.Stage = Stage.PendingRoute;
                }

                _routines[24] = teacher;
                busy.Add(24);
            }

            return BeginPublicReactionEscape(
                observer,
                room,
                choice,
                busy);
        }
        if (choice.Token == 8)
        {
            if (!FinalizeFightReaction())
            {
                return BlockPublicReaction(choice, "original fight reaction effect tables unavailable");
            }

            return BeginPublicFightObservation(
                observer,
                room,
                choice,
                busy);
        }
        if (!FinalizeFightReaction())
        {
            return BlockPublicReaction(choice, "original fight reaction effect tables unavailable");
        }

        if (choice.Token is 0 or 18)
        {
            return true;
        }

        if (choice.Token == 10)
        {
            return BeginPublicReactionGather(
                observer,
                room,
                choice,
                busy);
        }

        if (choice.Token == 2)
        {
            return BeginPublicReactionEscape(
                observer,
                room,
                choice,
                busy);
        }

        return BlockPublicReaction(choice, "unimplemented native fight operation");

        bool FinalizeFightReaction()
        {
            if (choice.OtherSeat is not { } other ||
                !_social.ApplyFightReaction(
                    choice.Token,
                    observer,
                    choice.TargetSeat,
                    other,
                    Draw))
            {
                return false;
            }

            _publicReactions.CompletePairChoice(observer, choice);

            return true;
        }
    }
}
