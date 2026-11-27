using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal static class CampusSpecialDoorRules
{
    private const int ResponseTableRows = 76;
    private const int DefaultNeutralLevel = 2;
    internal const int DefaultAmbienceCategory = 6;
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
    private static readonly int[] AmbienceCategoryRows = [6, 7, 8, 9, 12, 11, 13, 10];

    internal static CampusRoom StagingRoom(CampusRoom room, int initiator, int gender)
    {
        // 5A0AF0 chooses a public staging room from the initiator's contact room.
        if (initiator == GameSession.TeacherSeat)
            return room is CampusRoom.CampusRoute or CampusRoom.Station ? CampusRoom.Station : CampusRoom.GuidanceRoomFront;

        return room switch
        {
            CampusRoom.BackStreet or CampusRoom.CafeteriaFront or CampusRoom.AthleticField or CampusRoom.BallSportsFacility or CampusRoom.Cafeteria => CampusRoom.AthleticField,
            CampusRoom.GymnasiumFront or CampusRoom.Pool or CampusRoom.MartialArtsHall or CampusRoom.Gymnasium or CampusRoom.MartialArtsHallBack or CampusRoom.MartialArtsHallFront => CampusRoom.Gymnasium,
            CampusRoom.CampusRoute or CampusRoom.Station => CampusRoom.Station,
            CampusRoom.MaleLockerRoom or CampusRoom.MaleShower => CampusRoom.MaleShower,
            CampusRoom.FemaleLockerRoom or CampusRoom.FemaleShower => CampusRoom.FemaleShower,
            CampusRoom.OldBuildingFirstFloor or CampusRoom.OldBuildingSecondFloor or CampusRoom.OldBuildingThirdFloor or CampusRoom.Courtyard or CampusRoom.ThirdFloorWalkway or CampusRoom.ArtRoom or CampusRoom.MultipurposeRoom or CampusRoom.JapaneseStyleRoom =>
                gender == 0 ? CampusRoom.MaleShower : CampusRoom.FemaleShower,
            CampusRoom.MaleRestroom or CampusRoom.FemaleRestroom => room,
            _ => gender == 0 ? CampusRoom.MaleRestroom : CampusRoom.FemaleRestroom
        };
    }

    internal static CampusRoom PrivateRoom(CampusRoom stagingRoom)
    {
        return stagingRoom switch
        {
            CampusRoom.MaleShower => CampusRoom.MaleShowerPrivateRoom,
            CampusRoom.FemaleShower => CampusRoom.FemaleShowerPrivateRoom,
            CampusRoom.MaleRestroom => CampusRoom.MaleRestroomPrivateRoom,
            CampusRoom.FemaleRestroom => CampusRoom.FemaleRestroomPrivateRoom,
            CampusRoom.GuidanceRoomFront => CampusRoom.GuidanceRoomPrivateRoom,
            CampusRoom.Gymnasium => CampusRoom.GymnasiumPrivateRoom,
            CampusRoom.Station => CampusRoom.StationPrivateRoom,
            CampusRoom.AthleticField => CampusRoom.AthleticFieldPrivateRoom,
            _ => CampusRoom.Station
        };
    }

    internal static CampusRoom PublicRoom(CampusRoom privateRoom)
    {
        // 5A0A90 looks up the public room by the private room ID.
        return privateRoom switch
        {
            CampusRoom.MaleShowerPrivateRoom => CampusRoom.MaleShower,
            CampusRoom.FemaleShowerPrivateRoom => CampusRoom.FemaleShower,
            CampusRoom.MaleRestroomPrivateRoom => CampusRoom.MaleRestroom,
            CampusRoom.FemaleRestroomPrivateRoom => CampusRoom.FemaleRestroom,
            CampusRoom.GuidanceRoomPrivateRoom => CampusRoom.GuidanceRoomFront,
            CampusRoom.GymnasiumPrivateRoom => CampusRoom.Gymnasium,
            CampusRoom.StationPrivateRoom => CampusRoom.Station,
            CampusRoom.AthleticFieldPrivateRoom => CampusRoom.AthleticField,
            _ => throw new ArgumentOutOfRangeException(nameof(privateRoom))
        };
    }

    internal sealed record DoorResponseContext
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
        internal int DislikeLevel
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
        internal int RecipientMoodAxis
        {
            get; init;
        }
        internal int AmbienceCategory
        {
            get;
            init;
        } = DefaultAmbienceCategory;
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
        internal bool AcceptedConflictFromInitiator
        {
            get; init;
        }
        internal bool DominantDislike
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
        internal bool InitiatorHasRecentFirstContactRefusalForRecipient
        {
            get; init;
        }
        internal byte? OutgoingAgreementEarnedFlag
        {
            get; init;
        }
        internal byte? IncomingAgreementEarnedFlag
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
        internal int CurrentRoomId
        {
            get; init;
        }
        internal int Compatibility
        {
            get; init;
        }
        internal bool FemaleWithCycleRiskCodeTwo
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
        internal bool RecipientJealousTrait
        {
            get; init;
        }
        internal bool RecipientViolentTrait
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
    internal static int Score(IReadOnlyList<float> factors, DoorResponseContext context)
    {
        if (factors.Count != ResponseTableRows)
        {
            throw new ArgumentException("Special-door response table must have 76 rows.", nameof(factors));
        }

        int baseRow = context.Love == 0 ? 0 : context.Like == 0 ? 1 : context.Love == 1 || context.Like == 1 ? 2 :
            context.DislikeLevel != 2 ? 3 : context.Hate != 2 ? 4 : 5;
        float score = (int)factors[baseRow] * factors[AmbienceCategoryRows[Math.Clamp(context.AmbienceCategory, 0, 7)]];
        score *= factors[MoodRows[Math.Clamp(context.RecipientMoodAxis, 0, 8)]];
        int coefficientRow = 22 + Math.Min(3, context.Refusals);
        bool coefficientApplies = context.Refusals > 0;

        Apply(coefficientRow, coefficientApplies);
        bool repeatedManualPlayerAttempt = context.ManualPlayer && context.Attempts >= 3;

        Apply(26, repeatedManualPlayerAttempt);
        Apply(27, context.Grievance);
        if ((uint)context.InitiatorSociability <= 4)
        {
            score *= factors[28 + context.InitiatorSociability];
        }

        bool recipientHasNoLoveTokens = context.LoveCount == 0;

        Apply(33, recipientHasNoLoveTokens);
        bool recipientIsLoveNeutral = context.Love == 2;

        Apply(34, recipientIsLoveNeutral);
        bool acceptedConflictWithoutStrongLove = context.Love != 0 && context.AcceptedConflictFromInitiator;

        Apply(35, acceptedConflictWithoutStrongLove);

        int virtue = context.Virtue;
        ApplyVirtue(virtue);

        Apply(47, context.InitiatorHasRecentFirstContactRefusalForRecipient);
        if (context.OutgoingAgreementEarnedFlag is { } received)
        {
            score *= factors[received == 0 ? 48 : 49];
        }

        if (context.IncomingAgreementEarnedFlag is { } sent)
        {
            score *= factors[sent == 0 ? 50 : 51];
        }

        bool teacherWithVirtueAboveLow = context.RecipientTeacher && virtue > 1;

        Apply(57, teacherWithVirtueAboveLow);
        bool crowdedRoomWithVirtueAboveNormal = context.Occupants >= 3 && virtue > 2;

        Apply(58, crowdedRoomWithVirtueAboveNormal);
        bool highestVirtueInListedRooms = virtue == 4 && context.CurrentRoomId is (int)CampusRoom.MainGate or (int)CampusRoom.BackStreet or (int)CampusRoom.GymnasiumFront or (int)CampusRoom.CampusRoute or (int)CampusRoom.Rooftop or (int)CampusRoom.CafeteriaFront or (int)CampusRoom.Courtyard or (int)CampusRoom.ThirdFloorWalkway or (int)CampusRoom.Pool or (int)CampusRoom.AthleticField or (int)CampusRoom.BallSportsFacility or (int)CampusRoom.MartialArtsHallBack or (int)CampusRoom.MartialArtsHallFront or (int)CampusRoom.Station;

        Apply(59, highestVirtueInListedRooms);
        bool middleCompatibility = context.Compatibility is >= MediumCompatibilityMinimum and <= MediumCompatibilityMaximum;

        Apply(60, middleCompatibility);
        bool highCompatibility = context.Compatibility is >= HighCompatibilityMinimum and <= HighCompatibilityMaximum;

        Apply(61, highCompatibility);
        bool highVirtueFemaleWithCycleRiskCodeTwo = virtue > 2 && context.FemaleWithCycleRiskCodeTwo;

        Apply(62, highVirtueFemaleWithCycleRiskCodeTwo);
        if (context.BusyPeriod)
        {
            score *= factors[63];
            Apply(64, context.RecipientJealousTrait);
            Apply(65, context.RecipientViolentTrait);
            Apply(66, context.RecipientTeacher);
            bool teacherInitiatorNotManualPlayer = context.InitiatorTeacher && !context.InitiatorManualPlayer;

            Apply(67, teacherInitiatorNotManualPlayer);
        }
        Apply(68, context.Morning);
        bool highVirtueWithOtherLover = virtue > 2 && !context.Lover && context.RecipientHasOtherLover;

        Apply(69, highVirtueWithOtherLover);
        bool highestVirtueWithOtherInitiatorLover = virtue == 4 && !context.Lover && context.InitiatorHasOtherLover;

        Apply(70, highestVirtueWithOtherInitiatorLover);
        bool singlemindedWithoutFormalLover = context.SingleMinded && !context.Lover;

        Apply(71, singlemindedWithoutFormalLover);
        Apply(72, context.Lover);
        bool orientationExcludesPairGender = context.Orientation != 2 && (context.Orientation == 0 || !context.SameGender) &&
            (context.Orientation == 4 || context.SameGender);

        Apply(73, orientationExcludesPairGender);
        bool leansStraightWithSameGender = context.Orientation == 1 && context.SameGender;

        Apply(74, leansStraightWithSameGender);
        bool leansGayWithDifferentGender = context.Orientation == 3 && !context.SameGender;

        Apply(75, leansGayWithDifferentGender);

        return score is >= MinimumRoundedScore and <= 1 ? 1 : (int)MathF.Round(score, MidpointRounding.AwayFromZero);

        void ApplyVirtue(int virtueLevel)
        {
            switch (virtueLevel)
            {
                case 0:
                    score *= factors[52];
                    Apply(36, context.DominantHate);

                    return;
                case 1:
                    score *= factors[53];
                    bool dominantDislikeOrHate = context.DominantDislike || context.DominantHate;
                    Apply(37, dominantDislikeOrHate);

                    return;
                case 2:
                case 3:
                case 4:
                    ApplyOrdinaryVirtue(virtueLevel);

                    return;
                default:
                    return;
            }
        }

        void ApplyOrdinaryVirtue(int virtue)
        {
            int days = virtue == 4 ? 5 : virtue - 1;
            int virtueResponseRow = 52 + virtue;
            bool shortLoverDurationWithoutPairEncounter = context.DaysLovers < days && !context.ExperiencedPair;

            Apply(virtueResponseRow, shortLoverDurationWithoutPairEncounter);
            bool normalVirtueWithNeutralLoveAndLike = virtue == 2 && context.Love == 2 && context.Like == 2;

            Apply(38, normalVirtueWithNeutralLoveAndLike);
            if (virtue == 3)
            {
                bool highVirtueWithNeutralLove = context.Love == 2;

                Apply(39, highVirtueWithNeutralLove);
                bool highVirtueWithoutStrongLove = context.Love != 0;

                Apply(40, highVirtueWithoutStrongLove);
                bool highVirtueWithoutStrongLoveOrLover = context.Love != 0 || !context.Lover;

                Apply(41, highVirtueWithoutStrongLoveOrLover);
            }
            if (virtue == 4)
            {
                bool highestVirtueWithoutStrongLove = context.Love != 0;

                Apply(42, highestVirtueWithoutStrongLove);
                bool highestVirtueWithoutKissHistory = !context.KissedInitiator;

                Apply(44, highestVirtueWithoutKissHistory);
                bool highestVirtueWithoutHighestLove = !context.HighestLove;

                Apply(43, highestVirtueWithoutHighestLove);
                Apply(45, highestVirtueWithoutHighestLove);
                bool highestVirtueWithoutFormalLover = !context.Lover;

                Apply(45, highestVirtueWithoutFormalLover);
                bool highestVirtueWithoutInitiatorTouchHistory = !context.InitiatorTouchedRecipient;

                Apply(46, highestVirtueWithoutInitiatorTouchHistory);
            }
        }

        void Apply(int responseRow, bool condition)
        {
            if (condition)
            {
                score *= factors[responseRow];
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
