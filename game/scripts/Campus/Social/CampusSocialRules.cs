using System.Globalization;
using System.Text;
using Actor = CampusSocialState.Actor;

internal sealed partial class CampusSocialRules
{
    private const string Pack = "jg2p00_00_00";
    private const int MoodAxisCount = 9;
    private const int RelationshipMoodThreshold = 30;
    private const int LoveThresholdMoodRow = 13;
    private const int LikeThresholdMoodRow = 14;
    private const int HateThresholdMoodRow = 15;
    private static readonly int[] MoodRows = [14, 15, 16, 18, 17, 19, 20, 21, 22];
    private static readonly int[] MoodTraits = [9, 10, 11, 18, 12, 17, 13, 14, 15];
    private static readonly int[] MoodTraitRows = [10, 11, 12, 19, 13, 18, 14, 15, 16];
    private static readonly int[] TrainingMoodWeights = [35, 20, 25, 10, 5, 0, 15, 40, 30];
    private static readonly int[] TrainingGain = [-4, 2, 4, 6];
    private static readonly int[] MixedClubGain = [-1, 0, 1, 2];

    private readonly float[][] _reassurance;
    private readonly float[][] _suggestions;
    private readonly float[][] _about;
    private readonly float[][] _talk;
    private readonly float[][] _invitations;
    private readonly float[][] _deaf;
    private readonly float[][] _relationship;
    private readonly float[][] _aboutInitiatorRelationship;
    private readonly float[][] _aboutRecipientRelationship;
    private readonly float[][] _mood;
    private readonly float[][] _aboutInitiatorMood;
    private readonly float[][] _aboutRecipientMood;
    private readonly float[][] _specialMood;
    private readonly float[][] _trainingMood;
    private readonly float[][] _traits;

    private CampusSocialRules(Func<string, string, byte[]?> read)
    {
        _reassurance = ReadTable(
            read,
            "jg2_01_00_00.lst",
            40,
            5,
            skipIndex: true);
        _suggestions = ReadTable(
            read,
            "jg2_01_00_01.lst",
            41,
            5,
            skipIndex: true);
        _about = ReadTable(
            read,
            "jg2_01_00_02.lst",
            37,
            5,
            skipIndex: true);
        _talk = ReadTable(
            read,
            "jg2_01_00_03.lst",
            44,
            5,
            skipIndex: true);
        _invitations = ReadTable(
            read,
            "jg2_01_00_04.lst",
            87,
            13,
            skipIndex: true);
        _deaf = ReadTable(
            read,
            "jg2_01_00_13.lst",
            66,
            1,
            skipIndex: true);
        _relationship = ReadTable(
            read,
            "jg2_01_02_00.lst",
            186,
            8);
        _aboutInitiatorRelationship = ReadTable(
            read,
            "jg2_01_02_02.lst",
            139,
            8);
        _aboutRecipientRelationship = ReadTable(
            read,
            "jg2_01_02_01.lst",
            139,
            8);
        _mood = ReadTable(
            read,
            "jg2_01_01_00.lst",
            191,
            18);
        _aboutInitiatorMood = ReadTable(
            read,
            "jg2_01_01_02.lst",
            134,
            9);
        _aboutRecipientMood = ReadTable(
            read,
            "jg2_01_01_01.lst",
            134,
            9);
        _specialMood = ReadTable(
            read,
            "jg2_01_01_06.lst",
            27,
            9);
        _trainingMood = ReadTable(
            read,
            "jg2_01_01_03.lst",
            62,
            9);
        _traits = ReadTable(
            read,
            "jg2_00_00_04.lst",
            40,
            2);
    }

    internal static bool Supports(int action)
    {
        return action is >= 0 and <= 31;
    }

    internal static CampusSocialRules? Load(Func<string, string, byte[]?> read)
    {
        try
        {
            return new(read);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            Godot.GD.PushWarning($"Could not load the original campus social tables. {error.Message}");

            return null;
        }
    }

