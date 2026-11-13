internal sealed partial class NpcPlanner
{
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
        int week = Math.Max(details.CycleDay - 1, 0) / 7;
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
            Multiply(1, recipient == details.PlayerSeat);
        }

        Multiply(9, !social.HasOpinionFlag(seat, recipient, 4));
        Multiply(10, !social.HasOpinionFlag(seat, recipient, 5));
        Multiply(11, social.HasOpinionFlag(seat, recipient, 4) ||
            !social.HasHistoryEvent(
                seat,
                19,
                null,
                null,
                -1,
                recipient));
        Multiply(12, apology.Row12);
        Multiply(14, social.HasOpinionFlag(seat, recipient, 7));
        Multiply(24, actor.Club == member.Club);
        if (!encounter)
        {
            Multiply(28, !social.HasTrait(recipient, 35));
        }

        if (action is not (31 or 41) && !encounter)
        {
            Multiply(29, orientation < 0);
        }

        if (action is not (31 or 41 or 47 or 48))
        {
            Multiply(34, orientation < 0 && OrientationPair(recipient, sameGender, social) < 0);
        }

        if (action is not (31 or 48))
        {
            Multiply(35, history.AgreementTo == 0);
            Multiply(36, history.AgreementTo is > 0);
            Multiply(37, history.AgreementFrom is not null);
        }
        if (action is not (31 or 47 or 48))
        {
            Multiply(38, social.HasHistorySeat(
                seat,
                49,
                2,
                recipient));
        }

        int virtue = social.Virtue(seat);
        var (highest, previous) = LoveRanks(
            seat,
            recipient,
            details,
            social);
        if (action is not (31 or 41 or 47 or 48))
        {
            Multiply(39, virtue == 0 && HasPrimaryAxis(
                social,
                seat,
                recipient,
                3));
            Multiply(40, virtue == 1 && (HasPrimaryAxis(
                social,
                seat,
                recipient,
                2) || HasPrimaryAxis(
                    social,
                    seat,
                    recipient,
                    3)));
            Multiply(41, virtue == 2 && love == 2);
            Multiply(42, virtue == 3 && love != 0);
            Multiply(44, virtue == 4 && (love != 0 || !highest));
        }
        if (action is not (31 or 47 or 48))
        {
            Multiply(43, virtue == 3 && !lover && love != 0);
            Multiply(45, virtue == 4 && (!lover || love != 0 || !highest));
        }
        Multiply(46, history.PairCount != 0);
        for (int kind = 0; kind < 3; kind++)
        {
            Multiply(47 + kind, social.Grade(recipient, kind) >= 5);
        }

        Multiply(50, period == CampusPeriod.BeforeClass && social.HasHistorySeat(
            seat,
            1,
            int.MaxValue,
            recipient));
        Multiply(
            62,
            social.HasTrait(seat, 6) && new[]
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
                    recipient)));
        Multiply(63, social.OrdinaryRecipient63(seat, recipient));
        Multiply(
            64,
            social.HasTrait(seat, 6) && social.History(seat, 66).Any(
                entry => entry.Matches(recipient) &&
            entry.Seats.Length > 1 && entry.Seats[1] != seat && Affinity(seat, entry.Seats[1], social) < 2));
        Multiply(80, social.HasTrait(seat, 20) && social.RelationshipLevel(seat, recipient, 1) < 2 && social.IntroductionPopularityTier(recipient) < 2);
        if (action is not (23 or 31 or 41 or 47 or 48) && social.HasTrait(seat, 26) && love < 2)
        {
            Multiply(92, highest);
            Multiply(93, previous);
        }
        Multiply(
            94,
            social.HasTrait(seat, 26) && social.History(seat, 24)
                .Concat(social.History(seat, 26))
                .Any(
                    entry =>
            entry.Class < 3 && entry.Seats.Length >= 2 && (entry.Seats[0] == recipient || entry.Seats[1] == recipient) &&
            social.RelationshipLevel(seat, entry.Seats[0], 0) == 0 && social.RelationshipLevel(seat, entry.Seats[1], 0) == 0));
        Multiply(110, social.HasTrait(seat, 33) && lover && history.PairCount != 0 && history.ContactCount != 0);
        Multiply(123, recipient == 24 && OrdinaryCampusTime(period, details));
        Multiply(
            120,
            seat == 24 && roster.All(
                other => social.IntroductionPopularityTier(other) >= social.IntroductionPopularityTier(recipient)));
        Multiply(
            125,
            social.History(recipient, 30).Any(
                entry => entry.Class < 3 && entry.Value == 1 &&
            entry.Seats.Length >= 2 && entry.Seats[0] != seat && entry.Seats[1] != seat));
        Multiply(126, social.HasDailyAcceptedReceived(recipient, 43));
        Multiply(127, social.HasHistoryEvent(
            recipient,
            73,
            0,
            2,
            recipient));
        Multiply(
            128,
            social.History(recipient, 23)
                .Concat(social.History(recipient, 25))
                .Any(
                    entry => entry.Class < 3 && entry.Value != 0));
        for (int type = 0; type < 2; type++)
        {
            for (int response = 0; response < 2; response++)
            {
                Multiply(129 + type * 2 + response, social.HasHistoryEvent(
                    seat,
                    59 + type,
                    response,
                    null,
                    -1,
                    seat,
                    recipient));
            }
        }

        for (int kind = 0; kind < 3; kind++)
        {
            Multiply(133 + kind, (kind != 2 || actor.Club == member.Club) && social.Grade(seat, kind) <= social.Grade(recipient, kind) - 4);
        }

        Multiply(136, social.OrdinaryAssessmentGrade(recipient, week) == 5);
        Multiply(
            138,
            social.History(seat, 22).Any(
                entry => entry.Class == 3 && entry.Value == 0 && entry.Matches(seat, recipient)));
        Multiply(
            139,
            social.History(seat, 24)
                .Concat(social.History(seat, 26))
                .Any(
                    entry => entry.Class < 3 && entry.Value != recipient));
        Multiply(140, lover && social.HasHistorySeat(
            recipient,
            7,
            2,
            seat));
        Multiply(141, love == 0 && social.DailyConversation(seat, recipient, 83).Total != 0);
        for (int kind = 0; kind < 3; kind++)
        {
            Multiply(142 + kind * 2, social.HasHistoryEvent(
                recipient,
                44,
                3 + kind * 2,
                2));
        }

        Multiply(153, social.HasHistoryEvent(
            seat,
            61,
            1,
            null,
            -1,
            seat,
            recipient));
        Multiply(154, social.HasHistoryEvent(
            seat,
            61,
            1,
            null,
            recipient,
            seat));
        Multiply(156, Affinity(seat, recipient, social) < 2 && social.HasHistoryEvent(
            seat,
            62,
            1,
            null,
            -1,
            seat,
            recipient));
        Multiply(
            157,
            roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 0 && social.RelationshipLevel(other, recipient, 1) == 0));
        Multiply(158, love == 0);
        Multiply(160, social.HasDailyAcceptedSent(recipient, 0));
        Multiply(161, social.HasDailyAcceptedSent(recipient, 1));
        Multiply(162, social.HasHistoryEvent(
            seat,
            59,
            1,
            null,
            seat,
            -1,
            recipient));
        Multiply(163, social.HasHistoryEvent(
            seat,
            60,
            1,
            null,
            seat,
            -1,
            recipient));
        Multiply(
            164,
            social.HasDailyAcceptedSent(recipient, 38) || roster.Any(
                other => social.DailyConversation(recipient, other, 38).Total != 0));
        Multiply(165, social.HasHistoryEvent(
            seat,
            63,
            1,
            null,
            seat,
            -1,
            recipient));
        Multiply(166, social.HasHistoryEvent(
            seat,
            63,
            1,
            null,
            seat,
            recipient));
        Multiply(167, social.HasHistoryEvent(
            seat,
            64,
            null,
            null,
            -1,
            seat,
            recipient));
        Multiply(168, social.DailyConversation(recipient, seat, 41).Total != 0);
        Multiply(169, love == 0 && social.HasDailyReceived(recipient, 41));
        Multiply(
            170,
            roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 0 && social.DailyConversation(recipient, other, 41).Total != 0));
        Multiply(171, social.HasHistoryEvent(
            seat,
            63,
            1,
            null,
            seat,
            recipient,
            seat));
        if (action is not (31 or 41 or 38 or 47 or 48))
        {
            Multiply(286, social.HasTrait(seat, 25) && social.HasOtherLover(seat, recipient) && !lover);
            Multiply(287, social.HasTrait(seat, 25) && (love >= 2 || !highest));
            Multiply(288, virtue == 2 && love == 2);
            Multiply(289, virtue > 2 && love != 0);
            Multiply(290, virtue == 2 && social.HasOtherLover(recipient, seat));
            Multiply(291, virtue > 2 && social.HasOtherLover(recipient, seat));
        }
        if (action is not (31 or 47 or 48))
        {
            Multiply(299, social.HasTrait(seat, 5) && love != 0);
        }

        Multiply(301, social.HasTrait(seat, 5) && social.RelationshipCount(seat, recipient, 3) <= social.RelationshipCount(seat, recipient, 0));
        Multiply(302, social.RelationshipLevel(recipient, seat, 0) == 2 && social.RelationshipLevel(recipient, seat, 1) == 2);
        Multiply(310, recipientActivity.Flag2D || recipientActivity.Flag2E);
        if (action is not (31 or 41 or 47 or 48))
        {
            Multiply(312, social.DailyConversation(seat, recipient, action).Refusals != 0);
        }

        if (action is not (41 or 47 or 48))
        {
            for (int row = 313; row <= 315; row++)
            {
                Multiply(row, social.HasOpinionFlag(seat, recipient, 0x18 + row - 313));
            }

            Multiply(316, social.HasOpinionFlag(seat, recipient, 0x23));
        }
        if (action is not (47 or 48))
        {
            Multiply(317, social.HasOpinionFlag(seat, recipient, 0x3e) && virtue < 2);
        }

        Multiply(318, social.HasOpinionFlag(seat, recipient, 0x26));
        if (action is not (31 or 41 or 38 or 47 or 48))
        {
            Multiply(319, orientation == 0);
        }

        Multiply(320, !social.History(seat, 4).Any() || !social.History(recipient, 4).Any());
        Multiply(321, actorActivity.Activity68 == recipient);
        Multiply(322, social.HasTrait(seat, 35) && social.HasTrait(recipient, 28));
        Multiply(323, social.HasTrait(seat, 35) && social.HasHistoryEvent(
            seat,
            66,
            null,
            null,
            recipient,
            seat));
        Multiply(324, social.HasHistorySeat(
            seat,
            48,
            2,
            recipient));
        Multiply(329, virtue == 3 && Affinity(seat, recipient, social) < 2 && social.RelationshipCount(seat, recipient, 0) < social.RelationshipCount(seat, recipient, 1));
        Multiply(330, virtue == 4 && Affinity(seat, recipient, social) < 2 && social.RelationshipCount(seat, recipient, 0) < social.RelationshipCount(seat, recipient, 1));
        if (social.HasTrait(seat, 20) && social.RelationshipLevel(seat, recipient, 2) == 2 && social.RelationshipLevel(seat, recipient, 3) == 2)
        {
            Multiply(331, actor.Club == member.Club);
            Multiply(332, social.IsIntroductionBottomThree(recipient));
            Multiply(333, social.Sociability(recipient) < 2);
            Multiply(334, listener is { } from && social.RelationshipLevel(from, recipient, 0) == 0);
        }
        Multiply(343, social.HasTrait(recipient, 30));
        Multiply(344, social.HasTrait(recipient, 26) || social.HasTrait(recipient, 34));
        Multiply(347, listener is { } other && OrientationPair(other, details.Roster[other].Gender == member.Gender, social) < 0);
        Multiply(348, seat == details.PlayerSeat && Setting("pc_auto_mode"));
        Multiply(355, social.OrdinaryRecipient355(seat, recipient));
        Multiply(357, LinkedTo(recipientActivity, seat));
        Multiply(
            358,
            roster.Any(
                other => other != seat && other != recipient && LinkedTo(social.AiActivity(other), recipient)));
        Multiply(359, recipientActivity.State == 4 && recipientActivity.ControllerTargetSeat is { } approaching && approaching != seat ||
            recipientActivity.Action == 107 && recipientActivity.Operation107TargetSeat is { } operationTarget && operationTarget != seat);
        Multiply(360, apology.Row360);

        return;

        void Multiply(int row, bool applies)
        {
            Flag(flags, row, applies);
        }

        static bool LinkedTo(CampusAiActivity activity, int target)
        {
            return activity.State == 4 && activity.ControllerTargetSeat == target ||
                    activity.Action == 107 && activity.Operation107TargetSeat == target;
        }
    }
}
