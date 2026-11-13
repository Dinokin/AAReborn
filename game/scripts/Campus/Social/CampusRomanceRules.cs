using Actor = CampusSocialState.Actor;

internal sealed class CampusRomanceRules(float[][] response)
{
    private static readonly int[] MoodRows = [14, 15, 16, 18, 17, 19, 20, 21, 22];

    internal static CampusRomanceRules Load(Func<string, string, byte[]?> read)
    {
        return new(CampusSocialRules.ReadTable(
            read,
            "jg2_01_00_06.lst",
            65,
            5,
            skipIndex: true));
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
        int column = action - 39;
        int love = relation.Levels[0], like = relation.Levels[1];
        bool neutral = love == 2 && like == 2;
        bool sameGender = recipient.Gender == initiator.Gender;
        bool recipientLovesInitiator = recipient.HasLover(initiator.Seat);
        bool auto = !initiator.IsPlayer || CampusSocialRules.AdditionalFlag("pc_auto_mode");
        int row = love == 0 ? 0 : like == 0 ? 1 : love == 1 || like == 1 ? 2 :
            relation.Levels[2] != 2 ? 3 : relation.Levels[3] != 2 ? 4 : 5;
        float score = (int)response[row][column] * response[13][column];
        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : recipient.Mood.Mode;
        score *= response[MoodRows[mood]][column];
        if (attempts.Refusals != 0)
        {
            score *= response[22 + (int)Math.Min(3, attempts.Refusals)][column];
        }

        if (!auto && attempts.Total >= 3)
        {
            score *= response[26][column];
        }

        Apply(27, recipient.Opinion(initiator.Seat, 6));
        Apply(28 + recipient.Sociability, (uint)recipient.Sociability < 5);
        Apply(33, context.TopLove);
        Apply(34, recipient.Club == initiator.Club);
        //58AE79 divides by14, admits quotients1/2 and remainders9..13.
        Apply(35, context.CycleDay is >= 23 and <= 27 or >= 37 and <= 41);
        Apply(36, recipient.HasRecruitmentRecord(initiator.Seat));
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
        Apply(virtueRow, virtueRow >= 0);
        if (context.IsDatePartner)
        {
            Apply(56, true);
        }
        else if (context.HasOtherDatePartner)
        {
            Apply(context.LovesOrLikesOtherDatePartner ? 45 : 46, true);
        }

        Apply(recipientLovesInitiator ? 47 : 48, true);
        Apply(50, initiator.Seat == 24);
        Apply(51, recipient.Seat == 24);
        Apply(52, relation.Dominates(3));
        Apply(53, recipient.HasTrait(8));
        Apply(54, recipient.HasTrait(33));
        Apply(55, context.Weekday == DayOfWeek.Sunday);
        Apply(57, recipient.Orientation == 0 && sameGender || recipient.Orientation == 4 && !sameGender);
        Apply(58, recipient.HasTrait(25) && context.RecipientHasLover);
        Apply(59, context.InRecipientClubRoom);
        Apply(60, auto);
        Apply(61, recipient.Orientation == 1 && sameGender);
        Apply(62, recipient.Orientation == 3 && !sameGender);
        Apply(63, recipient.HasTrait(12));
        if (!recipientLovesInitiator && (context.RecipientHasLover || context.InitiatorHasLover))
        {
            Apply(49, recipient.Virtue == 3);
            Apply(64, recipient.Virtue == 4);
        }

        return CampusAiMath.RoundWeight(score);

        void Apply(int factorRow, bool applies)
        {
            if (applies)
            {
                score *= response[factorRow][column];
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
            39 => response == 1 ? 60 : initiator.Club == recipient.Club ? 62 : 61,
            40 when response == 1 => recipient.DatePartners.Contains(initiator.Seat) ? 65 : neutral ? 63 : 64,
            40 => neutral ? 66 : recipient.DatePartners.Any() ? 68 : 67,
            41 => response == 0 ? 71 : loves ? 70 : 69,
            42 when response == 1 => evil ? 74 : loves ? 73 : 72,
            42 when !neutral => initiator.Seat == 24 || recipient.Seat == 24 ? 75 : initiatorHasLover ? 76 : 77,
            42 when relation.Counts[0] == 0 => initiator.Gender == 0 ? 78 : 79,
            42 => relation.Dominates(3) ? 81 : 80,
            43 when response == 0 => evil ? 85 : 84,
            43 => relation.Levels[2] == 2 && relation.Levels[3] == 2 ? 82 : 83,
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
    }
}
