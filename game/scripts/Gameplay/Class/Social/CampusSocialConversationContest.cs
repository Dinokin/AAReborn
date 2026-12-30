using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Class.Social;

internal enum CampusConversationContestResult
{
    ChallengeAvoided = -1,
    Observer = 0,
    ApproachedParticipant = 1,
    Neither = 2,
    Pardon = 3,
    Unresolved = 4
}

internal sealed partial class CampusSocialState
{
    private int? ResolveConversationChallenge(int observer, int selected, int otherSeat, Func<int> draw, int actionId = (int)CampusAction.ContestConversation)
    {
        const int challengeRepeatThreshold = 3;
        const int moodAxisCount = 9;
        const int recipientImpulsiveMoodTrait = 16;
        const int repeatedRefusalHistoryType = 69;
        CampusSocialRules rules = _rules!;
        Actor sender = _actors[observer];
        Actor responder = _actors[otherSeat];
        Actor subject = _actors[selected];
        int score = ConversationChallengeScore(observer, selected, otherSeat);
        int roll = draw() % ResponseLotterySize;
        var challengeResponse = (int)CampusResponse.Refused;

        if (score > 0 && (score >= GuaranteedResponseChance || roll <= score))
        {
            challengeResponse = (int)CampusResponse.Accepted;

            if (score < GuaranteedResponseChance && responder.HasTrait(PardonTraitIndex))
            {
                int ignoreDraw = draw();

                if (rules.Ignores((int)CampusAction.NeverMind, ignoreDraw))
                    challengeResponse = (int)CampusResponse.Pardon;
            }
        }

        AauNpcReplyContext? moduleReply = Modules is { WatchesNpcReply: true } modules ? modules.BeforeNpcReply(otherSeat, new AauNpcReplyContext(observer, actionId, challengeResponse, score), draw) : null;

        if (moduleReply is not null)
        {
            if (!ModuleReplyParticipantsCurrent(sender, responder, subject))
                return null;

            challengeResponse = moduleReply.Response;
        }

        bool repeatedRefusal = challengeResponse == (int)CampusResponse.Refused && RecentAttempts(observer, otherSeat, actionId) >= challengeRepeatThreshold;
        int relationshipEffectRow = challengeResponse == (int)CampusResponse.Pardon ? PardonRelationshipRow : repeatedRefusal ? RepeatedRelationshipRow : -1;

        if (relationshipEffectRow >= 0)
        {
            CampusSocialRelation senderRelation = _relationships[(observer, otherSeat)];
            rules.ApplyRelationship(relationshipEffectRow, InitiatorRelationshipBlock, sender, responder, senderRelation, draw);
            CampusSocialRelation responderRelation = _relationships[(otherSeat, observer)];
            rules.ApplyRelationship(relationshipEffectRow, RecipientRelationshipBlock, responder, sender, responderRelation, draw);
            int moodEffectRow = challengeResponse == (int)CampusResponse.Pardon ? PardonMoodRow : RepeatedMoodRow;

            foreach ((Actor moodOwner, int block, Actor recipient) in new[]
            {
                (sender, InitiatorMoodBlock, responder),
                (responder, RecipientMoodBlock, sender)
            })
            {
                float[] moodBlock = _conversationResponseMoods![moodEffectRow].Skip(block).Take(moodAxisCount).ToArray();
                int[] points = ReactionMoodPoints(moodBlock, _conversationInterruptTraits!, trait => (block == InitiatorMoodBlock || trait == recipientImpulsiveMoodTrait) && moodOwner.HasTrait(trait));

                if (points.Sum() != 0)
                {
                    moodOwner.Mood.Apply(points, draw);
                    moodOwner.RecordMoodSources(recipient, points);
                }
            }

            if (repeatedRefusal)
                responder.Status.RecordEvent(repeatedRefusalHistoryType, 0, observer);
        }

        if (moduleReply is not null)
        {
            CompleteModuleNpcReply(otherSeat, moduleReply, draw);

            if (!ModuleReplyParticipantsCurrent(sender, responder, subject))
                return null;
        }

        return challengeResponse;
    }