    internal int Score(
        int action,
        Actor initiator,
        Actor recipient,
        CampusSocialRelation relation,
        int refusals,
        int initiatorRank,
        Func<int, bool> acceptedTalk,
        int pendingInvitationRow,
        bool hadLunch,
        bool hadBreak,
        int? aboutSeat,
        CampusSocialRelation? aboutRelation,
        CampusPeriod period = CampusPeriod.Home,
        DayOfWeek weekday = DayOfWeek.Monday,
        int cycleDay = 1,
        int priorAttempts = 0,
        int recipientOutfit = 0,
        bool recipientOutfitReady = true,
        bool highestLove = false)
    {
        // Response families 589290, 589500 and 589A70 share the same first 27 rows.
        var table = action <= 4 ? _reassurance : action <= 9 ? _suggestions : action <= 14 ? _about :
            action <= 19 ? _talk : _invitations;
        int column = action <= 4 ? action : action <= 9 ? action - 5 : action <= 14 ? action - 10 :
            action <= 19 ? action - 15 : action - 20;
        int baseRow = relation.Levels[0] == 0 ? 0 : relation.Levels[1] == 0 ? 1 :
            relation.Levels[0] == 1 || relation.Levels[1] == 1 ? 2 : relation.Levels[2] != 2 ? 3 :
            relation.Levels[3] != 2 ? 4 : 5;
        // Absent world state selects row13; the base table value is integer-valued.
        float common = (int)Factor(baseRow) * Factor(13);
        bool forceMood = AdditionalFlag("everyone_in_mood");
        common *= Factor(MoodRows[forceMood ? 6 : recipient.Mood.Mode]);
        if (refusals > 0)
        {
            common *= Factor(22 + Math.Min(3, refusals));
        }

        bool autoPc = AdditionalFlag("pc_auto_mode");
        // 5891D0 is shared by every ordinary response family: its fourth-attempt row
        // depends on total attempts (including accepted/ignored), only for the manual PC.
        if (priorAttempts >= 3 && initiator.IsPlayer && !autoPc)
        {
            common *= Factor(26);
        }

        bool opinion = recipient.Opinion(initiator.Seat, 6);
        float score = common;
        if (opinion)
        {
            score *= Factor(27);
        }

        if (action <= 4)
        {
            score *= Factor(MoodRows[forceMood ? 6 : initiator.Mood.Mode] + 14);
            if (recipient.HasTrait(0))
            {
                score *= Factor(37);
            }

            if (!initiator.IsPlayer || autoPc)
            {
                score *= Factor(38);
            }

            if (!opinion && recipient.HasOpinion(initiator.Seat) && !recipient.HasEvent(
                22,
                null,
                null,
                initiator.Seat))
            {
                score *= Factor(39);
            }
        }
        else if (action <= 9)
        {
            if ((uint)recipient.Virtue <= 4)
            {
                score *= Factor(28 + recipient.Virtue);
            }

            if (initiator.Seat == 24)
            {
                score *= Factor(33);
            }

            if (initiatorRank > 3)
            {
                score *= Factor(34);
            }

            if (initiator.HasTrait(21))
            {
                score *= Factor(35);
            }

            if (initiator.Club != recipient.Club)
            {
                score *= Factor(38);
            }
            else if (recipient.Values[2] < initiator.Values[2])
            {
                score *= Factor(36);
            }
            else if (recipient.Values[2] > initiator.Values[2])
            {
                score *= Factor(37);
            }

            if (recipient.Values[0] < initiator.Values[0])
            {
                score *= Factor(39);
            }

            if (recipient.Values[1] < initiator.Values[1])
            {
                score *= Factor(40);
            }
        }
        else if (action <= 14)
        {
            // 589760 checks the respondent's history and their directional relationship to the subject.
            if ((uint)recipient.Sociability <= 4)
            {
                score *= Factor(28 + recipient.Sociability);
            }

            if (aboutSeat is { } subject)
            {
                if (recipient.HasEvent(
                    59,
                    null,
                    null,
                    -1,
                    recipient.Seat,
                    subject))
                {
                    score *= Factor(33);
                }

                if (recipient.HasEvent(
                    60,
                    null,
                    null,
                    -1,
                    recipient.Seat,
                    subject))
                {
                    score *= Factor(34);
                }

                if (aboutRelation is not null)
                {
                    if (aboutRelation.Dominates(0) || aboutRelation.Dominates(1))
                    {
                        score *= Factor(35);
                    }

                    if (aboutRelation.Levels[3] != 2)
                    {
                        score *= Factor(36);
                    }
                }
            }
        }
        else if (action <= 19)
        {
            if ((uint)recipient.Sociability <= 4)
            {
                score *= Factor(28 + recipient.Sociability);
            }

            if (recipient.HasTrait(22))
            {
                score *= Factor(33);
            }

            if (recipient.HasTrait(23))
            {
                score *= Factor(34);
            }

            if (recipient.HasTrait(24))
            {
                score *= Factor(35);
            }

            if (recipient.HasTrait(14))
            {
                score *= Factor(36);
            }

            if (recipient.HasTrait(13))
            {
                score *= Factor(37);
            }

            for (int talk = 15; talk <= 18; talk++)
            {
                if (acceptedTalk(talk))
                {
                    score *= Factor(38 + talk - 15);
                }
            }

            score = acceptedTalk(19) ? score * Factor(42) : score;
            if (recipient.HasEvent(
                62,
                1,
                null,
                -1,
                recipient.Seat,
                initiator.Seat))
            {
                score *= Factor(43);
            }
        }
        else
        {
            // 589DD0 applies calendar and outfit factors around the common invitation multipliers.
            if ((uint)recipient.Sociability <= 4)
            {
                score *= Factor(28 + recipient.Sociability);
            }

            bool campusTime = weekday != DayOfWeek.Sunday &&
                period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs &&
                !(period == CampusPeriod.BeforeClass && weekday == DayOfWeek.Saturday && cycleDay % 14 == 0);
            if (campusTime)
            {
                score *= Factor(33);
                if (recipient.HasTrait(14))
                {
                    score *= Factor(34);
                }

                if (recipient.HasTrait(21))
                {
                    score *= Factor(35);
                }

                if (recipient.Seat == 24)
                {
                    score *= Factor(36);
                }

                if (initiator.Seat == 24 && (!initiator.IsPlayer || autoPc))
                {
                    score *= Factor(37);
                }
            }
            if (pendingInvitationRow >= 0)
            {
                score *= Factor(pendingInvitationRow);
            }

            if (initiator.Seat == 24)
            {
                score *= Factor(40);
                if (initiator.Club == recipient.Club)
                {
                    score *= Factor(41);
                }
            }
            if (recipient.Values[0] < initiator.Values[0])
            {
                score *= Factor(42);
            }

            if (recipient.Values[1] < initiator.Values[1])
            {
                score *= Factor(43);
            }

            if (initiator.Club != recipient.Club)
            {
                score *= Factor(45);
            }
            else if (recipient.Values[2] < initiator.Values[2])
            {
                score *= Factor(44);
            }

            if (!recipientOutfitReady)
            {
                score *= Factor(46);
            }

            if (recipient.HasTrait(23))
            {
                score *= Factor(47);
            }
            else if (hadLunch)
            {
                score *= Factor(48);
            }

            if (recipient.HasTrait(22))
            {
                score *= Factor(49);
            }

            if (hadBreak)
            {
                score *= Factor(50);
            }

            if (relation.Counts[0] == 0)
            {
                score *= Factor(51);
            }

            score = action == 31 ? HomeStudyScore(
                score,
                initiator,
                recipient,
                relation,
                highestLove,
                Factor) : score;
            if (recipient.Seat == 24 && recipient.Virtue > 2)
            {
                score *= Factor(70);
            }

            if (action == 31)
            {
                int compatibility = recipient.CompatibilityWith(initiator.Seat);
                if (compatibility is >= 400 and < 700)
                {
                    score *= Factor(71);
                }

                if (compatibility is >= 700 and < 1000)
                {
                    score *= Factor(72);
                }

                if (recipient.Virtue > 2 && recipient.Gender == 1 && recipient.CycleRisk(cycleDay) == 2)
                {
                    score *= Factor(73);
                }
            }
            if (period == CampusPeriod.BeforeClass)
            {
                score *= Factor(74);
            }

            if (recipientOutfit == 0)
            {
                score *= Factor(75);
            }

            if (campusTime && recipient.HasTrait(30))
            {
                score *= Factor(76);
            }

            if (action == 31 && !recipient.HasLover(initiator.Seat))
            {
                if (recipient.Virtue > 2 && Enumerable.Range(0, ClassSaves.SeatCount).Any(recipient.HasLover))
                {
                    score *= Factor(77);
                }

                if (recipient.Virtue == 4 && Enumerable.Range(0, ClassSaves.SeatCount).Any(initiator.HasLover))
                {
                    score *= Factor(78);
                }
            }
            if (recipient.HasTrait(25) && !recipient.HasLover(initiator.Seat))
            {
                score *= Factor(79);
            }

            if (recipientOutfit != 0)
            {
                score *= Factor(80);
            }

            if (recipient.HasLover(initiator.Seat))
            {
                score *= Factor(81);
            }

            if (action == 31)
            {
                bool sameGender = initiator.Gender == recipient.Gender;
                if (recipient.Orientation == (sameGender ? 0 : 4))
                {
                    score *= Factor(82);
                }

                if (sameGender && recipient.Orientation == 1)
                {
                    score *= Factor(84);
                }

                if (!sameGender && recipient.Orientation == 3)
                {
                    score *= Factor(85);
                }
            }
            if (campusTime && recipient.IsPlayer && autoPc)
            {
                score *= Factor(86);
            }
        }

        return CampusAiMath.RoundWeight(score);

        float Factor(int row)
        {
            return table[row][column];
        }
    }

