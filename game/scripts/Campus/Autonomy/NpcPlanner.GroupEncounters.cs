internal sealed partial class NpcPlanner
{
    private const int PlannerGroupEncounterAction = (int)CampusAction.GroupEncounter;
    private const int GroupTargetMinimumColumns = 3;
    private const int GroupTargetColumnCount = 109;
    private readonly int _groupEncounterTargetColumn = ReadTable("05_08")
        .Where(
            row => row.Length >= GroupTargetMinimumColumns && row[0] == PlannerGroupEncounterAction && row[1] == 0 && row[2] >= 0 && row[2] < GroupTargetColumnCount)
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
        const int row13OpinionOffset = 6;
        const int row20HistoryType = 65;
        const int row31HistoryType = 20;
        const int row51HistoryType = 71;
        const int row74HistoryType = 45;
        const int row132HistoryType = 60;
        const int row349HistoryType = 80;
        const int row51MaximumHistoryClassExclusive = 2;
        const int row51ValueThreshold = 3;
        const int repeatThreshold = 2;
        const int maximumVirtue = 4;
        const int longestLoverDayThreshold = 5;
        const int firstVirtueRow = 219;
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
        if (Blocked(affinity, true))
        {
            return false;
        }

        bool row13Enabled = social.HasOpinionFlag(seat, recipient, row13OpinionOffset);
        if (Blocked(13, row13Enabled))
        {
            return false;
        }

        bool row20Enabled = social.HasHistoryEvent(
            seat,
            row20HistoryType,
            1,
            2,
            -1,
            seat,
            recipient);
        if (Blocked(20, row20Enabled))
        {
            return false;
        }

        bool row31Enabled = social.HasHistorySeat(
            seat,
            row31HistoryType,
            2,
            recipient);
        if (Blocked(31, row31Enabled))
        {
            return false;
        }

        bool row51Enabled = social.History(seat, row51HistoryType).Any(
            entry => entry.Class < row51MaximumHistoryClassExclusive && entry.Value > row51ValueThreshold && entry.Matches(recipient));
        if (Blocked(51, row51Enabled))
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
        bool row29Enabled = OrientationPair(seat, sameGender, social) < 0;
        if (Blocked(29, row29Enabled))
        {
            return false;
        }

        bool row35Enabled = history.AgreementTo == 0;
        if (Blocked(35, row35Enabled))
        {
            return false;
        }

        bool row39Enabled = virtue == 0 && HasPrimaryAxis(
            social,
            seat,
            recipient,
            3);
        if (Blocked(39, row39Enabled))
        {
            return false;
        }

        bool row40Enabled = virtue == 1 && (HasPrimaryAxis(
            social,
            seat,
            recipient,
            2) ||
                HasPrimaryAxis(
                    social,
                    seat,
                    recipient,
                    3));
        if (Blocked(40, row40Enabled))
        {
            return false;
        }

        bool row41Enabled = virtue == 2 && love == 2;
        if (Blocked(41, row41Enabled))
        {
            return false;
        }

        bool row43Enabled = virtue == 3 && !lover && love != 0;
        if (Blocked(43, row43Enabled))
        {
            return false;
        }

        bool row45Enabled = virtue == maximumVirtue && (!lover || love != 0 || !mostLoved);
        if (Blocked(45, row45Enabled))
        {
            return false;
        }

        bool row74Enabled = social.HasTrait(seat, 14) && !social.History(recipient, row74HistoryType).Any();
        if (Blocked(74, row74Enabled))
        {
            return false;
        }

        bool row79Enabled = social.HasTrait(seat, 19);
        if (Blocked(79, row79Enabled))
        {
            return false;
        }

        bool row132Enabled = social.HasHistoryEvent(
            seat,
            row132HistoryType,
            1,
            null,
            -1,
            seat,
            recipient);
        if (Blocked(132, row132Enabled))
        {
            return false;
        }

        bool row286Enabled = social.HasTrait(seat, 25) && !lover && social.HasOtherLover(seat, recipient);
        if (Blocked(286, row286Enabled))
        {
            return false;
        }

        bool row287Enabled = social.HasTrait(seat, 25) && (love == 2 || !mostLoved);
        if (Blocked(287, row287Enabled))
        {
            return false;
        }

        if (virtue is >= 2 and <= maximumVirtue && history.PairCount == 0)
        {
            int days = virtue == maximumVirtue ? longestLoverDayThreshold : virtue - 1;
            int targetRow = firstVirtueRow + virtue;
            bool relationshipTooRecent = history.DaysLovers < days;
            if (Blocked(targetRow, relationshipTooRecent))
            {
                return false;
            }
        }
        var record = social.GroupEncounterTargetHistory(seat, recipient);

        bool row288Enabled = virtue == 2 && love == 2;
        if (Blocked(288, row288Enabled))
        {
            return false;
        }

        bool row289Enabled = virtue > 2 && love != 0;
        if (Blocked(289, row289Enabled))
        {
            return false;
        }

        bool row291Enabled = virtue > 2 && recipientHasOtherLover;
        if (Blocked(291, row291Enabled))
        {
            return false;
        }

        bool row299Enabled = social.HasTrait(seat, 5) && love != 0;
        if (Blocked(299, row299Enabled))
        {
            return false;
        }

        bool row349Enabled = social.HasHistorySeat(
            seat,
            row349HistoryType,
            1,
            recipient);
        if (Blocked(349, row349Enabled))
        {
            return false;
        }

        bool row351Enabled = record.Refusals >= repeatThreshold;
        if (Blocked(351, row351Enabled))
        {
            return false;
        }

        bool row354Enabled = record.Total >= repeatThreshold;
        if (Blocked(354, row354Enabled))
        {
            return false;
        }

        return true;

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
        const int relationshipAxisCount = 4;
        var counts = Enumerable.Range(0, relationshipAxisCount)
            .Select(
                index => social.RelationshipCount(seat, target, index))
            .ToArray();

        return count > 0 && count == counts.Max() && counts.Any(
            value => value > 0 && value < count);
    }
}
