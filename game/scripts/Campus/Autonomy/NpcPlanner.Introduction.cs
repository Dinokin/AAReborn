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
        // 57B1E0 writes these active filters; row96 is unit-valued in the shipped introduction column.
        weight = Apply(
            weight,
            _actionFactors,
            6,
            column,
            subjects.Count(
                candidate => candidate.Seat != seat && candidate.Room == room) < 3);
        weight = Apply(
            weight,
            _actionFactors,
            52,
            column,
            social.HasTrait(seat, 10));
        weight = Apply(
            weight,
            _actionFactors,
            63,
            column,
            social.HasTrait(seat, 20));
        weight = Apply(
            weight,
            _actionFactors,
            96,
            column,
            social.HasTrait(seat, 38));

        return Apply(
            weight,
            _actionFactors,
            173,
            column,
            social.IntroductionPopularityTier(seat) >= 3);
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
        int candidate = target.Seat;
        // 57E960 applies these to both columns (64 for the listener and 13 for the introduced classmate).
        Apply(13, social.HasOpinionFlag(seat, candidate, 6));
        Apply(
            19,
            love != 0 && social.History(seat, 66).Any(
                entry => entry.Value > 0 && entry.Matches(candidate, seat)));
        Apply(20, social.HasHistoryEvent(
            seat,
            65,
            1,
            2,
            -1,
            seat,
            candidate));
        Apply(31, social.HasHistorySeat(
            seat,
            20,
            2,
            candidate));
        Apply(
            51,
            social.History(seat, 71).Any(
                entry => entry.Class < 2 && entry.Value > 3 && entry.Matches(candidate)));
        Apply(311, target.Room == 17);
        if (listener is null || weight <= 0)
        {
            // The listener uses this native flag too; its stock column64 coefficient happens to be1.
            Apply(115, social.HasTrait(candidate, 38));

            return weight;
        }

        var owner = details.Roster[seat];
        var member = details.Roster[candidate];
        var others = details.Roster.Keys.Where(
            other => other != seat && other != candidate).ToArray();
        bool sameGender = owner.Gender == member.Gender;
        int candidateTier = social.IntroductionPopularityTier(candidate);
        Apply(57 + member.Gender, social.HasTrait(seat, 2 + member.Gender) && love != 0 && like != 0);
        Apply(67, social.HasTrait(seat, 8) && like == 0 && Level(candidate, seat, 1) == 0);
        Apply(68, social.HasTrait(seat, 8) && love == 0 && Level(candidate, seat, 0) == 0);
        Apply(
            71,
            social.HasTrait(seat, 11) && others.Any(
                other => Level(seat, other, 0) == 0 && Level(other, candidate, 0) < 2));
        if (social.HasTrait(seat, 20))
        {
            Apply(80, like < 2 && candidateTier < 2);
            Apply(
                81,
                others.Any(
                    other => Level(seat, other, 1) < 2 && Level(candidate, other, 1) >= 2));
            Apply(
                82,
                others.Any(
                    other => Level(seat, other, 1) < 2 && Level(other, candidate, 0) == 0));
            if (hate == 2 && dislike == 2)
            {
                Apply(331, owner.Club == member.Club);
                Apply(332, social.IsIntroductionBottomThree(candidate));
                Apply(333, social.Sociability(candidate) < 2);
                Apply(334, Level(listener.Value, candidate, 0) == 0);
            }
        }
        Apply(
            84,
            social.HasTrait(seat, 21) && others.Any(
                other => Level(candidate, other, 3) < 2 && Level(other, candidate, 3) < 2));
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
                Apply(92, candidateLove == highest);
                Apply(93, candidateLove == previous);
            }
            Apply(
                94,
                social.History(seat, 24)
                    .Concat(social.History(seat, 26))
                    .Any(
                        entry =>
                entry.Class < 3 && entry.Seats.Length >= 2 && (entry.Seats[0] == candidate || entry.Seats[1] == candidate) &&
                Level(seat, entry.Seats[0], 0) == 0 && Level(seat, entry.Seats[1], 0) == 0));
        }
        if (social.HasTrait(seat, 28))
        {
            Apply(
                100,
                love == 0 && others.Any(
                    other => Level(other, candidate, 0) < 2));
            Apply(
                101,
                love == 0 && others.Any(
                    other => Level(candidate, other, 0) == 0));
            Apply(102, hate < 2);
            if (owner.Gender == 1 && member.Gender == 1 && OrientationPair(seat, true, social) >= 0)
            {
                int loveCount = StrongLoveCount(candidate);
                Apply(
                    104,
                    details.Roster.Keys.All(
                        other => StrongLoveCount(other) <= loveCount));
            }
        }
        Apply(115, social.HasTrait(candidate, 38));
        Apply(
            120,
            seat == 24 && details.Roster.Keys.All(
                other => social.IntroductionPopularityTier(other) >= candidateTier));
        Apply(
            152,
            new[]
            {
                30,
                23,
                25
            }.Any(
                type => social.HasHistoryEvent(
                    candidate,
                    type,
                    null,
                    2)));
        Apply(154, social.HasHistoryEvent(
            seat,
            61,
            1,
            null,
            candidate,
            seat));
        Apply(159, social.HasHistoryEvent(
            seat,
            62,
            null,
            null,
            -1,
            seat,
            candidate));
        Apply(166, social.HasHistoryEvent(
            seat,
            63,
            1,
            null,
            seat,
            candidate));
        Apply(339, !sameGender && social.HasTrait(candidate, 4));
        Apply(352, sameGender && social.HasTrait(candidate, 6));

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