    private static float HomeStudyScore(
        float score,
        Actor initiator,
        Actor recipient,
        CampusSocialRelation relation,
        bool highestLove,
        Func<int, float> factor)
    {
        // 589DD0 uses recipient status, then the initiator's matching conversation history.
        int seat = initiator.Seat;
        bool loves = relation.Levels[0] == 0;
        if (!loves && recipient.Events(66).Any(
            entry => entry.Value > 0 && entry.Matches(seat, recipient.Seat)))
        {
            score *= factor(53);
        }

        int virtue = recipient.Virtue;
        if (virtue == 0)
        {
            score *= factor(65);
        }

        if (virtue is >= 2 and <= 4 && recipient.DaysLovers(seat) < (virtue == 4 ? 5 : virtue - 1) &&
            recipient.Status.PairEncounterCount(seat) == 0)
        {
            score *= factor(65 + virtue);
        }

        int virtueGate = virtue switch
        {
            0 when relation.Dominates(3) => 54,
            1 when relation.Dominates(2) || relation.Dominates(3) => 55,
            2 when relation.Levels[0] == 2 && relation.Levels[1] == 2 => 56,
            3 when !recipient.HasLover(seat) || !loves => 57,
            4 when !recipient.HasLover(seat) || !loves || !highestLove => 58,
            _ => -1,
        };
        if (virtueGate >= 0)
        {
            score *= factor(virtueGate);
        }

        if (virtue == 4 && !initiator.Events(5).Any(
            entry => entry.Seats.Contains((byte)recipient.Seat)))
        {
            score *= factor(59);
        }

        if (initiator.HasEvent(
            49,
            null,
            2,
            -1,
            recipient.Seat))
        {
            score *= factor(60);
        }

        if (recipient.Status.EncounterAgreement(1, seat) is { } first)
        {
            score *= factor(first == 0 ? 61 : 62);
        }

        return recipient.Status.EncounterAgreement(0, seat) is { } second
            ? score * factor(second == 0 ? 63 : 64) : score;
    }

