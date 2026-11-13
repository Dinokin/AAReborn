using Actor = CampusSocialState.Actor;

internal sealed class CampusConflictRules
{
    private static readonly int[] MoodRows = [14, 15, 16, 18, 17, 19, 20, 21, 22];
    private readonly float[][] _conflict;
    private readonly float[][] _affection;
    private readonly float[][] _directions;
    private readonly float[][] _follow;

    private CampusConflictRules(Func<string, string, byte[]?> read)
    {
        _conflict = CampusSocialRules.ReadTable(
            read,
            "jg2_01_00_05.lst",
            44,
            6,
            skipIndex: true);
        _affection = CampusSocialRules.ReadTable(
            read,
            "jg2_01_00_07.lst",
            70,
            5,
            skipIndex: true);
        _directions = CampusSocialRules.ReadTable(
            read,
            "jg2_01_00_08.lst",
            40,
            2,
            skipIndex: true);
        _follow = CampusSocialRules.ReadTable(
            read,
            "jg2_01_00_09.lst",
            46,
            1,
            skipIndex: true);
    }

    internal static CampusConflictRules? Load(Func<string, string, byte[]?> read)
    {
        try
        {
            return new(read);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            Godot.GD.PushWarning($"Could not load the original conflict and command tables. {error.Message}");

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
        bool hasEncounterWitness)
    {
        if (!recipient.HasOpinion(initiator.Seat))
        {
            return 0;
        }

        var table = action < 44 ? _conflict : action < 49 ? _affection : action == 49 ? _follow : _directions;
        int column = action < 44 ? action - 33 : action < 49 ? action - 44 : action == 49 ? 0 : action - 50;
        int baseRow = relation.Levels[0] == 0 ? 0 : relation.Levels[1] == 0 ? 1 :
            relation.Levels[0] == 1 || relation.Levels[1] == 1 ? 2 : relation.Levels[2] != 2 ? 3 :
            relation.Levels[3] != 2 ? 4 : 5;
        float score = (int)Factor(baseRow) * Factor(13);
        bool forceMood = CampusSocialRules.AdditionalFlag("everyone_in_mood");
        score *= Factor(MoodRows[forceMood ? 6 : recipient.Mood.Mode]);
        if (prior.Refusals > 0)
        {
            score *= Factor(22 + (int)Math.Min(3, prior.Refusals));
        }

        bool autonomous = !initiator.IsPlayer || CampusSocialRules.AdditionalFlag("pc_auto_mode");
        if (!autonomous && prior.Total >= 3)
        {
            score *= Factor(26);
        }

        bool grievance = recipient.Opinion(initiator.Seat, 6);
        bool lovesInitiator = relation.Levels[0] == 0;
        if (action < 44)
        {
            // 0x58A910 uses the recipient's grievance, relationship and trait flags in this order.
            bool exploitable = recipient.HasTrait(35);
            if (grievance && !exploitable)
            {
                score *= Factor(lovesInitiator ? 28 : 27);
            }
            else if (!grievance && exploitable)
            {
                score *= Factor(lovesInitiator ? 32 : 31);
            }
            else if (!grievance && (!lovesInitiator || recipient.Status.PairEncounterCount(initiator.Seat) == 0))
            {
                score *= Factor(lovesInitiator ? 30 : 29);
            }

            score *= Factor(IsNeutral(relation) ? 33 : 34);
            if (!recipient.HasTrait(31))
            {
                score *= Factor(exploitable ? 36 : 35);
            }

            if (!recipient.HasTrait(26))
            {
                score *= Factor(37);
            }

            if (!recipient.HasTrait(18))
            {
                score *= Factor(38);
            }

            if (recipient.Seat == ClassSaves.SeatCount - 1)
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
        else if (action < 49)
        {
            // 0x58B860 reads the affection response family in the original table order.
            int virtue = recipient.Virtue;
            bool lover = recipient.HasLover(initiator.Seat);
            bool sameGender = initiator.Gender == recipient.Gender;
            if (grievance)
            {
                score *= Factor(27);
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
                    entry.Value > 0 && entry.Matches(initiator.Seat, recipient.Seat)))
            {
                score *= Factor(30);
            }

            if (virtue <= 1)
            {
                score *= Factor(47 + virtue);
                if (relation.Dominates(3) || virtue == 1 && relation.Dominates(2))
                {
                    score *= Factor(31 + virtue);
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
                    entry => entry.Seats.Contains((byte)initiator.Seat)))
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
                    entry => entry.Seats.Contains((byte)recipient.Seat)))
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
                score *= Factor(outgoing == 0 ? 43 : 44);
            }

