using Actor = AAReborn.Gameplay.Class.Social.CampusSocialState.Actor;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct CampusConflictEffects(int Relationship, int MoodRow);

internal sealed class CampusConflictRules
{
    private const int ConflictRows = 44;
    private const int ConflictColumns = 6;
    private const int AffectionRows = 70;
    private const int AffectionColumns = 5;
    private const int DirectionRows = 40;
    private const int DirectionColumns = 2;
    private const int FollowRows = 46;
    private const int CommonAmbienceRow = 13;
    private const float MinimumRoundedScore = 0.01f;
    private const int MediumCompatibilityMinimum = 400;
    private const int MediumCompatibilityMaximum = 699;
    private const int HighCompatibilityMinimum = 700;
    private const int HighCompatibilityMaximum = 999;
    private const int FightStyleCount = 3;
    private const int CounterStyleOffset = 2;
    private const int FightStyleAdvantage = 3;
    private const int FightStyleCardOffset = 0x69c;
    private static readonly int[] MoodRows = [14, 15, 16, 18, 17, 19, 20, 21, 22];
    private readonly float[][] _conflict;
    private readonly float[][] _affection;
    private readonly float[][] _directions;
    private readonly float[][] _follow;
    private readonly float[][] _requests;

    private CampusConflictRules(Func<string, string, byte[]?> read)
    {
        _requests = CampusSocialRules.ReadTable(
            read,
            "jg2_01_00_12.lst",
            79,
            12,
            skipIndex: true);
        _conflict = CampusSocialRules.ReadTable(
            read,
            "jg2_01_00_05.lst",
            ConflictRows,
            ConflictColumns,
            skipIndex: true);
        _affection = CampusSocialRules.ReadTable(
            read,
            "jg2_01_00_07.lst",
            AffectionRows,
            AffectionColumns,
            skipIndex: true);
        _directions = CampusSocialRules.ReadTable(
            read,
            "jg2_01_00_08.lst",
            DirectionRows,
            DirectionColumns,
            skipIndex: true);
        _follow = CampusSocialRules.ReadTable(
            read,
            "jg2_01_00_09.lst",
            FollowRows,
            1,
            skipIndex: true);
    }

    internal static CampusConflictRules? Load(Func<string, string, byte[]?> read)
    {
        try
        {
            return new(
                read);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            string warningMessage = $"Could not load the original conflict and command tables. {error.Message}";
            Godot.GD.PushWarning(warningMessage);

            return null;
        }
    }

