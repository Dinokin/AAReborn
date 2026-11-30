using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<int, (int FirstSeat, int SecondSeat)[]> _conversationReactionViews = [];

    private void ObserveConversationReactions(int observer, IReadOnlyCollection<int> perceived, IReadOnlyCollection<int> pairedSeats)
    {
        var observerActivity = ReadAiActivity(observer);
        if (observerActivity.AiState == (int)CampusAiState.Executing || observerActivity.IsEncounterActive || _encounterParticipants.Contains(observer))
        {
            return;
        }

        var pairs = new List<(int FirstSeat, int SecondSeat)>();
        foreach (int visible in pairedSeats)
        {
            //553220/553CF0 use controller state, including the screen-owned
            //manual pair.45A6D0 explicitly leaves menu operation at−1.
            var visibleActivity = ReadAiActivity(visible);
            if (visibleActivity is not { AiState: (int)CampusAiState.Executing, PartnerSeat: { } partner, PreserveActivity: false, InteractionLocked: false } ||
                partner == observer || _encounterParticipants.Contains(visible) || _encounterParticipants.Contains(partner))
            {
                continue;
            }

            var partnerActivity = ReadAiActivity(partner);
            if (partnerActivity.AiState != (int)CampusAiState.Executing || partnerActivity.ActionId != visibleActivity.ActionId || partnerActivity.PartnerSeat != visible ||
                partnerActivity.PreserveActivity || partnerActivity.InteractionLocked)
            {
                continue;
            }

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
            _conversationReactionViews[observer] = pairs.ToArray();
        }
        // 553AB0's observer must be idle and perceive the initiating participant
        // while its motion is44/46/48; seeing the standing victim alone differs.
        foreach (var (routine, slap) in _publicSlaps)
        {
            if (slap.GestureStarted && perceived.Contains(routine.Seat))
            {
                _social.RecordPublicSlapWitness(observer, routine.Seat, slap.Outcome.RecipientSeat);
            }
        }
        //5538E0 does not require553CF0's reciprocal-pointer check. The third
        //participant retains its old pointer to the selected original partner.
        foreach (var outcome in _publicConversationReactions.Values.Select(
            interruptionController => interruptionController.Outcome).Where(
                outcome => outcome.ActionId == FirstNativeInterruptionAction))
        {
            ObserveContest(outcome.Observer, outcome.Selected, outcome.OtherSeat);
        }
        foreach (var (routine, roles) in _manualInterventions)
        {
            if (routine.Plan.Action == FirstNativeInterruptionAction)
                ObserveContest(routine.Seat, roles.Selected, roles.OtherSeat);
        }

        void ObserveContest(int challenger, int selected, int other)
        {
            if (observer == challenger || observer == selected || observer == other)
                return;

            foreach (int visible in perceived)
            {
                if (visible == challenger || visible == selected || visible == other)
                    _social.RecordConversationContestWitness(observer, visible, visible == selected ? challenger : selected);
            }
        }
    }

    private NpcReactionChoice? PlanConversationReaction(int observerSeat, double delta)
    {
        (int FirstSeat, int SecondSeat)[] pairs = _conversationReactionViews.GetValueOrDefault(observerSeat) ?? [];
        int category = (int)NpcReactionCategory.Conversation;
        int observerClothingState = (int)_world.SchoolDay.ClothingState(observerSeat);
        double milliseconds = delta * ReactionMillisecondsPerSecond;

        return _publicReactions.PlanPair(
            observerSeat,
            category,
            milliseconds,
            pairs,
            pair => _social.ConversationReactionWeights(
                category,
                observerSeat,
                pair.FirstSeat,
                pair.SecondSeat,
                observerClothingState),
            (operationToken, pair) => ConversationReactionOperationEnabled(observerSeat, operationToken, pair),
            (relationshipOwnerSeat, relationshipTargetSeat) => _social.RelationshipLevel(relationshipOwnerSeat, relationshipTargetSeat, PublicReactionLoveAxis),
            Draw);
    }

    private bool ConversationReactionOperationEnabled(int actor, int operationToken, (int FirstSeat, int SecondSeat) pair)
    {
        bool AdditionalSettingEnabled(string settingKey)
        {
            return CampusSocialRules.AdditionalFlag(settingKey);
        }

        if (operationToken is (int)NpcReactionToken.ContestConversation or (int)NpcReactionToken.ConversationIntervention)
        {
            // 5942C0 calls595BC0 with CL=2 (both contact and interruption). Pair membership determines
            // PC versus NPC settings even before594D20 chooses one target.
            bool playerPair = pair.FirstSeat == _class.PlayerSeat || pair.SecondSeat == _class.PlayerSeat;
            bool automaticPlayer = actor == _class.PlayerSeat && GameSession.EffectiveAutoPlayer;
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
            case NpcReactionToken.ContestConversation:
                return !AdditionalSettingEnabled("disable_fighting_over_someone");
            case NpcReactionToken.Escape:
                return !AdditionalSettingEnabled("prevent_npc_escape");
            case NpcReactionToken.None:
            case NpcReactionToken.FightIntervention:
            case NpcReactionToken.ConversationIntervention:
            case NpcReactionToken.Observe:
            case NpcReactionToken.ObserveAlternate:
            case NpcReactionToken.Gather:
            case NpcReactionToken.OutgoingSummons:
            case NpcReactionToken.IncomingSummons:
            case NpcReactionToken.SummonTeacher:
            case NpcReactionToken.GoAway:
            case NpcReactionToken.Insult:
            case NpcReactionToken.Fight:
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
}
