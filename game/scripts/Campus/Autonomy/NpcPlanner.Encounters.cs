internal sealed partial class NpcPlanner
{
    // 0x583EF0 applies these options when building the autonomous action list.
    private static bool IsEncounterEnabled(int action)
    {
        return action switch
        {
            36 => !Setting("disable_commands"),
            38 => !Setting("disable_commands") && !Setting("disable_sexual_acts_outside_scenes"),
            47 => !Setting("disable_close_contact"),
            48 => !Setting("disable_intimate_actions"),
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
        // The remaining stock 05_02 factors for these four actions are emitted by 0x57B1E0.
        var roster = details.Roster.Keys.Where(
            other => other != seat).ToArray();
        int virtue = social.Virtue(seat);
        Multiply(93, social.HasTrait(seat, 35));
        if (virtue is 3 or 4)
        {
            Flag(flags, 150 + virtue, true);
        }

        Multiply(212, social.HasDailyAcceptedReceived(seat, 9));
        if (action is 36 or 38)
        {
            bool scheming = social.HasTrait(seat, 28);
            Multiply(208, !scheming);
            Multiply(
                233,
                scheming && roster.Any(
                    other => social.HasTrait(other, 35)));

            return;
        }

        var lovers = roster.Where(
            other => social.HasLover(seat, other)).ToArray();
        bool strongLove = roster.Any(
            other => social.RelationshipLevel(seat, other, 0) == 0);
        Multiply(
            168,
            roster.Any(
                other => AcceptedRecently(other, 47)));
        Multiply(
            170,
            subjects.Count(
                other => other.Seat != seat && other.Room == room) == 1);
        Multiply(204, strongLove);
        Multiply(
            205,
            roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 1));
        if (action == 47)
        {
            Multiply(
                167,
                roster.Any(
                    other => AcceptedRecently(other, 46)));
            Multiply(
                227,
                lovers.Any(
                    other => social.DailyConversation(seat, other, 47).Acceptances == 0 &&
                social.DailyConversation(other, seat, 47).Acceptances == 0));
            Multiply(
                229,
                lovers.Any(
                    other => !AcceptedRecently(other, 45) && !AcceptedRecently(other, 46) &&
                !AcceptedRecently(other, 47) && !AcceptedRecently(other, 70) &&
                !Enumerable.Range(84, 3).Any(
                    id => social.HasRecentAction(seat, other, id) ||
                    social.HasRecentAction(other, seat, id))));

            return;
        }

        Multiply(16, details.Roster[seat].Gender != 0 && virtue > 2 && social.CycleRisk(seat, details.CycleDay) == 2);
        Multiply(
            177,
            roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 0 &&
            social.HasHistoryEvent(
                other,
                8,
                null,
                1,
                seat)));
        Multiply(
            180,
            roster.Any(
                other => social.DailyConversation(seat, other, 89).Total != 0));
        Multiply(192, social.HasHistoryEvent(
            seat,
            53,
            null,
            1));
        Multiply(
            199,
            social.History(seat, 47)
                .Where(
                    entry => entry.Class < 3)
                .Sum(
                    entry => entry.Value) > 299);
        Multiply(210, seat == ClassSaves.SeatCount - 1 && virtue > 1);
        Multiply(
            224,
            lovers.Any(
                other => social.EncounterTargetState(seat, other).PairCount == 0));
        Multiply(
            228,
            lovers.Any(
                other => social.EncounterTargetState(seat, other).ContactCount == 0));
        Multiply(237, social.HasTrait(seat, 5) && !strongLove);
        Multiply(255, mood != 6);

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
        // The remaining stock 05_03 factors for these actions come from 0x57E960.
        int recipient = target.Seat;
        bool sameGender = details.Roster[seat].Gender == details.Roster[recipient].Gender;
        int orientation = OrientationPair(seat, sameGender, social);
        Multiply(1, recipient == details.PlayerSeat);
        Multiply(28, !social.HasTrait(recipient, 35));
        Multiply(29, orientation < 0);
        if (action is 36 or 38)
        {
            Multiply(
                203,
                social.History(seat, 66).Any(
                    entry => entry.Value > 0 && entry.Matches(seat, recipient)));
        }

        if (action is 38 or 47 or 48)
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
            Multiply(279, social.DailyConversation(recipient, seat, 9).Acceptances != 0);
            Multiply(286, singleMinded && actorHasLover && !lover);
            Multiply(287, singleMinded && !(love < 2 && rank));
            Multiply(288, virtue == 2 && love == 2);
            Multiply(289, virtue > 2 && love != 0);
            Multiply(290, virtue == 2 && targetHasOtherLover);
            Multiply(291, virtue > 2 && targetHasOtherLover);
            Multiply(319, orientation == 0);
            if (action == 38)
            {
                return;
            }

            var history = social.EncounterTargetState(seat, recipient);
            bool indecisive = social.HasTrait(seat, 26);
            bool hadTouchToday = social.DailyConversation(seat, recipient, 47).Acceptances != 0 ||
                social.DailyConversation(recipient, seat, 47).Acceptances != 0;
            Multiply(34, orientation < 0 && OrientationPair(recipient, sameGender, social) < 0);
            Multiply(38, social.HasHistorySeat(
                seat,
                49,
                2,
                recipient));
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
            Multiply(41, virtue == 2 && love > 1);
            Multiply(42, virtue == 3 && love != 0);
            Multiply(43, virtue == 3 && !lover && love != 0);
            Multiply(44, virtue == 4 && (love != 0 || !rank));
            Multiply(45, virtue == 4 && (!lover || love != 0 || !rank));
            Multiply(92, indecisive && love < 2 && rank);
            Multiply(93, indecisive && love < 2 && previousRank);
            Multiply(216, love == 0 && rank);
            Multiply(228, social.DailyConversation(recipient, seat, 46).Acceptances != 0);
            Multiply(229, social.DailyConversation(recipient, seat, 47).Acceptances != 0);
            Multiply(248, virtue >= 3 && !lover && (actorHasLover || targetHasOtherLover || social.HasLover(recipient, seat)));
            Multiply(299, social.HasTrait(seat, 5) && love != 0);
            if (action == 47)
            {
                Multiply(295, lover && !hadTouchToday);

                return;
            }

            Multiply(35, history.AgreementTo == 0);
            Multiply(36, history.AgreementTo is > 0);
            Multiply(37, history.AgreementFrom is not null);
            Multiply(221, virtue == 2 && history.DaysLovers == 0 && history.PairCount == 0);
            Multiply(222, virtue == 3 && history.DaysLovers < 2 && history.PairCount == 0);
            Multiply(223, virtue == 4 && history.DaysLovers < 5 && history.PairCount == 0);
            Multiply(224, history.Compatibility is >= 400 and <= 699);
            Multiply(225, history.Compatibility >= 700);
            Multiply(
                233,
                history.PairCount == 0 && love < 2 && rank &&
                social.DailyConversation(seat, recipient, 89).Total == 0 &&
                details.Roster.Keys.Any(
                    other => social.DailyConversation(seat, other, 89).Total != 0));
            Multiply(251, love == 0 && social.HasHistorySeat(
                recipient,
                53,
                2,
                seat));
            Multiply(252, love == 0 && social.HasHistorySeat(
                seat,
                53,
                2,
                recipient));
            Multiply(253, love == 0 && social.HasHistoryEvent(
                recipient,
                53,
                1,
                null,
                seat));
            Multiply(254, love == 0 && social.HasHistoryEvent(
                recipient,
                27,
                null,
                null,
                seat));
            Multiply(255, love == 0 && social.HasHistoryEvent(
                recipient,
                8,
                null,
                2,
                seat));
            Multiply(256, love == 0 && social.HasHistoryEvent(
                seat,
                8,
                null,
                2,
                recipient));
            Multiply(
                257,
                (virtue < 3 || love < 2) && social.Virtue(recipient) == 0 && details.Roster.Keys.Count(
                    other =>
                social.EncounterTargetState(recipient, other).ContactCount != 0) > 2);
            Multiply(269, social.HasHistorySeat(
                seat,
                48,
                1,
                recipient));
            Multiply(296, lover && history.ContactCount == 0);
            Multiply(297, !lover && history.PairCount != 0 && history.ContactCount == 0);
            Multiply(298, social.HasTrait(seat, 13) && !social.HasHistoryEvent(
                seat,
                47,
                null,
                1));
            Multiply(312, social.DailyConversation(seat, recipient, action).Refusals != 0);
            Multiply(316, social.HasOpinionFlag(seat, recipient, 0x23));
            Multiply(317, social.HasOpinionFlag(seat, recipient, 0x3e) && virtue < 2);
            Multiply(338, social.Virtue(recipient) > 2);
            Multiply(346, social.HasTrait(seat, 13) && history.PairCount == 0);
        }

        return;

        void Multiply(int row, bool applies)
        {
            Flag(flags, row, applies);
        }
    }
}