    internal int Score(
        int action,
        Actor initiator,
        Actor recipient,
        CampusSocialRelation relation,
        CampusActionRecord prior,
        int? initiatorDestination,
        bool recipientHasPendingMeeting,
        bool destinationUnoccupied,
        bool wasForcedByInitiator,
        bool isHighestLove,
        bool recipientHasOtherLover,
        bool initiatorHasAnyLover,
        bool receivedReprimand,
        bool receivedHarmonyAdvice,
        bool witnessedFight,
        int? conversationRoom,
        int cycleDay,
        int roomOccupants,
        bool hasEncounterWitness,
        int ambienceRow = CommonAmbienceRow,
        CampusPeriod period = CampusPeriod.Home,
        DayOfWeek weekday = DayOfWeek.Monday,
        int? initiatorPartner = null)
    {
        if (!recipient.HasOpinion(initiator.Seat))
        {
            return 0;
        }

        bool isRequestAction = action is >= (int)CampusAction.RequestMassage and <= (int)CampusAction.LewdReward;
        var responseTable = isRequestAction ? _requests : action < (int)CampusAction.Caress ? _conflict : action < (int)CampusAction.FollowMe ? _affection : action == (int)CampusAction.FollowMe ? _follow : _directions;
        int actionColumn = isRequestAction ? action - (int)CampusAction.RequestMassage : action < (int)CampusAction.Caress ? action - (int)CampusAction.Insult : action < (int)CampusAction.FollowMe ? action - (int)CampusAction.Caress : action == (int)CampusAction.FollowMe ? 0 : action - (int)CampusAction.GoAway;
        int baseRow = relation.Levels[0] == 0 ? 0 : relation.Levels[1] == 0 ? 1 :
            relation.Levels[0] == 1 || relation.Levels[1] == 1 ? 2 : relation.Levels[2] != 2 ? 3 :
            relation.Levels[3] != 2 ? 4 : 5;
        float score = (int)Factor(baseRow) * Factor(ambienceRow);
        bool forceMood = CampusSocialRules.AdditionalFlag("everyone_in_mood");
        score *= Factor(MoodRows[forceMood ? 6 : recipient.Mood.Mode]);
        if (prior.Refusals > 0)
        {
            int refusalRow = 22 + (int)Math.Min(3, prior.Refusals);
            score *= Factor(refusalRow);
        }

        bool autonomous = !initiator.IsPlayer || CampusSocialRules.AdditionalFlag("pc_auto_mode");
        if (!autonomous && prior.Total >= 3)
        {
            score *= Factor(26);
        }

        bool grievance = recipient.Opinion(initiator.Seat, 6);
        bool lovesInitiator = relation.Levels[0] == 0;
        if (action < (int)CampusAction.Caress)
        {
            // 0x58A910 uses the recipient's grievance, relationship and trait flags in this order.
            bool exploitable = recipient.HasTrait(35);
            if (grievance && !exploitable)
            {
                int grievanceResponseRow = lovesInitiator ? 28 : 27;
                score *= Factor(grievanceResponseRow);
            }
            else if (!grievance && exploitable)
            {
                int exploitableResponseRow = lovesInitiator ? 32 : 31;
                score *= Factor(exploitableResponseRow);
            }
            else if (!grievance && (!lovesInitiator || recipient.Status.PairEncounterCount(initiator.Seat) == 0))
            {
                int noGrievanceHistoryRow = lovesInitiator ? 30 : 29;
                score *= Factor(noGrievanceHistoryRow);
            }

            int neutralRow = IsNeutral(relation) ? 33 : 34;
            score *= Factor(neutralRow);
            if (!recipient.HasTrait(31))
            {
                int conflictTraitRow = exploitable ? 36 : 35;
                score *= Factor(conflictTraitRow);
            }

            if (!recipient.HasTrait(26))
            {
                score *= Factor(37);
            }

            if (!recipient.HasTrait(18))
            {
                score *= Factor(38);
            }

            if (recipient.Seat == GameSession.TeacherSeat)
            {
                score *= Factor(39);
            }

            if (receivedHarmonyAdvice)
            {
                score *= Factor(40);
            }

            if (witnessedFight)
            {
                score *= Factor(41);
            }

            if (autonomous)
            {
                score *= Factor(42);
            }

            if (wasForcedByInitiator)
            {
                score *= Factor(43);
            }
        }
        else if (action < (int)CampusAction.FollowMe || isRequestAction)
        {
            // 0x58B860 reads the affection response family in the original table order.
            int virtue = recipient.Virtue;
            bool lover = recipient.HasLover(initiator.Seat);
            bool sameGender = initiator.Gender == recipient.Gender;
            if (grievance)
            {
                score *= Factor(27);
            }

            if (isRequestAction && (uint)initiator.Sociability <= 4)
            {
                int sociabilityRow = 28 + initiator.Sociability;
                score *= responseTable[sociabilityRow][actionColumn];
            }

            if (relation.Counts[0] == 0)
            {
                score *= Factor(28);
            }

            if (relation.Levels[0] == 2)
            {
                score *= Factor(29);
            }

            if (!lovesInitiator && recipient.Events(66).Any(
                entry =>
                    entry.Payload > 0 && entry.Matches(initiator.Seat, recipient.Seat)))
            {
                score *= Factor(30);
            }

            if (virtue <= 1)
            {
                int virtueResponseRow = 47 + virtue;
                score *= Factor(virtueResponseRow);
                if (relation.Dominates(3) || virtue == 1 && relation.Dominates(2))
                {
                    int dominanceRow = 31 + virtue;
                    score *= Factor(dominanceRow);
                }
            }
            if (virtue == 2 && IsNeutral(relation))
            {
                score *= Factor(33);
            }

            if (virtue == 3)
            {
                if (relation.Levels[0] == 2)
                {
                    score *= Factor(34);
                }

                if (!lovesInitiator)
                {
                    score *= Factor(35);
                }

                if (!lover || !lovesInitiator)
                {
                    score *= Factor(36);
                }
            }
            if (virtue == 4)
            {
                if (!lovesInitiator)
                {
                    score *= Factor(37);
                }

                if (!isHighestLove)
                {
                    score *= Factor(38);
                }

                if (!recipient.Events(4).Any(
                    entry =>
                    {
                        byte initiatorSeatByte = (byte)initiator.Seat;

                        return entry.Seats.Contains(initiatorSeatByte);
                    }))
                {
                    score *= Factor(39);
                }

                if (!isHighestLove)
                {
                    score *= Factor(40);
                }

                if (!lover)
                {
                    score *= Factor(40);
                }

                if (!initiator.Events(5).Any(
                    entry =>
                    {
                        byte recipientSeatByte = (byte)recipient.Seat;

                        return entry.Seats.Contains(recipientSeatByte);
                    }))
                {
                    score *= Factor(41);
                }
            }
            if (initiator.Events(49).Any(
                entry => entry.Class < 3 && entry.Matches(-1, recipient.Seat)))
            {
                score *= Factor(42);
            }

            if (recipient.Status.EncounterAgreement(1, initiator.Seat) is { } outgoing)
            {
                int outgoingAgreementRow = outgoing == 0 ? 43 : 44;
                score *= Factor(outgoingAgreementRow);
            }

            if (recipient.Status.EncounterAgreement(0, initiator.Seat) is { } incoming)
            {
                int incomingAgreementRow = incoming == 0 ? 45 : 46;
                score *= Factor(incomingAgreementRow);
            }

            if (virtue is >= 2 and <= 4 && recipient.DaysLovers(initiator.Seat) < (virtue == 4 ? 5 : virtue - 1) &&
                recipient.Status.PairEncounterCount(initiator.Seat) == 0)
            {
                int virtueResponseRow = 47 + virtue;
                score *= Factor(virtueResponseRow);
            }

            if (recipient.Seat == GameSession.TeacherSeat && virtue > 1)
            {
                score *= Factor(52);
            }

            if (roomOccupants >= 3 && virtue > 2)
            {
                score *= Factor(53);
            }

            if (virtue == 4 && conversationRoom is (int)CampusRoom.MainGate or (int)CampusRoom.BackStreet or (int)CampusRoom.GymnasiumFront or (int)CampusRoom.CampusRoute or (int)CampusRoom.Rooftop or (int)CampusRoom.CafeteriaFront or (int)CampusRoom.Courtyard or (int)CampusRoom.ThirdFloorWalkway or (int)CampusRoom.Pool or (int)CampusRoom.AthleticField or (int)CampusRoom.BallSportsFacility or (int)CampusRoom.MartialArtsHallBack or (int)CampusRoom.MartialArtsHallFront or (int)CampusRoom.Station)
            {
                score *= Factor(54);
            }

            int compatibility = recipient.CompatibilityWith(initiator.Seat);
            if (compatibility is >= MediumCompatibilityMinimum and <= MediumCompatibilityMaximum)
            {
                score *= Factor(55);
            }

            if (compatibility is >= HighCompatibilityMinimum and <= HighCompatibilityMaximum)
            {
                score *= Factor(56);
            }

            if (recipient.Gender != 0 && virtue > 2 && recipient.CycleRisk(cycleDay) == 2 && (!isRequestAction || !recipient.HasTrait(35)))
            {
                score *= Factor(57);
            }

            if (isRequestAction && recipient.HasTrait(14))
            {
                score *= responseTable[63][actionColumn];
            }

            if (recipientHasOtherLover && !lover && virtue > 2)
            {
                score *= Factor(58);
            }

            if (initiatorHasAnyLover && !lover && virtue == 4)
            {
                score *= Factor(59);
            }

            if (recipient.HasTrait(25) && !lover)
            {
                score *= Factor(60);
            }

            if (isRequestAction)
            {
                bool campusTime = weekday != DayOfWeek.Sunday && period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs &&
                    !(period == CampusPeriod.BeforeClass && weekday == DayOfWeek.Saturday && cycleDay % 14 == 0);
                if (campusTime)
                {
                    score *= responseTable[67][actionColumn];
                    if (recipient.HasTrait(14))
                    {
                        score *= responseTable[68][actionColumn];
                    }
                    if (recipient.HasTrait(21))
                    {
                        score *= responseTable[69][actionColumn];
                    }
                    if (recipient.Seat == GameSession.TeacherSeat)
                    {
                        score *= responseTable[70][actionColumn];
                    }
                    if (initiator.Seat == GameSession.TeacherSeat && autonomous)
                    {
                        score *= responseTable[71][actionColumn];
                    }
                }
                if (period == CampusPeriod.BeforeClass)
                {
                    score *= responseTable[72][actionColumn];
                }
            }

            if (lover)
            {
                score *= Factor(61);
            }

            if (recipient.Orientation != 2 && (recipient.Orientation == 0 || !sameGender) &&
                (recipient.Orientation == 4 || sameGender))
            {
                score *= Factor(62);
            }

            if (isRequestAction ? recipient.HasTrait(28) : receivedReprimand)
            {
                score *= Factor(63);
            }

            if (isRequestAction ? initiatorPartner is { } currentPartner && recipient.Status.PairEncounterCount(currentPartner) == 0 : hasEncounterWitness)
            {
                score *= Factor(64);
            }

            if (recipient.Orientation == 1 && sameGender)
            {
                score *= Factor(65);
            }

            if (recipient.Orientation == 3 && !sameGender)
            {
                score *= Factor(66);
            }

            if (!isRequestAction && recipient.HasTrait(12) && prior.Refusals > 0)
            {
                int repeatedRefusalRow = 66 + (int)Math.Min(3, prior.Refusals);
                score *= Factor(repeatedRefusalRow);
            }
        }
        else
        {
            if (grievance)
            {
                score *= Factor(27);
            }

            if ((uint)initiator.Sociability <= 4)
            {
                int initiatorSociabilityRow = 28 + initiator.Sociability;
                score *= Factor(initiatorSociabilityRow);
            }

            bool privateDestination = PrivateRoomFor(initiatorDestination, recipient.Gender);
            if (privateDestination && (uint)recipient.Virtue <= 4)
            {
                int privateDestinationVirtueRow = 33 + recipient.Virtue;
                score *= Factor(privateDestinationVirtueRow);
            }

            if (action == (int)CampusAction.FollowMe)
            {
                // 0x58C650 checks the opposite room restriction separately for mixed-gender pairs.
                int? destinationRoom = initiatorDestination;
                int oppositeGender = recipient.Gender ^ 1;
                bool oppositePrivate = PrivateRoomFor(destinationRoom, oppositeGender);
                if (oppositePrivate && recipient.Gender != initiator.Gender && (uint)recipient.Virtue <= 4)
                {
                    int oppositeDestinationVirtueRow = 38 + recipient.Virtue;
                    score *= Factor(oppositeDestinationVirtueRow);
                }

                if (oppositePrivate && recipient.HasLover(initiator.Seat) && destinationUnoccupied)
                {
                    score *= Factor(43);
                }

                if (autonomous)
                {
                    score *= Factor(44);
                }

                if (wasForcedByInitiator)
                {
                    score *= Factor(45);
                }
            }
            else
            {
                if (recipientHasPendingMeeting)
                {
                    score *= Factor(38);
                }

                if (autonomous)
                {
                    score *= Factor(39);
                }
            }
        }

        return score is >= MinimumRoundedScore and <= 1 ? 1 : (int)Math.Round(score, MidpointRounding.AwayFromZero);

        float Factor(int logicalResponseRow)
        {
            if (isRequestAction && logicalResponseRow >= 28)
            {
                logicalResponseRow += logicalResponseRow < 58 ? 5 : logicalResponseRow < 61 ? 6 : 12;
            }

            return responseTable[logicalResponseRow][actionColumn];
        }
    }

