using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private const int PlannerGroupEncounterAction = (int)CampusAction.GroupEncounter;
    private const int GroupTargetMinimumColumns = 3;
    private const int GroupTargetColumnCount = 109;
    private readonly int _groupEncounterTargetColumn = OriginalPlannerTables.Read("05_08", Assets.Instance.ReadMember)
        .Where(
            mappingRow => mappingRow.Length >= GroupTargetMinimumColumns && mappingRow[0] == PlannerGroupEncounterAction && mappingRow[1] == 0 && mappingRow[2] >= 0 && mappingRow[2] < GroupTargetColumnCount)
        .Select(
            mappingRow => (int)mappingRow[2])
        .DefaultIfEmpty(-1)
        .First();

    internal bool AllowsGroupEncounterTarget(
        int actorSeat,
        int recipient,
        ClassData details,
        CampusSocialState social)
    {
        const int grievanceOpinionOffset = 6;
        const int ignoreRequestHistoryType = 65;
        const int completedPromisedDateHistoryType = 20;
        const int pardonHistoryType = 71;
        const int outingAbsenceMarkerHistoryType = 45;
        const int badRumorHistoryType = 60;
        const int ignoredContactHistoryType = 80;
        const int pardonHistoryMaximumClassExclusive = 2;
        const int pardonCountThreshold = 3;
        const int repeatThreshold = 2;
        const int maximumVirtue = 4;
        const int longestLoverDayThreshold = 5;
        const int firstVirtueRow = 219;
        int targetFactorColumn = _groupEncounterTargetColumn;
        string contactSetting = recipient != details.PlayerSeat ? "disable_npc_to_npc_action" :
            Setting("pc_auto_mode") ? "disable_auto_pc_action" : "disable_npc_to_pc_action";
        if (targetFactorColumn < 0 || Blocked(0, true) || Setting(contactSetting))
        {
            return false;
        }

        // 5783C0 checks each enabled factor for a literal zero, without a selection roll.
        int love = social.RelationshipLevel(actorSeat, recipient, 0);
        int like = social.RelationshipLevel(actorSeat, recipient, 1);
        int hate = social.RelationshipLevel(actorSeat, recipient, 3);
        int dislike = social.RelationshipLevel(actorSeat, recipient, 2);
        int affinity = love == 0 ? 2 : like == 0 ? 3 : love == 1 ? 4 : like == 1 ? 5 : hate < 2 ? 6 : dislike < 2 ? 7 : 8;
        if (Blocked(affinity, true))
        {
            return false;
        }

        bool hasGrievanceAgainstRecipient = social.HasOpinionFlag(actorSeat, recipient, grievanceOpinionOffset);
        if (Blocked(13, hasGrievanceAgainstRecipient))
        {
            return false;
        }

        bool hasRecentAcceptedIgnoreRequestAboutRecipient = social.HasHistoryEvent(
            actorSeat,
            ignoreRequestHistoryType,
            1,
            2,
            -1,
            actorSeat,
            recipient);
        if (Blocked(20, hasRecentAcceptedIgnoreRequestAboutRecipient))
        {
            return false;
        }

        bool hasRecentPromisedDateHistoryWithRecipient = social.HasHistorySeat(
            actorSeat,
            completedPromisedDateHistoryType,
            2,
            recipient);
        if (Blocked(31, hasRecentPromisedDateHistoryWithRecipient))
        {
            return false;
        }

        bool hasPardonedRecipientMoreThanThreeTimesRecently = social.History(actorSeat, pardonHistoryType).Any(
            pardonHistoryEvent => pardonHistoryEvent.Class < pardonHistoryMaximumClassExclusive && pardonHistoryEvent.Payload > pardonCountThreshold && pardonHistoryEvent.Matches(recipient));
        if (Blocked(51, hasPardonedRecipientMoreThanThreeTimesRecently))
        {
            return false;
        }

        var history = social.EncounterTargetState(actorSeat, recipient);
        bool sameGender = details.Roster[actorSeat].Gender == details.Roster[recipient].Gender;
        int virtue = social.Virtue(actorSeat);
        bool lover = social.HasLover(actorSeat, recipient);
        bool recipientHasOtherLover = social.HasOtherLover(recipient, actorSeat);
        bool mostLoved = details.Roster.Keys.All(
            comparisonSeat => social.RelationshipCount(actorSeat, comparisonSeat, 0) <=
            social.RelationshipCount(actorSeat, recipient, 0));
        bool actorOrientationRejectsRecipientGender = OrientationPair(actorSeat, sameGender, social) < 0;
        if (Blocked(29, actorOrientationRejectsRecipientGender))
        {
            return false;
        }

        bool hasZeroOutgoingEncounterAgreement = history.AgreementTo == 0;
        if (Blocked(35, hasZeroOutgoingEncounterAgreement))
        {
            return false;
        }

        bool zeroVirtueWithPrimaryHateForRecipient = virtue == 0 && HasPrimaryAxis(
            social,
            actorSeat,
            recipient,
            3);
        if (Blocked(39, zeroVirtueWithPrimaryHateForRecipient))
        {
            return false;
        }

        bool oneVirtueWithPrimaryDislikeOrHateForRecipient = virtue == 1 && (HasPrimaryAxis(
            social,
            actorSeat,
            recipient,
            2) ||
                HasPrimaryAxis(
                    social,
                    actorSeat,
                    recipient,
                    3));
        if (Blocked(40, oneVirtueWithPrimaryDislikeOrHateForRecipient))
        {
            return false;
        }

        bool twoVirtueWithNeutralLoveForRecipient = virtue == 2 && love == 2;
        if (Blocked(41, twoVirtueWithNeutralLoveForRecipient))
        {
            return false;
        }

        bool threeVirtueWithoutLoverOrStrongLoveForRecipient = virtue == 3 && !lover && love != 0;
        if (Blocked(43, threeVirtueWithoutLoverOrStrongLoveForRecipient))
        {
            return false;
        }

        bool maximumVirtueWithoutLoverOrHighestStrongLove = virtue == maximumVirtue && (!lover || love != 0 || !mostLoved);
        if (Blocked(45, maximumVirtueWithoutLoverOrHighestStrongLove))
        {
            return false;
        }

        bool seriousWithNoRecipientOutingAbsenceMarker = social.HasTrait(actorSeat, 14) && !social.History(recipient, outingAbsenceMarkerHistoryType).Any();
        if (Blocked(74, seriousWithNoRecipientOutingAbsenceMarker))
        {
            return false;
        }

        bool hasPassiveTrait = social.HasTrait(actorSeat, 19);
        if (Blocked(79, hasPassiveTrait))
        {
            return false;
        }

        bool hasHeardAcceptedBadRumorAboutRecipient = social.HasHistoryEvent(
            actorSeat,
            badRumorHistoryType,
            1,
            null,
            -1,
            actorSeat,
            recipient);
        if (Blocked(132, hasHeardAcceptedBadRumorAboutRecipient))
        {
            return false;
        }

        bool singlemindedWithDifferentLoverFromRecipient = social.HasTrait(actorSeat, 25) && !lover && social.HasOtherLover(actorSeat, recipient);
        if (Blocked(286, singlemindedWithDifferentLoverFromRecipient))
        {
            return false;
        }

        bool singlemindedWithNeutralLoveOrWithoutMaximumLoveCount = social.HasTrait(actorSeat, 25) && (love == 2 || !mostLoved);
        if (Blocked(287, singlemindedWithNeutralLoveOrWithoutMaximumLoveCount))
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
        var recentGroupEncounterActionCounts = social.GroupEncounterTargetHistory(actorSeat, recipient);

        if (Blocked(288, twoVirtueWithNeutralLoveForRecipient))
        {
            return false;
        }

        bool highVirtueWithoutStrongLoveForRecipient = virtue > 2 && love != 0;
        if (Blocked(289, highVirtueWithoutStrongLoveForRecipient))
        {
            return false;
        }

        bool highVirtueRecipientHasOtherLover = virtue > 2 && recipientHasOtherLover;
        if (Blocked(291, highVirtueRecipientHasOtherLover))
        {
            return false;
        }

        bool tsundereWithoutStrongLoveForRecipient = social.HasTrait(actorSeat, 5) && love != 0;
        if (Blocked(299, tsundereWithoutStrongLoveForRecipient))
        {
            return false;
        }

        bool hasRecentlyBeenIgnoredByRecipient = social.HasHistorySeat(
            actorSeat,
            ignoredContactHistoryType,
            1,
            recipient);
        if (Blocked(349, hasRecentlyBeenIgnoredByRecipient))
        {
            return false;
        }

        bool hasRepeatedGroupEncounterRefusals = recentGroupEncounterActionCounts.Refusals >= repeatThreshold;
        if (Blocked(351, hasRepeatedGroupEncounterRefusals))
        {
            return false;
        }

        bool hasRepeatedGroupEncounterAttempts = recentGroupEncounterActionCounts.Total >= repeatThreshold;
        if (Blocked(354, hasRepeatedGroupEncounterAttempts))
        {
            return false;
        }

        return true;

        bool Blocked(int coefficientRow, bool enabled)
        {
            return enabled && Factor(_targetFactors, coefficientRow, targetFactorColumn) == 0;
        }
    }

    private static bool HasPrimaryAxis(
        CampusSocialState social,
        int ownerSeat,
        int targetSeat,
        int axisIndex)
    {
        // 57E960 leaves the primary axis list empty if there is no positive second place.
        int axisCount = social.RelationshipCount(ownerSeat, targetSeat, axisIndex);
        const int relationshipAxisCount = 4;
        var counts = Enumerable.Range(0, relationshipAxisCount)
            .Select(
                comparedAxisIndex => social.RelationshipCount(ownerSeat, targetSeat, comparedAxisIndex))
            .ToArray();

        return axisCount > 0 && axisCount == counts.Max() && counts.Any(
            otherAxisCount => otherAxisCount > 0 && otherAxisCount < axisCount);
    }
}
