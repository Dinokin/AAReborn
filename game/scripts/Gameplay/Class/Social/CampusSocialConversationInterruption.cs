internal sealed record CampusConversationInterruptionOutcome(
    int ActionId,
    int Observer,
    int Selected,
    int OtherSeat,
    int SelectedResponse,
    int OtherResponse,
    int ChallengeResponse,
    int ContestResult,
    int? Winner);

internal sealed partial class CampusSocialState
{
    private float[][]? _conversationInterruptResponses, _conversationContestResponse, _conversationContestWeights;
    private float[][]? _conversationInterruptRelations, _conversationContestRelations, _conversationInterruptMoods, _conversationInterruptTraits;
    private float[][]? _conversationResponseMoods;
    private bool _loadedConversationInterruptions;

    internal bool CanResolveConversationInterruption(
        int actionId,
        int observer,
        int selected,
        int otherSeat)
    {
        const int interruptRelationRows = 13;
        const int interruptRelationColumns = 16;
        const int contestRelationRows = 34;
        const int contestRelationColumns = 24;
        const int interruptMoodRows = 34;
        const int interruptMoodColumns = 9;
        const int interruptTraitRows = 40;
        const int interruptTraitColumns = 2;
        const int responseMoodRows = 191;
        const int responseMoodColumns = 18;
        const int ignoreRequestHistoryType = 65;
        const int maximumHistoryClassExclusive = 3;
        if (actionId is not ((int)CampusAction.ContestConversation or (int)CampusAction.ConversationIntervention or (int)CampusAction.ContestEncounter or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter) || observer == selected || observer == otherSeat || selected == otherSeat ||
            !_actors.ContainsKey(observer) || !_actors.ContainsKey(selected) || !_actors.ContainsKey(otherSeat))
        {
            return false;
        }

        if (!_loadedConversationInterruptions)
        {
            _loadedConversationInterruptions = true;
            _conversationInterruptResponses = ReadActivityTable("jg2_01_00_16.lst", InterruptionResponseRows, InterruptionResponseColumns);
            _conversationContestResponse = ReadActivityTable(
                "jg2_01_00_15.lst",
                ContestResponseRows,
                ContestResponseColumns,
                skipIndex: true);
            _conversationContestWeights = ReadActivityTable("jg2_01_00_14.lst", ContestWeightRows, ContestOutcomeCount);
            _conversationInterruptRelations = ReadActivityTable("jg2_01_02_05.lst", interruptRelationRows, interruptRelationColumns);
            _conversationContestRelations = ReadActivityTable("jg2_01_02_04.lst", contestRelationRows, contestRelationColumns);
            _conversationInterruptMoods = ReadActivityTable("jg2_01_01_04.lst", interruptMoodRows, interruptMoodColumns);
            _conversationInterruptTraits = ReadActivityTable("jg2_00_00_04.lst", interruptTraitRows, interruptTraitColumns);
            _conversationResponseMoods = ReadActivityTable("jg2_01_01_00.lst", responseMoodRows, responseMoodColumns);
        }

        return _conversationInterruptMoods is not null && _conversationInterruptTraits is not null && GetRules() is not null &&
            (actionId is (int)CampusAction.ConversationIntervention or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter ? _conversationInterruptResponses is not null && _conversationInterruptRelations is not null :
                _conversationContestResponse is not null && _conversationContestWeights is not null && _conversationContestRelations is not null && _conversationResponseMoods is not null) &&
            //43C610's provisional two-person Ignore888 continuation is separate.
            (actionId is (int)CampusAction.ContestEncounter or StopEncounterAction or (int)CampusAction.JoinThreeCharacterEncounter || !_actors[selected].Events(ignoreRequestHistoryType).Any(
                ignoreRequestEvent => ignoreRequestEvent.Class < maximumHistoryClassExclusive && ignoreRequestEvent.Payload == 1 && ignoreRequestEvent.Matches(-1, selected, observer)));
    }