    // 0x543A10 selects the directed relationship row. 0x53C7A0 selects mood independently.
    internal static CampusConflictEffects Effects(
        int action,
        int response,
        bool repeatedRefusal,
        Actor initiator,
        Actor recipient,
        CampusSocialRelation towardInitiator,
        bool acceptedPreviously,
        int cycleDay,
        int roomOccupants,
        bool initiatorHasAnyLover,
        bool refusedThisPeriod)
    {
        if (response == (int)CampusResponse.Pardon)
        {
            return new(184, 189);
        }

        if (repeatedRefusal)
        {
            return new(185, 190);
        }

        bool accepted = response == (int)CampusResponse.Accepted;
        bool neutral = IsNeutral(towardInitiator);
        bool loves = towardInitiator.Levels[0] == 0;
        bool masochist = recipient.HasTrait(31);

        switch (action)
        {
            case (int)CampusAction.Insult:
                return accepted ? new(28, 28) : new(29, 29);
            case (int)CampusAction.Fight:
                return accepted ? new(-1, -1) : new(30, 30);
            case (int)CampusAction.AskToIgnore when !accepted:
                {
                    int moodRow = masochist ? 38 : 34;

                    return new(34, moodRow);
                }
            case (int)CampusAction.AskToIgnore when masochist:
                {
                    int relationshipRow = acceptedPreviously ? loves ? 36 : 37 : loves ? 34 : 35;
                    int moodRow = acceptedPreviously ? 37 : loves ? 35 : 36;

                    return new(relationshipRow, moodRow);
                }
            case (int)CampusAction.AskToIgnore:
                {
                    int relationshipRow = acceptedPreviously ? 33 : loves ? 31 : 32;
                    int moodRow = acceptedPreviously ? 33 : loves ? 31 : 32;

                    return new(relationshipRow, moodRow);
                }
            case (int)CampusAction.AskToShow:
                {
                    int relationshipRow = accepted ? (masochist ? 2 : 0) + (loves ? 39 : 40) : loves ? 44 : 43;
                    int moodRow = (masochist ? 4 : 0) + (accepted ? loves ? 39 : 40 : loves ? 42 : 41);

                    return new(relationshipRow, moodRow);
                }
            case (int)CampusAction.AskToWear when !accepted:
                {
                    int relationshipRow = loves ? 53 : 52;
                    int moodRow = (masochist ? 5 : 0) + (loves ? 51 : 50);

                    return new(relationshipRow, moodRow);
                }
            case (int)CampusAction.AskToWear when masochist:
                {
                    int relationshipRow = acceptedPreviously ? loves ? 50 : 51 : loves ? 48 : 49;
                    int moodRow = 5 + (acceptedPreviously ? 49 : loves ? 47 : 48);

                    return new(relationshipRow, moodRow);
                }
            case (int)CampusAction.AskToWear:
                {
                    int relationshipRow = acceptedPreviously ? 47 : loves ? 45 : 46;
                    int moodRow = acceptedPreviously ? 49 : loves ? 47 : 48;

                    return new(relationshipRow, moodRow);
                }
            case (int)CampusAction.ForceEncounter:
                {
                    int relationshipRow = accepted ? (masochist ? 2 : 0) + (loves ? 54 : 55) : loves ? 59 : 58;
                    int moodRow = (masochist ? 4 : 0) + (accepted ? loves ? 57 : 58 : loves ? 60 : 59);

                    return new(relationshipRow, moodRow);
                }
            case (int)CampusAction.Caress:
                return accepted ? new(88, 93) : neutral ? new(86, 91) : new(87, 92);
            case (int)CampusAction.Hug:
                return accepted ? loves ? new(92, 97) : new(91, 96) : neutral ? new(89, 94) : new(90, 95);
            case (int)CampusAction.Kiss when !accepted:
                return neutral ? new(93, 98) : new(94, 99);
            case (int)CampusAction.Kiss when towardInitiator.Counts[0] < towardInitiator.Counts[1]:
                return recipient.Mood.Mode == 6 || CampusSocialRules.AdditionalFlag("everyone_in_mood") ? new(97, 102) : new(95, 100);
            case (int)CampusAction.Kiss:
                return recipient.Events(4).Any() ? new(98, 103) : new(96, 101);
            case (int)CampusAction.Touch:
                return accepted ? new(101, 106) : neutral ? new(99, 104) : new(100, 105);
            case (int)CampusAction.InviteToEncounter:
                return EncounterEffects(
                    accepted,
                    initiator,
                    recipient,
                    neutral,
                    cycleDay,
                    roomOccupants,
                    initiatorHasAnyLover,
                    refusedThisPeriod);
            case (int)CampusAction.FollowMe:
                return accepted ? new(128, 133) : neutral ? new(129, 134) : new(130, 135);
            case (int)CampusAction.GoAway:
                return accepted ? new(132, 137) : new(133, 138);
            case (int)CampusAction.MeetLater:
                return accepted ? new(134, 139) : neutral ? new(135, 140) : new(136, 141);
            case (int)CampusAction.RequestMassage:
                return accepted ? new(-1, -1) : neutral ? new(138, 143) : new(139, 144);
            case (int)CampusAction.RequestKiss:
                return accepted ? loves ? new(141, 146) : new(140, 145) : neutral ? new(142, 147) : new(143, 148);
            case (int)CampusAction.RequestHug:
                return accepted ? loves ? new(145, 150) : new(144, 149) : neutral ? new(146, 151) : new(147, 152);
            case (int)CampusAction.SkipClass:
            case (int)CampusAction.SkipClassWithEncounter:
            case (int)CampusAction.SkipClassSurpriseEncounter:
                return accepted ? new(148, 153) : neutral ? new(149, 154) : new(150, 155);
            case (int)CampusAction.ShowUnderwear:
                return accepted ? loves ? new(152, 157) : new(151, 156) : neutral ? new(153, 158) : new(154, 159);
            case (int)CampusAction.AskAboutExperience:
                return accepted ? new(recipient.HasEncounterExperience ? 155 : 156, 160) : new(157, neutral || recipient.HasEncounterExperience ? 162 : 161);
            case (int)CampusAction.ExchangeItems:
                return accepted ? ExchangeEffects(recipient, initiator, towardInitiator) : neutral ? new(161, 166) : new(162, 167);
            case (int)CampusAction.LewdPromise:
                return accepted ? loves ? new(166, 171) : new(165, 170) : neutral ? new(167, 172) : new(168, 173);
            case (int)CampusAction.LewdReward:
                return accepted ? new(-1, -1) : neutral ? new(169, 174) : new(170, 175);
            case (int)CampusAction.GustOfWind:
                return accepted ? new(163, 168) : new(164, 169);
            default:
                return new(-1, -1);
        }
    }