    private int ConversationChallengeScore(int observer, int selected, int otherSeat)
    {
        Actor responder = _actors[otherSeat];
        int observerLoveLevel = RelationshipLevel(otherSeat, observer, 0);
        int selectedLoveLevel = RelationshipLevel(otherSeat, selected, 0);
        float[][] responseTable = _conversationContestResponse!;
        int relationIndex = selectedLoveLevel * ContestResponseRelationStride + observerLoveLevel;
        int relationRow = Math.Min(relationIndex, ContestResponseMaximumRelationRow);
        float score = (int)responseTable[relationRow][0];

        float ResponseFactor(int responseRow) => _conversationContestResponse![responseRow][0];

        const int sociabilityFirstRow = 7;
        int sociabilityRow = sociabilityFirstRow + responder.Sociability;
        score *= ResponseFactor(sociabilityRow);
        int selectedLoverRow = responder.HasLover(selected) ? ContestSelectedLoverRow : ContestSelectedNonLoverRow;
        score *= ResponseFactor(selectedLoverRow);

        if (responder.HasLover(observer))
            score *= ResponseFactor(ContestPlayerLoverRow);

        int observerLoverRow = _actors[selected].HasLover(observer) ? ContestPartnerPlayerLoverRow : ContestPartnerPlayerNonLoverRow;
        score *= ResponseFactor(observerLoverRow);

        if (otherSeat == GameSession.TeacherSeat)
            score *= ResponseFactor(ContestTeacherRow);

        foreach ((int trait, int traitResponseRow) in new[]
        {
            (11, 18),
            (26, 19),
            (17, 20),
            (27, 21)
        })
        {
            if (responder.HasTrait(trait))
                score *= ResponseFactor(traitResponseRow);
        }

        int responseScore = CampusAiMath.RoundWeight(score);

        if (responseScore != 0 && _actors[observer].IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
            responseScore = ForcedPlayerResponseChance;

        return responseScore;
    }

    private int ConversationContestResult(int observer, int selected, int otherSeat, Func<int> draw)
    {
        const int unresolvedLeaderColumn = 3;
        Actor contestedActor = _actors[otherSeat];
        bool neutralA = IsNeutral(otherSeat, observer), neutralB = IsNeutral(otherSeat, selected);
        bool loverA = contestedActor.HasLover(observer), loverB = contestedActor.HasLover(selected);
        int difference = RelationshipCount(otherSeat, observer, 0) - RelationshipCount(otherSeat, selected, 0);
        var scores = new int[ContestOutcomeCount];
        float[][] weights = _conversationContestWeights!;

        if (neutralA && neutralB)
        {
            for (var column = 0; column < scores.Length; column++)
                scores[column] = (int)weights[0][column];
        }
        else
        {
            int relationRow = ContestPreferenceRow(loverA, loverB, difference);
            bool indecisive = contestedActor.HasTrait(ContestIndecisiveTrait);
            bool chivalrous = contestedActor.HasTrait(ContestChivalrousTrait);
            int pardonRow = contestedActor.HasTrait(PardonTraitIndex) ? IsNeutral(observer, selected) || IsNeutral(selected, observer) ? 4 : 3 : -1;
            bool singleminded = loverA != loverB && contestedActor.HasTrait(ContestSinglemindedTrait);
            bool hasIgnoreHistory = contestedActor.HasAcceptedIgnoreRequest(observer, selected);

            for (var column = 0; column < scores.Length; column++)
            {
                var score = (int)weights[relationRow][column];

                if (indecisive)
                    score += (int)weights[1][column];

                if (chivalrous)
                    score += (int)weights[2][column];

                if (pardonRow >= 0)
                    score += (int)weights[pardonRow][column];

                if (singleminded)
                    score += (int)weights[12][column];

                if (hasIgnoreHistory)
                    score += (int)weights[13][column];

                scores[column] = score;
            }
        }

        int top = scores.Max();

        if (top == 0)
            return ContestFallbackResult;

        if (scores[ContestPriorityScoreColumn] == top)
            return (int)CampusConversationContestResult.Unresolved;

        int leader = UniqueContestLeader(scores, top);

        if (leader < 0 || leader == unresolvedLeaderColumn)
            return ContestFallbackResult;

        return leader switch
        {
            0 => difference == 0 ? draw() % ContestWinnerCount : difference > 0 ? 0 : 1,
            1 => loverA ? 0 : 1,
            _ => loverA ? 1 : 0
        };
    }

    private void RecordConversationContestDecision(int observer, int selected, int other, int? winner)
    {
        // 456530 records the decision independently of the later settlement.
        const int contestParticipantHistoryType = 23;
        const int contestedActorHistoryType = 24;
        const int contestResultCounter = 2;
        _actors[other].Status.RecordEvent(contestedActorHistoryType, winner ?? -1, selected, observer);
        _actors[selected].Status.RecordEvent(contestParticipantHistoryType, winner == observer ? 0 : winner == selected ? 1 : -1, other, selected);
        _actors[observer].Status.RecordEvent(contestParticipantHistoryType, winner == selected ? 0 : winner == observer ? 1 : -1, other, observer);

        if (winner is { } victor)
            _actors[victor].Status.IncrementFixedCounter(contestResultCounter);
    }

    private void ApplyConversationContestEffects(Actor[] roles, CampusConversationContestResult result, Func<int> draw)
    {
        const int relationshipWidth = 4;
        // 44DC90/44DAB0 apply mood before the relationship blocks.
        ApplyMood(ManualInterventionRole.Observer, ManualInterventionRole.Selected, ManualInterventionRole.Other);
        ApplyMood(ManualInterventionRole.Selected, ManualInterventionRole.Observer, ManualInterventionRole.Other);
        ApplyMood(ManualInterventionRole.Other, ManualInterventionRole.Observer, ManualInterventionRole.Selected);
        ApplyRelationship(0, ManualInterventionRole.Observer, ManualInterventionRole.Other);
        ApplyRelationship(1, ManualInterventionRole.Observer, ManualInterventionRole.Selected);
        ApplyRelationship(4, ManualInterventionRole.Selected, ManualInterventionRole.Other);
        ApplyRelationship(5, ManualInterventionRole.Selected, ManualInterventionRole.Observer);
        ApplyRelationship(2, ManualInterventionRole.Other, ManualInterventionRole.Observer);
        ApplyRelationship(3, ManualInterventionRole.Other, ManualInterventionRole.Selected);

        void ApplyMood(ManualInterventionRole owner, ManualInterventionRole firstSource, ManualInterventionRole secondSource)
        {
            // 53E2D0 uses the loser and undecided-partner rows for raw result 4.
            int moodRow = result switch
            {
                CampusConversationContestResult.ChallengeAvoided => owner == ManualInterventionRole.Selected ? 9 : owner == ManualInterventionRole.Observer ? 10 : 11,
                CampusConversationContestResult.Neither => owner == ManualInterventionRole.Other ? 16 : 15,
                CampusConversationContestResult.Pardon => owner == ManualInterventionRole.Other ? 17 : 18,
                CampusConversationContestResult.Observer or CampusConversationContestResult.ApproachedParticipant or CampusConversationContestResult.Unresolved => owner == ManualInterventionRole.Other ? 14 : (int)owner == (int)result ? 12 : 13,
                _ => throw new ArgumentOutOfRangeException(nameof(result))
            };

            Actor actor = roles[(int)owner];
            int[] points = ReactionMoodPoints(_conversationInterruptMoods![moodRow], _conversationInterruptTraits!, actor.HasTrait);

            if (points.Sum() == 0)
                return;

            actor.Mood.Apply(points, draw);
            actor.RecordMoodSources(roles[(int)firstSource], points);
            actor.RecordMoodSources(roles[(int)secondSource], points);
        }

        void ApplyRelationship(int block, ManualInterventionRole owner, ManualInterventionRole recipient)
        {
            int row = (int)result + 1;
            float[][] table = _conversationContestRelations!;

            if ((uint)row >= table.Length)
                return;

            Span<int> points = stackalloc int[ReactionRelationshipColumns];

            if (ReadRelationshipPoints(table[row].AsSpan(block * relationshipWidth, relationshipWidth), points))
            {
                Actor ownerActor = roles[(int)owner];
                Actor recipientActor = roles[(int)recipient];
                _rules!.ApplyRelationshipValues(points, ownerActor, recipientActor, _relationships[(ownerActor.Seat, recipientActor.Seat)], draw, requireTransformedSum: false);
            }
        }
    }
}