            if (recipient.Status.EncounterAgreement(0, initiator.Seat) is { } incoming)
            {
                score *= Factor(incoming == 0 ? 45 : 46);
            }

            if (virtue is >= 2 and <= 4 && recipient.DaysLovers(initiator.Seat) < (virtue == 4 ? 5 : virtue - 1) &&
                recipient.Status.PairEncounterCount(initiator.Seat) == 0)
            {
                score *= Factor(47 + virtue);
            }

            if (recipient.Seat == ClassSaves.SeatCount - 1 && virtue > 1)
            {
                score *= Factor(52);
            }

            if (roomOccupants >= 3 && virtue > 2)
            {
                score *= Factor(53);
            }

            if (virtue == 4 && conversationRoom is 0 or 1 or 2 or 3 or 22 or 24 or 25 or 27 or 28 or 29 or 30 or 36 or 37 or 39)
            {
                score *= Factor(54);
            }

            int compatibility = recipient.CompatibilityWith(initiator.Seat);
            if (compatibility is >= 400 and <= 699)
            {
                score *= Factor(55);
            }

            if (compatibility is >= 700 and <= 999)
            {
                score *= Factor(56);
            }

            if (recipient.Gender != 0 && virtue > 2 && recipient.CycleRisk(cycleDay) == 2)
            {
                score *= Factor(57);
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

            if (lover)
            {
                score *= Factor(61);
            }

            if (recipient.Orientation != 2 && (recipient.Orientation == 0 || !sameGender) &&
                (recipient.Orientation == 4 || sameGender))
            {
                score *= Factor(62);
            }

            if (receivedReprimand)
            {
                score *= Factor(63);
            }

            if (hasEncounterWitness)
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

            if (recipient.HasTrait(12) && prior.Refusals > 0)
            {
                score *= Factor(66 + (int)Math.Min(3, prior.Refusals));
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
                score *= Factor(28 + initiator.Sociability);
            }

            bool privateDestination = PrivateRoomFor(initiatorDestination, recipient.Gender);
            if (privateDestination && (uint)recipient.Virtue <= 4)
            {
                score *= Factor(33 + recipient.Virtue);
            }

            if (action == 49)
            {
                // 0x58C650 checks the opposite room restriction separately for mixed-gender pairs.
                bool oppositePrivate = PrivateRoomFor(initiatorDestination, recipient.Gender ^ 1);
                if (oppositePrivate && recipient.Gender != initiator.Gender && (uint)recipient.Virtue <= 4)
                {
                    score *= Factor(38 + recipient.Virtue);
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

        return score is >= 0.01f and <= 1 ? 1 : (int)Math.Round(score, MidpointRounding.AwayFromZero);

        float Factor(int row)
        {
            return table[row][column];
        }
    }

    // 0x543A10 selects the directed relationship row. 0x53C7A0 selects mood independently.
    internal static (int Relationship, int Mood) Effects(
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
        if (response == 2)
        {
            return (184, 189);
        }

        if (repeatedRefusal)
        {
            return (185, 190);
        }

        bool accepted = response == 1;
        bool neutral = IsNeutral(towardInitiator);
        bool loves = towardInitiator.Levels[0] == 0;
        bool masochist = recipient.HasTrait(31);

        return action switch
        {
            33 => accepted ? (28, 28) : (29, 29),
            34 => accepted ? (-1, -1) : (30, 30),
            35 when !accepted => (34, masochist ? 38 : 34),
            35 when masochist => (acceptedPreviously ? loves ? 36 : 37 : loves ? 34 : 35,
                acceptedPreviously ? 37 : loves ? 35 : 36),
            35 => (acceptedPreviously ? 33 : loves ? 31 : 32, acceptedPreviously ? 33 : loves ? 31 : 32),
            36 => (accepted ? (masochist ? 2 : 0) + (loves ? 39 : 40) : loves ? 44 : 43,
                (masochist ? 4 : 0) + (accepted ? loves ? 39 : 40 : loves ? 42 : 41)),
            37 when !accepted => (loves ? 53 : 52, (masochist ? 5 : 0) + (loves ? 51 : 50)),
            37 when masochist => (acceptedPreviously ? loves ? 50 : 51 : loves ? 48 : 49,
                5 + (acceptedPreviously ? 49 : loves ? 47 : 48)),
            37 => (acceptedPreviously ? 47 : loves ? 45 : 46, acceptedPreviously ? 49 : loves ? 47 : 48),
            38 => (accepted ? (masochist ? 2 : 0) + (loves ? 54 : 55) : loves ? 59 : 58,
                (masochist ? 4 : 0) + (accepted ? loves ? 57 : 58 : loves ? 60 : 59)),
            44 => accepted ? (88, 93) : neutral ? (86, 91) : (87, 92),
            45 => accepted ? loves ? (92, 97) : (91, 96) : neutral ? (89, 94) : (90, 95),
            46 when !accepted => neutral ? (93, 98) : (94, 99),
            46 when towardInitiator.Counts[0] < towardInitiator.Counts[1] =>
                recipient.Mood.Mode == 6 || CampusSocialRules.AdditionalFlag("everyone_in_mood") ? (97, 102) : (95, 100),
            46 => recipient.Events(4).Any() ? (98, 103) : (96, 101),
            47 => accepted ? (101, 106) : neutral ? (99, 104) : (100, 105),
            48 => EncounterEffects(
                accepted,
                initiator,
                recipient,
                neutral,
                cycleDay,
                roomOccupants,
                initiatorHasAnyLover,
                refusedThisPeriod),
            49 => accepted ? (128, 133) : neutral ? (129, 134) : (130, 135),
            50 => accepted ? (132, 137) : (133, 138),
            51 => accepted ? (134, 139) : neutral ? (135, 140) : (136, 141),
            _ => (-1, -1),
        };
    }

    // 0x543A10 and 0x53C7A0 select parallel rows for the invitation result.
    private static (int Relationship, int Mood) EncounterEffects(
        bool accepted,
        Actor initiator,
        Actor recipient,
        bool neutral,
        int cycleDay,
        int roomOccupants,
        bool initiatorHasAnyLover,
        bool refusedThisPeriod)
    {
        int seat = initiator.Seat;
        int risk = recipient.Gender == 0 ? 0 : recipient.CycleRisk(cycleDay);
        bool sameGender = initiator.Gender == recipient.Gender;
        bool inexperienced = !recipient.HasEncounterExperience;
        if (accepted)
        {
            int row = AcceptedRow();

            return (initiator.Status.PairEncounterFlag(recipient.Seat) ? 102 : row,
                recipient.Status.PairEncounterFlag(seat) ? 107 : row + 5);
        }

        int specialSeat = ClassSaves.SeatCount - 1;
        if (initiator.Seat == specialSeat)
        {
            return (116, 121);
        }

        if (recipient.Seat == specialSeat)
        {
            return (115, 120);
        }

        if (neutral)
        {
            return (127, 132);
        }

        if (inexperienced && recipient.Virtue > 2)
        {
            return (117, 122);
        }

        if (recipient.Status.PairEncounterCount(seat) == 0)
        {
            if (sameGender && recipient.Orientation < 2)
            {
                return (118, 123);
            }

            if (!sameGender && recipient.Orientation > 2)
            {
                return (119, 124);
            }

            int moodOffset = recipient.Mood.Mode == 1 ? 0 : 1;

            return (120 + moodOffset, 125 + moodOffset);
        }
        if (risk == 2)
        {
            return recipient.Virtue > 2 ? (122, 127) : (123, 128);
        }

        if (recipient.Status.PairContactCount(seat) < 2)
        {
            return (126, roomOccupants >= 3 ? 130 : 131);
        }

        return (124, 129);

        int AcceptedRow()
        {
            if (inexperienced)
            {
                return 103;
            }

            if (recipient.Status.EncounterAgreement(0, seat) is not null ||
                recipient.Status.EncounterAgreement(1, seat) is not null)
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

            if (recipient.HasLover(seat))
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
        if ((firstStyle + 2) % 3 == secondStyle)
        {
            difference += 3;
        }

        if ((secondStyle + 2) % 3 == firstStyle)
        {
            difference -= 3;
        }

        return difference == 0 ? draw() % 2 == 0 : difference > 0;
    }

    internal static int FightStyle(Actor actor)
    {
        int field = RosterCard.PreviewLength(actor.Card) + 0x69c;

        return actor.Card[field] is <= 2 ? actor.Card[field] : 0;
    }

    // The original applies different private-room modifiers by recipient gender (0x445220).
    private static bool PrivateRoomFor(int? room, int gender)
    {
        return gender == 1
        ? room is 4 or 6 or 20 or 45 or 47
        : room is 5 or 7 or 21 or 46 or 48;
    }
}
