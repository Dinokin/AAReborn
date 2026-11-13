internal sealed partial class NpcPlanner
{
    private readonly int _groupEncounterTargetColumn = ReadTable("05_08")
        .Where(
            row => row.Length >= 3 && row[0] == 117 && row[1] == 0 && row[2] >= 0 && row[2] < 109)
        .Select(
            row => (int)row[2])
        .DefaultIfEmpty(-1)
        .First();

    internal bool AllowsGroupEncounterTarget(
        int seat,
        int recipient,
        ClassData details,
        CampusSocialState social)
    {
        int column = _groupEncounterTargetColumn;
        string contactSetting = recipient != details.PlayerSeat ? "disable_npc_to_npc_action" :
            Setting("pc_auto_mode") ? "disable_auto_pc_action" : "disable_npc_to_pc_action";
        if (column < 0 || Blocked(0, true) || Setting(contactSetting))
        {
            return false;
        }

        // 5783C0 checks each enabled factor for a literal zero, without a selection roll.
        int love = social.RelationshipLevel(seat, recipient, 0);
        int like = social.RelationshipLevel(seat, recipient, 1);
        int hate = social.RelationshipLevel(seat, recipient, 3);
        int dislike = social.RelationshipLevel(seat, recipient, 2);
        int affinity = love == 0 ? 2 : like == 0 ? 3 : love == 1 ? 4 : like == 1 ? 5 : hate < 2 ? 6 : dislike < 2 ? 7 : 8;
        if (Blocked(affinity, true) || Blocked(13, social.HasOpinionFlag(seat, recipient, 6)) ||
            Blocked(20, social.HasHistoryEvent(
                seat,
                65,
                1,
                2,
                -1,
                seat,
                recipient)) ||
            Blocked(31, social.HasHistorySeat(
                seat,
                20,
                2,
                recipient)) ||
            Blocked(
                51,
                social.History(seat, 71).Any(
                    entry => entry.Class < 2 && entry.Value > 3 && entry.Matches(recipient))))
        {
            return false;
        }

        var history = social.EncounterTargetState(seat, recipient);
        bool sameGender = details.Roster[seat].Gender == details.Roster[recipient].Gender;
        int virtue = social.Virtue(seat);
        bool lover = social.HasLover(seat, recipient);
        bool recipientHasOtherLover = social.HasOtherLover(recipient, seat);
        bool mostLoved = details.Roster.Keys.All(
            other => social.RelationshipCount(seat, other, 0) <=
            social.RelationshipCount(seat, recipient, 0));
        if (Blocked(29, OrientationPair(seat, sameGender, social) < 0) ||
            Blocked(35, history.AgreementTo == 0) ||
            Blocked(39, virtue == 0 && HasPrimaryAxis(
                social,
                seat,
                recipient,
                3)) ||
            Blocked(40, virtue == 1 && (HasPrimaryAxis(
                social,
                seat,
                recipient,
                2) ||
                HasPrimaryAxis(
                    social,
                    seat,
                    recipient,
                    3))) ||
            Blocked(41, virtue == 2 && love == 2) ||
            Blocked(43, virtue == 3 && !lover && love != 0) ||
            Blocked(45, virtue == 4 && (!lover || love != 0 || !mostLoved)))
        {
            return false;
        }

        if (Blocked(74, social.HasTrait(seat, 14) && !social.History(recipient, 45).Any()) ||
            Blocked(79, social.HasTrait(seat, 19)) ||
            Blocked(132, social.HasHistoryEvent(
                seat,
                60,
                1,
                null,
                -1,
                seat,
                recipient)) ||
            Blocked(286, social.HasTrait(seat, 25) && !lover && social.HasOtherLover(seat, recipient)) ||
            Blocked(287, social.HasTrait(seat, 25) && (love == 2 || !mostLoved)))
        {
            return false;
        }

        if (virtue is >= 2 and <= 4 && history.PairCount == 0)
        {
            int days = virtue == 4 ? 5 : virtue - 1;
            if (Blocked(219 + virtue, history.DaysLovers < days))
            {
                return false;
            }
        }
        var record = social.GroupEncounterTargetHistory(seat, recipient);

        return !Blocked(288, virtue == 2 && love == 2) &&
            !Blocked(289, virtue > 2 && love != 0) &&
            !Blocked(291, virtue > 2 && recipientHasOtherLover) &&
            !Blocked(299, social.HasTrait(seat, 5) && love != 0) &&
            !Blocked(349, social.HasHistorySeat(
                seat,
                80,
                1,
                recipient)) &&
            !Blocked(351, record.Refusals >= 2) &&
            !Blocked(354, record.Total >= 2);

        bool Blocked(int row, bool enabled)
        {
            return enabled && Factor(_targetFactors, row, column) == 0;
        }
    }

    private static bool HasPrimaryAxis(
        CampusSocialState social,
        int seat,
        int target,
        int axis)
    {
        // 57E960 leaves the primary axis list empty if there is no positive second place.
        int count = social.RelationshipCount(seat, target, axis);
        var counts = Enumerable.Range(0, 4)
            .Select(
                index => social.RelationshipCount(seat, target, index))
            .ToArray();

        return count > 0 && count == counts.Max() && counts.Any(
            value => value > 0 && value < count);
    }
}
