internal sealed partial class CampusAutonomy
{
    private const int PublicReactionLoveAxis = 0;
    private const int PublicReactionHateAxis = 3;
    private const int PublicReactionHateNeutralLevel = 2;
    private const int NativeContactAndInterruptionMode = 2;
    private readonly Dictionary<int, (int FirstSeat, int SecondSeat)[]> _fightReactionViews = [];

    private void ObserveFightReactions(int observer, IReadOnlyCollection<int> perceived)
    {
        var observerActivity = ReadAiActivity(observer);
        if (observerActivity.AiState == (int)CampusAiState.Executing || observerActivity.IsEncounterActive)
        {
            return;
        }

        var pairs = new List<(int FirstSeat, int SecondSeat)>();
        foreach (int visible in perceived)
        {
            var fighter = ReadAiActivity(visible);
            if (fighter is not { AiState: (int)CampusAiState.Executing, ActionId: (int)CampusAction.Fight, PartnerSeat: { } partner, GestureId: >= (int)CampusGesture.FightStance0 and <= (int)CampusGesture.FightReceive2 } ||
                partner == observer)
            {
                continue;
            }

            var partnerActivity = ReadAiActivity(partner);
            if (partnerActivity.AiState != (int)CampusAiState.Executing || partnerActivity.ActionId != (int)CampusAction.Fight || partnerActivity.PartnerSeat != visible)
            {
                continue;
            }
            //5537A0 emits15 for EACH visible fighter, even though the context
            //vector deduplicates the unordered pair independently afterwards.
            _social.RecordPublicFightWitness(observer, visible, partner);
            if (!pairs.Any(
                pair => pair.FirstSeat == visible && pair.SecondSeat == partner ||
                pair.FirstSeat == partner && pair.SecondSeat == visible))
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

    private bool IsFightRoomTarget(int observer, int targetSeat, bool resolving)
    {
        if (targetSeat == observer || !_actors.TryGetLocation(observer, out var actor) ||
            !TryTargetLocation(targetSeat, out var targetLocation) || actor.Room != targetLocation.Room ||
            _social.RelationshipLevel(observer, targetSeat, PublicReactionHateAxis) == PublicReactionHateNeutralLevel)
        {
            return false;
        }

        var activity = ReadAiActivity(targetSeat);

        return activity.CanBeContacted == true && !activity.IsEncounterActive && activity.ActionId != (int)CampusAction.Fight &&
            !(activity.PartnerSeat.HasValue && activity.AiState is (int)CampusAiState.ContactRecipient or (int)CampusAiState.ContactInitiator or (int)CampusAiState.Executing) &&
            (!resolving || !_social.HasFightIgnoreHistory(observer, targetSeat));
    }

    private NpcReactionChoice? PlanFightReaction(int observerSeat, double delta)
    {
        var pairs = _fightReactionViews.GetValueOrDefault(observerSeat) ?? [];
        bool targetAvailable = _class.Roster.Keys.Any(
            candidateSeat => IsFightRoomTarget(observerSeat, candidateSeat, resolving: false));
        int category = (int)NpcReactionCategory.Fight;
        double milliseconds = delta * ReactionMillisecondsPerSecond;

        return _publicReactions.PlanPair(
            observerSeat,
            category,
            milliseconds,
            pairs,
            pair => _social.FightReactionWeights(
                observerSeat,
                pair.FirstSeat,
                pair.SecondSeat,
                targetAvailable),
            (operationToken, pair) => FightReactionOperationEnabled(observerSeat, operationToken, pair),
            (relationshipOwnerSeat, relationshipTargetSeat) => _social.RelationshipLevel(relationshipOwnerSeat, relationshipTargetSeat, PublicReactionLoveAxis),
            Draw);
    }

    private bool FightReactionOperationEnabled(int observer, int operationToken, (int FirstSeat, int SecondSeat) pair)
    {
        bool AdditionalSettingEnabled(string settingKey)
        {
            return CampusSocialRules.AdditionalFlag(settingKey);
        }

        if (operationToken == (int)NpcReactionToken.FightIntervention)
        {
            bool playerPair = pair.FirstSeat == _class.PlayerSeat || pair.SecondSeat == _class.PlayerSeat;
            bool automaticPlayer = observer == _class.PlayerSeat && AdditionalSettingEnabled("pc_auto_mode");
            if (!CampusIntrusionReactionRules.InteractionEnabled(
                NativeContactAndInterruptionMode,
                playerPair,
                automaticPlayer,
                AdditionalSettingEnabled))
            {
                return false;
            }
        }

        switch ((NpcReactionToken)operationToken)
        {
            case NpcReactionToken.Fight:
                return !AdditionalSettingEnabled("disable_violence");
            case NpcReactionToken.Gather:
                return !AdditionalSettingEnabled("disable_everyone_actions");
            case NpcReactionToken.SummonTeacher:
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
            case NpcReactionToken.GoAway:
            case NpcReactionToken.Insult:
            case NpcReactionToken.PublicSlap:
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

    private bool DispatchFightReaction(
        int observer,
        int observerRoom,
        NpcReactionChoice choice,
        HashSet<int> busy)
    {
        switch ((NpcReactionToken)choice.Token)
        {
            case NpcReactionToken.Fight:
                return DispatchFightTarget();
            case NpcReactionToken.FightIntervention:
                return DispatchFightIntervention();
            case NpcReactionToken.SummonTeacher:
                return DispatchTeacher();
            case NpcReactionToken.Observe:
                return DispatchObservation();
            case NpcReactionToken.None:
            case NpcReactionToken.Escape:
            case NpcReactionToken.ContestConversation:
            case NpcReactionToken.ConversationIntervention:
            case NpcReactionToken.ObserveAlternate:
            case NpcReactionToken.Gather:
            case NpcReactionToken.OutgoingSummons:
            case NpcReactionToken.IncomingSummons:
            case NpcReactionToken.GoAway:
            case NpcReactionToken.Insult:
            case NpcReactionToken.PublicSlap:
            case NpcReactionToken.Remember:
            case NpcReactionToken.NoneAlternate:
            case NpcReactionToken.ContestEncounter:
            case NpcReactionToken.StopEncounter:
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
                candidateSeat => IsFightRoomTarget(observer, candidateSeat, resolving: true)).ToArray();
            for (int shuffleIndex = 1; shuffleIndex < candidates.Length; shuffleIndex++)
            {
                int swap = Draw() % (shuffleIndex + 1);
                (candidates[shuffleIndex], candidates[swap]) = (candidates[swap], candidates[shuffleIndex]);
            }
            //Actual592D80 failure: no effects, no timer reset, no lower category.
            if (candidates.Length == 0)
            {
                return false;
            }

            int selectedTargetSeat = candidates[0];

            bool AdditionalSettingEnabled(string settingKey)
            {
                return CampusSocialRules.AdditionalFlag(settingKey);
            }

            bool playerTarget = selectedTargetSeat == _class.PlayerSeat;
            bool automaticPlayer = observer == _class.PlayerSeat && AdditionalSettingEnabled("pc_auto_mode");
            if (!CampusIntrusionReactionRules.InteractionEnabled(
                NativePublicContactMode,
                playerTarget,
                automaticPlayer,
                AdditionalSettingEnabled))
            {
                return false;
            }

            choice = choice with
            {
                TargetSeat = selectedTargetSeat
            };
            if (IsManualPlayer(selectedTargetSeat) || !_social.CanResolvePublicFight(observer, selectedTargetSeat))
            {
                return BlockPublicReaction(choice, "native manual-PC fight34 or Ignore888 stream");
            }

            var fightPlan = new NpcPlan((int)CampusAction.Fight, selectedTargetSeat, observerRoom);
            var routine = new Routine(observer, fightPlan, running: true);
            if (!FinalizeFightReaction())
            {
                return BlockPublicReaction(choice, "original fight reaction effect tables unavailable");
            }

            if (!PrepareLeg(routine))
            {
                return BlockPublicReaction(choice, "fight target approach route unavailable");
            }

            _routines[observer] = routine;
            int[] participants = [observer, selectedTargetSeat];
            busy.UnionWith(participants);

            return true;
        }

        bool DispatchFightIntervention()
        {
            if (choice.OtherSeat is not { } otherFighterSeat || !(IsManualPlayer(choice.TargetSeat) || IsManualPlayer(otherFighterSeat)
                ? _social.CanBeginManualIntervention(
                    (int)CampusAction.FightIntervention,
                    observer,
                    choice.TargetSeat,
                    otherFighterSeat)
                : _social.CanResolveFightInterruption(observer, choice.TargetSeat, otherFighterSeat)))
            {
                return BlockPublicReaction(choice, "native65 selected triple or Ignore888 stream");
            }

            if (!FinalizeFightReaction())
            {
                return BlockPublicReaction(choice, "original fight reaction effect tables unavailable");
            }

            return BeginPublicConversationReactionApproach(
                observer,
                observerRoom,
                choice,
                busy);
        }

        bool DispatchTeacher()
        {
            var summons = PrepareFightTeacherSummons(observer, observerRoom, choice);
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
                    teacher.Stage = RoutineStage.PendingRoute;
                }

                _routines[GameSession.TeacherSeat] = teacher;
                busy.Add(GameSession.TeacherSeat);
            }

            return BeginPublicReactionEscape(
                observer,
                observerRoom,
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
                observerRoom,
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
                        observerRoom,
                        choice,
                        busy);
                case NpcReactionToken.Escape:
                    return BeginPublicReactionEscape(
                        observer,
                        observerRoom,
                        choice,
                        busy);
                case NpcReactionToken.FightIntervention:
                case NpcReactionToken.ContestConversation:
                case NpcReactionToken.ConversationIntervention:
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
                case NpcReactionToken.ContestEncounter:
                case NpcReactionToken.StopEncounter:
                case NpcReactionToken.JoinThreeCharacter:
                case NpcReactionToken.AlternatePartner:
                case NpcReactionToken.EncounterGroup:
                default:

                    return BlockPublicReaction(choice, "unimplemented native fight operation");
            }
        }

        bool FinalizeFightReaction()
        {
            if (choice.OtherSeat is not { } otherFighterSeat ||
                !_social.ApplyFightReaction(
                    choice.Token,
                    observer,
                    choice.TargetSeat,
                    otherFighterSeat,
                    Draw))
            {
                return false;
            }

            _publicReactions.CompletePairChoice(observer, choice);

            return true;
        }
    }
}
