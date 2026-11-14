internal sealed partial class NpcPlanner
{
    private const int OrdinaryRecipientWeekLength = 7;
    private const int OrdinaryRecipientGradeCount = 3;
    private const int OrdinaryRecipientGoodGrade = 5;
    private const int OrdinaryRecipientGradeGap = 4;
    private const int OrdinaryRecipientLinkedOperation = 107;

    // These 57E960 flags are shared by every recipient/about column. Keep their
    // conditions separate from execution eligibility and the shipped coefficients.
    private void EmitOrdinarySharedRecipientFlags(
        SortedSet<int> flags,
        int column,
        int action,
        int seat,
        NpcCandidate target,
        int? listener,
        CampusPeriod period,
        ClassData details,
        CampusSocialState social)
    {
        int recipient = target.Seat;
        int zeroBasedDay = details.CycleDay - 1;
        int week = Math.Max(zeroBasedDay, 0) / OrdinaryRecipientWeekLength;
        bool encounter = CampusSocialState.IsEncounterConversation(action);
        var actor = details.Roster[seat];
        var member = details.Roster[recipient];
        int love = social.RelationshipLevel(seat, recipient, 0);
        bool lover = social.HasLover(seat, recipient);
        bool sameGender = actor.Gender == member.Gender;
        int orientation = OrientationPair(seat, sameGender, social);
        var history = social.EncounterTargetState(seat, recipient);
        var apology = social.OrdinaryApologyPredicates(seat, recipient);
        var roster = details.Roster.Keys;
        var actorActivity = social.AiActivity(seat);
        var recipientActivity = social.AiActivity(recipient);
        EmitOrdinaryHistoryFlags(
            flags,
            action,
            seat,
            target,
            listener,
            period,
            details,
            social);
        if (!encounter)
        {
            bool row1Applies = recipient == details.PlayerSeat;

            Multiply(1, row1Applies);
        }

        bool row9Applies = !social.HasOpinionFlag(seat, recipient, 4);

        Multiply(9, row9Applies);
        bool row10Applies = !social.HasOpinionFlag(seat, recipient, 5);

        Multiply(10, row10Applies);
        bool row11Applies = social.HasOpinionFlag(seat, recipient, 4) ||
            !social.HasHistoryEvent(
                seat,
                19,
                null,
                null,
                -1,
                recipient);

        Multiply(11, row11Applies);
        Multiply(12, apology.Row12);
        bool row14Applies = social.HasOpinionFlag(seat, recipient, 7);

        Multiply(14, row14Applies);
        bool row24Applies = actor.Club == member.Club;

        Multiply(24, row24Applies);
        if (!encounter)
        {
            bool row28Applies = !social.HasTrait(recipient, 35);

            Multiply(28, row28Applies);
        }

        if (action is not ((int)CampusAction.StudyAtHome or (int)CampusAction.Confess) && !encounter)
        {
            bool row29Applies = orientation < 0;

            Multiply(29, row29Applies);
        }

        if (action is not ((int)CampusAction.StudyAtHome or (int)CampusAction.Confess or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool row34Applies = orientation < 0 && OrientationPair(recipient, sameGender, social) < 0;

            Multiply(34, row34Applies);
        }

        if (action is not ((int)CampusAction.StudyAtHome or (int)CampusAction.InviteToEncounter))
        {
            bool row35Applies = history.AgreementTo == 0;

            Multiply(35, row35Applies);
            bool row36Applies = history.AgreementTo is > 0;

            Multiply(36, row36Applies);
            bool row37Applies = history.AgreementFrom is not null;

            Multiply(37, row37Applies);
        }
        if (action is not ((int)CampusAction.StudyAtHome or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool row38Applies = social.HasHistorySeat(
                seat,
                49,
                2,
                recipient);

            Multiply(38, row38Applies);
        }

        int virtue = social.Virtue(seat);
        var (highest, previous) = LoveRanks(
            seat,
            recipient,
            details,
            social);
        if (action is not ((int)CampusAction.StudyAtHome or (int)CampusAction.Confess or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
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
            bool row41Applies = virtue == 2 && love == 2;

            Multiply(41, row41Applies);
            bool row42Applies = virtue == 3 && love != 0;

            Multiply(42, row42Applies);
            bool row44Applies = virtue == 4 && (love != 0 || !highest);

            Multiply(44, row44Applies);
        }
        if (action is not ((int)CampusAction.StudyAtHome or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool row43Applies = virtue == 3 && !lover && love != 0;

            Multiply(43, row43Applies);
            bool row45Applies = virtue == 4 && (!lover || love != 0 || !highest);

            Multiply(45, row45Applies);
        }
        bool row46Applies = history.PairCount != 0;

        Multiply(46, row46Applies);
        for (int kind = 0; kind < OrdinaryRecipientGradeCount; kind++)
        {
            int coefficientRow = 47 + kind;
            bool coefficientApplies = social.Grade(recipient, kind) >= OrdinaryRecipientGoodGrade;

            Multiply(coefficientRow, coefficientApplies);
        }

        bool row50Applies = period == CampusPeriod.BeforeClass && social.HasHistorySeat(
            seat,
            1,
            int.MaxValue,
            recipient);

        Multiply(50, row50Applies);
        bool row62Applies = social.HasTrait(seat, 6) && new[]
            {
                28,
                29,
                30
            }.Any(
                type => social.HasHistoryEvent(
                    seat,
                    type,
                    null,
                    2,
                    recipient));

        Multiply(62, row62Applies);
        bool row63Applies = social.OrdinaryRecipient63(seat, recipient);

        Multiply(63, row63Applies);
        bool row64Applies = social.HasTrait(seat, 6) && social.History(seat, 66).Any(
            entry => entry.Matches(recipient) &&
            entry.Seats.Length > 1 && entry.Seats[1] != seat && Affinity(seat, entry.Seats[1], social) < 2);

        Multiply(64, row64Applies);
        bool row80Applies = social.HasTrait(seat, 20) && social.RelationshipLevel(seat, recipient, 1) < 2 && social.IntroductionPopularityTier(recipient) < 2;

        Multiply(80, row80Applies);
        if (action is not ((int)CampusAction.Massage or (int)CampusAction.StudyAtHome or (int)CampusAction.Confess or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter) && social.HasTrait(seat, 26) && love < 2)
        {
            Multiply(92, highest);
            Multiply(93, previous);
        }
        bool row94Applies = social.HasTrait(seat, 26) && PairHistory(seat, 24, 26)
                .Any(
                    entry =>
            entry.Class < OrdinaryHistoryDayClass && entry.Seats.Length >= 2 && (entry.Seats[0] == recipient || entry.Seats[1] == recipient) &&
            social.RelationshipLevel(seat, entry.Seats[0], 0) == 0 && social.RelationshipLevel(seat, entry.Seats[1], 0) == 0);

        Multiply(94, row94Applies);
        bool row110Applies = social.HasTrait(seat, 33) && lover && history.PairCount != 0 && history.ContactCount != 0;

        Multiply(110, row110Applies);
        bool row123Applies = recipient == ClassSaves.TeacherSeat && OrdinaryCampusTime(period, details);

        Multiply(123, row123Applies);
        bool row120Applies = seat == ClassSaves.TeacherSeat && roster.All(
            other => social.IntroductionPopularityTier(other) >= social.IntroductionPopularityTier(recipient));

        Multiply(120, row120Applies);
        bool row125Applies = social.History(recipient, 30).Any(
            entry => entry.Class < OrdinaryHistoryDayClass && entry.Value == 1 &&
            entry.Seats.Length >= 2 && entry.Seats[0] != seat && entry.Seats[1] != seat);

        Multiply(125, row125Applies);
        bool row126Applies = social.HasDailyAcceptedReceived(recipient, (int)CampusAction.BreakUp);

        Multiply(126, row126Applies);
        bool row127Applies = social.HasHistoryEvent(
            recipient,
            73,
            0,
            2,
            recipient);

        Multiply(127, row127Applies);
        bool row128Applies = PairHistory(recipient, 23, 25)
                .Any(
                    entry => entry.Class < OrdinaryHistoryDayClass && entry.Value != 0);

        Multiply(128, row128Applies);
        for (int type = 0; type < 2; type++)
        {
            for (int response = 0; response < 2; response++)
            {
                int coefficientRow2 = 129 + type * 2 + response;
                int historyEvent = 59 + type;
                bool coefficientApplies2 = social.HasHistoryEvent(
                    seat,
                    historyEvent,
                    response,
                    null,
                    -1,
                    seat,
                    recipient);

                Multiply(coefficientRow2, coefficientApplies2);
            }
        }

        for (int kind = 0; kind < OrdinaryRecipientGradeCount; kind++)
        {
            int coefficientRow3 = 133 + kind;
            bool coefficientApplies3 = (kind != 2 || actor.Club == member.Club) && social.Grade(seat, kind) <= social.Grade(recipient, kind) - OrdinaryRecipientGradeGap;

            Multiply(coefficientRow3, coefficientApplies3);
        }

        bool row136Applies = social.OrdinaryAssessmentGrade(recipient, week) == 5;

        Multiply(136, row136Applies);
        bool row138Applies = social.History(seat, 22).Any(
            entry => entry.Class == OrdinaryHistoryDayClass && entry.Value == 0 && entry.Matches(seat, recipient));

        Multiply(138, row138Applies);
        bool row139Applies = PairHistory(seat, 24, 26)
                .Any(
                    entry => entry.Class < OrdinaryHistoryDayClass && entry.Value != recipient);

        Multiply(139, row139Applies);
        bool row140Applies = lover && social.HasHistorySeat(
            recipient,
            7,
            2,
            seat);

        Multiply(140, row140Applies);
        bool row141Applies = love == 0 && social.DailyConversation(seat, recipient, (int)CampusAction.PublicSlap).Total != 0;

        Multiply(141, row141Applies);
        for (int kind = 0; kind < OrdinaryRecipientGradeCount; kind++)
        {
            int coefficientRow4 = 142 + kind * 2;
            int absencePeriod = 3 + kind * 2;
            bool coefficientApplies4 = social.HasHistoryEvent(
                recipient,
                44,
                absencePeriod,
                2);

            Multiply(coefficientRow4, coefficientApplies4);
        }

        bool row153Applies = social.HasHistoryEvent(
            seat,
            61,
            1,
            null,
            -1,
            seat,
            recipient);

        Multiply(153, row153Applies);
        bool row154Applies = social.HasHistoryEvent(
            seat,
            61,
            1,
            null,
            recipient,
            seat);

        Multiply(154, row154Applies);
        bool row156Applies = Affinity(seat, recipient, social) < 2 && social.HasHistoryEvent(
            seat,
            62,
            1,
            null,
            -1,
            seat,
            recipient);

        Multiply(156, row156Applies);
        bool row157Applies = roster.Any(
            other => social.RelationshipLevel(seat, other, 0) == 0 && social.RelationshipLevel(other, recipient, 1) == 0);

        Multiply(157, row157Applies);
        bool row158Applies = love == 0;

        Multiply(158, row158Applies);
        bool row160Applies = social.HasDailyAcceptedSent(recipient, (int)CampusAction.Encourage);

        Multiply(160, row160Applies);
        bool row161Applies = social.HasDailyAcceptedSent(recipient, (int)CampusAction.Calm);

        Multiply(161, row161Applies);
        bool row162Applies = social.HasHistoryEvent(
            seat,
            59,
            1,
            null,
            seat,
            -1,
            recipient);

        Multiply(162, row162Applies);
        bool row163Applies = social.HasHistoryEvent(
            seat,
            60,
            1,
            null,
            seat,
            -1,
            recipient);

        Multiply(163, row163Applies);
        bool row164Applies = social.HasDailyAcceptedSent(recipient, (int)CampusAction.ForceEncounter) || roster.Any(
            other => social.DailyConversation(recipient, other, (int)CampusAction.ForceEncounter).Total != 0);

        Multiply(164, row164Applies);
        bool row165Applies = social.HasHistoryEvent(
            seat,
            63,
            1,
            null,
            seat,
            -1,
            recipient);

        Multiply(165, row165Applies);
        bool row166Applies = social.HasHistoryEvent(
            seat,
            63,
            1,
            null,
            seat,
            recipient);

        Multiply(166, row166Applies);
        bool row167Applies = social.HasHistoryEvent(
            seat,
            64,
            null,
            null,
            -1,
            seat,
            recipient);

        Multiply(167, row167Applies);
        bool row168Applies = social.DailyConversation(recipient, seat, (int)CampusAction.Confess).Total != 0;

        Multiply(168, row168Applies);
        bool row169Applies = love == 0 && social.HasDailyReceived(recipient, (int)CampusAction.Confess);

        Multiply(169, row169Applies);
        bool row170Applies = roster.Any(
            other => social.RelationshipLevel(seat, other, 0) == 0 && social.DailyConversation(recipient, other, (int)CampusAction.Confess).Total != 0);

        Multiply(170, row170Applies);
        bool row171Applies = social.HasHistoryEvent(
            seat,
            63,
            1,
            null,
            seat,
            recipient,
            seat);

        Multiply(171, row171Applies);
        if (action is not ((int)CampusAction.StudyAtHome or (int)CampusAction.Confess or (int)CampusAction.ForceEncounter or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool row286Applies = social.HasTrait(seat, 25) && social.HasOtherLover(seat, recipient) && !lover;

            Multiply(286, row286Applies);
            bool row287Applies = social.HasTrait(seat, 25) && (love >= 2 || !highest);

            Multiply(287, row287Applies);
            bool row288Applies = virtue == 2 && love == 2;

            Multiply(288, row288Applies);
            bool row289Applies = virtue > 2 && love != 0;

            Multiply(289, row289Applies);
            bool row290Applies = virtue == 2 && social.HasOtherLover(recipient, seat);

            Multiply(290, row290Applies);
            bool row291Applies = virtue > 2 && social.HasOtherLover(recipient, seat);

            Multiply(291, row291Applies);
        }
        if (action is not ((int)CampusAction.StudyAtHome or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool row299Applies = social.HasTrait(seat, 5) && love != 0;

            Multiply(299, row299Applies);
        }

        bool row301Applies = social.HasTrait(seat, 5) && social.RelationshipCount(seat, recipient, 3) <= social.RelationshipCount(seat, recipient, 0);

        Multiply(301, row301Applies);
        bool row302Applies = social.RelationshipLevel(recipient, seat, 0) == 2 && social.RelationshipLevel(recipient, seat, 1) == 2;

        Multiply(302, row302Applies);
        bool row310Applies = recipientActivity.Flag2D || recipientActivity.Flag2E;

        Multiply(310, row310Applies);
        if (action is not ((int)CampusAction.StudyAtHome or (int)CampusAction.Confess or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool row312Applies = social.DailyConversation(seat, recipient, action).Refusals != 0;

            Multiply(312, row312Applies);
        }

        if (action is not ((int)CampusAction.Confess or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            for (int row = 313; row <= 315; row++)
            {
                global::CampusSocialState receiverSocial = social;
                int computedOwnerSeat = seat;
                int computedOtherSeat = recipient;
                int computedNativeByteOffset = 0x18 + row - 313;
                bool coefficientApplies5 = receiverSocial.HasOpinionFlag(computedOwnerSeat, computedOtherSeat, computedNativeByteOffset);

                Multiply(row, coefficientApplies5);
            }

            bool row316Applies = social.HasOpinionFlag(seat, recipient, 0x23);

            Multiply(316, row316Applies);
        }
        if (action is not ((int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool row317Applies = social.HasOpinionFlag(seat, recipient, 0x3e) && virtue < 2;

            Multiply(317, row317Applies);
        }

        bool row318Applies = social.HasOpinionFlag(seat, recipient, 0x26);

        Multiply(318, row318Applies);
        if (action is not ((int)CampusAction.StudyAtHome or (int)CampusAction.Confess or (int)CampusAction.ForceEncounter or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool row319Applies = orientation == 0;

            Multiply(319, row319Applies);
        }

        bool row320Applies = !social.History(seat, 4).Any() || !social.History(recipient, 4).Any();

        Multiply(320, row320Applies);
        bool row321Applies = actorActivity.Activity68 == recipient;

        Multiply(321, row321Applies);
        bool row322Applies = social.HasTrait(seat, 35) && social.HasTrait(recipient, 28);

        Multiply(322, row322Applies);
        bool row323Applies = social.HasTrait(seat, 35) && social.HasHistoryEvent(
            seat,
            66,
            null,
            null,
            recipient,
            seat);

        Multiply(323, row323Applies);
        bool row324Applies = social.HasHistorySeat(
            seat,
            48,
            2,
            recipient);

        Multiply(324, row324Applies);
        bool row329Applies = virtue == 3 && Affinity(seat, recipient, social) < 2 && social.RelationshipCount(seat, recipient, 0) < social.RelationshipCount(seat, recipient, 1);

        Multiply(329, row329Applies);
        bool row330Applies = virtue == 4 && Affinity(seat, recipient, social) < 2 && social.RelationshipCount(seat, recipient, 0) < social.RelationshipCount(seat, recipient, 1);

        Multiply(330, row330Applies);
        if (social.HasTrait(seat, 20) && social.RelationshipLevel(seat, recipient, 2) == 2 && social.RelationshipLevel(seat, recipient, 3) == 2)
        {
            bool row331Applies = actor.Club == member.Club;

            Multiply(331, row331Applies);
            bool row332Applies = social.IsIntroductionBottomThree(recipient);

            Multiply(332, row332Applies);
            bool row333Applies = social.Sociability(recipient) < 2;

            Multiply(333, row333Applies);
            bool row334Applies = listener is { } from && social.RelationshipLevel(from, recipient, 0) == 0;

            Multiply(334, row334Applies);
        }
        bool row343Applies = social.HasTrait(recipient, 30);

        Multiply(343, row343Applies);
        bool row344Applies = social.HasTrait(recipient, 26) || social.HasTrait(recipient, 34);

        Multiply(344, row344Applies);
        bool row347Applies = false;
        if (listener is { } other)
        {
            bool listenerSameGender = details.Roster[other].Gender == member.Gender;
            row347Applies = OrientationPair(other, listenerSameGender, social) < 0;
        }

        Multiply(347, row347Applies);
        bool row348Applies = seat == details.PlayerSeat && Setting("pc_auto_mode");

        Multiply(348, row348Applies);
        bool row355Applies = social.OrdinaryRecipient355(seat, recipient);

        Multiply(355, row355Applies);
        bool row357Applies = LinkedTo(recipientActivity, seat);

        Multiply(357, row357Applies);
        bool row358Applies = roster.Any(
            other =>
            {
                if (other == seat || other == recipient)

                    return false;

                var activity = social.AiActivity(other);

                return LinkedTo(activity, recipient);
            });

        Multiply(358, row358Applies);
        bool row359Applies = recipientActivity.State == (int)CampusAiState.NativeTask4 && recipientActivity.ControllerTargetSeat is { } approaching && approaching != seat ||
            recipientActivity.Action == OrdinaryRecipientLinkedOperation && recipientActivity.Operation107TargetSeat is { } operationTarget && operationTarget != seat;

        Multiply(359, row359Applies);
        Multiply(360, apology.Row360);

        return;

        IEnumerable<CampusSocialEvent> PairHistory(int owner, int firstType, int secondType)
        {
            var firstHistory = social.History(owner, firstType);
            var secondHistory = social.History(owner, secondType);

            return firstHistory.Concat(secondHistory);
        }

        void Multiply(int row, bool applies)
        {
            Flag(flags, row, applies);
        }

        static bool LinkedTo(CampusAiActivity activity, int target)
        {
            return activity.State == (int)CampusAiState.NativeTask4 && activity.ControllerTargetSeat == target ||
                    activity.Action == OrdinaryRecipientLinkedOperation && activity.Operation107TargetSeat == target;
        }
    }
}
