internal sealed record CampusConversationInterruptionOutcome(
    int Action,
    int Observer,
    int Selected,
    int Other,
    int SelectedResponse,
    int OtherResponse,
    int ChallengeResponse,
    int Result,
    int? Winner);

internal sealed partial class CampusSocialState
{
    private float[][]? _conversationInterruptResponses, _conversationContestResponse, _conversationContestWeights;
    private float[][]? _conversationInterruptRelations, _conversationContestRelations, _conversationInterruptMoods, _conversationInterruptTraits;
    private float[][]? _conversationResponseMoods;
    private bool _loadedConversationInterruptions;

    internal bool CanResolveConversationInterruption(
        int action,
        int observer,
        int selected,
        int other)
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
        const int agreementHistoryType = 65;
        const int maximumHistoryClassExclusive = 3;
        if (action is not ((int)CampusAction.ContestConversation or (int)CampusAction.ConversationIntervention or (int)CampusAction.ContestEncounter or EncounterInterruptionAction67 or (int)CampusAction.JoinThreeCharacterEncounter) || observer == selected || observer == other || selected == other ||
            !_actors.ContainsKey(observer) || !_actors.ContainsKey(selected) || !_actors.ContainsKey(other))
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
            (action is (int)CampusAction.ConversationIntervention or EncounterInterruptionAction67 or (int)CampusAction.JoinThreeCharacterEncounter ? _conversationInterruptResponses is not null && _conversationInterruptRelations is not null :
                _conversationContestResponse is not null && _conversationContestWeights is not null && _conversationContestRelations is not null && _conversationResponseMoods is not null) &&
            //43C610's provisional two-person Ignore888 continuation is separate.
            (action is (int)CampusAction.ContestEncounter or EncounterInterruptionAction67 or (int)CampusAction.JoinThreeCharacterEncounter || !_actors[selected].Events(agreementHistoryType).Any(
                entry => entry.Class < maximumHistoryClassExclusive && entry.Value == 1 && entry.Matches(-1, selected, observer)));
    }

    internal CampusConversationInterruptionOutcome? ResolveConversationInterruption(
        int action,
        int observer,
        int selected,
        int other,
        Func<int> draw)
    {
        if (!CanResolveConversationInterruption(
            action,
            observer,
            selected,
            other))
        {
            return null;
        }

        const int controllerRecordedResponse = 0;
        const int responseCount = (int)CampusResponse.Pardon + 1;
        const int refusedMoodRow = 2;
        const int acceptedMoodRow = 3;
        const int pardonMoodRow = 4;
        const int contestOtherOpinionOffset = 0x45;
        const int contestWinnerOpinionOffset = 0x46;
        const int participantResultHistoryType = 23;
        const int otherResultHistoryType = 24;
        const int contestResultCounter = 2;
        const int relationshipWidth = 4;
        Actor[] roles = [_actors[observer], _actors[selected], _actors[other]];
        var rules = _rules!;
        //4397E0 reuses the old pair controller via43C0E0/43C610 before43C280.
        //587C00 returns0 for63..68 before its lottery/effects.43DC30 contacts
        //a second time; the ordinary action tally therefore records response0.
        Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
        Contact((int)EncounterInterruptionRole.Observer, (int)EncounterInterruptionRole.Target);
        roles[(int)EncounterInterruptionRole.Observer].Status.RecordAction(
            selected,
            action,
            controllerRecordedResponse,
            sent: true);
        roles[(int)EncounterInterruptionRole.Target].Status.RecordAction(
            observer,
            action,
            controllerRecordedResponse,
            sent: false);
        var key = (observer, selected, action);
        _recent[key] = _recent.GetValueOrDefault(key).Add(controllerRecordedResponse);
        _daily[key] = _daily.GetValueOrDefault(key).Add(controllerRecordedResponse);
        roles[(int)EncounterInterruptionRole.Observer].RefreshContactHistory(selected);
        roles[(int)EncounterInterruptionRole.Target].RefreshContactHistory(observer);
        roles[(int)EncounterInterruptionRole.Target].RefreshGrievance(observer);
        int selectedResponse = 0, otherResponse = 0, challenge = 0, result = -1;
        int? winner = null;
        if (action == (int)CampusAction.ConversationIntervention)
        {
            //588840: four ordered strong-love bits, then neutral additions.
            int row = (Love(selected, other) == 0 ? 0 : 8) + (Love(other, selected) == 0 ? 0 : 4) +
                (Love(selected, observer) == 0 ? 0 : 2) + (Love(other, observer) == 0 ? 0 : 1);
            selectedResponse = (int)_conversationInterruptResponses![row][0] + (Neutral(selected, observer) ? 1 : 0);
            otherResponse = (int)_conversationInterruptResponses[row][1] + (Neutral(other, observer) ? 1 : 0);
            row = selectedResponse is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon && otherResponse is >= (int)CampusResponse.Refused and <= (int)CampusResponse.Pardon ? selectedResponse * responseCount + otherResponse : -1;
            ApplyRelation(
                _conversationInterruptRelations!,
                row,
                0,
                (int)EncounterInterruptionRole.Observer,
                (int)EncounterInterruptionRole.Target);
            ApplyRelation(
                _conversationInterruptRelations!,
                row,
                1,
                (int)EncounterInterruptionRole.Observer,
                (int)EncounterInterruptionRole.Other);
            ApplyRelation(
                _conversationInterruptRelations!,
                row,
                2,
                (int)EncounterInterruptionRole.Target,
                (int)EncounterInterruptionRole.Observer);
            ApplyRelation(
                _conversationInterruptRelations!,
                row,
                3,
                (int)EncounterInterruptionRole.Other,
                (int)EncounterInterruptionRole.Observer);
            int computedRow = !Neutral(observer, selected) || !Neutral(observer, other) ? 0 : 1;
            ApplyMood((int)EncounterInterruptionRole.Observer, computedRow);
            int computedRow2 = selectedResponse switch
            {
                (int)CampusResponse.Refused => refusedMoodRow,
                (int)CampusResponse.Accepted => acceptedMoodRow,
                (int)CampusResponse.Pardon => pardonMoodRow,
                _ => pardonMoodRow,
            };
            ApplyMood((int)EncounterInterruptionRole.Target, computedRow2);
            int computedRow3 = otherResponse switch
            {
                (int)CampusResponse.Refused => refusedMoodRow,
                (int)CampusResponse.Accepted => acceptedMoodRow,
                (int)CampusResponse.Pardon => pardonMoodRow,
                _ => pardonMoodRow,
            };
            ApplyMood((int)EncounterInterruptionRole.Other, computedRow3);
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
                other,
                draw);
            switch ((CampusResponse)challenge)
            {
                case CampusResponse.Accepted:
                    result = ConversationContestResult(
                        observer,
                        selected,
                        other,
                        draw);
                    break;
                case CampusResponse.Refused:
                    result = -1;
                    break;
                case CampusResponse.Pardon:
                default:
                    result = ContestFallbackOutcome;
                    break;
            }
            if (result is (int)EncounterInterruptionRole.Observer or (int)EncounterInterruptionRole.Target)
            {
                winner = result == (int)EncounterInterruptionRole.Observer ? observer : selected;
                int loser = result == (int)EncounterInterruptionRole.Observer ? selected : observer;
                _actors[loser].SetOpinion(other, contestOtherOpinionOffset, true);
                _actors[loser].RefreshGrievance(other);
                _actors[loser].SetOpinion(winner.Value, contestWinnerOpinionOffset, true);
                _actors[loser].RefreshGrievance(winner.Value);
            }
            for (int role = 0; role < roles.Length; role++)
            {
                int computedRole = role;
                int computedRow4 = result switch
                {
                    -1 => role switch
                    {
                        (int)EncounterInterruptionRole.Target => 9,
                        (int)EncounterInterruptionRole.Observer => 10,
                        (int)EncounterInterruptionRole.Other => 11,
                        _ => 11,
                    },
                    2 => role == (int)EncounterInterruptionRole.Other ? 16 : 15,
                    3 => role == (int)EncounterInterruptionRole.Other ? 17 : 18,
                    0 or 1 => role == (int)EncounterInterruptionRole.Other ? 14 : role == result ? 12 : 13,
                    _ => role == (int)EncounterInterruptionRole.Other ? 14 : role == result ? 12 : 13,
                };
                ApplyMood(computedRole, computedRow4);
            }

            int row = result + 1;
            ApplyRelation(
                _conversationContestRelations!,
                row,
                0,
                (int)EncounterInterruptionRole.Observer,
                (int)EncounterInterruptionRole.Other);
            ApplyRelation(
                _conversationContestRelations!,
                row,
                1,
                (int)EncounterInterruptionRole.Observer,
                (int)EncounterInterruptionRole.Target);
            ApplyRelation(
                _conversationContestRelations!,
                row,
                4,
                (int)EncounterInterruptionRole.Target,
                (int)EncounterInterruptionRole.Other);
            ApplyRelation(
                _conversationContestRelations!,
                row,
                5,
                (int)EncounterInterruptionRole.Target,
                (int)EncounterInterruptionRole.Observer);
            ApplyRelation(
                _conversationContestRelations!,
                row,
                2,
                (int)EncounterInterruptionRole.Other,
                (int)EncounterInterruptionRole.Observer);
            ApplyRelation(
                _conversationContestRelations!,
                row,
                3,
                (int)EncounterInterruptionRole.Other,
                (int)EncounterInterruptionRole.Target);
            //456530 writes role-specific23/24 tuples and result values.
            var otherResultOwner = roles[(int)EncounterInterruptionRole.Other];
            int otherResult = winner ?? -1;
            otherResultOwner.RecordEvent(
                otherResultHistoryType,
                otherResult,
                selected,
                observer);
            var selectedResultOwner = roles[(int)EncounterInterruptionRole.Target];
            int selectedResult = winner == observer ? 0 : winner == selected ? 1 : -1;
            selectedResultOwner.RecordEvent(
                participantResultHistoryType,
                selectedResult,
                other,
                selected);
            var observerResultOwner = roles[(int)EncounterInterruptionRole.Observer];
            int observerResult = winner == selected ? 0 : winner == observer ? 1 : -1;
            observerResultOwner.RecordEvent(
                participantResultHistoryType,
                observerResult,
                other,
                observer);
            if (winner is { } victor)
            {
                _actors[victor].Status.IncrementFixedCounter(contestResultCounter); //status1E4
            }
        }
        if (action == (int)CampusAction.ContestConversation)
        {
            foreach (var owner in roles)
            {
                foreach (var recipient in roles.Where(
                    recipient => recipient != owner))
                {
                    owner.RefreshContactHistory(recipient.Seat);
                }
            }
        }

        return new(
            action,
            observer,
            selected,
            other,
            selectedResponse,
            otherResponse,
            challenge,
            result,
            winner);

        int Love(int owner, int target)
        {
            return RelationshipLevel(owner, target, 0);
        }

        bool Neutral(int owner, int target)
        {
            return Love(owner, target) == 2 && RelationshipLevel(owner, target, 1) == 2;
        }

        void Contact(int first, int second)
        {
            foreach (int type in new[]
            {
                EncounterFirstContactHistoryType,
                EncounterSecondContactHistoryType
            })
            {
                roles[first].RecordEvent(type, 1, roles[second].Seat);
                roles[second].RecordEvent(type, 1, roles[first].Seat);
            }
        }

        void ApplyRelation(
            float[][] table,
            int row,
            int block,
            int owner,
            int recipient)
        {
            if ((uint)row >= table.Length)
            {
                return;
            }

            var source = table[row];
            int offset = block * relationshipWidth;
            int[] points = source.Skip(offset)
                .Take(relationshipWidth)
                .Select(
                    value => (int)value)
                .ToArray();
            if (points.Sum() != 0)
            {
                var ownerActor = roles[owner];
                var recipientActor = roles[recipient];
                var relation = _relationships[(roles[owner].Seat, roles[recipient].Seat)];
                rules.ApplyRelationshipValues(
                    points,
                    ownerActor,
                    recipientActor,
                    relation,
                    draw,
                    requireTransformedSum: false);
            }
        }

        void ApplyMood(int role, int row)
        {
            var owner = roles[role];
            int[] points = CampusEncounterInterruptionEffects.MoodPoints(
                _conversationInterruptMoods![row],
                _conversationInterruptTraits!,
                owner.HasTrait);
            global::CampusSocialState.Actor computedOwner = owner;
            int[] computedPoints = points;
            global::System.Collections.Generic.IEnumerable<global::CampusSocialState.Actor> computedRecipients = roles.Where(
                recipient => recipient != owner);
            ApplyMoodValues(
                computedOwner,
                computedPoints,
                computedRecipients);
        }

        void ApplyMoodValues(Actor owner, int[] points, IEnumerable<Actor> recipients)
        {
            if (points.Sum() == 0)
            {
                return;
            }

            owner.Mood.Apply(
                points,
                draw);
            foreach (var recipient in recipients)
            {
                owner.RecordMoodSources(recipient, points);
            }
        }
    }

    private int ResolveConversationChallenge(
        int observer,
        int selected,
        int other,
        Func<int> draw,
        int action = (int)CampusAction.ContestConversation)
    {
        const int challengeRepeatThreshold = 3;
        const int moodAxisCount = 9;
        const int recipientMoodTrait = 16;
        const int repeatedHistoryType = 69;
        var rules = _rules!;
        var sender = _actors[observer];
        var responder = _actors[other];
        int score = ConversationChallengeScore(observer, selected, other);
        int roll = draw() % ResponseLotterySize;
        int challenge = (int)CampusResponse.Refused;
        if (score > 0 && (score >= GuaranteedResponseChance || roll <= score))
        {
            challenge = (int)CampusResponse.Accepted;
            if (score < GuaranteedResponseChance && responder.HasTrait(PardonTraitIndex))
            {
                int ignoreDraw = draw();
                if (rules.Ignores((int)CampusAction.NeverMind, ignoreDraw))
                {
                    challenge = (int)CampusResponse.Pardon;
                }
            }
        }
        bool repeated = challenge == (int)CampusResponse.Refused && RecentAttempts(observer, other, action) >= challengeRepeatThreshold;
        int relationRow = challenge == (int)CampusResponse.Pardon ? PardonRelationshipRow : repeated ? RepeatedRelationshipRow : -1;
        if (relationRow >= 0)
        {
            var senderRelation = _relationships[(observer, other)];
            rules.ApplyRelationship(
                relationRow,
                InitiatorRelationshipBlock,
                sender,
                responder,
                senderRelation,
                draw);
            var responderRelation = _relationships[(other, observer)];
            rules.ApplyRelationship(
                relationRow,
                RecipientRelationshipBlock,
                responder,
                sender,
                responderRelation,
                draw);
            int moodRow = challenge == (int)CampusResponse.Pardon ? PardonMoodRow : RepeatedMoodRow;
            foreach (var (owner, block, recipient) in new[]
            {
                (sender, InitiatorMoodBlock, responder),
                (responder, RecipientMoodBlock, sender)
            })
            {
                var source = _conversationResponseMoods![moodRow].Skip(block)
                    .Take(moodAxisCount)
                    .ToArray();
                int[] points = CampusEncounterInterruptionEffects.MoodPoints(
                    source,
                    _conversationInterruptTraits!,
                    trait => (block == InitiatorMoodBlock || trait == recipientMoodTrait) && owner.HasTrait(trait));
                if (points.Sum() != 0)
                {
                    owner.Mood.Apply(
                        points,
                        draw);
                    owner.RecordMoodSources(recipient, points);
                }
            }
            if (repeated)
            {
                responder.RecordEvent(repeatedHistoryType, 0, observer);
            }
        }

        return challenge;
    }

    private int ConversationChallengeScore(int observer, int selected, int other)
    {
        var owner = _actors[other];
        int a = RelationshipLevel(other, observer, 0);
        int b = RelationshipLevel(other, selected, 0);
        var responseTable = _conversationContestResponse!;
        int relationIndex = b * ContestResponseRelationStride + a;
        int relationRow = Math.Min(relationIndex, ContestResponseMaximumRelationRow);
        float score = (int)responseTable[relationRow][0];

        float Factor(int row)
        {
            return _conversationContestResponse![row][0];
        }

        const int sociabilityFirstRow = 7;
        int sociabilityRow = sociabilityFirstRow + owner.Sociability;
        score *= Factor(sociabilityRow);
        int selectedLoverRow = owner.HasLover(selected) ? ContestSelectedLoverRow : ContestSelectedNonLoverRow;
        score *= Factor(selectedLoverRow);
        if (owner.HasLover(observer))
        {
            score *= Factor(ContestPlayerLoverRow);
        }

        int observerLoverRow = _actors[selected].HasLover(observer) ? ContestPartnerPlayerLoverRow : ContestPartnerPlayerNonLoverRow;
        score *= Factor(observerLoverRow);
        if (other == ClassSaves.TeacherSeat)
        {
            score *= Factor(ContestTeacherRow);
        }

        foreach (var (trait, row) in new[]
        {
            (11, 18),
            (26, 19),
            (17, 20),
            (27, 21)
        })
        {
            if (owner.HasTrait(trait))
            {
                score *= Factor(row);
            }
        }

        int result = CampusAiMath.RoundWeight(score);
        if (result != 0 && _actors[observer].IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
        {
            result = ForcedPlayerResponseChance;
        }

        return result;
    }

    private int ConversationContestResult(
        int observer,
        int selected,
        int other,
        Func<int> draw)
    {
        const int agreementHistoryType = 65;
        const int maximumHistoryClassExclusive = 3;
        const int priorityOutcomeResult = 3;
        const int unresolvedLeaderColumn = 3;
        var owner = _actors[other];
        bool neutralA = IsNeutral(other, observer), neutralB = IsNeutral(other, selected);
        bool loverA = owner.HasLover(observer), loverB = owner.HasLover(selected);
        int difference = RelationshipCount(other, observer, 0) - RelationshipCount(other, selected, 0);
        var scores = new int[ContestOutcomeCount];
        for (int column = 0; column < ContestOutcomeCount; column++)
        {
            int Factor(int row)
            {
                return (int)_conversationContestWeights![row][column];
            }

            if (neutralA && neutralB)
            {
                scores[column] = Factor(0);
                continue;
            }
            int row = loverA && loverB ? Math.Abs(difference) > ContestBothLoversDifferenceThreshold ? 6 : 5 : !loverA && !loverB ? Math.Abs(difference) > ContestNeitherLoversDifferenceThreshold ? 8 : 7 :
                (loverA ? difference : -difference) switch
                {
                    >= ContestPreferredDifferenceMinimum => 9,
                    < ContestOtherDifferenceMaximumExclusive => 10,
                    _ => 11
                };
            int score = Factor(row);
            if (owner.HasTrait(26))
            {
                score += Factor(1);
            }

            if (owner.HasTrait(6))
            {
                score += Factor(2);
            }

            if (owner.HasTrait(34))
            {
                int neutralRow = IsNeutral(observer, selected) || IsNeutral(selected, observer) ? 4 : 3;
                score += Factor(neutralRow);
            }

            if (loverA != loverB && owner.HasTrait(25))
            {
                score += Factor(12);
            }

            if (owner.Events(agreementHistoryType).Any(
                entry => entry.Class < maximumHistoryClassExclusive && entry.Value == 1 &&
                (entry.Matches(-1, other, observer) || entry.Matches(-1, other, selected))))
            {
                score += Factor(13);
            }

            scores[column] = score;
        }
        int top = scores.Max();
        if (top == 0)
        {
            return ContestFallbackOutcome;
        }

        if (scores[ContestPriorityOutcome] == top)
        {
            return priorityOutcomeResult;
        }

        var leaders = Enumerable.Range(0, ContestOrdinaryOutcomeCount)
            .Where(
                index => scores[index] == top)
            .ToArray();
        if (leaders.Length != 1 || leaders[0] == unresolvedLeaderColumn)
        {
            return ContestFallbackOutcome;
        }

        return leaders[0] switch
        {
            0 => difference == 0 ? draw() % ContestWinnerCount : difference > 0 ? 0 : 1,
            1 => loverA ? 0 : 1,
            _ => loverA ? 1 : 0
        };
    }
}
