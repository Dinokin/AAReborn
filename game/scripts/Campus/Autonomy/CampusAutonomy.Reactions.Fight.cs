internal sealed partial class CampusAutonomy
{
    private const int PublicReactionLoveAxis = 0;
    private const int PublicReactionDislikeAxis = 3;
    private const int PublicReactionDislikeRejectionLevel = 2;
    private const int NativePairInterruptionMode = 2;
    private readonly Dictionary<int, (int First, int Second)[]> _fightReactionViews = [];

    private void ObserveFightReactions(int observer, IReadOnlyCollection<int> perceived)
    {
        var owner = ReadAiActivity(observer);
        if (owner.State == (int)CampusAiState.Executing || owner.F79)
        {
            return;
        }

        var pairs = new List<(int First, int Second)>();
        foreach (int visible in perceived)
        {
            var fighter = ReadAiActivity(visible);
            if (fighter is not { State: (int)CampusAiState.Executing, Action: (int)CampusAction.Fight, PartnerSeat: { } partner, Motion: >= (int)CampusGesture.FightStance0 and <= (int)CampusGesture.FightReceive2 } ||
                partner == observer)
            {
                continue;
            }

            var other = ReadAiActivity(partner);
            if (other.State != (int)CampusAiState.Executing || other.Action != (int)CampusAction.Fight || other.PartnerSeat != visible)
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
                var observedPair = (First: visible, Second: partner);
                pairs.Add(observedPair);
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
            _social.RelationshipLevel(observer, target, PublicReactionDislikeAxis) == PublicReactionDislikeRejectionLevel)
        {
            return false;
        }

        var activity = ReadAiActivity(target);

        return activity.CanBeContacted == true && !activity.F79 && activity.Action != (int)CampusAction.Fight &&
            !(activity.PartnerSeat.HasValue && activity.State is (int)CampusAiState.ContactRecipient or (int)CampusAiState.ContactInitiator or (int)CampusAiState.Executing) &&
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
            (owner, target) => _social.RelationshipLevel(owner, target, PublicReactionLoveAxis),
            Draw);
    }

    private bool FightReactionOperationEnabled(int observer, int token, (int First, int Second) pair)
    {
        bool Flag(string key)
        {
            return CampusSocialRules.AdditionalFlag(key);
        }

        if (token == (int)NpcReactionToken.Action65)
        {
            bool playerPair = pair.First == _class.PlayerSeat || pair.Second == _class.PlayerSeat;
            bool automaticPlayer = observer == _class.PlayerSeat && Flag("pc_auto_mode");
            if (!CampusIntrusionReactionRules.InteractionEnabled(
                NativePairInterruptionMode,
                playerPair,
                automaticPlayer,
                Flag))
            {
                return false;
            }
        }

        switch ((NpcReactionToken)token)
        {
            case NpcReactionToken.Fight:
                return !Flag("disable_violence");
            case NpcReactionToken.Gather:
                return !Flag("disable_everyone_actions");
            case NpcReactionToken.SummonTeacher:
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
            case NpcReactionToken.GoAway:
            case NpcReactionToken.Insult:
            case NpcReactionToken.PublicSlap:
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

    private bool DispatchFightReaction(
        int observer,
        int room,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        switch ((NpcReactionToken)choice.Token)
        {
            case NpcReactionToken.Fight:
                return DispatchFightTarget();
            case NpcReactionToken.Action65:
                return DispatchFightIntervention();
            case NpcReactionToken.SummonTeacher:
                return DispatchTeacher();
            case NpcReactionToken.Observe:
                return DispatchObservation();
            case NpcReactionToken.None:
            case NpcReactionToken.Escape:
            case NpcReactionToken.Action63:
            case NpcReactionToken.Action64:
            case NpcReactionToken.ObserveAlternate:
            case NpcReactionToken.Gather:
            case NpcReactionToken.OutgoingSummons:
            case NpcReactionToken.IncomingSummons:
            case NpcReactionToken.GoAway:
            case NpcReactionToken.Insult:
            case NpcReactionToken.PublicSlap:
            case NpcReactionToken.Remember:
            case NpcReactionToken.NoneAlternate:
            case NpcReactionToken.Action66:
            case NpcReactionToken.Action67:
            case NpcReactionToken.JoinThreeCharacter:
            case NpcReactionToken.AlternatePartner:
            case NpcReactionToken.EncounterGroup:
            default:

                return DispatchRemaining();
        }

        //16 replaces the first effect target with594DB0's whole-room candidate,
        //retaining the second originally selected fighter in the common tail.
        bool DispatchFightTarget()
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

            bool playerTarget = target == _class.PlayerSeat;
            bool automaticPlayer = observer == _class.PlayerSeat && Flag("pc_auto_mode");
            if (!CampusIntrusionReactionRules.InteractionEnabled(
                NativePublicContactMode,
                playerTarget,
                automaticPlayer,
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

            var plan = new NpcPlan((int)CampusAction.Fight, target, room);
            var routine = new Routine(observer, plan, running: true);
            if (!FinalizeFightReaction())
            {
                return BlockPublicReaction(choice, "original fight reaction effect tables unavailable");
            }

            if (!PrepareLeg(routine))
            {
                return BlockPublicReaction(choice, "fight target approach route unavailable");
            }

            _routines[observer] = routine;
            int[] participants = [observer, target];
            busy.UnionWith(participants);

            return true;
        }

        bool DispatchFightIntervention()
        {
            if (choice.OtherSeat is not { } other || !(IsManualPlayer(choice.TargetSeat) || IsManualPlayer(other)
                ? _social.CanBeginManualIntervention(
                    (int)CampusAction.FightIntervention,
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

        bool DispatchTeacher()
        {
            var summons = PrepareFightTeacherSummons(observer, room, choice);
            if (!summons.Accepted)
            {
                return BlockPublicReaction(choice, "native595310 moving teacher eligibility unresolved");
            }

            if (!FinalizeFightReaction())
            {
                return BlockPublicReaction(choice, "original fight reaction effect tables unavailable");
            }

            if (summons.Teacher is { } teacher)
            {
                //The native teacher command is written before the common
                //tail, but its task's route initialization runs afterwards.
                if (!PrepareLeg(teacher))
                {
                    teacher.Stage = Stage.PendingRoute;
                }

                _routines[ClassSaves.TeacherSeat] = teacher;
                busy.Add(ClassSaves.TeacherSeat);
            }

            return BeginPublicReactionEscape(
                observer,
                room,
                choice,
                busy);
        }

        bool DispatchObservation()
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

        bool DispatchRemaining()
        {
            if (!FinalizeFightReaction())
            {
                return BlockPublicReaction(choice, "original fight reaction effect tables unavailable");
            }

            switch ((NpcReactionToken)choice.Token)
            {
                case NpcReactionToken.None:
                case NpcReactionToken.Remember:
                    return true;
                case NpcReactionToken.Gather:
                    return BeginPublicReactionGather(
                        observer,
                        room,
                        choice,
                        busy);
                case NpcReactionToken.Escape:
                    return BeginPublicReactionEscape(
                        observer,
                        room,
                        choice,
                        busy);
                case NpcReactionToken.Action65:
                case NpcReactionToken.Action63:
                case NpcReactionToken.Action64:
                case NpcReactionToken.Observe:
                case NpcReactionToken.ObserveAlternate:
                case NpcReactionToken.OutgoingSummons:
                case NpcReactionToken.IncomingSummons:
                case NpcReactionToken.SummonTeacher:
                case NpcReactionToken.GoAway:
                case NpcReactionToken.Insult:
                case NpcReactionToken.Fight:
                case NpcReactionToken.PublicSlap:
                case NpcReactionToken.NoneAlternate:
                case NpcReactionToken.Action66:
                case NpcReactionToken.Action67:
                case NpcReactionToken.JoinThreeCharacter:
                case NpcReactionToken.AlternatePartner:
                case NpcReactionToken.EncounterGroup:
                default:

                    return BlockPublicReaction(choice, "unimplemented native fight operation");
            }
        }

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