    internal bool SupportsActiveCoefficients(int action)
    {
        return action < 20 ||
        Enumerable.Range(27, 60).All(
            row =>
            row is >= 27 and <= 51 or 70 or >= 74 and <= 76 or >= 79 and <= 81 or 83 or 86 ||
            action == 31 && row is >= 53 and <= 65 or >= 67 and <= 69 or >= 71 and <= 73 or 77 or 78 or 82 or 84 or 85 ||
            _invitations[row][action - 20] == 1);
    }

    internal bool Ignores(int action, int draw)
    {
        int weight = (int)_deaf[action][0];

        // 6315D0 includes the upper bound of the first candidate's interval.
        return draw * (1f / 32767f) * 100 > 100 - weight && weight > 0;
    }

    internal static int EffectRow(
        int action,
        int response,
        bool repeatedRefusal,
        CampusSocialRelation relation,
        bool hadLunch = false,
        bool campusTime = false)
    {
        if (response == 2)
        {
            return 184;
        }

        if (repeatedRefusal)
        {
            return 185;
        }

        bool neutral = relation.Levels[0] == 2 && relation.Levels[1] == 2;

        return action switch
        {
            0 or 1 => response == 1 ? 0 : 1,
            2 => response == 1 ? 2 : 3,
            3 => response == 1 ? 4 : 5,
            4 => response == 1 ? 6 : 7,
            >= 5 and <= 9 => response == 1 ? 8 : neutral ? 9 : 10,
            >= 15 and <= 19 => response == 1 ? -1 : neutral ? 11 : 12,
            20 or 21 or 22 or 23 or 26 => response == 1 ? -1 : neutral ? 13 : 14,
            24 or 27 => response == 1 ? relation.Levels[0] == 0 ? 19 : 18 : neutral ? 20 : 21,
            25 => response == 1 ? -1 : neutral ? 15 : hadLunch ? 17 : 16,
            >= 28 and <= 30 => response == 1 ? -1 : neutral ? 22 : campusTime ? 24 : 23,
            31 => response == 1 ? -1 : neutral ? 25 : relation.Levels[0] == 0 ? 26 : 27,
            _ => -1,
        };
    }

