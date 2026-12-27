using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private int _maximumLoveCount;
    private int _previousLoveCount;
    private int _rankOwner = -1;

    private static int Affinity(int actorSeat, int targetSeat, CampusSocialState social)
    {
        int loveLevel = social.RelationshipLevel(actorSeat, targetSeat, 0);
        int likeLevel = social.RelationshipLevel(actorSeat, targetSeat, 1);

        return Math.Min(loveLevel, likeLevel);
    }

    private static int OrientationPair(int actorSeat, bool sameGender, CampusSocialState social)
    {
        return social.Orientation(actorSeat) switch
        {
            0 => sameGender ? -1 : 1,
            1 => sameGender ? 0 : 1,
            2 => 1,
            3 => sameGender ? 1 : 0,
            4 => sameGender ? 1 : -1,
            _ => 0
        };
    }

    private CampusLoveRanks LoveRanks(int ownerSeat, int recipient, CampusSocialState social)
    {
        if (_preferences is null || _rankOwner != ownerSeat)
        {
            _maximumLoveCount = -1;
            _previousLoveCount = -1;

            for (var otherSeat = 0; otherSeat < GameSession.SeatCount; otherSeat++)
            {
                int? savedCount = social.OrdinaryLoveCount(ownerSeat, otherSeat);

                if (otherSeat == ownerSeat || savedCount is not { } loveCount || loveCount <= _maximumLoveCount)
                    continue;

                _previousLoveCount = _maximumLoveCount;
                _maximumLoveCount = loveCount;
            }

            _rankOwner = ownerSeat;
        }

        int recipientLoveCount = social.RelationshipCount(ownerSeat, recipient, 0);

        bool matchesMaximumLoveCount = recipientLoveCount == _maximumLoveCount;
        bool matchesPreviousLoveRecord = recipientLoveCount == _previousLoveCount;

        return new CampusLoveRanks(matchesMaximumLoveCount, matchesPreviousLoveRecord);
    }

    private static RelationshipRanks RankRelationshipAxes(CampusSocialState social, int ownerSeat, int targetSeat)
    {
        const int relationshipAxisCount = 4;
        var maximum = 0;
        var runnerUp = 0;
        RelationshipAxes primary = RelationshipAxes.None;
        RelationshipAxes secondary = RelationshipAxes.None;

        for (var axis = 0; axis < relationshipAxisCount; axis++)
        {
            int count = social.RelationshipCount(ownerSeat, targetSeat, axis);

            if (count <= 0)
                continue;

            var mark = (RelationshipAxes)(1 << axis);

            if (count > maximum)
            {
                runnerUp = maximum;
                secondary = primary;
                maximum = count;
                primary = mark;
            }
            else if (count == maximum)
            {
                primary |= mark;
            }
            else if (count > runnerUp)
            {
                runnerUp = count;
                secondary = mark;
            }
            else if (count == runnerUp)
            {
                secondary |= mark;
            }
        }

        // 57E960 leaves both rankings empty without a strictly lower positive count.
        return runnerUp > 0 ? new RelationshipRanks(primary, secondary) : default;
    }

    [Flags]
    private enum RelationshipAxes
    {
        None = 0,
        Love = 1,
        Like = 2,
        Dislike = 4,
        Hate = 8
    }

    private readonly record struct RelationshipRanks(RelationshipAxes Primary, RelationshipAxes Secondary);

    private readonly record struct CampusLoveRanks(bool Highest, bool MatchesPreviousLoveRecord);
}