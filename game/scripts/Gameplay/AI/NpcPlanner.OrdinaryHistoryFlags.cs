using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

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
    private const int OrdinaryHistoryStrongValueBoundary = 199;
    private const int OrdinaryConversationContestHistoryType = 23;
    private const int OrdinaryEncounterContestHistoryType = 25;
    private const int OrdinaryConversationContestWitnessHistoryType = 24;
    private const int OrdinaryEncounterContestWitnessHistoryType = 26;
    private const int OrdinaryFightResultHistoryType = 30;
    private const int OrdinaryContestLossPayload = 0;
    private const int OrdinaryContestWinPayload = 1;
    private const int OrdinaryContestRecentMaximumClass = 2;
    private const int OrdinaryRequestKissAction = 70;

    private sealed record OrdinaryPopularity(byte[] Tiers, int LowestTier, int HighestTier, int SecondTier);
    private readonly record struct OrdinaryHistoryRule(int Row, int HistoryType);

    private static readonly OrdinaryHistoryRule[] DailyActivityHistoryRules = [new(191, 40), new(192, 39), new(193, 41), new(195, 43)];
    private static readonly OrdinaryHistoryRule[] PairedRelationshipHistoryRules = [new(218, 12), new(219, 9)];
    private static ReadOnlySpan<int> OrdinaryContestHistoryTypes => [OrdinaryConversationContestHistoryType, OrdinaryEncounterContestHistoryType];
    private static ReadOnlySpan<int> OrdinaryKissAliases => [PlannerGoodMorningKissAction, PlannerGoodbyeKissAction, PlannerUnpromptedKissAction];
    private OrdinaryPopularity? _ordinaryPopularity;

    private OrdinaryPopularity GetOrdinaryPopularity(PlanningInputs inputs)
    {
        if (_ordinaryPopularity is not null)
            return _ordinaryPopularity;

        var tiers = new byte[GameSession.SeatCount];
        var roster = inputs.Details.Roster;
        int lowestTier = int.MaxValue;
        int highestTier = 0;
        int secondTier = 0;
        for (int seat = 0; seat < tiers.Length; seat++)
        {
            if (!roster.ContainsKey(seat))
                continue;

            int tier = inputs.Social.PopularityTier(seat);
            tiers[seat] = (byte)tier;
            lowestTier = Math.Min(lowestTier, tier);
            // A new maximum does not demote the previous maximum to second.
            if (highestTier < tier)
                highestTier = tier;
            else if (secondTier < tier && tier < highestTier)
                secondTier = tier;
        }

        return _ordinaryPopularity = new(tiers, lowestTier, highestTier, secondTier);
    }

    // Remaining directly represented history/reservation predicates in57E960.
    // These flags are independent of the selected05_03 coefficient column.
    private CampusLoveRanks EmitOrdinaryHistoryFlags(SortedSet<int> coefficientRows, RecipientEvaluation evaluation, PlanningInputs inputs, RecipientAffection affection)
    {
        var ((actorSeat, _), period, details, social) = inputs;
        var (action, target, listener, _) = evaluation;
        var (love, lover, primaryAxes) = affection;
        int recipient = target.Seat;
        RelationshipRanks? reverseRanks = null;
        int like = social.RelationshipLevel(actorSeat, recipient, 1);
        var roster = details.Roster.Keys;
        var ranks = LoveRanks(
            actorSeat,
            recipient,
            social);
        var popularity = GetOrdinaryPopularity(inputs);
        int tier = popularity.Tiers[recipient];
        int highestTier = popularity.HighestTier;
        int actorTier = popularity.Tiers[actorSeat];
        bool hasDatePromiseWithRecipient = social.HasDatePromise(actorSeat, recipient);

        AddCoefficientRowIf(coefficientRows, 30, hasDatePromiseWithRecipient);
        bool lacksOutgoingReservationToRecipient = !social.HasOrdinaryReservationTo(actorSeat, recipient);

        AddCoefficientRowIf(coefficientRows, 53, lacksOutgoingReservationToRecipient);
        bool affableWithHighestPrimaryLikeRecipient = false;
        if (social.HasTrait(actorSeat, 1) && ((primaryAxes & RelationshipAxes.Like) != 0))
        {
            int recipientLike = social.RelationshipCount(actorSeat, recipient, 1);
            affableWithHighestPrimaryLikeRecipient = roster.All(other => other == actorSeat || social.RelationshipCount(actorSeat, other, 1) <= recipientLike);
        }

        AddCoefficientRowIf(coefficientRows, 55, affableWithHighestPrimaryLikeRecipient);
        bool affableWithStrongLikeAndNonneutralHate = social.HasTrait(actorSeat, 1) && like == 0 && social.RelationshipLevel(actorSeat, recipient, 3) < 2;

        AddCoefficientRowIf(coefficientRows, 56, affableWithStrongLikeAndNonneutralHate);
        bool tsundereWithPrimaryAndReciprocalSecondaryLoveOrHate = social.HasTrait(actorSeat, 5) && ((primaryAxes & (RelationshipAxes.Love | RelationshipAxes.Hate)) != 0) &&
            (((reverseRanks ??= RankRelationshipAxes(social, recipient, actorSeat)).Secondary & (RelationshipAxes.Love | RelationshipAxes.Hate)) != 0);

        AddCoefficientRowIf(coefficientRows, 61, tsundereWithPrimaryAndReciprocalSecondaryLoveOrHate);
        bool sameGenderForOrientation = details.Roster[actorSeat].Gender == details.Roster[recipient].Gender;
        int orientation = OrientationPair(actorSeat, sameGenderForOrientation, social);
        bool trendyWithTopPopularityAndReducedOrientationMatch = social.HasTrait(actorSeat, 7) && orientation < 1 && tier == highestTier;

        AddCoefficientRowIf(coefficientRows, 65, trendyWithTopPopularityAndReducedOrientationMatch);
        bool trendyWithTrackedTopOrSecondaryPopularityAndCompatibleGender = social.HasTrait(actorSeat, 7) && orientation >= 0 && (tier == highestTier || tier == popularity.SecondTier);

        AddCoefficientRowIf(coefficientRows, 66, trendyWithTrackedTopOrSecondaryPopularityAndCompatibleGender);
        bool impulsiveWithMatchingMood = social.HasTrait(actorSeat, 16) && EffectiveMoodAxis(actorSeat, social) == EffectiveMoodAxis(recipient, social);

        AddCoefficientRowIf(coefficientRows, 76, impulsiveWithMatchingMood);
        bool violentFemaleActorWithMaleRecipient = social.HasTrait(actorSeat, 18) && details.Roster[actorSeat].Gender == 1 && details.Roster[recipient].Gender == 0;

        AddCoefficientRowIf(coefficientRows, 78, violentFemaleActorWithMaleRecipient);
        bool bothHaveChattyTrait = social.HasTrait(actorSeat, 22) && social.HasTrait(recipient, 22);

        AddCoefficientRowIf(coefficientRows, 85, bothHaveChattyTrait);
        bool hungryActorAndRecipientHasNotGoneToEat = social.HasTrait(actorSeat, 23) && !social.HasPeriodEventCompletion(recipient, 39);

        AddCoefficientRowIf(coefficientRows, 88, hungryActorAndRecipientHasNotGoneToEat);
        bool hasContestWinOrFightLossHistoryIncludingRecipient = HasWinOrFightLoss(OrdinaryFightResultHistoryType) ||
            HasWinOrFightLoss(OrdinaryEncounterContestHistoryType) || HasWinOrFightLoss(OrdinaryConversationContestHistoryType);

        AddCoefficientRowIf(coefficientRows, 95, hasContestWinOrFightLossHistoryIncludingRecipient);
        bool sameGender = details.Roster[actorSeat].Gender == details.Roster[recipient].Gender;
        bool competitiveWithMorePopularSameGenderRecipient = social.HasTrait(actorSeat, 27) && sameGender && actorTier < tier;

        AddCoefficientRowIf(coefficientRows, 96, competitiveWithMorePopularSameGenderRecipient);
        bool competitiveWithStrongerSameGenderRecipient = social.HasTrait(actorSeat, 27) && sameGender && social.AbilityGrade(actorSeat, 0) < social.AbilityGrade(recipient, 0) && social.AbilityGrade(actorSeat, 1) < social.AbilityGrade(recipient, 1);

        AddCoefficientRowIf(coefficientRows, 97, competitiveWithStrongerSameGenderRecipient);
        bool wildWithPrimaryDislikeRecipient = social.HasTrait(actorSeat, 30) && ((primaryAxes & RelationshipAxes.Dislike) != 0);

        AddCoefficientRowIf(coefficientRows, 107, wildWithPrimaryDislikeRecipient);
        bool schemingWithRecipientPrimaryDislike = social.HasTrait(actorSeat, 28) && (((reverseRanks ??= RankRelationshipAxes(social, recipient, actorSeat)).Primary & RelationshipAxes.Dislike) != 0);

        AddCoefficientRowIf(coefficientRows, 108, schemingWithRecipientPrimaryDislike);
        bool recipientPopularityExceedsActorByGap = actorTier <= tier - OrdinaryHistoryPopularityGap;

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
        foreach (var rule in DailyActivityHistoryRules)
        {
            bool coefficientApplies = social.History(actorSeat, rule.HistoryType).Any(
                entry => entry.Class == OrdinaryHistoryDayClass && OrdinaryHistoryIncludesSeat(entry, recipient));

            AddCoefficientRowIf(coefficientRows, rule.Row, coefficientApplies);
        }

        bool recipientInsultAcceptedToday = social.DailyConversation(recipient, actorSeat, (int)CampusAction.Insult).Acceptances != 0;

        AddCoefficientRowIf(coefficientRows, 200, recipientInsultAcceptedToday);
        var actor = details.Roster[actorSeat];
        var member = details.Roster[recipient];
        int actorClubCategory = (uint)actor.Club < details.Clubs.Count ? details.Clubs[actor.Club].Category : 0;
        int recipientClubCategory = (uint)member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        if (actor.Club != member.Club)
        {
            if (actorClubCategory < OrdinaryHistoryClubLimit)
            {
                bool physical = actorClubCategory < OrdinaryHistoryUpperClubMinimum;
                int grade = social.AbilityGrade(recipient, physical ? 1 : 0);
                int row = grade switch
                {
                    < OrdinaryHistoryMiddleGrade => 204,
                    < OrdinaryHistoryHighGrade => 206,
                    _ => 208
                };
                coefficientRows.Add(physical ? row : row + 1);
            }
            bool differentClubsShareCategory = actorClubCategory == recipientClubCategory;

            AddCoefficientRowIf(coefficientRows, 210, differentClubsShareCategory);
            int recipientClubCount = details.Roster.Values.Count(other => other.Club == member.Club);
            bool sameOtherCategoryAndRecipientClubLarger = actorClubCategory == 7 && actorClubCategory == recipientClubCategory && roster.Count(
                other => details.Roster[other].Club == actor.Club) < recipientClubCount;

            AddCoefficientRowIf(coefficientRows, 211, sameOtherCategoryAndRecipientClubLarger);
            AddCoefficientRowIf(coefficientRows, 212, recipientClubCount == 1);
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

        AddMatrixHistoryRows();

        // 581DB5/581EFE load EAX15/2D immediately before the51C8C0 calls.
        bool hasBestDateHistoryWithRecipient = social.HasHistorySeat(
            actorSeat,
            21,
            int.MaxValue,
            recipient);

        AddCoefficientRowIf(coefficientRows, 215, hasBestDateHistoryWithRecipient);
        bool recipientIsStrongestLovedSeat = love == 0 && ranks.Highest;

        AddCoefficientRowIf(coefficientRows, 216, recipientIsStrongestLovedSeat);
        bool stronglyLovedRecipientHasAnotherDatePromise = love == 0 && social.HasDatePromiseOnlyWithOthers(recipient, actorSeat);

        AddCoefficientRowIf(coefficientRows, 217, stronglyLovedRecipientHasAnotherDatePromise);
        foreach (var rule in PairedRelationshipHistoryRules)
        {
            bool recentHistoryPairsRecipientWithStronglyLovedSeat = social.History(actorSeat, rule.HistoryType).Any(
                entry => entry.Class < OrdinaryHistoryDayClass && entry.Seats.Length >= 2 &&
                (entry.Seats[0] == recipient && social.OrdinaryMatrixLevel(actorSeat, entry.Seats[1], 0) == 0 || entry.Seats[1] == recipient && social.OrdinaryMatrixLevel(actorSeat, entry.Seats[0], 0) == 0));

            AddCoefficientRowIf(coefficientRows, rule.Row, recentHistoryPairsRecipientWithStronglyLovedSeat);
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
            ((primaryAxes & (RelationshipAxes.Dislike | RelationshipAxes.Hate)) != 0);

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
        bool recipientLatestContestHistoryExcludesActor = LatestContestExcludesActor(OrdinaryConversationContestWitnessHistoryType) ||
            LatestContestExcludesActor(OrdinaryEncounterContestWitnessHistoryType);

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
        bool recipientWitnessedWithActorsLoverToday = social.History(actorSeat, 7).Any(
            entry => entry.Class < OrdinaryHistoryDayClass && entry.Seats.Length >= 2 &&
            (entry.Seats[1] == recipient && social.HasLover(actorSeat, entry.Seats[0]) || entry.Seats[0] == recipient && social.HasLover(actorSeat, entry.Seats[1])));

        AddCoefficientRowIf(coefficientRows, 250, recipientWitnessedWithActorsLoverToday);
        bool highestLovedRecipientWithCheatingAnnouncedElsewhere = pairState.PairCount == 0 && love < 2 && ranks.Highest &&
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
        bool strongLoveAndRecipientWitnessedActorSoloToday = love == 0 && recipientWitnessedActorSoloToday;

        AddCoefficientRowIf(coefficientRows, 255, strongLoveAndRecipientWitnessedActorSoloToday);
        bool strongLoveAndActorWitnessedRecipientSoloToday = love == 0 && social.HasHistoryEvent(
            actorSeat,
            8,
            null,
            2,
            recipient);

        AddCoefficientRowIf(coefficientRows, 256, strongLoveAndActorWitnessedRecipientSoloToday);

        bool hasRecentUnidentifiedHistoryWithRecipient = social.HasHistorySeat(
            actorSeat,
            UnidentifiedHistoryType,
            1,
            recipient);

        AddCoefficientRowIf(coefficientRows, 269, hasRecentUnidentifiedHistoryWithRecipient);

        bool recipientHasIgnoreShowWearOrForceHistoryWithThirdSeat = love != 0 && like != 0 && social.History(actorSeat, 66).Any(
            entry => entry.Seats.Length >= 2 && entry.Seats[0] == recipient && entry.Seats[1] != actorSeat &&
            (social.RelationshipLevel(actorSeat, entry.Seats[1], 0) != 0 || social.RelationshipLevel(actorSeat, entry.Seats[1], 1) != 0));

        AddCoefficientRowIf(coefficientRows, 259, recipientHasIgnoreShowWearOrForceHistoryWithThirdSeat);
        bool recipientContestHistoryIncludesStronglyLikedThirdSeatToday = ContestIncludesStronglyLikedThirdSeat(OrdinaryConversationContestWitnessHistoryType) ||
            ContestIncludesStronglyLikedThirdSeat(OrdinaryEncounterContestWitnessHistoryType);

        AddCoefficientRowIf(coefficientRows, 260, recipientContestHistoryIncludesStronglyLikedThirdSeatToday);

        bool strongLoveAndLoverWitnessedActorEncounterToday = lover && love == 0 && recipientWitnessedActorEncounterToday;

        AddCoefficientRowIf(coefficientRows, 264, strongLoveAndLoverWitnessedActorEncounterToday);

        bool hasLostContestHistoryWithRecipientToday = false;
        bool hasWonContestHistoryWithRecipientToday = false;
        foreach (int historyType in OrdinaryContestHistoryTypes)
        {
            foreach (var contest in social.History(actorSeat, historyType))
            {
                if (contest.Class > OrdinaryContestRecentMaximumClass || !contest.MatchesSeat(0, recipient))
                    continue;

                switch (contest.Payload)
                {
                    case OrdinaryContestLossPayload:
                        hasLostContestHistoryWithRecipientToday = true;
                        break;
                    case OrdinaryContestWinPayload:
                        hasWonContestHistoryWithRecipientToday = true;
                        break;
                    default:
                        continue;
                }

                if (hasLostContestHistoryWithRecipientToday && hasWonContestHistoryWithRecipientToday)
                    break;
            }

            if (hasLostContestHistoryWithRecipientToday && hasWonContestHistoryWithRecipientToday)
                break;
        }

        AddCoefficientRowIf(coefficientRows, 266, hasLostContestHistoryWithRecipientToday);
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
        bool loverWithoutAcceptedHugToday = lover && !DailyAccepted((int)CampusAction.Hug);

        AddCoefficientRowIf(coefficientRows, 293, loverWithoutAcceptedHugToday);
        bool loverWithoutAcceptedKissVariantToday = lover && !DailyAccepted((int)CampusAction.Kiss) && !DailyAccepted(OrdinaryRequestKissAction) && !HasDailyKissAlias();

        AddCoefficientRowIf(coefficientRows, 294, loverWithoutAcceptedKissVariantToday);
        bool loverWithoutAcceptedTouchToday = lover && !DailyAccepted((int)CampusAction.Touch);

        AddCoefficientRowIf(coefficientRows, 295, loverWithoutAcceptedTouchToday);
        bool loverWithoutPairContact = lover && pairState.ContactCount == 0;

        AddCoefficientRowIf(coefficientRows, 296, loverWithoutPairContact);
        bool nonloverWithPairHistoryButNoContact = !lover && pairState.PairCount != 0 && pairState.ContactCount == 0;

        AddCoefficientRowIf(coefficientRows, 297, nonloverWithPairHistoryButNoContact);
        bool pervertedWithoutCompatibilityHistoryThisPeriod = social.HasTrait(actorSeat, 13) && !social.HasHistoryEvent(
            actorSeat,
            47,
            null,
            1);

        AddCoefficientRowIf(coefficientRows, 298, pervertedWithoutCompatibilityHistoryThisPeriod);
        bool hasNoPairHistory = pairState.PairCount == 0;

        AddCoefficientRowIf(coefficientRows, 303, hasNoPairHistory);
        bool recipientReadyInEvening = period == CampusPeriod.Evening && UniformReady(recipient, period, details);

        AddCoefficientRowIf(coefficientRows, 305, recipientReadyInEvening);
        bool physicalClubRecipientWearingClubOutfit = recipientClubCategory < OrdinaryHistoryUpperClubMinimum && schoolDay?.Outfit(recipient) == 3;

        AddCoefficientRowIf(coefficientRows, 306, physicalClubRecipientWearingClubOutfit);
        bool playerRecipientHasSelfContactHistory = recipient == details.PlayerSeat && social.HasStatusSeatFlag(recipient, details.PlayerSeat);

        AddCoefficientRowIf(coefficientRows, 308, playerRecipientHasSelfContactHistory);
        AddCoefficientRowIf(coefficientRows, 309, !hasDatePromiseWithRecipient);
        AddCoefficientRowIf(coefficientRows, 338, social.Virtue(recipient) > 2);
        AddCoefficientRowIf(coefficientRows, 346, social.HasTrait(actorSeat, 13) && pairState.PairCount == 0);
        bool lowestVirtueNonloverWithPairCount = social.Virtue(actorSeat) == 0 && !lover && pairState.PairCount != 0;

        AddCoefficientRowIf(coefficientRows, 325, lowestVirtueNonloverWithPairCount);
        bool lowVirtueNonloverWithPairCount = social.Virtue(actorSeat) == 1 && !lover && pairState.PairCount != 0;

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

        bool actorHasOtherLoverNotNeutralInHateToRecipient = roster.Any(
            other => other != recipient && social.HasLover(actorSeat, other) && social.RelationshipLevel(other, recipient, 3) < 2);

        AddCoefficientRowIf(coefficientRows, 356, actorHasOtherLoverNotNeutralInHateToRecipient);

        return ranks;

        bool HasWinOrFightLoss(int historyType)
        {
            foreach (var result in social.History(actorSeat, historyType))
                if (result.Payload == OrdinaryContestWinPayload && OrdinaryHistoryIncludesSeat(result, recipient))
                    return true;

            return false;
        }

        bool LatestContestExcludesActor(int historyType)
        {
            return social.History(recipient, historyType).FirstOrDefault() is { } first && first.Class < 2 && !OrdinaryHistoryIncludesSeat(first, actorSeat);
        }

        bool ContestIncludesStronglyLikedThirdSeat(int historyType)
        {
            foreach (var contest in social.History(recipient, historyType))
            {
                if (contest.Class >= OrdinaryHistoryDayClass)
                    continue;

                var seats = contest.Seats;
                int participantCount = Math.Min(seats.Length, 2);
                for (int index = 0; index < participantCount; index++)
                {
                    int other = seats[index];
                    if (other != actorSeat && other != recipient && social.OrdinaryMatrixLevel(actorSeat, other, 1) == 0)
                        return true;
                }
            }

            return false;
        }

        bool HasDailyKissAlias()
        {
            foreach (int actionId in OrdinaryKissAliases)
                if (social.HasOrdinaryDailyAction(actorSeat, recipient, actionId) || social.HasOrdinaryDailyAction(recipient, actorSeat, actionId))
                    return true;

            return false;
        }

        void AddMatrixHistoryRows()
        {
            bool hasMutualAffection = false;
            bool hasMutualHostility = false;
            bool receivedLoverResponse = false;
            bool lovedSeatHasThirdPartyContact = false;
            bool hasOtherContact = false;
            bool recipientPartnered = false;
            bool contactedActorsLover = false;
            bool loverContactedNeutralSeat = false;
            bool contactedLoverOfLikedThird = false;
            int contactCount = 0;

            bool countContacts = love < 2 && social.Virtue(recipient) == 0;
            bool checkActorsLover = love > 1 && like == 0;
            bool checkLikedThird = love > 1 || like > 1;
            bool popular = tier >= OrdinaryHistoryHighPopularityTier && tier == highestTier;
            bool trendy = social.HasTrait(actorSeat, 7);
            bool romantic = social.HasTrait(actorSeat, 24);
            var recipientStatus = social.ActorAt(recipient)?.Status;
            for (int other = 0; other < GameSession.SeatCount; other++)
            {
                if (!hasMutualAffection && (social.OrdinaryMatrixLevel(recipient, other, 0) < 2 || social.OrdinaryMatrixLevel(recipient, other, 1) < 2))
                    hasMutualAffection = social.OrdinaryMatrixLevel(other, recipient, 0) < 2 || social.OrdinaryMatrixLevel(other, recipient, 1) < 2;
                if (!hasMutualHostility && (social.OrdinaryMatrixLevel(recipient, other, 2) == 0 || social.OrdinaryMatrixLevel(recipient, other, 3) == 0))
                    hasMutualHostility = social.OrdinaryMatrixLevel(other, recipient, 2) == 0 || social.OrdinaryMatrixLevel(other, recipient, 3) == 0;
                if ((popular || trendy || romantic) && !recipientPartnered)
                    recipientPartnered = social.HasLover(recipient, other);

                int? actorLove = null;
                if (other != actorSeat && (!receivedLoverResponse || !lovedSeatHasThirdPartyContact) && (actorLove = social.OrdinaryMatrixLevel(actorSeat, other, 0)) == 0)
                {
                    if (!receivedLoverResponse)
                        receivedLoverResponse = social.HasHistoryEvent(recipient, 73, null, 2, -1, other);
                    if (!lovedSeatHasThirdPartyContact && social.ActorAt(other) is { } loved)
                    {
                        for (int third = 0; third < GameSession.SeatCount; third++)
                        {
                            if (third == actorSeat || third == recipient || !loved.Status.HasSeatFlag(third))
                                continue;

                            lovedSeatHasThirdPartyContact = true;
                            break;
                        }
                    }
                }

                if (recipientStatus is null || !recipientStatus.HasSeatFlag(other))
                    continue;

                if (countContacts && contactCount < 3)
                    contactCount++;
                if (checkActorsLover && !contactedActorsLover)
                    contactedActorsLover = social.HasLover(actorSeat, other);
                if (other == actorSeat)
                    continue;

                hasOtherContact = true;
                if (lover && !loverContactedNeutralSeat)
                    loverContactedNeutralSeat = (actorLove ?? social.OrdinaryMatrixLevel(actorSeat, other, 0)) > 1 || social.OrdinaryMatrixLevel(actorSeat, other, 1) > 1;
                if (checkLikedThird && !contactedLoverOfLikedThird)
                {
                    for (int third = 0; third < GameSession.SeatCount; third++)
                    {
                        if (third == actorSeat || third == recipient || !social.HasLover(other, third) || social.OrdinaryMatrixLevel(actorSeat, third, 1) != 0)
                            continue;

                        contactedLoverOfLikedThird = true;
                        break;
                    }
                }
            }

            AddCoefficientRowIf(coefficientRows, 213, !hasMutualAffection);
            AddCoefficientRowIf(coefficientRows, 214, hasMutualHostility);
            AddCoefficientRowIf(coefficientRows, 237, receivedLoverResponse);
            AddCoefficientRowIf(coefficientRows, 241, lovedSeatHasThirdPartyContact);
            AddCoefficientRowIf(coefficientRows, 242, !hasOtherContact);
            AddCoefficientRowIf(coefficientRows, 249, lover && hasOtherContact);
            AddCoefficientRowIf(coefficientRows, 257, contactCount >= 3);
            AddCoefficientRowIf(coefficientRows, 258, popular && !recipientPartnered);
            AddCoefficientRowIf(coefficientRows, 262, contactedActorsLover);
            AddCoefficientRowIf(coefficientRows, 263, loverContactedNeutralSeat);
            AddCoefficientRowIf(coefficientRows, 265, contactedLoverOfLikedThird);
            AddCoefficientRowIf(coefficientRows, 335, trendy && recipientPartnered);
            AddCoefficientRowIf(coefficientRows, 336, romantic && !recipientPartnered);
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

}
