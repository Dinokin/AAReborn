using AAReborn.Characters;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private const int OrdinaryHistoryPopularityGap = 4;
    private const int OrdinaryHistoryHighPopularityTier = 4;
    private const int OrdinaryHistoryMiddleGrade = 4;
    private const int OrdinaryHistoryHighGrade = 7;
    private const int OrdinaryHistoryUpperClubMinimum = 5;
    private const int OrdinaryHistoryClubLimit = 8;
    private const int OrdinaryHistoryShortLoverDelay = 2;
    private const int OrdinaryHistoryLongLoverDelay = 5;
    private const int OrdinaryHistoryMediumCompatibility = 400;
    private const int OrdinaryHistoryHighCompatibility = 700;
    private const int OrdinaryHistoryAffectionCount = 4;
    private const int OrdinaryHistoryDayClass = 3;
    private const int OrdinaryHistoryAxisCount = 4;
    private const int OrdinaryHistoryStrongValueBoundary = 199;

    // Remaining directly represented history/reservation predicates in57E960.
    // These flags are independent of the selected05_03 coefficient column.
    private void EmitOrdinaryHistoryFlags(
        SortedSet<int> coefficientRows,
        int action,
        int actorSeat,
        NpcCandidate target,
        int? listener,
        CampusPeriod period,
        ClassData details,
        CampusSocialState social)
    {
        int recipient = target.Seat;
        int love = social.RelationshipLevel(actorSeat, recipient, 0);
        int like = social.RelationshipLevel(actorSeat, recipient, 1);
        bool lover = social.HasLover(actorSeat, recipient);
        var roster = details.Roster.Keys;
        var matrixSeats = Enumerable.Range(0, GameSession.SeatCount);
        var (highest, _) = LoveRanks(
            actorSeat,
            recipient,
            social);
        int tier = social.PopularityTier(recipient);
        int highestTier = 0;
        int secondTier = 0;
        foreach (int other in roster.Order())
        {
            int otherPopularityTier = social.PopularityTier(other);
            if (highestTier < otherPopularityTier)
            {
                highestTier = otherPopularityTier;
            }

            if (secondTier < otherPopularityTier && otherPopularityTier < highestTier)
            {
                secondTier = otherPopularityTier;
            }
        }
        bool hasDatePromiseWithRecipient = social.HasDatePromise(actorSeat, recipient);

        AddCoefficientRowIf(coefficientRows, 30, hasDatePromiseWithRecipient);
        bool lacksOutgoingReservationToRecipient = !social.HasOrdinaryReservationTo(actorSeat, recipient);

        AddCoefficientRowIf(coefficientRows, 53, lacksOutgoingReservationToRecipient);
        bool affableWithHighestPrimaryLikeRecipient = social.HasTrait(actorSeat, 1) && HasPrimaryAxis(
            social,
            actorSeat,
            recipient,
            1) &&
            roster.All(
                other => other == actorSeat || social.RelationshipCount(actorSeat, other, 1) <= social.RelationshipCount(actorSeat, recipient, 1));

        AddCoefficientRowIf(coefficientRows, 55, affableWithHighestPrimaryLikeRecipient);
        bool affableWithStrongLikeAndNonneutralHate = social.HasTrait(actorSeat, 1) && like == 0 && social.RelationshipLevel(actorSeat, recipient, 3) < 2;

        AddCoefficientRowIf(coefficientRows, 56, affableWithStrongLikeAndNonneutralHate);
        bool tsundereWithPrimaryAndReciprocalSecondaryLoveOrHate = social.HasTrait(actorSeat, 5) && (HasPrimaryAxis(
            social,
            actorSeat,
            recipient,
            0) || HasPrimaryAxis(
                social,
                actorSeat,
                recipient,
                3)) &&
            (HasSecondaryAxis(
                social,
                recipient,
                actorSeat,
                0) || HasSecondaryAxis(
                    social,
                    recipient,
                    actorSeat,
                    3));

        AddCoefficientRowIf(coefficientRows, 61, tsundereWithPrimaryAndReciprocalSecondaryLoveOrHate);
        int orientationActorSeat = actorSeat;
        bool sameGenderForOrientation = details.Roster[actorSeat].Gender == details.Roster[recipient].Gender;
        int orientation = OrientationPair(orientationActorSeat, sameGenderForOrientation, social);
        bool trendyWithTopPopularityAndReducedOrientationMatch = social.HasTrait(actorSeat, 7) && orientation < 1 && tier == highestTier;

        AddCoefficientRowIf(coefficientRows, 65, trendyWithTopPopularityAndReducedOrientationMatch);
        bool trendyWithTrackedTopOrSecondaryPopularityAndCompatibleGender = social.HasTrait(actorSeat, 7) && orientation >= 0 && (tier == highestTier || tier == secondTier);

        AddCoefficientRowIf(coefficientRows, 66, trendyWithTrackedTopOrSecondaryPopularityAndCompatibleGender);
        bool impulsiveWithMatchingMood = social.HasTrait(actorSeat, 16) && EffectiveMoodAxis(actorSeat, social) == EffectiveMoodAxis(recipient, social);

        AddCoefficientRowIf(coefficientRows, 76, impulsiveWithMatchingMood);
        bool violentFemaleActorWithMaleRecipient = social.HasTrait(actorSeat, 18) && details.Roster[actorSeat].Gender == 1 && details.Roster[recipient].Gender == 0;

        AddCoefficientRowIf(coefficientRows, 78, violentFemaleActorWithMaleRecipient);
        bool bothHaveChattyTrait = social.HasTrait(actorSeat, 22) && social.HasTrait(recipient, 22);

        AddCoefficientRowIf(coefficientRows, 85, bothHaveChattyTrait);
        bool hungryActorAndRecipientHasNotGoneToEat = social.HasTrait(actorSeat, 23) && !social.HasPeriodEventCompletion(recipient, 39);

        AddCoefficientRowIf(coefficientRows, 88, hungryActorAndRecipientHasNotGoneToEat);
        bool hasContestWinOrFightLossHistoryIncludingRecipient = new[]
            {
                30,
                25,
                23
            }.Any(
                type => social.History(actorSeat, type).Any(
                    entry => entry.Payload == 1 && OrdinaryHistoryIncludesSeat(entry, recipient)));

        AddCoefficientRowIf(coefficientRows, 95, hasContestWinOrFightLossHistoryIncludingRecipient);
        bool sameGender = details.Roster[actorSeat].Gender == details.Roster[recipient].Gender;
        bool competitiveWithMorePopularSameGenderRecipient = social.HasTrait(actorSeat, 27) && sameGender && social.PopularityTier(actorSeat) < social.PopularityTier(recipient);

        AddCoefficientRowIf(coefficientRows, 96, competitiveWithMorePopularSameGenderRecipient);
        bool competitiveWithStrongerSameGenderRecipient = social.HasTrait(actorSeat, 27) && sameGender && social.AbilityGrade(actorSeat, 0) < social.AbilityGrade(recipient, 0) && social.AbilityGrade(actorSeat, 1) < social.AbilityGrade(recipient, 1);

        AddCoefficientRowIf(coefficientRows, 97, competitiveWithStrongerSameGenderRecipient);
        bool wildWithPrimaryDislikeRecipient = social.HasTrait(actorSeat, 30) && HasPrimaryAxis(
            social,
            actorSeat,
            recipient,
            2);

        AddCoefficientRowIf(coefficientRows, 107, wildWithPrimaryDislikeRecipient);
        bool schemingWithRecipientPrimaryDislike = social.HasTrait(actorSeat, 28) && HasPrimaryAxis(
            social,
            recipient,
            actorSeat,
            2);

        AddCoefficientRowIf(coefficientRows, 108, schemingWithRecipientPrimaryDislike);
        bool recipientPopularityExceedsActorByGap = social.PopularityTier(actorSeat) <= tier - OrdinaryHistoryPopularityGap;

        AddCoefficientRowIf(coefficientRows, 137, recipientPopularityExceedsActorByGap);
        bool receivedAcceptedGetAlongRequestForFamiliarSeat = social.History(actorSeat, 62).Any(
            entry => entry.Payload == 1 && entry.Seats.Length >= 3 && entry.Seats[1] == actorSeat && Affinity(actorSeat, entry.Seats[2], social) < 2);

        AddCoefficientRowIf(coefficientRows, 155, receivedAcceptedGetAlongRequestForFamiliarSeat);
        bool recipientWasSecondInMassageToday = social.HasHistoryEvent(
            actorSeat,
            57,
            null,
            2,
            -1,
            recipient);

        AddCoefficientRowIf(coefficientRows, 183, recipientWasSecondInMassageToday);
        bool recipientWasFirstInMassageToday = social.HasHistoryEvent(
            actorSeat,
            57,
            null,
            2,
            recipient);

        AddCoefficientRowIf(coefficientRows, 181, recipientWasFirstInMassageToday);
        bool actorLedHigherOutcomeMassageBeforeToday = social.History(actorSeat, 57).Any(
            entry => entry.Class == OrdinaryHistoryDayClass && entry.Payload > 1 && entry.Matches(actorSeat));

        AddCoefficientRowIf(coefficientRows, 182, actorLedHigherOutcomeMassageBeforeToday);
        bool recipientInChangingOrActorClubRoom = IsOwnChangingRoom(target.Room, details.Roster[recipient].Gender) || target.Room == CampusSchedule.ClubRoomId(actorSeat, details);

        AddCoefficientRowIf(coefficientRows, 186, recipientInChangingOrActorClubRoom);
        bool actorWasSecondInHigherOutcomeMassageBeforeToday = social.History(actorSeat, 57).Any(
            entry => entry.Class == OrdinaryHistoryDayClass && entry.Payload > 1 && entry.Matches(-1, actorSeat));

        AddCoefficientRowIf(coefficientRows, 184, actorWasSecondInHigherOutcomeMassageBeforeToday);
        bool hasPriorDayGoHomeHistoryWithRecipient = social.History(actorSeat, 33).Any(
            entry => entry.Class == OrdinaryHistoryDayClass && OrdinaryHistoryIncludesSeat(entry, recipient));

        AddCoefficientRowIf(coefficientRows, 190, hasPriorDayGoHomeHistoryWithRecipient);
        bool hasPriorDayHomeStudyHistoryWithRecipient = social.History(actorSeat, 42).Any(
            entry => entry.Class == OrdinaryHistoryDayClass && OrdinaryHistoryIncludesSeat(entry, recipient));

        AddCoefficientRowIf(coefficientRows, 194, hasPriorDayHomeStudyHistoryWithRecipient);
        foreach (var rule in new[]
        {
            (191, 40),
            (192, 39),
            (193, 41),
            (195, 43)
        })
        {
            int coefficientRow = rule.Item1;
            bool coefficientApplies = social.History(actorSeat, rule.Item2).Any(
                entry => entry.Class == OrdinaryHistoryDayClass && OrdinaryHistoryIncludesSeat(entry, recipient));

            AddCoefficientRowIf(coefficientRows, coefficientRow, coefficientApplies);
        }

        bool recipientInsultAcceptedToday = social.DailyConversation(recipient, actorSeat, (int)CampusAction.Insult).Acceptances != 0;

        AddCoefficientRowIf(coefficientRows, 200, recipientInsultAcceptedToday);
        var actor = details.Roster[actorSeat];
        var member = details.Roster[recipient];
        int actorClubCategory = (uint)actor.Club < details.Clubs.Count ? details.Clubs[actor.Club].Category : 0;
        int recipientClubCategory = (uint)member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        if (actor.Club != member.Club)
        {
            bool physicalClubActorAndLowRecipientStrength = actorClubCategory < OrdinaryHistoryUpperClubMinimum && social.AbilityGrade(recipient, 1) < OrdinaryHistoryMiddleGrade;

            AddCoefficientRowIf(coefficientRows, 204, physicalClubActorAndLowRecipientStrength);
            bool nonphysicalClubActorAndLowRecipientIntelligence = actorClubCategory is >= OrdinaryHistoryUpperClubMinimum and < OrdinaryHistoryClubLimit && social.AbilityGrade(recipient, 0) < OrdinaryHistoryMiddleGrade;

            AddCoefficientRowIf(coefficientRows, 205, nonphysicalClubActorAndLowRecipientIntelligence);
            bool physicalClubActorAndMiddleRecipientStrength = actorClubCategory < OrdinaryHistoryUpperClubMinimum && social.AbilityGrade(recipient, 1) is >= OrdinaryHistoryMiddleGrade and < OrdinaryHistoryHighGrade;

            AddCoefficientRowIf(coefficientRows, 206, physicalClubActorAndMiddleRecipientStrength);
            bool nonphysicalClubActorAndMiddleRecipientIntelligence = actorClubCategory is >= OrdinaryHistoryUpperClubMinimum and < OrdinaryHistoryClubLimit && social.AbilityGrade(recipient, 0) is >= OrdinaryHistoryMiddleGrade and < OrdinaryHistoryHighGrade;

            AddCoefficientRowIf(coefficientRows, 207, nonphysicalClubActorAndMiddleRecipientIntelligence);
            bool physicalClubActorAndHighRecipientStrength = actorClubCategory < OrdinaryHistoryUpperClubMinimum && social.AbilityGrade(recipient, 1) >= OrdinaryHistoryHighGrade;

            AddCoefficientRowIf(coefficientRows, 208, physicalClubActorAndHighRecipientStrength);
            bool nonphysicalClubActorAndHighRecipientIntelligence = actorClubCategory is >= OrdinaryHistoryUpperClubMinimum and < OrdinaryHistoryClubLimit && social.AbilityGrade(recipient, 0) >= OrdinaryHistoryHighGrade;

            AddCoefficientRowIf(coefficientRows, 209, nonphysicalClubActorAndHighRecipientIntelligence);
            bool differentClubsShareCategory = actorClubCategory == recipientClubCategory;

            AddCoefficientRowIf(coefficientRows, 210, differentClubsShareCategory);
            bool sameOtherCategoryAndRecipientClubLarger = actorClubCategory == 7 && actorClubCategory == recipientClubCategory && roster.Count(
                other => details.Roster[other].Club == actor.Club) < roster.Count(
                    other => details.Roster[other].Club == member.Club);

            AddCoefficientRowIf(coefficientRows, 211, sameOtherCategoryAndRecipientClubLarger);
            bool recipientIsSoleClubMember = roster.Count(
                other => details.Roster[other].Club == member.Club) == 1;

            AddCoefficientRowIf(coefficientRows, 212, recipientIsSoleClubMember);
        }
        bool hasNonzeroFightResultWithRecipient = social.History(actorSeat, 30).Any(
            entry => entry.Payload != 0 && (entry.Matches(recipient) || entry.Matches(-1, recipient)));

        AddCoefficientRowIf(coefficientRows, 201, hasNonzeroFightResultWithRecipient);
        if (action is not ((int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter))
        {
            bool hasAcceptedIgnoreShowWearOrForceHistoryForRecipient = social.History(actorSeat, 66).Any(
                entry => entry.Payload > 0 && entry.Matches(actorSeat, recipient));

            AddCoefficientRowIf(coefficientRows, 203, hasAcceptedIgnoreShowWearOrForceHistoryForRecipient);
        }

        bool recipientHasNoMutualLoveOrLike = !Enumerable.Range(0, GameSession.SeatCount).Any(
            other => (social.OrdinaryMatrixLevel(recipient, other, 0) < 2 || social.OrdinaryMatrixLevel(recipient, other, 1) < 2) &&
                (social.OrdinaryMatrixLevel(other, recipient, 0) < 2 || social.OrdinaryMatrixLevel(other, recipient, 1) < 2));

        AddCoefficientRowIf(coefficientRows, 213, recipientHasNoMutualLoveOrLike);
        bool recipientHasMutualStrongDislikeOrHate = Enumerable.Range(0, GameSession.SeatCount).Any(
            other => (social.OrdinaryMatrixLevel(recipient, other, 2) == 0 || social.OrdinaryMatrixLevel(recipient, other, 3) == 0) &&
            (social.OrdinaryMatrixLevel(other, recipient, 2) == 0 || social.OrdinaryMatrixLevel(other, recipient, 3) == 0));

        AddCoefficientRowIf(coefficientRows, 214, recipientHasMutualStrongDislikeOrHate);
        // 581DB5/581EFE load EAX15/2D immediately before the51C8C0 calls.
        bool hasBestDateHistoryWithRecipient = social.HasHistorySeat(
            actorSeat,
            21,
            int.MaxValue,
            recipient);

        AddCoefficientRowIf(coefficientRows, 215, hasBestDateHistoryWithRecipient);
        bool recipientIsStrongestLovedSeat = love == 0 && highest;

        AddCoefficientRowIf(coefficientRows, 216, recipientIsStrongestLovedSeat);
        bool stronglyLovedRecipientHasAnotherDatePromise = love == 0 && social.HasDatePromiseOnlyWithOthers(recipient, actorSeat);

        AddCoefficientRowIf(coefficientRows, 217, stronglyLovedRecipientHasAnotherDatePromise);
        foreach (var rule in new[]
        {
            (218, 12),
            (219, 9)
        })
        {
            int historyPairCoefficientRow = rule.Item1;
            bool recentHistoryPairsRecipientWithStronglyLovedSeat = social.History(actorSeat, rule.Item2).Any(
                entry => entry.Class < OrdinaryHistoryDayClass && entry.Seats.Length >= 2 &&
                (entry.Seats[0] == recipient && social.OrdinaryMatrixLevel(actorSeat, entry.Seats[1], 0) == 0 || entry.Seats[1] == recipient && social.OrdinaryMatrixLevel(actorSeat, entry.Seats[0], 0) == 0));

            AddCoefficientRowIf(coefficientRows, historyPairCoefficientRow, recentHistoryPairsRecipientWithStronglyLovedSeat);
        }

        bool hasOutingAbsenceHistoryWithRecipient = social.HasHistorySeat(
            actorSeat,
            45,
            int.MaxValue,
            recipient);

        AddCoefficientRowIf(coefficientRows, 220, hasOutingAbsenceHistoryWithRecipient);
        var pairState = social.EncounterTargetState(actorSeat, recipient);
        int virtue = social.Virtue(actorSeat);
        bool normalVirtueWithoutLoverDaysOrPairCount = virtue == 2 && pairState.DaysLovers == 0 && pairState.PairCount == 0;

        AddCoefficientRowIf(coefficientRows, 221, normalVirtueWithoutLoverDaysOrPairCount);
        bool highVirtueBelowShortLoverDelayWithoutPairCount = virtue == 3 && pairState.DaysLovers < OrdinaryHistoryShortLoverDelay && pairState.PairCount == 0;

        AddCoefficientRowIf(coefficientRows, 222, highVirtueBelowShortLoverDelayWithoutPairCount);
        bool highestVirtueBelowLongLoverDelayWithoutPairCount = virtue == 4 && pairState.DaysLovers < OrdinaryHistoryLongLoverDelay && pairState.PairCount == 0;

        AddCoefficientRowIf(coefficientRows, 223, highestVirtueBelowLongLoverDelayWithoutPairCount);
        bool hasMediumPairCompatibility = pairState.Compatibility is >= OrdinaryHistoryMediumCompatibility and < OrdinaryHistoryHighCompatibility;

        AddCoefficientRowIf(coefficientRows, 224, hasMediumPairCompatibility);
        bool hasHighPairCompatibility = pairState.Compatibility >= OrdinaryHistoryHighCompatibility;

        AddCoefficientRowIf(coefficientRows, 225, hasHighPairCompatibility);
        for (int affectionIndex = 0; affectionIndex < OrdinaryHistoryAffectionCount; affectionIndex++)
        {
            int affectionCoefficientRow = 226 + affectionIndex;
            int affectionAction = (int)CampusAction.Caress + affectionIndex;
            bool recipientInitiatedAcceptedAffectionToday = social.DailyConversation(recipient, actorSeat, affectionAction).Acceptances != 0;

            AddCoefficientRowIf(coefficientRows, affectionCoefficientRow, recipientInitiatedAcceptedAffectionToday);
        }

        bool hasPregnancyHistoryWithRecipient = social.HasHistorySeat(
            actorSeat,
            46,
            int.MaxValue,
            recipient);

        AddCoefficientRowIf(coefficientRows, 232, hasPregnancyHistoryWithRecipient);
        bool breakupRefusedWithPrimaryDislikeOrHate = social.DailyConversation(actorSeat, recipient, (int)CampusAction.BreakUp).Refusals != 0 &&
            (HasPrimaryAxis(
                social,
                actorSeat,
                recipient,
                2) || HasPrimaryAxis(
                    social,
                    actorSeat,
                    recipient,
                    3));

        AddCoefficientRowIf(coefficientRows, 231, breakupRefusedWithPrimaryDislikeOrHate);
        // 582280 loads EDX1 before51CB10 and582292 copies its preserved DL.
        bool lacksRecipientRepeatInteractionMarkerThisPeriod = !social.HasHistorySeat(
            actorSeat,
            69,
            1,
            recipient);

        AddCoefficientRowIf(coefficientRows, 236, lacksRecipientRepeatInteractionMarkerThisPeriod);
        bool recipientWitnessedActorSoloToday = social.HasHistoryEvent(
            recipient,
            8,
            null,
            2,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 234, recipientWitnessedActorSoloToday);
        bool recipientWitnessedActorEncounterToday = social.HasHistorySeat(
            recipient,
            7,
            2,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 235, recipientWitnessedActorEncounterToday);
        bool recipientHasLoverResponseWithStronglyLovedSeatToday = matrixSeats.Any(
            other => other != actorSeat && social.OrdinaryMatrixLevel(actorSeat, other, 0) == 0 && social.HasHistoryEvent(
                recipient,
                73,
                null,
                2,
                -1,
                other));

        AddCoefficientRowIf(coefficientRows, 237, recipientHasLoverResponseWithStronglyLovedSeatToday);
        bool recipientHasNoLoverResponseAsResponderToday = !social.HasHistoryEvent(
            recipient,
            73,
            null,
            2,
            -1,
            recipient);

        AddCoefficientRowIf(coefficientRows, 238, recipientHasNoLoverResponseAsResponderToday);
        bool unlovedOtherHasDateHistoryWithoutActorOrRecipient = roster.Any(
            other => other != actorSeat && social.RelationshipLevel(actorSeat, other, 0) == 0 &&
            social.History(other, 20).Any(
                entry => !OrdinaryHistoryIncludesSeat(entry, actorSeat) && !OrdinaryHistoryIncludesSeat(entry, recipient)));

        AddCoefficientRowIf(coefficientRows, 239, unlovedOtherHasDateHistoryWithoutActorOrRecipient);
        bool recipientHasNoDateHistoryIncludingActor = !social.HasHistorySeat(
            recipient,
            20,
            int.MaxValue,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 240, recipientHasNoDateHistoryIncludingActor);
        bool stronglyLovedSeatHasContactWithThirdParty = matrixSeats.Any(
            other => other != actorSeat && social.OrdinaryMatrixLevel(actorSeat, other, 0) == 0 &&
            matrixSeats.Any(
                third => third != actorSeat && third != recipient && Contact(other, third)));

        AddCoefficientRowIf(coefficientRows, 241, stronglyLovedSeatHasContactWithThirdParty);
        bool recipientHasNoContactWithOtherSeats = !matrixSeats.Any(
            other => other != actorSeat && Contact(recipient, other));

        AddCoefficientRowIf(coefficientRows, 242, recipientHasNoContactWithOtherSeats);
        bool strongAffectionWithoutRecentIgnoreShowWearOrForceFromRecipient = (love == 0 || like == 0) && !social.HasHistoryEvent(
            actorSeat,
            66,
            null,
            1,
            recipient,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 243, strongAffectionWithoutRecentIgnoreShowWearOrForceFromRecipient);
        bool strongHateWithAcceptedIgnoreShowWearOrForceFromRecipient = social.RelationshipLevel(actorSeat, recipient, 3) == 0 && social.History(actorSeat, 66).Any(
            entry => entry.Payload > 0 && entry.Matches(recipient, actorSeat));

        AddCoefficientRowIf(coefficientRows, 244, strongHateWithAcceptedIgnoreShowWearOrForceFromRecipient);
        bool recipientLatestContestHistoryExcludesActor = new[]
            {
                24,
                26
            }.Any(
                type => social.History(recipient, type).FirstOrDefault() is { } first && first.Class < 2 && !OrdinaryHistoryIncludesSeat(first, actorSeat));

        AddCoefficientRowIf(coefficientRows, 245, recipientLatestContestHistoryExcludesActor);
        bool recipientLeftFollowingActorThisPeriod = social.HasHistoryEvent(
            actorSeat,
            67,
            null,
            1,
            recipient);

        AddCoefficientRowIf(coefficientRows, 246, recipientLeftFollowingActorThisPeriod);
        bool hasPrivateDoorRefusalHistoryWithRecipientThisPeriod = social.HasHistoryEvent(
            actorSeat,
            68,
            null,
            1,
            recipient);

        AddCoefficientRowIf(coefficientRows, 247, hasPrivateDoorRefusalHistoryWithRecipientThisPeriod);
        bool highOrHighestVirtueNonloverWithLoverInvolvement = virtue >= 3 && !lover && (social.HasOtherLover(actorSeat, recipient) || social.HasOtherLover(recipient, actorSeat) || social.HasLover(recipient, actorSeat));

        AddCoefficientRowIf(coefficientRows, 248, highOrHighestVirtueNonloverWithLoverInvolvement);
        bool loverRecipientHasOtherContact = lover && matrixSeats.Any(
            other => other != actorSeat && Contact(recipient, other));

        AddCoefficientRowIf(coefficientRows, 249, loverRecipientHasOtherContact);
        bool recipientWitnessedWithActorsLoverToday = social.History(actorSeat, 7).Any(
            entry => entry.Class < OrdinaryHistoryDayClass && entry.Seats.Length >= 2 &&
            (entry.Seats[1] == recipient && social.HasLover(actorSeat, entry.Seats[0]) || entry.Seats[0] == recipient && social.HasLover(actorSeat, entry.Seats[1])));

        AddCoefficientRowIf(coefficientRows, 250, recipientWitnessedWithActorsLoverToday);
        bool highestLovedRecipientWithCheatingAnnouncedElsewhere = pairState.PairCount == 0 && love < 2 && highest &&
            social.DailyConversation(actorSeat, recipient, 89).Total == 0 &&
            details.Roster.Keys.Any(
                other => social.DailyConversation(actorSeat, other, 89).Total != 0);

        AddCoefficientRowIf(coefficientRows, 233, highestLovedRecipientWithCheatingAnnouncedElsewhere);
        bool strongLoveAndRecipientReactedToActorEncounterToday = love == 0 && social.HasHistorySeat(
            recipient,
            53,
            2,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 251, strongLoveAndRecipientReactedToActorEncounterToday);
        bool strongLoveAndActorReactedToRecipientEncounterToday = love == 0 && social.HasHistorySeat(
            actorSeat,
            53,
            2,
            recipient);

        AddCoefficientRowIf(coefficientRows, 252, strongLoveAndActorReactedToRecipientEncounterToday);
        bool strongLoveAndRecipientContinuedEncounterReaction = love == 0 && social.HasHistoryEvent(
            recipient,
            53,
            1,
            null,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 253, strongLoveAndRecipientContinuedEncounterReaction);
        bool strongLoveAndRecipientEscapedActorEncounter = love == 0 && social.HasHistoryEvent(
            recipient,
            27,
            null,
            null,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 254, strongLoveAndRecipientEscapedActorEncounter);
        bool strongLoveAndRecipientWitnessedActorSoloToday = love == 0 && social.HasHistoryEvent(
            recipient,
            8,
            null,
            2,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 255, strongLoveAndRecipientWitnessedActorSoloToday);
        bool strongLoveAndActorWitnessedRecipientSoloToday = love == 0 && social.HasHistoryEvent(
            actorSeat,
            8,
            null,
            2,
            recipient);

        AddCoefficientRowIf(coefficientRows, 256, strongLoveAndActorWitnessedRecipientSoloToday);
        bool lovedLowestVirtueRecipientHasMultipleContactSlots = love < 2 && social.Virtue(recipient) == 0 && matrixSeats.Count(
            other =>
            social.EncounterTargetState(recipient, other).ContactCount != 0) > 2;

        AddCoefficientRowIf(coefficientRows, 257, lovedLowestVirtueRecipientHasMultipleContactSlots);
        bool hasRecentUnidentifiedHistoryWithRecipient = social.HasHistorySeat(
            actorSeat,
            UnidentifiedHistoryType,
            1,
            recipient);

        AddCoefficientRowIf(coefficientRows, 269, hasRecentUnidentifiedHistoryWithRecipient);
        bool highPopularityRecipientHasNoLover = tier >= OrdinaryHistoryHighPopularityTier && tier == highestTier && !matrixSeats.Any(
            other => social.HasLover(recipient, other));

        AddCoefficientRowIf(coefficientRows, 258, highPopularityRecipientHasNoLover);
        bool recipientHasIgnoreShowWearOrForceHistoryWithThirdSeat = love != 0 && like != 0 && social.History(actorSeat, 66).Any(
            entry => entry.Seats.Length >= 2 && entry.Seats[0] == recipient && entry.Seats[1] != actorSeat &&
            (social.RelationshipLevel(actorSeat, entry.Seats[1], 0) != 0 || social.RelationshipLevel(actorSeat, entry.Seats[1], 1) != 0));

        AddCoefficientRowIf(coefficientRows, 259, recipientHasIgnoreShowWearOrForceHistoryWithThirdSeat);
        bool recipientContestHistoryIncludesStronglyLikedThirdSeatToday = new[]
            {
                24,
                26
            }.Any(
                type => social.History(recipient, type).Any(
                    entry => entry.Class < OrdinaryHistoryDayClass && entry.Seats.Take(2).Any(
                        other =>
            other != actorSeat && other != recipient && social.OrdinaryMatrixLevel(actorSeat, other, 1) == 0)));

        AddCoefficientRowIf(coefficientRows, 260, recipientContestHistoryIncludesStronglyLikedThirdSeatToday);
        bool neutralLoveAndStrongLikeWithRecipientsContactedLover = love > 1 && like == 0 && matrixSeats.Any(
            other => social.HasLover(actorSeat, other) && Contact(recipient, other));

        AddCoefficientRowIf(coefficientRows, 262, neutralLoveAndStrongLikeWithRecipientsContactedLover);
        bool loverRecipientContactsSeatNeutralInLoveOrLike = lover && matrixSeats.Any(
            other => other != actorSeat && Contact(recipient, other) &&
            (social.OrdinaryMatrixLevel(actorSeat, other, 0) > 1 || social.OrdinaryMatrixLevel(actorSeat, other, 1) > 1));

        AddCoefficientRowIf(coefficientRows, 263, loverRecipientContactsSeatNeutralInLoveOrLike);
        bool strongLoveAndLoverWitnessedActorEncounterToday = lover && love == 0 && social.HasHistorySeat(
            recipient,
            7,
            2,
            actorSeat);

        AddCoefficientRowIf(coefficientRows, 264, strongLoveAndLoverWitnessedActorEncounterToday);
        bool neutralLoveOrLikeAndRecipientContactsAnotherLover = (love > 1 || like > 1) && matrixSeats.Any(
            other => other != actorSeat && Contact(recipient, other) && matrixSeats.Any(
                third => third != actorSeat && third != recipient &&
            social.HasLover(other, third) && social.OrdinaryMatrixLevel(actorSeat, third, 1) == 0));

        AddCoefficientRowIf(coefficientRows, 265, neutralLoveOrLikeAndRecipientContactsAnotherLover);
        bool hasLostContestHistoryWithRecipientToday = new[]
            {
                23,
                25
            }.Any(
                type => social.HasHistoryEvent(
                    actorSeat,
                    type,
                    0,
                    2,
                    recipient));

        AddCoefficientRowIf(coefficientRows, 266, hasLostContestHistoryWithRecipientToday);
        bool hasWonContestHistoryWithRecipientToday = new[]
            {
                23,
                25
            }.Any(
                type => social.HasHistoryEvent(
                    actorSeat,
                    type,
                    1,
                    2,
                    recipient));

        AddCoefficientRowIf(coefficientRows, 267, hasWonContestHistoryWithRecipientToday);
        bool hasLargeCompatibilityGainWithRecipientToday = social.History(actorSeat, 47).Any(
            entry => entry.Class < OrdinaryHistoryDayClass && entry.Payload > OrdinaryHistoryStrongValueBoundary && OrdinaryHistoryIncludesSeat(entry, recipient));

        AddCoefficientRowIf(coefficientRows, 268, hasLargeCompatibilityGainWithRecipientToday);
        if (listener is { } topicRecipient)
        {
            bool recipientAskedTopicSubjectToBeLoversToday = social.DailyConversation(recipient, topicRecipient, (int)CampusAction.AskToBeLovers).Total != 0;

            AddCoefficientRowIf(coefficientRows, 270, recipientAskedTopicSubjectToBeLoversToday);
            bool recipientHasDateHistoryWithTopicSubject = social.HasHistorySeat(
                recipient,
                20,
                int.MaxValue,
                topicRecipient);

            AddCoefficientRowIf(coefficientRows, 271, recipientHasDateHistoryWithTopicSubject);
        }
        bool notPlayerRecipientWhoseEncounterInvitationActorRefusedToday = !(recipient == details.PlayerSeat && social.HasHistoryEvent(
            actorSeat,
            72,
            null,
            2,
            actorSeat,
            recipient));

        AddCoefficientRowIf(coefficientRows, 273, notPlayerRecipientWhoseEncounterInvitationActorRefusedToday);
        bool recipientIsNpcOrAutoPlayer = recipient != details.PlayerSeat || AutoPlayer;

        AddCoefficientRowIf(coefficientRows, 274, recipientIsNpcOrAutoPlayer);
        bool isNotFemaleActorToMaleRecipient = details.Roster[actorSeat].Gender != 1 || details.Roster[recipient].Gender != 0;

        AddCoefficientRowIf(coefficientRows, 277, isNotFemaleActorToMaleRecipient);
        bool recipientEncouragedFriendlinessAcceptedToday = social.DailyConversation(recipient, actorSeat, (int)CampusAction.EncourageFriendliness).Acceptances != 0;

        AddCoefficientRowIf(coefficientRows, 278, recipientEncouragedFriendlinessAcceptedToday);
        if (action is not ((int)CampusAction.ForceEncounter or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool recipientReprimandAcceptedToday = social.DailyConversation(recipient, actorSeat, (int)CampusAction.Reprimand).Acceptances != 0;

            AddCoefficientRowIf(coefficientRows, 279, recipientReprimandAcceptedToday);
        }

        bool recipientHasEvilTrait = social.HasTrait(recipient, 33);

        AddCoefficientRowIf(coefficientRows, 280, recipientHasEvilTrait);
        bool recipientIsNonschemingNpc = !social.HasTrait(recipient, 28) && recipient != details.PlayerSeat;

        AddCoefficientRowIf(coefficientRows, 281, recipientIsNonschemingNpc);
        bool actorAskedRecipientToBeLoversToday = social.DailyConversation(actorSeat, recipient, (int)CampusAction.AskToBeLovers).Total != 0;

        AddCoefficientRowIf(coefficientRows, 282, actorAskedRecipientToBeLoversToday);
        bool distinctRecipientHasDateHistoryWithActor = actorSeat != recipient && social.HasHistorySeat(
            actorSeat,
            20,
            int.MaxValue,
            recipient);

        AddCoefficientRowIf(coefficientRows, 283, distinctRecipientHasDateHistoryWithActor);
        var pair = social.EncounterTargetState(actorSeat, recipient);
        bool loverWithoutAcceptedHugToday = lover && !DailyAccepted((int)CampusAction.Hug);

        AddCoefficientRowIf(coefficientRows, 293, loverWithoutAcceptedHugToday);
        bool loverWithoutAcceptedKissVariantToday = lover && !DailyAccepted((int)CampusAction.Kiss) && !DailyAccepted(70) && !new[]
            {
                84,
                85,
                86
            }.Any(
                actionId =>
            social.HasOrdinaryDailyAction(
                actorSeat,
                recipient,
                actionId,
                true) || social.HasOrdinaryDailyAction(
                    recipient,
                    actorSeat,
                    actionId,
                    true));

        AddCoefficientRowIf(coefficientRows, 294, loverWithoutAcceptedKissVariantToday);
        bool loverWithoutAcceptedTouchToday = lover && !DailyAccepted((int)CampusAction.Touch);

        AddCoefficientRowIf(coefficientRows, 295, loverWithoutAcceptedTouchToday);
        bool loverWithoutPairContact = lover && pair.ContactCount == 0;

        AddCoefficientRowIf(coefficientRows, 296, loverWithoutPairContact);
        bool nonloverWithPairHistoryButNoContact = !lover && pair.PairCount != 0 && pair.ContactCount == 0;

        AddCoefficientRowIf(coefficientRows, 297, nonloverWithPairHistoryButNoContact);
        bool pervertedWithoutCompatibilityHistoryThisPeriod = social.HasTrait(actorSeat, 13) && !social.HasHistoryEvent(
            actorSeat,
            47,
            null,
            1);

        AddCoefficientRowIf(coefficientRows, 298, pervertedWithoutCompatibilityHistoryThisPeriod);
        bool hasNoPairHistory = pair.PairCount == 0;

        AddCoefficientRowIf(coefficientRows, 303, hasNoPairHistory);
        bool recipientReadyInEvening = period == CampusPeriod.Evening && UniformReady(recipient, period, details);

        AddCoefficientRowIf(coefficientRows, 305, recipientReadyInEvening);
        bool physicalClubRecipientWearingClubOutfit = recipientClubCategory < OrdinaryHistoryUpperClubMinimum && schoolDay?.Outfit(recipient) == 3;

        AddCoefficientRowIf(coefficientRows, 306, physicalClubRecipientWearingClubOutfit);
        bool playerRecipientHasSelfContactHistory = recipient == details.PlayerSeat && Contact(recipient, details.PlayerSeat);

        AddCoefficientRowIf(coefficientRows, 308, playerRecipientHasSelfContactHistory);
        bool lacksDatePromiseWithRecipient = !social.HasDatePromise(actorSeat, recipient);

        AddCoefficientRowIf(coefficientRows, 309, lacksDatePromiseWithRecipient);
        AddCoefficientRowIf(coefficientRows, 338, social.Virtue(recipient) > 2);
        AddCoefficientRowIf(coefficientRows, 346, social.HasTrait(actorSeat, 13) && pairState.PairCount == 0);
        bool lowestVirtueNonloverWithPairCount = social.Virtue(actorSeat) == 0 && !lover && pair.PairCount != 0;

        AddCoefficientRowIf(coefficientRows, 325, lowestVirtueNonloverWithPairCount);
        bool lowVirtueNonloverWithPairCount = social.Virtue(actorSeat) == 1 && !lover && pair.PairCount != 0;

        AddCoefficientRowIf(coefficientRows, 326, lowVirtueNonloverWithPairCount);
        bool lowestVirtueNonloverWithFormerLoverHistory = virtue == 0 && !lover && social.HasHistorySeat(
            actorSeat,
            6,
            int.MaxValue,
            recipient);

        AddCoefficientRowIf(coefficientRows, 327, lowestVirtueNonloverWithFormerLoverHistory);
        bool lowVirtueNonloverWithFormerLoverHistory = virtue == 1 && !lover && social.HasHistorySeat(
            actorSeat,
            6,
            int.MaxValue,
            recipient);

        AddCoefficientRowIf(coefficientRows, 328, lowVirtueNonloverWithFormerLoverHistory);
        bool trendyActorWithPartneredRecipient = social.HasTrait(actorSeat, 7) && Enumerable.Range(0, GameSession.SeatCount).Any(
            other => social.HasLover(recipient, other));

        AddCoefficientRowIf(coefficientRows, 335, trendyActorWithPartneredRecipient);
        bool romanticActorWithUnpartneredRecipient = social.HasTrait(actorSeat, 24) && !Enumerable.Range(0, GameSession.SeatCount).Any(
            other => social.HasLover(recipient, other));

        AddCoefficientRowIf(coefficientRows, 336, romanticActorWithUnpartneredRecipient);
        bool actorHasOtherLoverNotNeutralInHateToRecipient = roster.Any(
            other => other != recipient && social.HasLover(actorSeat, other) && social.RelationshipLevel(other, recipient, 3) < 2);

        AddCoefficientRowIf(coefficientRows, 356, actorHasOtherLoverNotNeutralInHateToRecipient);

        bool Contact(int owner, int other)
        {
            return social.EncounterTargetState(owner, other).ContactCount != 0;
        }

        bool DailyAccepted(int actionId)
        {
            return social.DailyConversation(actorSeat, recipient, actionId).Acceptances != 0 || social.DailyConversation(recipient, actorSeat, actionId).Acceptances != 0;
        }

    }

    private static bool OrdinaryHistoryIncludesSeat(CampusSocialEvent entry, int seat)
    {
        var seats = entry.Seats;
        byte encodedSeat = (byte)seat;

        return seats.Contains(encodedSeat);
    }

    private static bool HasSecondaryAxis(
        CampusSocialState social,
        int owner,
        int other,
        int axis)
    {
        int[] counts = Enumerable.Range(0, OrdinaryHistoryAxisCount)
            .Select(
                index => social.RelationshipCount(owner, other, index))
            .ToArray();
        int maximum = counts.Max();
        int second = counts.Where(
            count => count < maximum)
            .DefaultIfEmpty()
            .Max();

        return maximum > 0 && second > 0 && counts[axis] == second;
    }
}
