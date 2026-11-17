internal sealed partial class NpcPlanner
{
    // 0x583EF0 applies these options when building the autonomous action list.
    private static bool IsEncounterEnabled(int action)
    {
        return action switch
        {
            (int)CampusAction.AskToShow => !Setting("disable_commands"),
            (int)CampusAction.ForceEncounter => !Setting("disable_commands") && !Setting("disable_sexual_acts_outside_scenes"),
            (int)CampusAction.Touch => !Setting("disable_close_contact"),
            (int)CampusAction.InviteToEncounter => !Setting("disable_intimate_actions"),
            _ => false,
        };
    }

    private void EmitEncounterActionFlags(
        SortedSet<int> flags,
        int column,
        int action,
        int seat,
        int room,
        int mood,
        ClassData details,
        IReadOnlyList<NpcCandidate> subjects,
        CampusSocialState social)
    {
        const int recentAliasCount = 3;
        const int recentEncounterAction70 = 70;
        const int dailyEncounterAction89 = 89;
        const int recentEncounterHistory8 = 8;
        const int reactionHistory53 = 53;
        const int compatibilityHistory47 = 47;
        const int historyMaximumClassExclusive = 3;
        const int historyValueThreshold = 299;
        const int cyclePhase = 2;
        // The remaining stock 05_02 factors for these four actions are emitted by 0x57B1E0.
        var roster = details.Roster.Keys.Where(
            other => other != seat).ToArray();
        int virtue = social.Virtue(seat);
        bool row93Applies = social.HasTrait(seat, 35);

        Multiply(93, row93Applies);
        if (virtue is 3 or 4)
        {
            int coefficientRow = 150 + virtue;

            Flag(flags, coefficientRow, true);
        }

        bool row212Applies = social.HasDailyAcceptedReceived(seat, (int)CampusAction.Reprimand);

        Multiply(212, row212Applies);
        if (action is (int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter)
        {
            bool scheming = social.HasTrait(seat, 28);
            bool row208Applies = !scheming;

            Multiply(208, row208Applies);
            bool row233Applies = scheming && roster.Any(
                other => social.HasTrait(other, 35));

            Multiply(233, row233Applies);

            return;
        }

        var lovers = roster.Where(
            other => social.HasLover(seat, other)).ToArray();
        bool strongLove = Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => social.OrdinaryMatrixLevel(seat, other, 0) == 0);
        bool row168Applies = roster.Any(
            other => AcceptedRecently(other, (int)CampusAction.Touch));

        Multiply(168, row168Applies);
        bool row170Applies = subjects.Count(
            other => other.Seat != seat && other.Room == room) == 1;

        Multiply(170, row170Applies);
        Multiply(204, strongLove);
        bool row205Applies = Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => social.OrdinaryMatrixLevel(seat, other, 0) == 1);

        Multiply(205, row205Applies);
        if (action == (int)CampusAction.Touch)
        {
            bool row167Applies = roster.Any(
                other => AcceptedRecently(other, (int)CampusAction.Kiss));

            Multiply(167, row167Applies);
            bool row227Applies = lovers.Any(
                other => social.DailyConversation(seat, other, (int)CampusAction.Touch).Acceptances == 0 &&
                social.DailyConversation(other, seat, (int)CampusAction.Touch).Acceptances == 0);

            Multiply(227, row227Applies);
            bool row229Applies = lovers.Any(
                other => !AcceptedRecently(other, (int)CampusAction.Hug) && !AcceptedRecently(other, (int)CampusAction.Kiss) &&
                !AcceptedRecently(other, (int)CampusAction.Touch) && !AcceptedRecently(other, recentEncounterAction70) &&
                !Enumerable.Range(PlannerGoodMorningKissAction, recentAliasCount).Any(
                    id => social.HasRecentAction(seat, other, id) ||
                    social.HasRecentAction(other, seat, id)));

            Multiply(229, row229Applies);

            return;
        }

        bool row16Applies = details.Roster[seat].Gender != 0 && virtue > 2 && social.CycleRisk(seat, details.CycleDay) == cyclePhase;

        Multiply(16, row16Applies);
        bool row177Applies = roster.Any(
            other => social.RelationshipLevel(seat, other, 0) == 0 &&
            social.HasHistoryEvent(
                other,
                recentEncounterHistory8,
                null,
                1,
                seat));

        Multiply(177, row177Applies);
        bool row180Applies = roster.Any(
            other => social.DailyConversation(seat, other, dailyEncounterAction89).Total != 0);

        Multiply(180, row180Applies);
        bool row192Applies = social.HasHistoryEvent(
            seat,
            reactionHistory53,
            null,
            1);

        Multiply(192, row192Applies);
        bool row199Applies = social.History(seat, compatibilityHistory47)
                .Where(
                    entry => entry.Class < historyMaximumClassExclusive)
                .Sum(
                    entry => entry.Value) > historyValueThreshold;

        Multiply(199, row199Applies);
        bool row210Applies = seat == ClassSaves.TeacherSeat && virtue > 1;

        Multiply(210, row210Applies);
        bool row224Applies = lovers.Any(
            other => social.EncounterTargetState(seat, other).PairCount == 0);

        Multiply(224, row224Applies);
        bool row228Applies = lovers.Any(
            other => social.EncounterTargetState(seat, other).ContactCount == 0);

        Multiply(228, row228Applies);
        bool row237Applies = social.HasTrait(seat, 5) && !strongLove;

        Multiply(237, row237Applies);
        bool row255Applies = mood != PlannerEveryoneMood;

        Multiply(255, row255Applies);

        return;

        bool AcceptedRecently(int other, int id)
        {
            return social.RecentAcceptances(seat, other, id) != 0 ||
            social.RecentAcceptances(other, seat, id) != 0;
        }

        void Multiply(int row, bool applies)
        {
            Flag(flags, row, applies);
        }
    }

    private void EmitEncounterRecipientFlags(
        SortedSet<int> flags,
        int column,
        int action,
        int seat,
        NpcCandidate target,
        ClassData details,
        CampusSocialState social,
        int love,
        bool lover)
    {
        const int dailyEncounterAction89 = 89;
        const int encounterHistory66 = 66;
        const int history49 = 49;
        const int history53 = 53;
        const int history27 = 27;
        const int history8 = 8;
        const int history48 = 48;
        const int history47 = 47;
        const int middleDaysThreshold = 2;
        const int maximumDaysThreshold = 5;
        const int firstCompatibilityMinimum = 400;
        const int firstCompatibilityMaximum = 699;
        const int secondCompatibilityMinimum = 700;
        const int contactPartnerThreshold = 2;
        const int interestOpinionOffset = 0x23;
        const int row317OpinionOffset = 0x3e;
        // The remaining stock 05_03 factors for these actions come from 0x57E960.
        int recipient = target.Seat;
        bool sameGender = details.Roster[seat].Gender == details.Roster[recipient].Gender;
        int orientation = OrientationPair(seat, sameGender, social);
        bool row1Applies = recipient == details.PlayerSeat;

        Multiply(1, row1Applies);
        bool row28Applies = !social.HasTrait(recipient, 35);

        Multiply(28, row28Applies);
        bool row29Applies = orientation < 0;

        Multiply(29, row29Applies);
        if (action is (int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter)
        {
            bool row203Applies = social.History(seat, encounterHistory66).Any(
                entry => entry.Value > 0 && entry.Matches(seat, recipient));

            Multiply(203, row203Applies);
        }

        if (action is (int)CampusAction.ForceEncounter or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter)
        {
            int virtue = social.Virtue(seat);
            bool targetHasOtherLover = social.HasOtherLover(recipient, seat);
            bool actorHasLover = lover || social.HasOtherLover(seat, recipient);
            bool singleMinded = social.HasTrait(seat, 25);
            var (rank, previousRank) = LoveRankMembership(
                details,
                social,
                seat,
                recipient);
            bool row279Applies = social.DailyConversation(recipient, seat, (int)CampusAction.Reprimand).Acceptances != 0;

            Multiply(279, row279Applies);
            bool row286Applies = singleMinded && actorHasLover && !lover;

            Multiply(286, row286Applies);
            bool row287Applies = singleMinded && !(love < 2 && rank);

            Multiply(287, row287Applies);
            bool row288Applies = virtue == 2 && love == 2;

            Multiply(288, row288Applies);
            bool row289Applies = virtue > 2 && love != 0;

            Multiply(289, row289Applies);
            bool row290Applies = virtue == 2 && targetHasOtherLover;

            Multiply(290, row290Applies);
            bool row291Applies = virtue > 2 && targetHasOtherLover;

            Multiply(291, row291Applies);
            bool row319Applies = orientation == 0;

            Multiply(319, row319Applies);
            if (action == (int)CampusAction.ForceEncounter)
            {
                return;
            }

            var history = social.EncounterTargetState(seat, recipient);
            bool indecisive = social.HasTrait(seat, 26);
            bool hadTouchToday = social.DailyConversation(seat, recipient, (int)CampusAction.Touch).Acceptances != 0 ||
                social.DailyConversation(recipient, seat, (int)CampusAction.Touch).Acceptances != 0;
            bool row34Applies = orientation < 0 && OrientationPair(recipient, sameGender, social) < 0;

            Multiply(34, row34Applies);
            bool row38Applies = social.HasHistorySeat(
                seat,
                history49,
                2,
                recipient);

            Multiply(38, row38Applies);
            bool row39Applies = virtue == 0 && HasPrimaryAxis(
                social,
                seat,
                recipient,
                3);

            Multiply(39, row39Applies);
            bool row40Applies = virtue == 1 && (HasPrimaryAxis(
                social,
                seat,
                recipient,
                2) || HasPrimaryAxis(
                    social,
                    seat,
                    recipient,
                    3));

            Multiply(40, row40Applies);
            bool row41Applies = virtue == 2 && love > 1;

            Multiply(41, row41Applies);
            bool row42Applies = virtue == 3 && love != 0;

            Multiply(42, row42Applies);
            bool row43Applies = virtue == 3 && !lover && love != 0;

            Multiply(43, row43Applies);
            bool row44Applies = virtue == 4 && (love != 0 || !rank);

            Multiply(44, row44Applies);
            bool row45Applies = virtue == 4 && (!lover || love != 0 || !rank);

            Multiply(45, row45Applies);
            bool row92Applies = indecisive && love < 2 && rank;

            Multiply(92, row92Applies);
            bool row93Applies2 = indecisive && love < 2 && previousRank;

            Multiply(93, row93Applies2);
            bool row216Applies = love == 0 && rank;

            Multiply(216, row216Applies);
            bool row228Applies2 = social.DailyConversation(recipient, seat, (int)CampusAction.Kiss).Acceptances != 0;

            Multiply(228, row228Applies2);
            bool row229Applies2 = social.DailyConversation(recipient, seat, (int)CampusAction.Touch).Acceptances != 0;

            Multiply(229, row229Applies2);
            bool row248Applies = virtue >= 3 && !lover && (actorHasLover || targetHasOtherLover || social.HasLover(recipient, seat));

            Multiply(248, row248Applies);
            bool row299Applies = social.HasTrait(seat, 5) && love != 0;

            Multiply(299, row299Applies);
            if (action == (int)CampusAction.Touch)
            {
                bool row295Applies = lover && !hadTouchToday;

                Multiply(295, row295Applies);

                return;
            }

            bool row35Applies = history.AgreementTo == 0;

            Multiply(35, row35Applies);
            bool row36Applies = history.AgreementTo is > 0;

            Multiply(36, row36Applies);
            bool row37Applies = history.AgreementFrom is not null;

            Multiply(37, row37Applies);
            bool row221Applies = virtue == 2 && history.DaysLovers == 0 && history.PairCount == 0;

            Multiply(221, row221Applies);
            bool row222Applies = virtue == 3 && history.DaysLovers < middleDaysThreshold && history.PairCount == 0;

            Multiply(222, row222Applies);
            bool row223Applies = virtue == 4 && history.DaysLovers < maximumDaysThreshold && history.PairCount == 0;

            Multiply(223, row223Applies);
            bool row224Applies2 = history.Compatibility is >= firstCompatibilityMinimum and <= firstCompatibilityMaximum;

            Multiply(224, row224Applies2);
            bool row225Applies = history.Compatibility >= secondCompatibilityMinimum;

            Multiply(225, row225Applies);
            bool row233Applies2 = history.PairCount == 0 && love < 2 && rank &&
                social.DailyConversation(seat, recipient, dailyEncounterAction89).Total == 0 &&
                details.Roster.Keys.Any(
                    other => social.DailyConversation(seat, other, dailyEncounterAction89).Total != 0);

            Multiply(233, row233Applies2);
            bool row251Applies = love == 0 && social.HasHistorySeat(
                recipient,
                history53,
                2,
                seat);

            Multiply(251, row251Applies);
            bool row252Applies = love == 0 && social.HasHistorySeat(
                seat,
                history53,
                2,
                recipient);

            Multiply(252, row252Applies);
            bool row253Applies = love == 0 && social.HasHistoryEvent(
                recipient,
                history53,
                1,
                null,
                seat);

            Multiply(253, row253Applies);
            bool row254Applies = love == 0 && social.HasHistoryEvent(
                recipient,
                history27,
                null,
                null,
                seat);

            Multiply(254, row254Applies);
            bool row255Applies2 = love == 0 && social.HasHistoryEvent(
                recipient,
                history8,
                null,
                2,
                seat);

            Multiply(255, row255Applies2);
            bool row256Applies = love == 0 && social.HasHistoryEvent(
                seat,
                history8,
                null,
                2,
                recipient);

            Multiply(256, row256Applies);
            bool row257Applies = love < 2 && social.Virtue(recipient) == 0 && Enumerable.Range(0, ClassSaves.SeatCount).Count(
                other =>
                social.EncounterTargetState(recipient, other).ContactCount != 0) > contactPartnerThreshold;

            Multiply(257, row257Applies);
            bool row269Applies = social.HasHistorySeat(
                seat,
                history48,
                1,
                recipient);

            Multiply(269, row269Applies);
            bool row296Applies = lover && history.ContactCount == 0;

            Multiply(296, row296Applies);
            bool row297Applies = !lover && history.PairCount != 0 && history.ContactCount == 0;

            Multiply(297, row297Applies);
            bool row298Applies = social.HasTrait(seat, 13) && !social.HasHistoryEvent(
                seat,
                history47,
                null,
                1);

            Multiply(298, row298Applies);
            bool row312Applies = social.DailyConversation(seat, recipient, action).Refusals != 0;

            Multiply(312, row312Applies);
            bool row316Applies = social.HasOpinionFlag(seat, recipient, interestOpinionOffset);

            Multiply(316, row316Applies);
            bool row317Applies = social.HasOpinionFlag(seat, recipient, row317OpinionOffset) && virtue < 2;

            Multiply(317, row317Applies);
            bool row338Applies = social.Virtue(recipient) > 2;

            Multiply(338, row338Applies);
            bool row346Applies = social.HasTrait(seat, 13) && history.PairCount == 0;

            Multiply(346, row346Applies);
        }

        return;

        void Multiply(int row, bool applies)
        {
            Flag(flags, row, applies);
        }
    }
}