    internal void ApplyAboutRelationship(
        int action,
        int response,
        bool initiatorOwns,
        bool aboutIsInitiator,
        Actor owner,
        Actor other,
        Actor subject,
        CampusSocialRelation relation,
        CampusSocialRelation? toSubject,
        Func<int> draw)
    {
        if (response == 2)
        {
            return;
        }

        int row;
        if (action != 14)
        {
            row = (action - 10) * 18 + (response == 0 ? 9 : 0) + 3 * RelationCategory(relation) + RelationCategory(toSubject);
        }
        else if (response == 0)
        {
            row = aboutIsInitiator ? (IsNeutral(relation) ? 84 : 85) : (IsNeutral(relation) ? 77 : 78);
        }
        else if (aboutIsInitiator)
        {
            row = relation.Levels[0] == 0 ? (toSubject is null ? 82 : 79) : 83;
        }
        else
        {
            row = relation.Levels[0] == 0 ? RelationshipAboutBand(toSubject) : 76;
        }

        // 544A40 switches both the table and its directed owner by activity byte 19.
        var source = (initiatorOwns ? _aboutInitiatorRelationship : _aboutRecipientRelationship)[row];
        ApplyBlock(
            0,
            other,
            relation,
            backlog: true);
        if (!aboutIsInitiator && toSubject is not null)
        {
            ApplyBlock(
                4,
                subject,
                toSubject,
                backlog: false);
        }

        void ApplyBlock(
            int column,
            Actor contact,
            CampusSocialRelation targetRelation,
            bool backlog)
        {
            int[] points = [(int)source[column], (int)source[column + 1], (int)source[column + 2], (int)source[column + 3]];
            if (points.Sum() != 0)
            {
                ApplyRelationshipValues(
                    points,
                    owner,
                    contact,
                    targetRelation,
                    draw,
                    backlog,
                    thresholdMood: false,
                    requireTransformedSum: false);
            }
        }
    }

