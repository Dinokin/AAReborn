namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int SocialLowRankMaximum = 60;
    private const int SocialMiddleRankMaximum = 200;
    private const int SocialHighRankMaximum = 600;
    private const int SocialTopRankMaximum = 800;
    private const int SocialLovePopularityWeight = 2;
    private const int UnknownPopularityTier = -1;
    private const int IntroductionBottomCount = 3;

    private readonly HashSet<int> _mostPopularSeats = [];

    // 57E960 passes [seat, low byte of popularity] records to the stable signed-byte sort at 584F30.
    private uint? _bottomThree;
    private int _highestPopularityTier = UnknownPopularityTier;
    private bool _popularityDirty = true;

    private int[]? _popularityTiers;

    internal int PopularityTier(int seat) => !_popularityDirty && _popularityTiers is not null && (uint)seat < _popularityTiers.Length ? _popularityTiers[seat] : PopularityTierFromScore(Popularity(seat));

    internal void InvalidateRelationships()
    {
        _popularityDirty = true;
        _planningRelationships = null;
        _bottomThree = null;
    }

    internal void UpdatePopularityCache()
    {
        if (!_popularityDirty)
            return;

        _popularityTiers ??= new int[ClassData.SeatCount];
        Array.Clear(_popularityTiers);
        int highestScore = UnknownPopularityTier;
        _highestPopularityTier = UnknownPopularityTier;
        _mostPopularSeats.Clear();

        Span<long> scores = stackalloc long[ClassData.SeatCount];
        scores.Clear();
        uint signedContributions = 0;

        foreach (((int OwnerSeat, int OtherSeat) pair, CampusSocialRelation relation) in _relationships)
        {
            if (pair.OwnerSeat == pair.OtherSeat)
                continue;

            int contribution = PopularityContribution(relation);
            scores[pair.OtherSeat] += contribution;

            if (contribution < 0)
                signedContributions |= 1u << pair.OtherSeat;
        }

        foreach (int seat in _actors.Keys)
        {
            // Signed counts from an imported save can make checked addition sensitive to owner order.
            int score = (signedContributions & (1u << seat)) != 0 ? Popularity(seat) : checked((int)scores[seat]);

            _popularityTiers[seat] = PopularityTierFromScore(score);

            if (score > highestScore)
            {
                highestScore = score;
                _highestPopularityTier = PopularityTierFromScore(score);
                _mostPopularSeats.Clear();
                _mostPopularSeats.Add(seat);
            }
            else if (score == highestScore)
            {
                _mostPopularSeats.Add(seat);
            }
        }

        _popularityDirty = false;
    }

    private static int PopularityTierFromScore(int score)
    {
        return score switch
        {
            <= 0 => 0,
            <= SocialLowRankMaximum => 1,
            <= SocialMiddleRankMaximum => 2,
            <= SocialHighRankMaximum => 3,
            <= SocialTopRankMaximum => 4,
            _ => 5
        };
    }

    // 0x56be90 sums incoming Love twice and Like once.
    private int Popularity(int seat)
    {
        var score = 0;

        foreach (int ownerSeat in _actors.Keys)
        {
            if (ownerSeat == seat || !_relationships.TryGetValue((ownerSeat, seat), out CampusSocialRelation? relation))
                continue;

            score = checked(score + PopularityContribution(relation));
        }

        return score;
    }

    private static int PopularityContribution(CampusSocialRelation relation) => relation.Counts[LoveRelationshipAxis] * SocialLovePopularityWeight + relation.Counts[LikeRelationshipAxis];

    internal bool IsIntroductionBottomThree(int seat)
    {
        if (_actors.Count < IntroductionBottomCount || (uint)seat >= ClassData.SeatCount)
            return false;

        if (_bottomThree is not { } mask)
        {
            Span<int> seats = stackalloc int[_actors.Count];
            Span<sbyte> scores = stackalloc sbyte[_actors.Count];
            var count = 0;

            foreach (int candidate in _actors.Keys)
                seats[count++] = candidate;

            seats.Sort();
            mask = 0;

            for (var index = 0; index < seats.Length; index++)
                scores[index] = unchecked((sbyte)Popularity(seats[index]));

            for (var rank = 0; rank < IntroductionBottomCount; rank++)
            {
                int lowest = -1;

                for (var index = 0; index < seats.Length; index++)
                {
                    if ((mask & (1u << seats[index])) == 0 && (lowest < 0 || scores[index] <= scores[lowest]))
                        lowest = index;
                }

                mask |= 1u << seats[lowest];
            }

            _bottomThree = mask;
        }

        return (mask & (1u << seat)) != 0;
    }
}