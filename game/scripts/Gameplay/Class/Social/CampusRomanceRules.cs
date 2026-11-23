using Actor = AAReborn.Gameplay.Class.Social.CampusSocialState.Actor;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed class CampusRomanceRules(float[][] response)
{
    private const int ResponseRows = 65;
    private const int ResponseColumns = 5;
    private const int FirstCycleWindowStart = 23;
    private const int FirstCycleWindowEnd = 27;
    private const int SecondCycleWindowStart = 37;
    private const int SecondCycleWindowEnd = 41;
    private static readonly int[] MoodRows = [14, 15, 16, 18, 17, 19, 20, 21, 22];

    internal static CampusRomanceRules Load(Func<string, string, byte[]?> read)
    {
        float[][] responseTable = CampusSocialRules.ReadTable(
            read,
            "jg2_01_00_06.lst",
            ResponseRows,
            ResponseColumns,
            skipIndex: true);

        return new(responseTable);
    }

    internal readonly record struct Context(
        bool TopLove,
        bool NoClubmates,
        bool NeutralClubmate,
        bool HostileClubmate,
        bool IsDatePartner,
        bool HasOtherDatePartner,
        bool LovesOrLikesOtherDatePartner,
        bool RecipientHasLover,
        bool InitiatorHasLover,
        bool InRecipientClubRoom,
        int CycleDay,
        DayOfWeek Weekday);

    // AA2Play 58AC50 uses the romance response family at native action index minus 39.
    internal int Score(
        int action,
        Actor initiator,
        Actor recipient,
        CampusSocialRelation relation,
        CampusActionRecord attempts,
        Context context)
    {
        int actionColumn = action - (int)CampusAction.RecruitToClub;
        int love = relation.Levels[0], like = relation.Levels[1];
        bool neutral = love == 2 && like == 2;
        bool sameGender = recipient.Gender == initiator.Gender;
        bool recipientLovesInitiator = recipient.HasLover(initiator.Seat);
        bool auto = !initiator.IsPlayer || CampusSocialRules.AdditionalFlag("pc_auto_mode");
        int relationshipBaseRow = love == 0 ? 0 : like == 0 ? 1 : love == 1 || like == 1 ? 2 :
            relation.Levels[2] != 2 ? 3 : relation.Levels[3] != 2 ? 4 : 5;
        float score = (int)response[relationshipBaseRow][actionColumn] * response[13][actionColumn];
        int recipientMoodAxis = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : recipient.Mood.Mode;
        score *= response[MoodRows[recipientMoodAxis]][actionColumn];
        if (attempts.Refusals != 0)
        {
            score *= response[22 + (int)Math.Min(3, attempts.Refusals)][actionColumn];
        }

        if (!auto && attempts.Total >= 3)
        {
            score *= response[26][actionColumn];
        }

        bool hasGrievance = recipient.Opinion(initiator.Seat, 6);

        Apply(27, hasGrievance);
        int coefficientRow = 28 + recipient.Sociability;
        bool validSociability = (uint)recipient.Sociability < 5;

        Apply(coefficientRow, validSociability);
        Apply(33, context.TopLove);
        bool sameClub = recipient.Club == initiator.Club;

        Apply(34, sameClub);
        //58AE79 divides by14, admits quotients1/2 and remainders9..13.
        bool inLateCycleWindow = context.CycleDay is >= FirstCycleWindowStart and <= FirstCycleWindowEnd or >= SecondCycleWindowStart and <= SecondCycleWindowEnd;

        Apply(35, inLateCycleWindow);
        bool hasClubAssessmentAgreement = recipient.HasRecruitmentRecord(initiator.Seat);

        Apply(36, hasClubAssessmentAgreement);
        Apply(37, context.NoClubmates);
        Apply(38, context.NeutralClubmate);
        Apply(39, context.HostileClubmate);

        int virtueRow = recipient.Virtue switch
        {
            0 when relation.Dominates(3) => 40,
            1 when relation.Dominates(2) || relation.Dominates(3) => 41,
            2 when neutral => 42,
            3 when love != 0 => 43,
            4 when !context.TopLove => 44,
            _ => -1,
        };
        bool hasVirtueCoefficient = virtueRow >= 0;

        Apply(virtueRow, hasVirtueCoefficient);
        if (context.IsDatePartner)
        {
            Apply(56, true);
        }
        else if (context.HasOtherDatePartner)
        {
            int otherDatePartnerRow = context.LovesOrLikesOtherDatePartner ? 45 : 46;

            Apply(otherDatePartnerRow, true);
        }

        int loverStatusRow = recipientLovesInitiator ? 47 : 48;

        Apply(loverStatusRow, true);
        bool initiatorIsTeacher = initiator.Seat == GameSession.TeacherSeat;

        Apply(50, initiatorIsTeacher);
        bool recipientIsTeacher = recipient.Seat == GameSession.TeacherSeat;

        Apply(51, recipientIsTeacher);
        bool hateDominates = relation.Dominates(3);

        Apply(52, hateDominates);
        bool recipientObedient = recipient.HasTrait(8);

        Apply(53, recipientObedient);
        bool recipientEvil = recipient.HasTrait(33);

        Apply(54, recipientEvil);
        bool isSunday = context.Weekday == DayOfWeek.Sunday;

        Apply(55, isSunday);
        bool orientationMismatch = recipient.Orientation == 0 && sameGender || recipient.Orientation == 4 && !sameGender;

        Apply(57, orientationMismatch);
        bool singlemindedRecipientHasLover = recipient.HasTrait(25) && context.RecipientHasLover;

        Apply(58, singlemindedRecipientHasLover);
        Apply(59, context.InRecipientClubRoom);
        Apply(60, auto);
        bool leansStraightSameGender = recipient.Orientation == 1 && sameGender;

        Apply(61, leansStraightSameGender);
        bool leansGayDifferentGender = recipient.Orientation == 3 && !sameGender;

        Apply(62, leansGayDifferentGender);
        bool recipientMelancholic = recipient.HasTrait(12);

        Apply(63, recipientMelancholic);
        if (!recipientLovesInitiator && (context.RecipientHasLover || context.InitiatorHasLover))
        {
            bool recipientHighVirtue = recipient.Virtue == 3;

            Apply(49, recipientHighVirtue);
            bool recipientHighestVirtue = recipient.Virtue == 4;

            Apply(64, recipientHighestVirtue);
        }

        return CampusAiMath.RoundWeight(score);

        void Apply(int factorRow, bool applies)
        {
            if (applies)
            {
                score *= response[factorRow][actionColumn];
            }
        }

    }

    // 543A10 selects relationship rows. 53C7A0 inserts five mood-only rows before this family.
    internal static int EffectRow(
        int action,
        int response,
        Actor initiator,
        Actor recipient,
        CampusSocialRelation relation,
        bool initiatorHasLover)
    {
        bool loves = relation.Levels[0] == 0;
        bool neutral = relation.Levels[0] == 2 && relation.Levels[1] == 2;
        bool evil = recipient.HasTrait(33);

        return action switch
        {
            (int)CampusAction.RecruitToClub => response == (int)CampusResponse.Accepted ? 60 : initiator.Club == recipient.Club ? 62 : 61,
            (int)CampusAction.InviteOnDate when response == (int)CampusResponse.Accepted => recipient.DatePartners.Contains(initiator.Seat) ? 65 : neutral ? 63 : 64,
            (int)CampusAction.InviteOnDate => neutral ? 66 : recipient.DatePartners.Any() ? 68 : 67,
            (int)CampusAction.Confess => response == (int)CampusResponse.Refused ? 71 : loves ? 70 : 69,
            (int)CampusAction.AskToBeLovers when response == (int)CampusResponse.Accepted => evil ? 74 : loves ? 73 : 72,
            (int)CampusAction.AskToBeLovers when !neutral => initiator.Seat == GameSession.TeacherSeat || recipient.Seat == GameSession.TeacherSeat ? 75 : initiatorHasLover ? 76 : 77,
            (int)CampusAction.AskToBeLovers when relation.Counts[0] == 0 => initiator.Gender == 0 ? 78 : 79,
            (int)CampusAction.AskToBeLovers => relation.Dominates(3) ? 81 : 80,
            (int)CampusAction.BreakUp when response == (int)CampusResponse.Refused => evil ? 85 : 84,
            (int)CampusAction.BreakUp => relation.Levels[2] == 2 && relation.Levels[3] == 2 ? 82 : 83,
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
    }
}