    internal CampusConversationInterruptionOutcome? ResolveConversationInterruption(
        int actionId,
        int observer,
        int selected,
        int otherSeat,
        Func<int> draw)
    {
        if (!CanResolveConversationInterruption(
            actionId,
            observer,
            selected,
            otherSeat))
        {
            return null;
        }

        const int controllerRecordedResponse = 0;
        const int responseCombinationStride = (int)CampusResponse.Pardon + 1;
        const int refusedMoodRow = 2;
        const int acceptedMoodRow = 3;
        const int pardonMoodRow = 4;
        const int contestOtherOpinionOffset = 0x45;
        const int contestWinnerOpinionOffset = 0x46;
        const int contestParticipantHistoryType = 23;
        const int contestedActorHistoryType = 24;
        const int contestResultCounter = 2;
        const int relationshipWidth = 4;
        Actor[] roles = [_actors[observer], _actors[selected], _actors[otherSeat]];
        var rules = _rules!;
        //4397E0 reuses the old pair controller via43C0E0/43C610 before43C280.
        //587C00 returns0 for63..68 before its lottery/effects.43DC30 contacts
        //a second time; the ordinary action tally therefore records response0.
        Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
        Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
        roles[(int)EncounterInterruptionRole.Observer].Status.RecordAction(
            selected,
            actionId,
            controllerRecordedResponse,
            sent: true);
        roles[(int)EncounterInterruptionRole.Target].Status.RecordAction(
            observer,
            actionId,
            controllerRecordedResponse,
            sent: false);
        var interruptionHistoryKey = (observer, selected, actionId);
        _recent[interruptionHistoryKey] = _recent.GetValueOrDefault(interruptionHistoryKey).Add(controllerRecordedResponse);
        _daily[interruptionHistoryKey] = _daily.GetValueOrDefault(interruptionHistoryKey).Add(controllerRecordedResponse);
        roles[(int)EncounterInterruptionRole.Observer].RefreshContactHistory(selected);
        roles[(int)EncounterInterruptionRole.Target].RefreshContactHistory(observer);
        roles[(int)EncounterInterruptionRole.Target].RefreshGrievance(observer);
        int selectedResponse = 0, otherResponse = 0, challenge = 0, contestResult = -1;
        int? winner = null;
        if (actionId == (int)CampusAction.ConversationIntervention)
        {
            //588840: four ordered strong-love bits, then neutral additions.
            int interventionEffectRow = (Love(selected, otherSeat) == 0 ? 0 : 8) + (Love(otherSeat, selected) == 0 ? 0 : 4) +
                (Love(selected, observer) == 0 ? 0 : 2) + (Love(otherSeat, observer) == 0 ? 0 : 1);
            selectedResponse = (int)_conversationInterruptResponses![interventionEffectRow][0] + (Neutral(selected, observer) ? 1 : 0);
            otherResponse = (int)_conversationInterruptResponses[interventionEffectRow][1] + (Neutral(otherSeat, observer) ? 1 : 0);
            interventionEffectRow = selectedResponse is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon && otherResponse is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon ? selectedResponse * responseCombinationStride + otherResponse : -1;
            ApplyRelation(
                _conversationInterruptRelations!,
                interventionEffectRow,
                0,
                (int)EncounterInterruptionRole.Observer,
                (int)EncounterInterruptionRole.Target);
            ApplyRelation(
                _conversationInterruptRelations!,
                interventionEffectRow,
                1,
                (int)EncounterInterruptionRole.Observer,
                (int)EncounterInterruptionRole.Other);
            ApplyRelation(
                _conversationInterruptRelations!,
                interventionEffectRow,
                2,
                (int)EncounterInterruptionRole.Target,
                (int)EncounterInterruptionRole.Observer);
            ApplyRelation(
                _conversationInterruptRelations!,
                interventionEffectRow,
                3,
                (int)EncounterInterruptionRole.Other,
                (int)EncounterInterruptionRole.Observer);
            int observerMoodRow = !Neutral(observer, selected) || !Neutral(observer, otherSeat) ? 0 : 1;
            ApplyMood((int)EncounterInterruptionRole.Observer, observerMoodRow);
            int selectedMoodRow = selectedResponse switch
            {
                (int)CampusResponse.Refused => refusedMoodRow,
                (int)CampusResponse.Accepted => acceptedMoodRow,
                (int)CampusResponse.Pardon => pardonMoodRow,
                _ => pardonMoodRow,
            };
            ApplyMood((int)EncounterInterruptionRole.Target, selectedMoodRow);
            int otherMoodRow = otherResponse switch
            {
                (int)CampusResponse.Refused => refusedMoodRow,
                (int)CampusResponse.Accepted => acceptedMoodRow,
                (int)CampusResponse.Pardon => pardonMoodRow,
                _ => pardonMoodRow,
            };
            ApplyMood((int)EncounterInterruptionRole.Other, otherMoodRow);
            Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
            Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Other);
            Contact((int)EncounterInterruptionRole.Target, (int)EncounterInterruptionRole.Other);
        }
        else
        {
            Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
            Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Other);
            Contact((int)EncounterInterruptionRole.Target, (int)EncounterInterruptionRole.Other);
            //43CF30..3E/5882E0: response owner is role2 (+24). Preserve the
            //native roles even though the subsequent Ans voice belongs to1.
            challenge = ResolveConversationChallenge(
                observer,
                selected,
                otherSeat,
                draw);
            switch ((CampusResponse)challenge)
            {
                case CampusResponse.Accepted:
                    contestResult = ConversationContestResult(
                        observer,
                        selected,
                        otherSeat,
                        draw);
                    break;
                case CampusResponse.Refused:
                    contestResult = -1;
                    break;
                case CampusResponse.Pardon:
                default:
                    contestResult = ContestFallbackResult;
                    break;
            }
            if (contestResult is (int)EncounterInterruptionRole.Observer or (int)EncounterInterruptionRole.Target)
            {
                winner = contestResult == (int)EncounterInterruptionRole.Observer ? observer : selected;
                int losingActor = contestResult == (int)EncounterInterruptionRole.Observer ? selected : observer;
                _actors[losingActor].SetOpinion(otherSeat, contestOtherOpinionOffset, true);
                _actors[losingActor].RefreshGrievance(otherSeat);
                _actors[losingActor].SetOpinion(winner.Value, contestWinnerOpinionOffset, true);
                _actors[losingActor].RefreshGrievance(winner.Value);
            }
            for (int roleIndex = 0; roleIndex < roles.Length; roleIndex++)
            {
                int moodOwnerRole = roleIndex;
                int contestMoodRow = contestResult switch
                {
                    -1 => roleIndex switch
                    {
                        (int)EncounterInterruptionRole.Target => 9,
                        (int)EncounterInterruptionRole.Observer => 10,
                        (int)EncounterInterruptionRole.Other => 11,
                        _ => 11,
                    },
                    2 => roleIndex == (int)EncounterInterruptionRole.Other ? 16 : 15,
                    3 => roleIndex == (int)EncounterInterruptionRole.Other ? 17 : 18,
                    0 or 1 => roleIndex == (int)EncounterInterruptionRole.Other ? 14 : roleIndex == contestResult ? 12 : 13,
                    _ => roleIndex == (int)EncounterInterruptionRole.Other ? 14 : roleIndex == contestResult ? 12 : 13,
                };
                ApplyMood(moodOwnerRole, contestMoodRow);
            }

