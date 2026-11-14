internal static class CampusSpecialDoorRules
{
    private const int ResponseTableRows = 76;
    private const int DefaultNeutralLevel = 2;
    private const int DefaultWorldMode = 6;
    private const int DefaultOccupants = 2;
    private const int DefaultOrientation = 2;
    private const float MinimumRoundedScore = 0.01f;
    private const int ResponseLotterySize = 101;
    private const int GuaranteedResponseChance = 100;
    private const int MediumCompatibilityMinimum = 400;
    private const int MediumCompatibilityMaximum = 699;
    private const int HighCompatibilityMinimum = 700;
    private const int HighCompatibilityMaximum = 999;
    private static readonly int[] MoodRows = [14, 15, 16, 18, 17, 19, 20, 21, 22];
    private static readonly int[] WorldRows = [6, 7, 8, 9, 12, 11, 13, 10];

    internal sealed record State
    {
        internal int Love
        {
            get;
            init;
        } = DefaultNeutralLevel;
        internal int Like
        {
            get;
            init;
        } = DefaultNeutralLevel;
        internal int Desire
        {
            get;
            init;
        } = DefaultNeutralLevel;
        internal int Hate
        {
            get;
            init;
        } = DefaultNeutralLevel;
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
        } = DefaultWorldMode;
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
        } = DefaultOccupants;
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
        } = DefaultOrientation;
        internal bool SameGender
        {
            get; init;
        }
    }

    // 587680 loads 00_10 at +CC. 58CA60 uses its single column for action 102,
    // independently of the ordinary affection (00_07) response table.
    internal static int Score(IReadOnlyList<float> factors, State state)
    {
        if (factors.Count != ResponseTableRows)
        {
            throw new ArgumentException("Special-door response table must have 76 rows.", nameof(factors));
        }

        int baseRow = state.Love == 0 ? 0 : state.Like == 0 ? 1 : state.Love == 1 || state.Like == 1 ? 2 :
            state.Desire != 2 ? 3 : state.Hate != 2 ? 4 : 5;
        float score = (int)factors[baseRow] * factors[WorldRows[Math.Clamp(state.WorldMode, 0, 7)]];
        score *= factors[MoodRows[Math.Clamp(state.Mood, 0, 8)]];
        int coefficientRow = 22 + Math.Min(3, state.Refusals);
        bool coefficientApplies = state.Refusals > 0;

        Apply(coefficientRow, coefficientApplies);
        bool row26Applies = state.ManualPlayer && state.Attempts >= 3;

        Apply(26, row26Applies);
        Apply(27, state.Grievance);
        if ((uint)state.InitiatorSociability <= 4)
        {
            score *= factors[28 + state.InitiatorSociability];
        }

        bool row33Applies = state.LoveCount == 0;

        Apply(33, row33Applies);
        bool row34Applies = state.Love == 2;

        Apply(34, row34Applies);
        bool row35Applies = state.Love != 0 && state.WasForcedByInitiator;

        Apply(35, row35Applies);

        int virtue = state.Virtue;
        ApplyVirtue(virtue);

        Apply(47, state.InitiatorHasRecentRejection);
        if (state.ReceivedAgreement is { } received)
        {
            score *= factors[received == 0 ? 48 : 49];
        }

        if (state.SentAgreement is { } sent)
        {
            score *= factors[sent == 0 ? 50 : 51];
        }

        bool row57Applies = state.RecipientTeacher && virtue > 1;

        Apply(57, row57Applies);
        bool row58Applies = state.Occupants >= 3 && virtue > 2;

        Apply(58, row58Applies);
        bool row59Applies = virtue == 4 && state.Room is (int)CampusRoom.MainGate or (int)CampusRoom.BackStreet or (int)CampusRoom.GymnasiumFront or (int)CampusRoom.CampusRoute or (int)CampusRoom.Rooftop or (int)CampusRoom.CafeteriaFront or (int)CampusRoom.Courtyard or (int)CampusRoom.ThirdFloorWalkway or (int)CampusRoom.Pool or (int)CampusRoom.AthleticField or (int)CampusRoom.BallSportsFacility or (int)CampusRoom.MartialArtsHallBack or (int)CampusRoom.MartialArtsHallFront or (int)CampusRoom.Station;

        Apply(59, row59Applies);
        bool row60Applies = state.Compatibility is >= MediumCompatibilityMinimum and <= MediumCompatibilityMaximum;

        Apply(60, row60Applies);
        bool row61Applies = state.Compatibility is >= HighCompatibilityMinimum and <= HighCompatibilityMaximum;

        Apply(61, row61Applies);
        bool row62Applies = virtue > 2 && state.Fertile;

        Apply(62, row62Applies);
        if (state.BusyPeriod)
        {
            score *= factors[63];
            Apply(64, state.Serious);
            Apply(65, state.ScheduleTrait18);
            Apply(66, state.RecipientTeacher);
            bool row67Applies = state.InitiatorTeacher && !state.InitiatorManualPlayer;

            Apply(67, row67Applies);
        }
        Apply(68, state.Morning);
        bool row69Applies = virtue > 2 && !state.Lover && state.RecipientHasOtherLover;

        Apply(69, row69Applies);
        bool row70Applies = virtue == 4 && !state.Lover && state.InitiatorHasOtherLover;

        Apply(70, row70Applies);
        bool row71Applies = state.SingleMinded && !state.Lover;

        Apply(71, row71Applies);
        Apply(72, state.Lover);
        bool row73Applies = state.Orientation != 2 && (state.Orientation == 0 || !state.SameGender) &&
            (state.Orientation == 4 || state.SameGender);

        Apply(73, row73Applies);
        bool row74Applies = state.Orientation == 1 && state.SameGender;

        Apply(74, row74Applies);
        bool row75Applies = state.Orientation == 3 && !state.SameGender;

        Apply(75, row75Applies);

        return score is >= MinimumRoundedScore and <= 1 ? 1 : (int)MathF.Round(score, MidpointRounding.AwayFromZero);

        void ApplyVirtue(int value)
        {
            switch (value)
            {
                case 0:
                    score *= factors[52];
                    Apply(36, state.DominantHate);

                    return;
                case 1:
                    score *= factors[53];
                    bool row37Applies = state.DominantDesire || state.DominantHate;
                    Apply(37, row37Applies);

                    return;
                case 2:
                case 3:
                case 4:
                    ApplyOrdinaryVirtue(value);

                    return;
                default:
                    return;
            }
        }

        void ApplyOrdinaryVirtue(int virtue)
        {
            int days = virtue == 4 ? 5 : virtue - 1;
            int coefficientRow2 = 52 + virtue;
            bool coefficientApplies2 = state.DaysLovers < days && !state.ExperiencedPair;

            Apply(coefficientRow2, coefficientApplies2);
            bool row38Applies = virtue == 2 && state.Love == 2 && state.Like == 2;

            Apply(38, row38Applies);
            if (virtue == 3)
            {
                bool row39Applies = state.Love == 2;

                Apply(39, row39Applies);
                bool row40Applies = state.Love != 0;

                Apply(40, row40Applies);
                bool row41Applies = state.Love != 0 || !state.Lover;

                Apply(41, row41Applies);
            }
            if (virtue == 4)
            {
                bool row42Applies = state.Love != 0;

                Apply(42, row42Applies);
                bool row44Applies = !state.KissedInitiator;

                Apply(44, row44Applies);
                bool row43Applies = !state.HighestLove;

                Apply(43, row43Applies);
                bool row45Applies = !state.HighestLove;

                Apply(45, row45Applies);
                bool row45Applies2 = !state.Lover;

                Apply(45, row45Applies2);
                bool row46Applies = !state.InitiatorTouchedRecipient;

                Apply(46, row46Applies);
            }
        }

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
        int roll = draw() % ResponseLotterySize;

        return score > 0 && (score >= GuaranteedResponseChance || roll <= score);
    }
}
