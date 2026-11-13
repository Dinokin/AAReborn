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
        if (action is not (63 or 64) || observer == selected || observer == other || selected == other ||
            !_actors.ContainsKey(observer) || !_actors.ContainsKey(selected) || !_actors.ContainsKey(other))
        {
            return false;
        }

        if (!_loadedConversationInterruptions)
        {
            _loadedConversationInterruptions = true;
            _conversationInterruptResponses = ReadActivityTable("jg2_01_00_16.lst", 16, 2);
            _conversationContestResponse = ReadActivityTable(
                "jg2_01_00_15.lst",
                22,
                1,
                skipIndex: true);
            _conversationContestWeights = ReadActivityTable("jg2_01_00_14.lst", 14, 5);
            _conversationInterruptRelations = ReadActivityTable("jg2_01_02_05.lst", 13, 16);
            _conversationContestRelations = ReadActivityTable("jg2_01_02_04.lst", 34, 24);
            _conversationInterruptMoods = ReadActivityTable("jg2_01_01_04.lst", 34, 9);
            _conversationInterruptTraits = ReadActivityTable("jg2_00_00_04.lst", 40, 2);
            _conversationResponseMoods = ReadActivityTable("jg2_01_01_00.lst", 191, 18);
        }

        return _conversationInterruptMoods is not null && _conversationInterruptTraits is not null && GetRules() is not null &&
            (action == 64 ? _conversationInterruptResponses is not null && _conversationInterruptRelations is not null :
                _conversationContestResponse is not null && _conversationContestWeights is not null && _conversationContestRelations is not null && _conversationResponseMoods is not null) &&
            //43C610's provisional two-person Ignore888 continuation is separate.
            !_actors[selected].Events(65).Any(
                entry => entry.Class < 3 && entry.Value == 1 && entry.Matches(-1, selected, observer));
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

        Actor[] roles = [_actors[observer], _actors[selected], _actors[other]];
        var rules = _rules!;
        //4397E0 reuses the old pair controller via43C0E0/43C610 before43C280.
        //587C00 returns0 for63..68 before its lottery/effects.43DC30 contacts
        //a second time; the ordinary action tally therefore records response0.
        Contact(0, 1);
        Contact(0, 1);
        roles[0].Status.RecordAction(
            selected,
            action,
            0,
            sent: true);
        roles[1].Status.RecordAction(
            observer,
            action,
            0,
            sent: false);
        var key = (observer, selected, action);
        _recent[key] = _recent.GetValueOrDefault(key).Add(0);
        _daily[key] = _daily.GetValueOrDefault(key).Add(0);
        roles[0].RefreshContactHistory(selected);
        roles[1].RefreshContactHistory(observer);
        roles[1].RefreshGrievance(observer);
        int selectedResponse = 0, otherResponse = 0, challenge = 0, result = -1;
        int? winner = null;
        if (action == 64)
        {
            //588840: four ordered strong-love bits, then neutral additions.
            int row = (Love(selected, other) == 0 ? 0 : 8) + (Love(other, selected) == 0 ? 0 : 4) +
                (Love(selected, observer) == 0 ? 0 : 2) + (Love(other, observer) == 0 ? 0 : 1);
            selectedResponse = (int)_conversationInterruptResponses![row][0] + (Neutral(selected, observer) ? 1 : 0);
            otherResponse = (int)_conversationInterruptResponses[row][1] + (Neutral(other, observer) ? 1 : 0);
            row = selectedResponse is >= 0 and <= 2 && otherResponse is >= 0 and <= 2 ? selectedResponse * 3 + otherResponse : -1;
            ApplyRelation(
                _conversationInterruptRelations!,
                row,
                0,
                0,
                1);
            ApplyRelation(
                _conversationInterruptRelations!,
                row,
                1,
                0,
                2);
            ApplyRelation(
                _conversationInterruptRelations!,
                row,
                2,
                1,
                0);
            ApplyRelation(
                _conversationInterruptRelations!,
                row,
                3,
                2,
                0);
            ApplyMood(0, !Neutral(observer, selected) || !Neutral(observer, other) ? 0 : 1);
            ApplyMood(1, selectedResponse == 0 ? 2 : selectedResponse == 1 ? 3 : 4);
            ApplyMood(2, otherResponse == 0 ? 2 : otherResponse == 1 ? 3 : 4);
            Contact(0, 1);
            Contact(0, 2);
            Contact(1, 2);
        }
        else
        {
            Contact(0, 1);
            Contact(0, 2);
            Contact(1, 2);
            //43CF30..3E/5882E0: response owner is role2 (+24). Preserve the
            //native roles even though the subsequent Ans voice belongs to1.
            int score = ConversationChallengeScore(observer, selected, other);
            int roll = draw() % 101; //588B00 draws even when score<=0 or>=100.
            challenge = score > 0 && (score >= 100 || roll <= score)
                ? score < 100 && roles[2].HasTrait(34) && rules.Ignores(52, draw()) ? 2 : 1 : 0;
            bool repeated = challenge == 0 && RecentAttempts(observer, other, 63) >= 3;
            int relationRow = challenge == 2 ? 184 : repeated ? 185 : -1;
            if (relationRow >= 0)
            {
                rules.ApplyRelationship(
                    relationRow,
                    0,
                    roles[0],
                    roles[2],
                    _relationships[(observer, other)],
                    draw);
                rules.ApplyRelationship(
                    relationRow,
                    4,
                    roles[2],
                    roles[0],
                    _relationships[(other, observer)],
                    draw);
                int moodRow = challenge == 2 ? 189 : 190;
                //588A80 ->53C5F0 also attributes transformed >=30 axes to
                //the corresponding other participant; ApplyMood alone omits it.
                foreach (var (role, block, recipient) in new[]
                {
                    (0, 0, 2),
                    (2, 9, 0)
                })
                {
                    var moodOwner = roles[role];
                    var source = _conversationResponseMoods![moodRow].Skip(block)
                        .Take(9)
                        .ToArray();
                    int[] points = CampusEncounterInterruptionEffects.MoodPoints(
                        source,
                        _conversationInterruptTraits!,
                        trait => (block == 0 || trait == 16) && moodOwner.HasTrait(trait));
                    ApplyMoodValues(moodOwner, points, [roles[recipient]]);
                }
                if (repeated)
                {
                    roles[2].RecordEvent(69, 0, observer);
                }
            }
            result = challenge == 1 ? ConversationContestResult(
                observer,
                selected,
                other,
                draw) : challenge == 0 ? -1 : 2;
            if (result is 0 or 1)
            {
                winner = result == 0 ? observer : selected;
                int loser = result == 0 ? selected : observer;
                _actors[loser].SetOpinion(other, 0x45, true);
                _actors[loser].RefreshGrievance(other);
                _actors[loser].SetOpinion(winner.Value, 0x46, true);
                _actors[loser].RefreshGrievance(winner.Value);
            }
            for (int role = 0; role < 3; role++)
            {
                ApplyMood(role, result == -1 ? role == 1 ? 9 : role == 0 ? 10 : 11 :
                    result == 2 ? role == 2 ? 16 : 15 : result == 3 ? role == 2 ? 17 : 18 :
                    role == 2 ? 14 : role == result ? 12 : 13);
            }

            int row = result + 1;
            ApplyRelation(
                _conversationContestRelations!,
                row,
                0,
                0,
                2);
            ApplyRelation(
                _conversationContestRelations!,
                row,
                1,
                0,
                1);
            ApplyRelation(
                _conversationContestRelations!,
                row,
                4,
                1,
                2);
            ApplyRelation(
                _conversationContestRelations!,
                row,
                5,
                1,
                0);
            ApplyRelation(
                _conversationContestRelations!,
                row,
                2,
                2,
                0);
            ApplyRelation(
                _conversationContestRelations!,
                row,
                3,
                2,
                1);
            //456530 writes role-specific23/24 tuples and result values.
            roles[2].RecordEvent(
                24,
                winner ?? -1,
                selected,
                observer);
            roles[1].RecordEvent(
                23,
                winner == observer ? 0 : winner == selected ? 1 : -1,
                other,
                selected);
            roles[0].RecordEvent(
                23,
                winner == selected ? 0 : winner == observer ? 1 : -1,
                other,
                observer);
            if (winner is { } victor)
            {
                _actors[victor].Status.IncrementFixedCounter(2); //status1E4
            }
        }
        if (action == 63)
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
                0,
                1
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

            int[] points = table[row].Skip(block * 4)
                .Take(4)
                .Select(
                    value => (int)value)
                .ToArray();
            if (points.Sum() != 0)
            {
                rules.ApplyRelationshipValues(
                    points,
                    roles[owner],
                    roles[recipient],
                    _relationships[(roles[owner].Seat, roles[recipient].Seat)],
                    draw,
                    requireTransformedSum: false);
            }
        }

        void ApplyMood(int role, int row)
        {
            var owner = roles[role];
            int[] points = CampusEncounterInterruptionEffects.MoodPoints(_conversationInterruptMoods![row],
                _conversationInterruptTraits!, owner.HasTrait);
            ApplyMoodValues(
                owner,
                points,
                roles.Where(
                    recipient => recipient != owner));
        }

        void ApplyMoodValues(Actor owner, int[] points, IEnumerable<Actor> recipients)
        {
            if (points.Sum() == 0)
            {
                return;
            }

            owner.Mood.Apply(points, draw);
            foreach (var recipient in recipients)
            {
                owner.RecordMoodSources(recipient, points);
            }
        }
    }

    private int ConversationChallengeScore(int observer, int selected, int other)
    {
        var owner = _actors[other];
        int a = RelationshipLevel(other, observer, 0), b = RelationshipLevel(other, selected, 0);
        float score = (int)_conversationContestResponse![Math.Min(b * 3 + a, 6)][0];

        float Factor(int row)
        {
            return _conversationContestResponse[row][0];
        }

        score *= Factor(7 + owner.Sociability);
        score *= Factor(owner.HasLover(selected) ? 12 : 13);
        if (owner.HasLover(observer))
        {
            score *= Factor(14);
        }

        score *= Factor(_actors[selected].HasLover(observer) ? 15 : 16);
        if (other == 24)
        {
            score *= Factor(17);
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
            result = 1000;
        }

        return result;
    }

    private int ConversationContestResult(
        int observer,
        int selected,
        int other,
        Func<int> draw)
    {
        var owner = _actors[other];
        bool neutralA = IsNeutral(other, observer), neutralB = IsNeutral(other, selected);
        bool loverA = owner.HasLover(observer), loverB = owner.HasLover(selected);
        int difference = RelationshipCount(other, observer, 0) - RelationshipCount(other, selected, 0);
        var scores = new int[5];
        for (int column = 0; column < 5; column++)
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
            int row = loverA && loverB ? Math.Abs(difference) > 7 ? 6 : 5 : !loverA && !loverB ? Math.Abs(difference) > 3 ? 8 : 7 :
                (loverA ? difference : -difference) switch
                {
                    >= 2 => 9,
                    < -5 => 10,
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
                score += Factor(IsNeutral(observer, selected) || IsNeutral(selected, observer) ? 4 : 3);
            }

            if (loverA != loverB && owner.HasTrait(25))
            {
                score += Factor(12);
            }

            if (owner.Events(65).Any(
                entry => entry.Class < 3 && entry.Value == 1 &&
                (entry.Matches(-1, other, observer) || entry.Matches(-1, other, selected))))
            {
                score += Factor(13);
            }

            scores[column] = score;
        }
        int top = scores.Max();
        if (top == 0)
        {
            return 2;
        }

        if (scores[4] == top)
        {
            return 3;
        }

        var leaders = Enumerable.Range(0, 4)
            .Where(
                index => scores[index] == top)
            .ToArray();
        if (leaders.Length != 1 || leaders[0] == 3)
        {
            return 2;
        }

        return leaders[0] switch
        {
            0 => difference == 0 ? draw() % 2 : difference > 0 ? 0 : 1,
            1 => loverA ? 0 : 1,
            _ => loverA ? 1 : 0
        };
    }
}