    internal void ApplyAboutMood(
        int action,
        int response,
        bool initiatorOwns,
        bool aboutIsInitiator,
        Actor owner,
        Actor other,
        CampusSocialRelation relation,
        CampusSocialRelation? toSubject,
        Func<int> draw)
    {
        if (response == 2)
        {
            return;
        }

        int row;
        if (action != 14)
        {
            row = (action - 10) * 18 + (response == 0 ? 0 : 9) + 3 * RelationCategory(relation) + RelationCategory(toSubject);
        }
        else if (response == 0)
        {
            row = IsNeutral(relation) ? 78 : 79;
        }
        else if (relation.Levels[0] != 0)
        {
            row = 77;
        }
        else if (aboutIsInitiator)
        {
            row = owner.HasLover(other.Seat) ? 73 : 72;
        }
        else
        {
            row = toSubject?.Levels[0] == 0 ? 73 : !IsNeutral(toSubject) ? 74 : toSubject?.Levels[3] == 2 ? 76 : 75;
        }

        float[][] table = _aboutRecipientMood;
        if (initiatorOwns)
        {
            table = _aboutInitiatorMood;
        }

        ApplyMood(
            table[row],
            0,
            owner,
            draw,
            other);
    }

    private static int RelationCategory(CampusSocialRelation? relation)
    {
        return relation?.Levels[0] == 0 ? 0 :
        IsNeutral(relation) ? 2 : 1;
    }

    private static int RelationshipAboutBand(CampusSocialRelation? relation)
    {
        return relation is null ? 75 :
        relation.Levels[0] == 0 ? 72 : !IsNeutral(relation) ? 73 : relation.Levels[3] != 2 ? 74 : 75;
    }

    private static bool IsNeutral(CampusSocialRelation? relation)
    {
        return relation is null ||
        relation.Levels[0] == 2 && relation.Levels[1] == 2;
    }

    internal bool ApplyRelationship(
        int row,
        int block,
        Actor owner,
        Actor other,
        CampusSocialRelation relation,
        Func<int> draw)
    {
        var source = _relationship[row];

        return ApplyRelationshipValues(
            [(int)source[block], (int)source[block + 1], (int)source[block + 2],
            (int)source[block + 3]],
            owner,
            other,
            relation,
            draw);
    }

