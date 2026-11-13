internal static class CampusSpecialDoorRules
{
    private static readonly int[] MoodRows = [14, 15, 16, 18, 17, 19, 20, 21, 22];
    private static readonly int[] WorldRows = [6, 7, 8, 9, 12, 11, 13, 10];

    internal sealed record State
    {
        internal int Love
        {
            get;
            init;
        } = 2;
        internal int Like
        {
            get;
            init;
        } = 2;
        internal int Desire
        {
            get;
            init;
        } = 2;
        internal int Hate
        {
            get;
            init;
        } = 2;
        internal int LoveCount
        {
            get; init;
        }
        internal int Mood
        {
            get; init;
        }
        internal int WorldMode
        {
            get;
            init;
        } = 6;
        internal int Refusals
        {
            get; init;
        }
        internal int Attempts
        {
            get; init;
        }
        internal bool ManualPlayer
        {
            get; init;
        }
        internal bool Grievance
        {
            get; init;
        }
        internal int InitiatorSociability
        {
            get; init;
        }
        internal int Virtue
        {
            get; init;
        }
        internal bool WasForcedByInitiator
        {
            get; init;
        }
        internal bool DominantDesire
        {
            get; init;
        }
        internal bool DominantHate
        {
            get; init;
        }
        internal bool Lover
        {
            get; init;
        }
        internal bool ExperiencedPair
        {
            get; init;
        }
        internal int DaysLovers
        {
            get; init;
        }
        internal bool HighestLove
        {
            get; init;
        }
        internal bool KissedInitiator
        {
            get; init;
        }
        internal bool InitiatorTouchedRecipient
        {
            get; init;
        }
        internal bool InitiatorHasRecentRejection
        {
            get; init;
        }
        internal byte? ReceivedAgreement
        {
            get; init;
        }
        internal byte? SentAgreement
        {
            get; init;
        }
        internal bool RecipientTeacher
        {
            get; init;
        }
        internal bool InitiatorTeacher
        {
            get; init;
        }
        internal bool InitiatorManualPlayer
        {
            get; init;
        }
        internal int Occupants
        {
            get;
            init;
        } = 2;
        internal int Room
        {
            get; init;
        }
        internal int Compatibility
        {
            get; init;
        }
        internal bool Fertile
        {
            get; init;
        }
        internal bool BusyPeriod
        {
            get; init;
        }
        internal bool Morning
        {
            get; init;
        }
        internal bool Serious
        {
            get; init;
        }
        internal bool ScheduleTrait18
        {
            get; init;
        }
        internal bool RecipientHasOtherLover
        {
            get; init;
        }
        internal bool InitiatorHasOtherLover
        {
            get; init;
        }
        internal bool SingleMinded
        {
            get; init;
        }
        internal int Orientation
        {
            get;
            init;
        } = 2;
        internal bool SameGender
        {
            get; init;
        }
    }

    // 587680 loads 00_10 at +CC. 58CA60 uses its single column for action 102,
    // independently of the ordinary affection (00_07) response table.
    internal static int Score(IReadOnlyList<float> factors, State state)
    {
        if (factors.Count != 76)
        {
            throw new ArgumentException("Special-door response table must have 76 rows.", nameof(factors));
        }

        int baseRow = state.Love == 0 ? 0 : state.Like == 0 ? 1 : state.Love == 1 || state.Like == 1 ? 2 :
            state.Desire != 2 ? 3 : state.Hate != 2 ? 4 : 5;
        float score = (int)factors[baseRow] * factors[WorldRows[Math.Clamp(state.WorldMode, 0, 7)]];
        score *= factors[MoodRows[Math.Clamp(state.Mood, 0, 8)]];
        Apply(22 + Math.Min(3, state.Refusals), state.Refusals > 0);
        Apply(26, state.ManualPlayer && state.Attempts >= 3);
        Apply(27, state.Grievance);
        if ((uint)state.InitiatorSociability <= 4)
        {
            score *= factors[28 + state.InitiatorSociability];
        }

        Apply(33, state.LoveCount == 0);
        Apply(34, state.Love == 2);
        Apply(35, state.Love != 0 && state.WasForcedByInitiator);

        int virtue = state.Virtue;
        if (virtue == 0)
        {
            score *= factors[52];
            Apply(36, state.DominantHate);
        }
        else if (virtue == 1)
        {
            score *= factors[53];
            Apply(37, state.DominantDesire || state.DominantHate);
        }
        else if (virtue is >= 2 and <= 4)
        {
            int days = virtue == 4 ? 5 : virtue - 1;
            Apply(52 + virtue, state.DaysLovers < days && !state.ExperiencedPair);
            Apply(38, virtue == 2 && state.Love == 2 && state.Like == 2);
            if (virtue == 3)
            {
                Apply(39, state.Love == 2);
                Apply(40, state.Love != 0);
                Apply(41, state.Love != 0 || !state.Lover);
            }
            if (virtue == 4)
            {
                Apply(42, state.Love != 0);
                Apply(44, !state.KissedInitiator);
                Apply(43, !state.HighestLove);
                Apply(45, !state.HighestLove);
                Apply(45, !state.Lover);
                Apply(46, !state.InitiatorTouchedRecipient);
            }
        }

        Apply(47, state.InitiatorHasRecentRejection);
        if (state.ReceivedAgreement is { } received)
        {
            score *= factors[received == 0 ? 48 : 49];
        }

        if (state.SentAgreement is { } sent)
        {
            score *= factors[sent == 0 ? 50 : 51];
        }

        Apply(57, state.RecipientTeacher && virtue > 1);
        Apply(58, state.Occupants >= 3 && virtue > 2);
        Apply(59, virtue == 4 && state.Room is 0 or 1 or 2 or 3 or 22 or 24 or 25 or 27 or 28 or 29 or 30 or 36 or 37 or 39);
        Apply(60, state.Compatibility is >= 400 and <= 699);
        Apply(61, state.Compatibility is >= 700 and <= 999);
        Apply(62, virtue > 2 && state.Fertile);
        if (state.BusyPeriod)
        {
            score *= factors[63];
            Apply(64, state.Serious);
            Apply(65, state.ScheduleTrait18);
            Apply(66, state.RecipientTeacher);
            Apply(67, state.InitiatorTeacher && !state.InitiatorManualPlayer);
        }
        Apply(68, state.Morning);
        Apply(69, virtue > 2 && !state.Lover && state.RecipientHasOtherLover);
        Apply(70, virtue == 4 && !state.Lover && state.InitiatorHasOtherLover);
        Apply(71, state.SingleMinded && !state.Lover);
        Apply(72, state.Lover);
        Apply(73, state.Orientation != 2 && (state.Orientation == 0 || !state.SameGender) &&
            (state.Orientation == 4 || state.SameGender));
        Apply(74, state.Orientation == 1 && state.SameGender);
        Apply(75, state.Orientation == 3 && !state.SameGender);

        return score is >= 0.01f and <= 1 ? 1 : (int)MathF.Round(score, MidpointRounding.AwayFromZero);

        void Apply(int row, bool condition)
        {
            if (condition)
            {
                score *= factors[row];
            }
        }
    }

    // 587FB0 always consumes the draw, even at an unconditional boundary.
    internal static bool Accept(int score, Func<int> draw)
    {
        int roll = draw() % 101;

        return score > 0 && (score >= 100 || roll <= score);
    }
}