    internal static CreatorItem ExchangeCategory(Actor owner, Actor other, CampusSocialRelation relation)
    {
        if (relation.Counts[0] <= relation.Counts[1])
        {
            return CreatorItem.Friend;
        }

        return owner.HasLover(other.Seat) && (owner.Mood.Mode == 6 || CampusSocialRules.AdditionalFlag("everyone_in_mood")) ? CreatorItem.Sexual : CreatorItem.Lover;
    }

    private static CampusConflictEffects ExchangeEffects(Actor owner, Actor other, CampusSocialRelation relation)
    {
        return ExchangeCategory(owner, other, relation) switch
        {
            CreatorItem.Lover => new(159, 164),
            CreatorItem.Friend => new(158, 163),
            CreatorItem.Sexual => new(160, 165),
            _ => throw new InvalidOperationException()
        };
    }

    // 0x543A10 and 0x53C7A0 select parallel rows for the invitation result.
    private static CampusConflictEffects EncounterEffects(
        bool accepted,
        Actor initiator,
        Actor recipient,
        bool neutral,
        int cycleDay,
        int roomOccupants,
        bool initiatorHasAnyLover,
        bool refusedThisPeriod)
    {
        int initiatorSeat = initiator.Seat;
        int risk = recipient.Gender == 0 ? 0 : recipient.CycleRisk(cycleDay);
        bool sameGender = initiator.Gender == recipient.Gender;
        bool inexperienced = !recipient.HasEncounterExperience;
        if (accepted)
        {
            int acceptedBaseRow = AcceptedRow();

            int acceptedRelationshipRow = initiator.Status.PairEncounterFlag(recipient.Seat) ? 102 : acceptedBaseRow;
            int acceptedMoodRow = recipient.Status.PairEncounterFlag(initiatorSeat) ? 107 : acceptedBaseRow + 5;

            return new(acceptedRelationshipRow, acceptedMoodRow);
        }

        int teacherSeat = GameSession.TeacherSeat;
        if (initiator.Seat == teacherSeat)
        {
            return new(116, 121);
        }

        if (recipient.Seat == teacherSeat)
        {
            return new(115, 120);
        }

        if (neutral)
        {
            return new(127, 132);
        }

        if (inexperienced && recipient.Virtue > 2)
        {
            return new(117, 122);
        }

        if (recipient.Status.PairEncounterCount(initiatorSeat) == 0)
        {
            if (sameGender && recipient.Orientation < 2)
            {
                return new(118, 123);
            }

            if (!sameGender && recipient.Orientation > 2)
            {
                return new(119, 124);
            }

            int moodOffset = recipient.Mood.Mode == 1 ? 0 : 1;

            int firstEncounterRelationshipRow = 120 + moodOffset;
            int firstEncounterMoodRow = 125 + moodOffset;

            return new(firstEncounterRelationshipRow, firstEncounterMoodRow);
        }
        if (risk == 2)
        {
            return recipient.Virtue > 2 ? new(122, 127) : new(123, 128);
        }

        if (recipient.Status.PairContactCount(initiatorSeat) < 2)
        {
            int contactMoodRow = roomOccupants >= 3 ? 130 : 131;

            return new(126, contactMoodRow);
        }

        return new(124, 129);

        int AcceptedRow()
        {
            if (inexperienced)
            {
                return 103;
            }

            if (recipient.Status.EncounterAgreement(0, initiatorSeat) is not null ||
                recipient.Status.EncounterAgreement(1, initiatorSeat) is not null)
            {
                return 104;
            }

            if (recipient.Virtue >= 2 && risk == 2)
            {
                return 105;
            }

            if (recipient.Virtue < 2 && risk == 1)
            {
                return 106;
            }

            if (recipient.Virtue >= 2 && risk == 1)
            {
                return 107;
            }

            if (recipient.Virtue < 2 && risk == 2)
            {
                return 108;
            }

            if (recipient.HasLover(initiatorSeat))
            {
                if (recipient.Mood.Mode == 6 || CampusSocialRules.AdditionalFlag("everyone_in_mood"))
                {
                    return 109;
                }

                return recipient.PrefersEncounterType ? 110 : 111;
            }

            return refusedThisPeriod ? 112 : initiatorHasAnyLover ? 113 : 114;
        }
    }