            int contestRelationshipRow = contestResult + 1;
            ApplyRelation(
                _conversationContestRelations!,
                contestRelationshipRow,
                0,
                (int)EncounterInterruptionRole.Observer,
                (int)EncounterInterruptionRole.Other);
            ApplyRelation(
                _conversationContestRelations!,
                contestRelationshipRow,
                1,
                (int)EncounterInterruptionRole.Observer,
                (int)EncounterInterruptionRole.Target);
            ApplyRelation(
                _conversationContestRelations!,
                contestRelationshipRow,
                4,
                (int)EncounterInterruptionRole.Target,
                (int)EncounterInterruptionRole.Other);
            ApplyRelation(
                _conversationContestRelations!,
                contestRelationshipRow,
                5,
                (int)EncounterInterruptionRole.Target,
                (int)EncounterInterruptionRole.Observer);
            ApplyRelation(
                _conversationContestRelations!,
                contestRelationshipRow,
                2,
                (int)EncounterInterruptionRole.Other,
                (int)EncounterInterruptionRole.Observer);
            ApplyRelation(
                _conversationContestRelations!,
                contestRelationshipRow,
                3,
                (int)EncounterInterruptionRole.Other,
                (int)EncounterInterruptionRole.Target);
            //456530 writes role-specific23/24 tuples and result values.
            var contestedActor = roles[(int)EncounterInterruptionRole.Other];
            int winningSeatOrNone = winner ?? -1;
            contestedActor.RecordEvent(
                contestedActorHistoryType,
                winningSeatOrNone,
                selected,
                observer);
            var selectedActor = roles[(int)EncounterInterruptionRole.Target];
            int selectedContestOutcome = winner == observer ? 0 : winner == selected ? 1 : -1;
            selectedActor.RecordEvent(
                contestParticipantHistoryType,
                selectedContestOutcome,
                otherSeat,
                selected);
            var observerActor = roles[(int)EncounterInterruptionRole.Observer];
            int observerContestOutcome = winner == selected ? 0 : winner == observer ? 1 : -1;
            observerActor.RecordEvent(
                contestParticipantHistoryType,
                observerContestOutcome,
                otherSeat,
                observer);
            if (winner is { } victor)
            {
                _actors[victor].Status.IncrementFixedCounter(contestResultCounter); //status1E4
            }
        }
        if (actionId == (int)CampusAction.ContestConversation)
        {
            foreach (var contactOwner in roles)
            {
                foreach (var recipient in roles.Where(
                    recipient => recipient != contactOwner))
                {
                    contactOwner.RefreshContactHistory(recipient.Seat);
                }
            }
        }

        return new(
            actionId,
            observer,
            selected,
            otherSeat,
            selectedResponse,
            otherResponse,
            challenge,
            contestResult,
            winner);

        int Love(int ownerSeat, int targetSeat)
        {
            return RelationshipLevel(ownerSeat, targetSeat, 0);
        }

        bool Neutral(int ownerSeat, int targetSeat)
        {
            return Love(ownerSeat, targetSeat) == 2 && RelationshipLevel(ownerSeat, targetSeat, 1) == 2;
        }

        void Contact(int firstRole, int secondRole)
        {
            foreach (int contactHistoryType in new[]
            {
                EncounterFirstContactHistoryType,
                EncounterSecondContactHistoryType
            })
            {
                roles[firstRole].RecordEvent(contactHistoryType, 1, roles[secondRole].Seat);
                roles[secondRole].RecordEvent(contactHistoryType, 1, roles[firstRole].Seat);
            }
        }

        void ApplyRelation(
            float[][] table,
            int effectRow,
            int block,
            int ownerRole,
            int recipient)
        {
            if ((uint)effectRow >= table.Length)
            {
                return;
            }

            var relationshipRow = table[effectRow];
            int relationshipBlockOffset = block * relationshipWidth;
            int[] points = relationshipRow.Skip(relationshipBlockOffset)
                .Take(relationshipWidth)
                .Select(
                    relationshipPoint => (int)relationshipPoint)
                .ToArray();
            if (points.Sum() != 0)
            {
                var ownerActor = roles[ownerRole];
                var recipientActor = roles[recipient];
                var relation = _relationships[(roles[ownerRole].Seat, roles[recipient].Seat)];
                rules.ApplyRelationshipValues(
                    points,
                    ownerActor,
                    recipientActor,
                    relation,
                    draw,
                    requireTransformedSum: false);
            }
        }

        void ApplyMood(int ownerRole, int moodRow)
        {
            var moodOwner = roles[ownerRole];
            int[] points = CampusEncounterInterruptionEffects.MoodPoints(
                _conversationInterruptMoods![moodRow],
                _conversationInterruptTraits!,
                moodOwner.HasTrait);
            global::CampusSocialState.Actor moodOwnerActor = moodOwner;
            int[] moodPoints = points;
            global::System.Collections.Generic.IEnumerable<global::CampusSocialState.Actor> moodSourceActors = roles.Where(
                recipient => recipient != moodOwner);
            ApplyMoodValues(
                moodOwnerActor,
                moodPoints,
                moodSourceActors);
        }

        void ApplyMoodValues(Actor moodOwner, int[] points, IEnumerable<Actor> recipients)
        {
            if (points.Sum() == 0)
            {
                return;
            }

            moodOwner.Mood.Apply(
                points,
                draw);
            foreach (var recipient in recipients)
            {
                moodOwner.RecordMoodSources(recipient, points);
            }
        }
    }

    private int ResolveConversationChallenge(
        int observer,
        int selected,
        int otherSeat,
        Func<int> draw,
        int actionId = (int)CampusAction.ContestConversation)
    {
        const int challengeRepeatThreshold = 3;
        const int moodAxisCount = 9;
        const int recipientImpulsiveMoodTrait = 16;
        const int repeatedRefusalHistoryType = 69;
        var rules = _rules!;
        var sender = _actors[observer];
        var responder = _actors[otherSeat];
        int score = ConversationChallengeScore(observer, selected, otherSeat);
        int roll = draw() % ResponseLotterySize;
        int challengeResponse = (int)CampusResponse.Refused;
        if (score > 0 && (score >= GuaranteedResponseChance || roll <= score))
        {
            challengeResponse = (int)CampusResponse.Accepted;
            if (score < GuaranteedResponseChance && responder.HasTrait(PardonTraitIndex))
            {
                int ignoreDraw = draw();
                if (rules.Ignores((int)CampusAction.NeverMind, ignoreDraw))
                {
                    challengeResponse = (int)CampusResponse.Pardon;
                }
            }
        }
        bool repeatedRefusal = challengeResponse == (int)CampusResponse.Refused && RecentAttempts(observer, otherSeat, actionId) >= challengeRepeatThreshold;
        int relationshipEffectRow = challengeResponse == (int)CampusResponse.Pardon ? PardonRelationshipRow : repeatedRefusal ? RepeatedRelationshipRow : -1;
        if (relationshipEffectRow >= 0)
        {
            var senderRelation = _relationships[(observer, otherSeat)];
            rules.ApplyRelationship(
                relationshipEffectRow,
                InitiatorRelationshipBlock,
                sender,
                responder,
                senderRelation,
                draw);
            var responderRelation = _relationships[(otherSeat, observer)];
            rules.ApplyRelationship(
                relationshipEffectRow,
                RecipientRelationshipBlock,
                responder,
                sender,
                responderRelation,
                draw);
            int moodEffectRow = challengeResponse == (int)CampusResponse.Pardon ? PardonMoodRow : RepeatedMoodRow;
            foreach (var (moodOwner, block, recipient) in new[]
            {
                (sender, InitiatorMoodBlock, responder),
                (responder, RecipientMoodBlock, sender)
            })
            {
                var moodBlock = _conversationResponseMoods![moodEffectRow].Skip(block)
                    .Take(moodAxisCount)
                    .ToArray();
                int[] points = CampusEncounterInterruptionEffects.MoodPoints(
                    moodBlock,
                    _conversationInterruptTraits!,
                    trait => (block == InitiatorMoodBlock || trait == recipientImpulsiveMoodTrait) && moodOwner.HasTrait(trait));
                if (points.Sum() != 0)
                {
                    moodOwner.Mood.Apply(
                        points,
                        draw);
                    moodOwner.RecordMoodSources(recipient, points);
                }
            }
            if (repeatedRefusal)
            {
                responder.RecordEvent(repeatedRefusalHistoryType, 0, observer);
            }
        }

        return challengeResponse;
    }

    private int ConversationChallengeScore(int observer, int selected, int otherSeat)
    {
        var responder = _actors[otherSeat];
        int observerLoveLevel = RelationshipLevel(otherSeat, observer, 0);
        int selectedLoveLevel = RelationshipLevel(otherSeat, selected, 0);
        var responseTable = _conversationContestResponse!;
        int relationIndex = selectedLoveLevel * ContestResponseRelationStride + observerLoveLevel;
        int relationRow = Math.Min(relationIndex, ContestResponseMaximumRelationRow);
        float score = (int)responseTable[relationRow][0];

        float ResponseFactor(int responseRow)
        {
            return _conversationContestResponse![responseRow][0];
        }

        const int sociabilityFirstRow = 7;
        int sociabilityRow = sociabilityFirstRow + responder.Sociability;
        score *= ResponseFactor(sociabilityRow);
        int selectedLoverRow = responder.HasLover(selected) ? ContestSelectedLoverRow : ContestSelectedNonLoverRow;
        score *= ResponseFactor(selectedLoverRow);
        if (responder.HasLover(observer))
        {
            score *= ResponseFactor(ContestPlayerLoverRow);
        }

        int observerLoverRow = _actors[selected].HasLover(observer) ? ContestPartnerPlayerLoverRow : ContestPartnerPlayerNonLoverRow;
        score *= ResponseFactor(observerLoverRow);
        if (otherSeat == GameSession.TeacherSeat)
        {
            score *= ResponseFactor(ContestTeacherRow);
        }

        foreach (var (trait, traitResponseRow) in new[]
        {
            (11, 18),
            (26, 19),
            (17, 20),
            (27, 21)
        })
        {
            if (responder.HasTrait(trait))
            {
                score *= ResponseFactor(traitResponseRow);
            }
        }

        int responseScore = CampusAiMath.RoundWeight(score);
        if (responseScore != 0 && _actors[observer].IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
        {
            responseScore = ForcedPlayerResponseChance;
        }

        return responseScore;
    }

    private int ConversationContestResult(
        int observer,
        int selected,
        int otherSeat,
        Func<int> draw)
    {
        const int ignoreRequestHistoryType = 65;
        const int maximumHistoryClassExclusive = 3;
        const int priorityOutcomeResult = 3;
        const int unresolvedLeaderColumn = 3;
        var contestedActor = _actors[otherSeat];
        bool neutralA = IsNeutral(otherSeat, observer), neutralB = IsNeutral(otherSeat, selected);
        bool loverA = contestedActor.HasLover(observer), loverB = contestedActor.HasLover(selected);
        int difference = RelationshipCount(otherSeat, observer, 0) - RelationshipCount(otherSeat, selected, 0);
        var scores = new int[ContestOutcomeCount];
        for (int outcomeColumn = 0; outcomeColumn < ContestOutcomeCount; outcomeColumn++)
        {
            int ContestScoreCell(int scoreRow)
            {
                return (int)_conversationContestWeights![scoreRow][outcomeColumn];
            }

            if (neutralA && neutralB)
            {
                scores[outcomeColumn] = ContestScoreCell(0);
                continue;
            }
            int loverPreferenceRow = loverA && loverB ? Math.Abs(difference) > ContestBothLoversDifferenceThreshold ? 6 : 5 : !loverA && !loverB ? Math.Abs(difference) > ContestNeitherLoversDifferenceThreshold ? 8 : 7 :
                (loverA ? difference : -difference) switch
                {
                    >= ContestPreferredDifferenceMinimum => 9,
                    < ContestOtherDifferenceMaximumExclusive => 10,
                    _ => 11
                };
            int score = ContestScoreCell(loverPreferenceRow);
            if (contestedActor.HasTrait(26))
            {
                score += ContestScoreCell(1);
            }

            if (contestedActor.HasTrait(6))
            {
                score += ContestScoreCell(2);
            }

            if (contestedActor.HasTrait(34))
            {
                int neutralRow = IsNeutral(observer, selected) || IsNeutral(selected, observer) ? 4 : 3;
                score += ContestScoreCell(neutralRow);
            }

            if (loverA != loverB && contestedActor.HasTrait(25))
            {
                score += ContestScoreCell(12);
            }

            if (contestedActor.Events(ignoreRequestHistoryType).Any(
                ignoreRequestEvent => ignoreRequestEvent.Class < maximumHistoryClassExclusive && ignoreRequestEvent.Payload == 1 &&
                (ignoreRequestEvent.Matches(-1, otherSeat, observer) || ignoreRequestEvent.Matches(-1, otherSeat, selected))))
            {
                score += ContestScoreCell(13);
            }

            scores[outcomeColumn] = score;
        }
        int top = scores.Max();
        if (top == 0)
        {
            return ContestFallbackResult;
        }

        if (scores[ContestPriorityScoreColumn] == top)
        {
            return priorityOutcomeResult;
        }

        var leaders = Enumerable.Range(0, ContestOrdinaryOutcomeCount)
            .Where(
                candidateColumn => scores[candidateColumn] == top)
            .ToArray();
        if (leaders.Length != 1 || leaders[0] == unresolvedLeaderColumn)
        {
            return ContestFallbackResult;
        }

        return leaders[0] switch
        {
            0 => difference == 0 ? draw() % ContestWinnerCount : difference > 0 ? 0 : 1,
            1 => loverA ? 0 : 1,
            _ => loverA ? 1 : 0
        };
    }
}