    internal bool ApplyRelationshipValues(
        ReadOnlySpan<int> points,
        Actor owner,
        Actor other,
        CampusSocialRelation relation,
        Func<int> draw,
        bool backlog = true,
        bool thresholdMood = true,
        bool requireTransformedSum = true)
    {
        int love = points[0], like = points[1], dislike = points[2], hate = points[3];
        bool sameGender = owner.Gender == other.Gender;
        if (owner.HasTrait(0) && relation.Dominates(0))
        {
            love = Multiply(love, _traits[1][0]);
        }

        if (owner.HasTrait(1) && relation.Dominates(1))
        {
            like = Multiply(like, _traits[2][0]);
        }

        int badWith = other.Gender == 0 ? 2 : 3;
        if (owner.HasTrait(badWith))
        {
            love = Multiply(love, _traits[badWith + 1][1]);
            like = Multiply(like, _traits[badWith + 1][1]);
            dislike = Multiply(dislike, _traits[badWith + 1][0]);
            hate = Multiply(hate, _traits[badWith + 1][0]);
        }
        if (other.HasTrait(4))
        {
            if (sameGender)
            {
                dislike = Multiply(dislike, _traits[5][1]);
                hate = Multiply(hate, _traits[5][1]);
            }
            else
            {
                love = Multiply(love, _traits[5][0]);
                like = Multiply(like, _traits[5][0]);
            }
        }
        if (owner.HasTrait(5))
        {
            float loveShare = Math.Clamp(relation.Counts[0] * (1f / 21f), 0, 1);
            float hateShare = Math.Clamp(relation.Counts[3] * (1f / 21f), 0, 1);
            float loveTransfer = hateShare * 0.8f;
            float hateTransfer = loveShare * -0.8f + 0.8f;
            int oldLove = love;
            love += Multiply(hate, loveTransfer);
            hate += Multiply(oldLove, hateTransfer);
        }
        if (sameGender && other.HasTrait(6))
        {
            love = Multiply(love, _traits[7][0]);
            like = Multiply(like, _traits[7][0]);
        }
        if (owner.HasTrait(7))
        {
            love = Multiply(love, _traits[8][0]);
            like = Multiply(like, _traits[8][0]);
            dislike = Multiply(dislike, _traits[8][0]);
            hate = Multiply(hate, _traits[8][0]);
        }
        if (owner.HasTrait(17))
        {
            dislike = Multiply(dislike, _traits[18][1]);
            hate = Multiply(hate, _traits[18][1]);
        }
        // 546020 checks the literal card byte 0x6F1, independently of community trait names.
        if (other.HasTrait(38))
        {
            love = Multiply(love, _traits[39][0]);
            like = Multiply(like, _traits[39][0]);
        }

        string ratePrefix = owner.IsPlayer ? "pc_to_npc" : other.IsPlayer ? "npc_to_pc" : "npc_to_npc";
        int? positiveRate = AdditionalRate(ratePrefix + "_love");
        int? negativeRate = AdditionalRate(ratePrefix + "_hate");
        love *= positiveRate ?? 1;
        like *= positiveRate ?? 1;
        dislike *= negativeRate ?? 1;
        hate *= negativeRate ?? 1;

        (love, like) = (owner.Orientation, sameGender) switch
        {
            (0, true) or (4, false) => (0, like),
            (0, false) or (4, true) => (love, 0),
            (1, true) or (3, false) => (love >> 1, like),
            (1, false) or (3, true) => (love, like >> 1),
            _ => (love, like),
        };
        if (backlog && relation.TokenCount < 21)
        {
            int scale = !owner.IsPlayer && !other.IsPlayer || AdditionalFlag("pc_auto_mode") ? 10 : 2;
            if (!positiveRate.HasValue)
            {
                love *= scale;
                like *= scale;
            }
            if (!negativeRate.HasValue)
            {
                dislike *= scale / 2;
                hate *= scale / 2;
            }
        }
        if (requireTransformedSum && love + like + dislike + hate == 0)
        {
            return false;
        }

        if (thresholdMood)
        {
            if (love >= RelationshipMoodThreshold)
            {
                ApplySpecialMood(
                    LoveThresholdMoodRow,
                    owner,
                    draw,
                    other);
            }

            if (like >= RelationshipMoodThreshold)
            {
                ApplySpecialMood(
                    LikeThresholdMoodRow,
                    owner,
                    draw,
                    other);
            }

            if (hate >= RelationshipMoodThreshold)
            {
                ApplySpecialMood(
                    HateThresholdMoodRow,
                    owner,
                    draw,
                    other);
            }
        }

        relation.Apply(
            [love, like, dislike, hate],
            draw,
            () => owner.RecordEvent(70, 0, other.Seat));
        owner.RefreshRelationOpinion(other.Seat, relation);

        return true;
    }

    internal bool ApplyMood(
        int row,
        int block,
        Actor owner,
        Func<int> draw,
        Actor? other = null)
    {
        float[] source = _mood[row];

        return ApplyMood(
            source,
            block,
            owner,
            draw,
            other);
    }

    internal void ApplySpecialMood(
        int row,
        Actor owner,
        Func<int> draw,
        Actor? other = null)
    {
        float[] source = _specialMood[row];
        ApplyMood(
            source,
            0,
            owner,
            draw,
            other);
    }

    internal void ApplyTrainingMood(int row, Actor owner, Func<int> draw)
    {
        ApplyMood(
            _trainingMood[row],
            0,
            owner,
            draw);
    }

    internal int CompleteTraining(
        int kind,
        int category,
        Actor actor,
        Func<int> draw)
    {
        // 569370 reads current mood tokens, runs 56A680's outcome lottery, then dispatches 56A880.
        float average = actor.Mood.CurrentAverage(TrainingMoodWeights);
        int outcome = actor.IsPlayer && AdditionalFlag("max_training_bonus") ? 3 : PickTrainingOutcome(average, draw);
        ApplyTrainingGains(
            kind,
            category,
            outcome,
            actor);
        ApplyTrainingMood(58 + outcome, actor, draw);

        return outcome;
    }

