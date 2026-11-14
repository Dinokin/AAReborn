internal sealed partial class NpcPlanner
{
    private float IntroductionActionWeight(
        float weight,
        int column,
        int seat,
        int room,
        IReadOnlyList<NpcCandidate> subjects,
        CampusSocialState social)
    {
        const int minimumIntroductionPopulation = 3;
        const int popularityThreshold = 3;
        // 57B1E0 writes these active filters; row96 is unit-valued in the shipped introduction column.
        float computedWeight2 = weight;
        float[][] computedTable3 = _actionFactors;
        int computedColumn5 = column;
        bool computedEnabled21 = subjects.Count(
            candidate => candidate.Seat != seat && candidate.Room == room) < minimumIntroductionPopulation;
        weight = Apply(
            computedWeight2,
            computedTable3,
            6,
            computedColumn5,
            computedEnabled21);
        float computedWeight3 = weight;
        float[][] computedTable4 = _actionFactors;
        int computedColumn6 = column;
        bool computedEnabled22 = social.HasTrait(seat, 10);
        weight = Apply(
            computedWeight3,
            computedTable4,
            52,
            computedColumn6,
            computedEnabled22);
        float computedWeight4 = weight;
        float[][] computedTable5 = _actionFactors;
        int computedColumn7 = column;
        bool computedEnabled23 = social.HasTrait(seat, 20);
        weight = Apply(
            computedWeight4,
            computedTable5,
            63,
            computedColumn7,
            computedEnabled23);
        float computedWeight5 = weight;
        float[][] computedTable6 = _actionFactors;
        int computedColumn8 = column;
        bool computedEnabled24 = social.HasTrait(seat, 38);
        weight = Apply(
            computedWeight5,
            computedTable6,
            96,
            computedColumn8,
            computedEnabled24);

        float computedWeight = weight;
        float[][] computedTable = _actionFactors;
        int computedColumn = column;
        bool computedEnabled = social.IntroductionPopularityTier(seat) >= popularityThreshold;

        return Apply(
            computedWeight,
            computedTable,
            173,
            computedColumn,
            computedEnabled);
    }

    private float IntroductionTargetWeight(
        float weight,
        int column,
        int seat,
        NpcCandidate target,
        int? listener,
        ClassData details,
        CampusSocialState social,
        int love,
        int like,
        int dislike,
        int hate)
    {
        const int grievanceOpinionOffset = 6;
        const int history66 = 66;
        const int history65 = 65;
        const int history20 = 20;
        const int history71 = 71;
        const int history24 = 24;
        const int history26 = 26;
        const int history61 = 61;
        const int history62 = 62;
        const int history63 = 63;
        const int historyMaximumClassExclusive = 3;
        const int comparisonHistoryMaximumClassExclusive = 2;
        const int historyValueThreshold = 3;
        const int twoSeatHistoryMinimum = 2;
        const int lowPopularityThreshold = 2;
        const int lowSociabilityThreshold = 2;
        const int genderTraitStart = 2;
        int candidate = target.Seat;
        // 57E960 applies these to both columns (64 for the listener and 13 for the introduced classmate).
        bool row13Applies = social.HasOpinionFlag(seat, candidate, grievanceOpinionOffset);

        Apply(13, row13Applies);
        bool row19Applies = love != 0 && social.History(seat, history66).Any(
            entry => entry.Value > 0 && entry.Matches(candidate, seat));

        Apply(19, row19Applies);
        bool row20Applies = social.HasHistoryEvent(
            seat,
            history65,
            1,
            2,
            -1,
            seat,
            candidate);

        Apply(20, row20Applies);
        bool row31Applies = social.HasHistorySeat(
            seat,
            history20,
            2,
            candidate);

        Apply(31, row31Applies);
        bool row51Applies = social.History(seat, history71).Any(
            entry => entry.Class < comparisonHistoryMaximumClassExclusive && entry.Value > historyValueThreshold && entry.Matches(candidate));

        Apply(51, row51Applies);
        bool row311Applies = target.Room == (int)CampusRoom.Infirmary;

        Apply(311, row311Applies);
        if (listener is null || weight <= 0)
        {
            // The listener uses this native flag too; its stock column64 coefficient happens to be1.
            bool row115Applies = social.HasTrait(candidate, 38);

            Apply(115, row115Applies);

            return weight;
        }

        var owner = details.Roster[seat];
        var member = details.Roster[candidate];
        var others = details.Roster.Keys.Where(
            other => other != seat && other != candidate).ToArray();
        bool sameGender = owner.Gender == member.Gender;
        int candidateTier = social.IntroductionPopularityTier(candidate);
        int coefficientRow = 57 + member.Gender;
        int genderTrait = genderTraitStart + member.Gender;
        bool coefficientApplies = social.HasTrait(seat, genderTrait) && love != 0 && like != 0;

        Apply(coefficientRow, coefficientApplies);
        bool row67Applies = social.HasTrait(seat, 8) && like == 0 && Level(candidate, seat, 1) == 0;

        Apply(67, row67Applies);
        bool row68Applies = social.HasTrait(seat, 8) && love == 0 && Level(candidate, seat, 0) == 0;

        Apply(68, row68Applies);
        bool row71Applies = social.HasTrait(seat, 11) && others.Any(
            other => Level(seat, other, 0) == 0 && Level(other, candidate, 0) < 2);

        Apply(71, row71Applies);
        if (social.HasTrait(seat, 20))
        {
            bool row80Applies = like < 2 && candidateTier < lowPopularityThreshold;

            Apply(80, row80Applies);
            bool row81Applies = others.Any(
                other => Level(seat, other, 1) < 2 && Level(candidate, other, 1) >= 2);

            Apply(81, row81Applies);
            bool row82Applies = others.Any(
                other => Level(seat, other, 1) < 2 && Level(other, candidate, 0) == 0);

            Apply(82, row82Applies);
            if (hate == 2 && dislike == 2)
            {
                bool row331Applies = owner.Club == member.Club;

                Apply(331, row331Applies);
                bool row332Applies = social.IsIntroductionBottomThree(candidate);

                Apply(332, row332Applies);
                bool row333Applies = social.Sociability(candidate) < lowSociabilityThreshold;

                Apply(333, row333Applies);
                bool row334Applies = Level(listener.Value, candidate, 0) == 0;

                Apply(334, row334Applies);
            }
        }
        bool row84Applies = social.HasTrait(seat, 21) && others.Any(
            other => Level(candidate, other, 3) < 2 && Level(other, candidate, 3) < 2);

        Apply(84, row84Applies);
        if (social.HasTrait(seat, 26))
        {
            if (love < 2)
            {
                int highest = -1;
                int previous = -1;
                foreach (int other in details.Roster.Keys.Where(
                    other => other != seat).Order())
                {
                    int count = social.RelationshipCount(seat, other, 0);
                    if (count <= highest)
                    {
                        continue;
                    }

                    previous = highest;
                    highest = count;
                }
                int candidateLove = social.RelationshipCount(seat, candidate, 0);
                bool row92Applies = candidateLove == highest;

                Apply(92, row92Applies);
                bool row93Applies = candidateLove == previous;

                Apply(93, row93Applies);
            }
            var firstHistory = social.History(seat, history24);
            var secondHistory = social.History(seat, history26);
            bool row94Applies = firstHistory
                    .Concat(secondHistory)
                    .Any(
                        entry =>
                entry.Class < historyMaximumClassExclusive && entry.Seats.Length >= twoSeatHistoryMinimum && (entry.Seats[0] == candidate || entry.Seats[1] == candidate) &&
                Level(seat, entry.Seats[0], 0) == 0 && Level(seat, entry.Seats[1], 0) == 0);

            Apply(94, row94Applies);
        }
        if (social.HasTrait(seat, 28))
        {
            bool row100Applies = love == 0 && others.Any(
                other => Level(other, candidate, 0) < 2);

            Apply(100, row100Applies);
            bool row101Applies = love == 0 && others.Any(
                other => Level(candidate, other, 0) == 0);

            Apply(101, row101Applies);
            bool row102Applies = hate < 2;

            Apply(102, row102Applies);
            if (owner.Gender == 1 && member.Gender == 1 && OrientationPair(seat, true, social) >= 0)
            {
                int loveCount = StrongLoveCount(candidate);
                bool row104Applies = details.Roster.Keys.All(
                    other => StrongLoveCount(other) <= loveCount);

                Apply(104, row104Applies);
            }
        }
        bool row115Applies2 = social.HasTrait(candidate, 38);

        Apply(115, row115Applies2);
        bool row120Applies = seat == ClassSaves.TeacherSeat && details.Roster.Keys.All(
            other => social.IntroductionPopularityTier(other) >= candidateTier);

        Apply(120, row120Applies);
        bool row152Applies = new[]
            {
                30,
                23,
                25
            }.Any(
                type => social.HasHistoryEvent(
                    candidate,
                    type,
                    null,
                    2));

        Apply(152, row152Applies);
        bool row154Applies = social.HasHistoryEvent(
            seat,
            history61,
            1,
            null,
            candidate,
            seat);

        Apply(154, row154Applies);
        bool row159Applies = social.HasHistoryEvent(
            seat,
            history62,
            null,
            null,
            -1,
            seat,
            candidate);

        Apply(159, row159Applies);
        bool row166Applies = social.HasHistoryEvent(
            seat,
            history63,
            1,
            null,
            seat,
            candidate);

        Apply(166, row166Applies);
        bool row339Applies = !sameGender && social.HasTrait(candidate, 4);

        Apply(339, row339Applies);
        bool row352Applies = sameGender && social.HasTrait(candidate, 6);

        Apply(352, row352Applies);

        return weight;

        void Apply(int row, bool condition)
        {
            if (condition)
            {
                weight *= Factor(_targetFactors, row, column);
            }
        }

        int Level(int from, int to, int axis)
        {
            return social.RelationshipLevel(from, to, axis);
        }

        int StrongLoveCount(int from)
        {
            return details.Roster.Keys.Count(
                to => to != from && Level(from, to, 0) == 0);
        }
    }
}
