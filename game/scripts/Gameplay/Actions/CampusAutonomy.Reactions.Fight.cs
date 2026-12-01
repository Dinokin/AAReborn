using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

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
        if (targetSeat == observer || _world.Location(observer) is not { } actor ||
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
            _draw);
    }

    private bool FightReactionOperationEnabled(int observer, int operationToken, (int FirstSeat, int SecondSeat) pair)
    {
        if (operationToken == (int)NpcReactionToken.FightIntervention)
        {
            bool playerPair = pair.FirstSeat == _class.PlayerSeat || pair.SecondSeat == _class.PlayerSeat;
            bool automaticPlayer = observer == _class.PlayerSeat && GameSession.EffectiveAutoPlayer;
            if (!CampusIntrusionReactionRules.InteractionEnabled(
                NativeContactAndInterruptionMode,
                playerPair,
                automaticPlayer,
                CampusSocialRules.AdditionalFlag))
            {
                return false;
            }
        }

        switch ((NpcReactionToken)operationToken)
        {
            case NpcReactionToken.Fight:
                return !CampusSocialRules.AdditionalFlag("disable_violence");
            case NpcReactionToken.Gather:
                return !CampusSocialRules.AdditionalFlag("disable_everyone_actions");
            case NpcReactionToken.SummonTeacher:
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

            //Actual592D80 failure: no effects, no timer reset, no lower category.
            if (candidates.Length == 0)
            {
                return false;
            }

            int selectedTargetSeat = candidates[CampusRandom.FirstShuffledIndex(candidates.Length, _draw)];

            bool playerTarget = selectedTargetSeat == _class.PlayerSeat;
            bool automaticPlayer = observer == _class.PlayerSeat && GameSession.EffectiveAutoPlayer;
            if (!CampusIntrusionReactionRules.InteractionEnabled(
                NativePublicContactMode,
                playerTarget,
                automaticPlayer,
                CampusSocialRules.AdditionalFlag))
            {
                return false;
            }

            choice = choice with
            {
                TargetSeat = selectedTargetSeat
            };
            if (!_social.CanResolveConflict((int)CampusAction.Fight, observer, selectedTargetSeat))
            {
                return true; // Fight contact unavailable.
            }

            var fightPlan = new NpcPlan((int)CampusAction.Fight, selectedTargetSeat, observerRoom);
            var routine = new Routine(observer, fightPlan, running: true);
            if (!FinalizeFightReaction())
            {
                return true; // Original fight reaction effect tables unavailable.
            }

            if (!PrepareLeg(routine))
            {
                return true; // Fight target approach route unavailable.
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
                return true; // Native65 selected triple or Ignore888 stream.
            }

            if (!FinalizeFightReaction())
            {
                return true; // Original fight reaction effect tables unavailable.
            }

            BeginPublicConversationReactionApproach(
                observer,
                observerRoom,
                choice,
                busy);

            return true;
        }

        bool DispatchTeacher()
        {
            bool summonTeacher = PrepareFightTeacherSummons(observer, choice);
            if (!FinalizeFightReaction())
            {
                return true; // Original fight reaction effect tables unavailable.
            }

            if (summonTeacher)
            {
                // The native summons is recorded before the reaction tail and dispatched afterwards.
                QueueRoomSummons(GameSession.TeacherSeat, observerRoom, prepareRoute: true);
                busy.Add(GameSession.TeacherSeat);
            }

            BeginPublicReactionEscape(
                observer,
                observerRoom,
                choice,
                busy);

            return true;
        }

        bool DispatchObservation()
        {
            if (!FinalizeFightReaction())
            {
                return true; // Original fight reaction effect tables unavailable.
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
                return true; // Original fight reaction effect tables unavailable.
            }

            switch ((NpcReactionToken)choice.Token)
            {
                case NpcReactionToken.None:
                case NpcReactionToken.Remember:
                    return true;
                case NpcReactionToken.Gather:
                    BeginPublicReactionGather(
                        observer,
                        observerRoom,
                        busy);

                    return true;
                case NpcReactionToken.Escape:
                    BeginPublicReactionEscape(
                        observer,
                        observerRoom,
                        choice,
                        busy);

                    return true;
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

                    return true; // Unimplemented native fight operation.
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
                    _draw))
            {
                return false;
            }

            _publicReactions.CompletePairChoice(observer, choice);

            return true;
        }
    }
}
