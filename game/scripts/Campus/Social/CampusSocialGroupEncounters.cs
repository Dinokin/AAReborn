internal sealed partial class CampusSocialState
{
    private float[][]? _pairResponses;
    private bool _loadedPairResponses;

    internal CampusActionRecord GroupEncounterTargetHistory(int seat, int recipient)
    {
        return _recent.GetValueOrDefault((seat, recipient, 117));
    }

    internal IReadOnlyList<CampusEncounterRequest> SelectGroupEncounterPairs(
        CampusGroupTask task,
        ClassData details,
        Func<int> draw,
        NpcPlanner planner,
        int roomOccupants)
    {
        if (!_loadedPairResponses)
        {
            _loadedPairResponses = true;
            _pairResponses = ReadActivityTable(
                "jg2_01_00_18.lst",
                70,
                1,
                skipIndex: true);
        }
        if (task.Action != 117 || _pairResponses is null)
        {
            return [];
        }

        // 5A11A0 tries both directions, then assigns each seat to at most one pair.
        var members = task.Participants.Prepend(task.Initiator)
            .Distinct()
            .Where(_actors.ContainsKey)
            .ToArray();
        Shuffle(members, draw);
        bool manualPlayer = !CampusSocialRules.AdditionalFlag("pc_auto_mode");
        var candidates = new List<(int First, int Second, int Rank, bool Lover)>();
        foreach (int first in members)
        {
            foreach (int second in members)
            {
                if (first == task.Initiator || first == second ||
                    !(manualPlayer && _actors[first].IsPlayer || planner.AllowsGroupEncounterTarget(
                        first,
                        second,
                        details,
                        this)) ||
                    !_relationships.TryGetValue((first, second), out var outgoing) ||
                    !_relationships.TryGetValue((second, first), out var incoming))
                {
                    continue;
                }

                var initiator = _actors[first];
                var recipient = _actors[second];
                if (!AcceptPair(initiator, recipient, incoming) &&
                    (!manualPlayer || !recipient.IsPlayer))
                {
                    continue;
                }

                int rank = outgoing.Counts[1] + incoming.Counts[1] + 2 * (outgoing.Counts[0] + incoming.Counts[0]);
                candidates.Add((first, second, rank, _actors[first].HasLover(second)));
            }
        }

        var pairs = new List<CampusEncounterRequest>();
        var assigned = new HashSet<int>();
        foreach (var ranking in candidates.GroupBy(
            pair => pair.Rank).OrderByDescending(
                group => group.Key))
        {
            var tied = ranking.ToArray();
            Shuffle(tied, draw);
            foreach (var pair in tied.OrderByDescending(
                candidate => candidate.Lover))
            {
                if (assigned.Contains(pair.First) || assigned.Contains(pair.Second))
                {
                    continue;
                }

                assigned.Add(pair.First);
                assigned.Add(pair.Second);
                pairs.Add(new(
                    48,
                    pair.First,
                    pair.Second,
                    task.Room,
                    CampusEncounterRoute.Invitation,
                    GroupAction: 117));
            }
        }

        return pairs;

        bool AcceptPair(Actor initiator, Actor recipient, CampusSocialRelation relation)
        {
            if (!recipient.HasOpinion(initiator.Seat))
            {
                return false;
            }

            int score = GroupEncounterScore(
                initiator,
                recipient,
                relation,
                details.CycleDay,
                task.Room,
                roomOccupants);
            if (score != 0 && initiator.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
            {
                score = 1000;
            }

            int roll = draw() % 101;

            return score > 0 && score >= roll;
        }
    }

    private int GroupEncounterScore(
        Actor initiator,
        Actor recipient,
        CampusSocialRelation relation,
        int cycleDay,
        int room,
        int roomOccupants)
    {
        // 58E5A0 reads a separate response table after the initial group invitation.
        int seat = initiator.Seat;
        int love = relation.Levels[0], like = relation.Levels[1];
        int baseRow = love == 0 ? 0 : like == 0 ? 1 : love == 1 || like == 1 ? 2 :
            relation.Levels[2] != 2 ? 3 : relation.Levels[3] != 2 ? 4 : 5;
        float score = (int)Factor(baseRow) * Factor(13); // 588FD0 fallback without the native world-state object.
        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : recipient.Mood.Mode;
        score *= Factor(GroupMoodRows[mood]);
        var history = _recent.GetValueOrDefault((seat, recipient.Seat, 117));
        if (history.Refusals > 0)
        {
            score *= Factor(22 + (int)Math.Min(3, history.Refusals));
        }

        Apply(26, history.Total >= 3 && initiator.IsPlayer && !CampusSocialRules.AdditionalFlag("pc_auto_mode"));

        bool lover = recipient.HasLover(seat);
        int virtue = recipient.Virtue;
        Apply(27, recipient.Opinion(seat, 6));
        Apply(28, relation.Counts[0] == 0);
        Apply(29, love == 2);
        Apply(
            30,
            love != 0 && recipient.Status.Events(66).Any(
                entry => entry.Value > 0 && entry.Matches(seat, recipient.Seat)));
        Apply(47 + virtue, virtue is >= 0 and <= 1);
        Apply(31, virtue == 0 && relation.Dominates(3));
        Apply(32, virtue == 1 && (relation.Dominates(2) || relation.Dominates(3)));
        if (virtue is >= 2 and <= 4)
        {
            int days = virtue == 4 ? 5 : virtue - 1;
            Apply(47 + virtue, recipient.DaysLovers(seat) < days && recipient.Status.PairEncounterCount(seat) == 0);
        }
        Apply(33, virtue == 2 && love == 2 && like == 2);
        Apply(34, virtue == 3 && love == 2);
        Apply(35, virtue == 3 && love != 0);
        Apply(36, virtue == 3 && (love != 0 || !lover));
        if (virtue == 4)
        {
            bool highestLove = IsHighestLove(recipient.Seat, seat);
            Apply(37, love != 0);
            Apply(
                39,
                !initiator.Status.Events(4).Any(
                    entry => entry.Seats.Contains((byte)recipient.Seat)));
            Apply(38, !highestLove);
            Apply(40, !highestLove);
            Apply(40, !lover);
            Apply(
                41,
                !initiator.Status.Events(5).Any(
                    entry => entry.Seats.Contains((byte)recipient.Seat)));
        }

        Apply(
            42,
            initiator.Status.Events(49).Any(
                entry => entry.Class < 3 && entry.Matches(-1, recipient.Seat)));
        if (recipient.Status.EncounterAgreement(1, seat) is { } received)
        {
            score *= Factor(received == 0 ? 43 : 44);
        }

        if (recipient.Status.EncounterAgreement(0, seat) is { } sent)
        {
            score *= Factor(sent == 0 ? 45 : 46);
        }

        Apply(52, recipient.Seat == 24 && virtue > 1);
        Apply(53, roomOccupants >= 3 && virtue > 2);
        Apply(54, virtue == 4 && room is 0 or 1 or 2 or 3 or 22 or 24 or 25 or 27 or 28 or 29 or 30 or 36 or 37 or 39);
        int compatibility = recipient.CompatibilityWith(seat);
        Apply(55, compatibility is >= 400 and <= 699);
        Apply(56, compatibility is >= 700 and <= 999);
        Apply(57, virtue > 2 && recipient.Gender != 0 && recipient.CycleRisk(cycleDay) == 2);
        Apply(58, virtue > 2 && !lover && HasOtherLover(recipient.Seat, seat));
        Apply(59, virtue == 4 && !lover && (initiator.HasLover(recipient.Seat) || HasOtherLover(seat, recipient.Seat)));
        Apply(60, recipient.HasTrait(25) && !lover);
        Apply(61, lover);
        bool sameGender = initiator.Gender == recipient.Gender;
        Apply(62, recipient.Orientation == 0 && sameGender || recipient.Orientation == 4 && !sameGender);
        Apply(63, HasDailyAcceptedReceived(recipient.Seat, 9));
        Apply(65, recipient.Orientation == 1 && sameGender);
        Apply(66, recipient.Orientation == 3 && !sameGender);
        if (recipient.HasTrait(12) && recipient.Status.Action(seat, 24, sent: false).Refusals is > 0 and var refusals)
        {
            score *= Factor(66 + (int)Math.Min(3, refusals));
        }

        return score is >= 0.01f and <= 1 ? 1 : (int)MathF.Round(score, MidpointRounding.AwayFromZero);

        float Factor(int row)
        {
            return _pairResponses![row][0];
        }

        void Apply(int row, bool enabled)
        {
            if (enabled)
            {
                score *= Factor(row);
            }
        }
    }
}