    internal static void ApplyTrainingGains(
        int kind,
        int category,
        int outcome,
        Actor actor)
    {
        int gain = TrainingGain[outcome];
        var (intelligence, strength) = (kind, category) switch
        {
            (0, _) or (2, 5 or 6) => (gain, -2),
            (1, _) or (2, < 5) => (-2, gain),
            _ => (MixedClubGain[outcome], MixedClubGain[outcome]),
        };
        actor.Train(intelligence, strength, category);
    }

    internal static int PickTrainingOutcome(float average, Func<int> draw)
    {
        if (average < 0.1f || average >= 37.1f)
        {
            return average >= 37.1f ? 3 : 0;
        }

        var (high, highCount) = average switch
        {
            < 10f => (1, 50),
            < 26.1f => (2, 30),
            < 30.1f => (2, 70),
            _ => (3, 50),
        };
        int[] tickets = new int[100];
        Array.Fill(
            tickets,
            high,
            0,
            highCount);
        Array.Fill(
            tickets,
            high - 1,
            highCount,
            tickets.Length - highCount);
        CampusSocialState.Shuffle(tickets, draw);

        return tickets[draw() % tickets.Length];
    }

    internal bool ApplyMood(
        float[] source,
        int block,
        Actor owner,
        Func<int> draw,
        Actor? other = null)
    {
        Span<int> points = stackalloc int[MoodAxisCount];
        int total = 0;
        for (int axis = 0; axis < points.Length; axis++)
        {
            int value = (int)source[axis + block];
            // 53F800 uses the absolute column, so only the first block gets the per-axis trait multipliers.
            if (owner.HasTrait(16))
            {
                value = Multiply(value, _traits[17][0]);
            }
            else if (block == 0)
            {
                if (owner.HasTrait(MoodTraits[axis]))
                {
                    value = Multiply(value, _traits[MoodTraitRows[axis]][0]);
                }

                if (axis == 6 && owner.HasTrait(19))
                {
                    value = Multiply(value, _traits[20][0]);
                }
            }

            points[axis] = value;
            total += value;
        }

        if (total == 0)
        {
            return false;
        }

        owner.Mood.Apply(points, draw);
        if (other is not null)
        {
            owner.RecordMoodSources(other, points);
        }

        return true;
    }

    private static int Multiply(int value, float scale)
    {
        return (int)(value * scale);
    }

    internal static bool AdditionalFlag(string key)
    {
        return GameSettings.Instance?.GetValue("additional", key).AsBool() ?? false;
    }

    private static int? AdditionalRate(string key)
    {
        return AdditionalFlag(key + "_enabled")
        ? GameSettings.Instance.GetValue("additional", key).AsInt32() : null;
    }

    internal static float[][] ReadTable(
        Func<string, string, byte[]?> read,
        string name,
        int rowCount,
        int columns,
        bool skipIndex = false)
    {
        var bytes = read(Pack, name) ?? throw new InvalidDataException($"Missing {name}.");
        var lines = Encoding.ASCII.GetString(bytes).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != rowCount)
        {
            throw new InvalidDataException($"Invalid row count in {name}.");
        }

        var result = new float[rowCount][];
        int first = skipIndex ? 1 : 0;
        for (int row = 0; row < rowCount; row++)
        {
            var fields = lines[row].Split('\t');
            if (fields.Length != columns + first)
            {
                throw new InvalidDataException($"Invalid column count in {name} at row {row}.");
            }

            result[row] = new float[columns];
            for (int column = 0; column < columns; column++)
            {
                if (!float.TryParse(
                    fields[column + first],
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float value) ||
                    !float.IsFinite(value) || Math.Abs(value) > 10000)
                {
                    throw new InvalidDataException($"Invalid coefficient in {name} at row {row}.");
                }

                result[row][column] = value;
            }
        }

        return result;
    }
}