    private static bool IsNeutral(CampusSocialRelation relation)
    {
        return relation.Levels[0] == 2 && relation.Levels[1] == 2;
    }

    internal static bool InitiatorWinsFight(Actor initiator, Actor recipient, Func<int> draw)
    {
        // 0x5881C0 gives three points for a winning fighting style, then compares Strength grades.
        int firstStyle = FightStyle(initiator);
        int secondStyle = FightStyle(recipient);
        int difference = initiator.Grades[1] - recipient.Grades[1];
        if ((firstStyle + CounterStyleOffset) % FightStyleCount == secondStyle)
        {
            difference += FightStyleAdvantage;
        }

        if ((secondStyle + CounterStyleOffset) % FightStyleCount == firstStyle)
        {
            difference -= FightStyleAdvantage;
        }

        return difference == 0 ? draw() % 2 == 0 : difference > 0;
    }

    internal static int FightStyle(Actor actor)
    {
        int style = NativeFightStyle(actor);

        return style < FightStyleCount ? style : 0;
    }

    internal static int NativeFightStyle(Actor actor)
    {
        int styleCardIndex = RosterCard.PreviewLength(actor.Card) + FightStyleCardOffset;

        return actor.Card[styleCardIndex];
    }

    internal static void SetFightStyle(Actor actor, int style)
    {
        byte[] card = (byte[])actor.Card.Clone();
        card[RosterCard.PreviewLength(card) + FightStyleCardOffset] = unchecked((byte)(style % FightStyleCount));
        actor.Card = card;
        actor.AauCardChanged = true;
    }

    // The original applies different private-room modifiers by recipient gender (0x445220).
    private static bool PrivateRoomFor(int? room, int gender)
    {
        return room is { } roomId && CampusIntrusionReactionRules.WrongGenderRoom(roomId, gender);
    }
}
