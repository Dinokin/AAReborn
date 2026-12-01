using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private void EmitOrdinaryActionHistoryFlags(
        SortedSet<int> coefficientRows,
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        ClassData details,
        CampusSocialState social)
    {
        const int dangerousCycleRisk = 2;
        const int outingAbsenceHistoryType = 44;
        const int fightResultHistoryType = 30;
        const int encounterWitnessHistoryType = 7;
        const int soloEncounterWitnessHistoryType = 8;
        const int compatibilityDeltaHistoryType = 47;
        const int encounterReactionHistoryType = 53;
        const int refusedEncounterInvitationHistoryType = 72;
        const int kissHistoryType = 4;
        const int scheduleHistoryClass = 3;
        const int beforeClassHistoryValue = 3;
        const int lunchHistoryValue = 5;
        const int beforeClubsTupleSeat = 7;
        const int historyMaximumClassExclusive = 3;
        const int shortHistoryMaximumClassExclusive = 2;
        const int pairSeatCount = 2;
        const int assessmentGradeMaximumExclusive = 3;
        const int lowPopularityMaximumExclusive = 2;
        const int compatibilityValueThreshold = 199;
        const int compatibilitySumThreshold = 299;
        const int firstLoverCountThreshold = 3;
        const int noLoverRosterCountThreshold = 9;
        const int requestKissAction = 70;
        const int encounterInterruptionAction = 67;
        const int concernOpinionOffset = 7;
        var roster = details.Roster.Keys;
        var lovers = Enumerable.Range(0, GameSession.SeatCount).Where(
            other => social.OrdinaryLoverFlag(actorSeat, other) != 0).ToArray();
        int virtue = social.Virtue(actorSeat);
        bool femaleActorHasHighVirtueAndDangerousCycleRisk = details.Roster[actorSeat].Gender != 0 && virtue > 2 && social.CycleRisk(actorSeat, details.CycleDay) == dangerousCycleRisk;

        AddCoefficientRowIf(coefficientRows, 16, femaleActorHasHighVirtueAndDangerousCycleRisk);
        bool closeReserved = social.OrdinaryReservedSeats(actorSeat).Any(
            other => Affinity(actorSeat, other, social) < 2);
        bool hasOutgoingReservation = social.HasOutgoingRoomReservation(actorSeat);
        bool hasOutgoingReservationWithNonneutralAffection = hasOutgoingReservation && closeReserved;

        AddCoefficientRowIf(coefficientRows, 14, hasOutgoingReservationWithNonneutralAffection);
        bool hasOutgoingReservationWithoutNonneutralAffection = hasOutgoingReservation && !closeReserved;

        AddCoefficientRowIf(coefficientRows, 15, hasOutgoingReservationWithoutNonneutralAffection);
        bool hasDate = false;
        bool strongDate = false;
        foreach (int other in roster)
        {
            if (!social.HasDatePromise(actorSeat, other))
                continue;

            hasDate = true;
            if (Affinity(actorSeat, other, social) == 0)
            {
                strongDate = true;
                break;
            }
        }
        AddCoefficientRowIf(coefficientRows, 17, strongDate);
        AddCoefficientRowIf(coefficientRows, 18, hasDate && !strongDate);
        bool singlemindedActorHasLoverWithoutNegativeAffection = social.HasTrait(actorSeat, 25) && lovers.Any(
            other => social.OrdinaryMatrixLevel(actorSeat, other, 2) > 1 && social.OrdinaryMatrixLevel(actorSeat, other, 3) > 1);

        AddCoefficientRowIf(coefficientRows, 72, singlemindedActorHasLoverWithoutNegativeAffection);
        bool nonmasochistActorReceivedInsultToday = !social.HasTrait(actorSeat, 31) && social.HasDailyReceived(actorSeat, (int)CampusAction.Insult);

        AddCoefficientRowIf(coefficientRows, 87, nonmasochistActorReceivedInsultToday);
        bool actorIsEvil = social.HasTrait(actorSeat, 33);

        AddCoefficientRowIf(coefficientRows, 89, actorIsEvil);
        bool evilActorHasLoverWithPairAndContactCounts = actorIsEvil && lovers.Any(
            other => social.EncounterTargetState(actorSeat, other) is var pair && pair.PairCount != 0 && pair.ContactCount != 0);

        AddCoefficientRowIf(coefficientRows, 90, evilActorHasLoverWithPairAndContactCounts);
        bool beforeClassHasPriorDayClassOutingAbsence = period == CampusPeriod.BeforeClass && social.History(actorSeat, outingAbsenceHistoryType).Any(
            entry => entry.Class == scheduleHistoryClass && entry.Payload == beforeClassHistoryValue);

        AddCoefficientRowIf(coefficientRows, 146, beforeClassHasPriorDayClassOutingAbsence);
        bool lunchHasPriorDayClassOutingAbsence = period == CampusPeriod.Lunch && social.History(actorSeat, outingAbsenceHistoryType).Any(
            entry => entry.Class == scheduleHistoryClass && entry.Payload == lunchHistoryValue);

        AddCoefficientRowIf(coefficientRows, 147, lunchHasPriorDayClassOutingAbsence);
        // 57D163 pushes literal tuple seat7 to51C970.
        bool beforeClubsHasPriorDayClassAbsenceWithSeatSevenFirst = period == CampusPeriod.BeforeClubs && social.History(actorSeat, outingAbsenceHistoryType).Any(
            entry => entry.Class == scheduleHistoryClass && entry.Matches(beforeClubsTupleSeat));

        AddCoefficientRowIf(coefficientRows, 148, beforeClubsHasPriorDayClassAbsenceWithSeatSevenFirst);
        bool rosterHasActorWithMultipleLovers = roster.Any(
            other => roster.Count(
                loverSeat => social.HasLover(other, loverSeat)) > 1);

        AddCoefficientRowIf(coefficientRows, 155, rosterHasActorWithMultipleLovers);
        bool stronglyLikedPeerLostFightWithoutActor = roster.Any(
            other => other != actorSeat && social.RelationshipLevel(actorSeat, other, 1) == 0 && social.History(other, fightResultHistoryType).Any(
                entry =>
            entry.Payload == 1 && entry.Seats.Length >= pairSeatCount && entry.Seats[0] != actorSeat && entry.Seats[1] != actorSeat));

        AddCoefficientRowIf(coefficientRows, 158, stronglyLikedPeerLostFightWithoutActor);
        bool hasValidWeekZeroAssessmentGrade = social.OrdinaryAssessmentGrade(actorSeat, 0) is >= 0 and < assessmentGradeMaximumExclusive;

        AddCoefficientRowIf(coefficientRows, 161, hasValidWeekZeroAssessmentGrade);
        bool loverHasNeutralLoveAndLike = lovers.Any(
            other => social.OrdinaryMatrixLevel(actorSeat, other, 0) == 2 && social.OrdinaryMatrixLevel(actorSeat, other, 1) == 2);

        AddCoefficientRowIf(coefficientRows, 163, loverHasNeutralLoveAndLike);
        bool stronglyLovedRosterMemberHasNoRosterLover = roster.Any(
            other => social.RelationshipLevel(actorSeat, other, 0) == 0 && !roster.Any(
                loverSeat => social.HasLover(other, loverSeat)));

        AddCoefficientRowIf(coefficientRows, 164, stronglyLovedRosterMemberHasNoRosterLover);
        // 577DA0: EAX is current room, ECX is seat, stack argument is gender.
        int gender = details.Roster[actorSeat].Gender;
        bool isInNativePublicActionRoomSet = actorRoom == (int)CampusRoom.Station || actorSeat < GameSession.TeacherSeat && (actorRoom is (int)CampusRoom.GymnasiumFront or (int)CampusRoom.AthleticField || actorRoom == (int)CampusRoom.MaleRestroom + gender || actorRoom == (int)CampusRoom.MaleShower + gender) || actorSeat == GameSession.TeacherSeat && actorRoom == (int)CampusRoom.JapaneseStyleRoom;

        AddCoefficientRowIf(coefficientRows, 169, isInNativePublicActionRoomSet);
        bool dayClassEncounterWitnessIncludesLover = social.History(actorSeat, encounterWitnessHistoryType).Any(
            entry => entry.Class < historyMaximumClassExclusive && entry.Seats.Take(pairSeatCount).Any(
                other => social.HasLover(actorSeat, other)));

        AddCoefficientRowIf(coefficientRows, 174, dayClassEncounterWitnessIncludesLover);
        bool introductionPopularityTierIsBelowTwo = social.PopularityTier(actorSeat) < lowPopularityMaximumExclusive;

        AddCoefficientRowIf(coefficientRows, 176, introductionPopularityTierIsBelowTwo);
        bool stronglyLovedPeerRecentlyWitnessedActorSoloEncounter = roster.Any(
            other => social.RelationshipLevel(actorSeat, other, 0) == 0 && social.HasHistoryEvent(
                other,
                soloEncounterWitnessHistoryType,
                null,
                1,
                actorSeat));

        AddCoefficientRowIf(coefficientRows, 177, stronglyLovedPeerRecentlyWitnessedActorSoloEncounter);
        bool recentSoloWitnessFirstParticipantIsStronglyLoved = social.History(actorSeat, soloEncounterWitnessHistoryType).Any(
            entry => entry.HistoryType == soloEncounterWitnessHistoryType && entry.Class < shortHistoryMaximumClassExclusive && entry.Seats.Length > 0 && social.RelationshipLevel(actorSeat, entry.Seats[0], 0) == 0);

        AddCoefficientRowIf(coefficientRows, 178, recentSoloWitnessFirstParticipantIsStronglyLoved);
        bool dayClassEncounterWitnessHasOtherSecondParticipantAndLover = social.History(actorSeat, encounterWitnessHistoryType).Any(
            entry => entry.HistoryType == encounterWitnessHistoryType && entry.Class < historyMaximumClassExclusive && entry.Seats.Length >= pairSeatCount && entry.Seats[1] != actorSeat &&
            entry.Seats.Take(pairSeatCount).Any(
                other => social.HasLover(actorSeat, other)));

        AddCoefficientRowIf(coefficientRows, 179, dayClassEncounterWitnessHasOtherSecondParticipantAndLover);
        bool hasNoOutgoingRoomReservation = !hasOutgoingReservation;

        AddCoefficientRowIf(coefficientRows, 181, hasNoOutgoingRoomReservation);
        bool hasNpcReservationInCurrentRoom = social.HasNpcRoomReservation(actorSeat, actorRoom);

        AddCoefficientRowIf(coefficientRows, 182, hasNpcReservationInCurrentRoom);
        bool newCompatibilityDeltaExceedsThreshold = social.History(actorSeat, compatibilityDeltaHistoryType).Any(
            entry => entry.Class == 0 && entry.Payload > compatibilityValueThreshold);

        AddCoefficientRowIf(coefficientRows, 200, newCompatibilityDeltaExceedsThreshold);
        bool actorRecentlyReactedToEncounter = social.HasHistoryEvent(
            actorSeat,
            encounterReactionHistoryType,
            null,
            1);

        AddCoefficientRowIf(coefficientRows, 192, actorRecentlyReactedToEncounter);
        bool dayClassCompatibilityDeltaSumExceedsThreshold = social.History(actorSeat, compatibilityDeltaHistoryType)
                .Where(
                    entry => entry.Class < historyMaximumClassExclusive)
                .Sum(
                    entry => entry.Payload) > compatibilitySumThreshold;

        AddCoefficientRowIf(coefficientRows, 199, dayClassCompatibilityDeltaSumExceedsThreshold);
        bool isOutsideOrdinaryCampusTime = !OrdinaryCampusTime(period, details);

        AddCoefficientRowIf(coefficientRows, 202, isOutsideOrdinaryCampusTime);
        bool singlemindedActorHasLover = social.HasTrait(actorSeat, 25) && lovers.Length != 0;

        AddCoefficientRowIf(coefficientRows, 209, singlemindedActorHasLover);
        bool actorRefusedPlayerEncounterInvitationByDayClass = social.HasHistoryEvent(
            actorSeat,
            refusedEncounterInvitationHistoryType,
            null,
            2,
            actorSeat,
            details.PlayerSeat);

        AddCoefficientRowIf(coefficientRows, 215, actorRefusedPlayerEncounterInvitationByDayClass);
        bool lowVirtueActorHasOverThreeLovers = virtue == 1 && lovers.Length > firstLoverCountThreshold;

        AddCoefficientRowIf(coefficientRows, 216, lowVirtueActorHasOverThreeLovers);
        bool normalVirtueActorHasMultipleLovers = virtue == 2 && lovers.Length > 1;

        AddCoefficientRowIf(coefficientRows, 217, normalVirtueActorHasMultipleLovers);
        bool highVirtueActorHasMultipleLovers = virtue == 3 && lovers.Length > 1;

        AddCoefficientRowIf(coefficientRows, 218, highVirtueActorHasMultipleLovers);
        bool highestVirtueActorHasLover = virtue == 4 && lovers.Length != 0;

        AddCoefficientRowIf(coefficientRows, 219, highestVirtueActorHasLover);
        bool singlemindedActorHasMultipleLovers = social.HasTrait(actorSeat, 25) && lovers.Length >= 2;

        AddCoefficientRowIf(coefficientRows, 220, singlemindedActorHasMultipleLovers);
        bool aboveNormalVirtueActorHasMultipleLovers = virtue >= 3 && lovers.Length >= 2;

        AddCoefficientRowIf(coefficientRows, 221, aboveNormalVirtueActorHasMultipleLovers);
        bool actorHasNoLoverAmongManyPartneredRosterMembers = lovers.Length == 0 && roster.Count(
            other => roster.Any(
                loverSeat => social.HasLover(other, loverSeat))) > noLoverRosterCountThreshold;

        AddCoefficientRowIf(coefficientRows, 222, actorHasNoLoverAmongManyPartneredRosterMembers);
        bool loverHasNoKissHistory = lovers.Any(
            other => !social.HasHistorySeat(
                actorSeat,
                kissHistoryType,
                int.MaxValue,
                other));

        AddCoefficientRowIf(coefficientRows, 223, loverHasNoKissHistory);
        bool loverHasNoPairEncounterCount = lovers.Any(
            other => social.EncounterTargetState(actorSeat, other).PairCount == 0);

        AddCoefficientRowIf(coefficientRows, 224, loverHasNoPairEncounterCount);
        bool loverHasNoAcceptedHugToday = lovers.Any(
            other => !DailyAccepted(other, (int)CampusAction.Hug));

        AddCoefficientRowIf(coefficientRows, 225, loverHasNoAcceptedHugToday);
        bool loverHasNoAcceptedKissOrKissAliasToday = lovers.Any(
            other => !DailyAccepted(other, (int)CampusAction.Kiss) && !DailyAccepted(other, requestKissAction) && !new[]
                {
                    PlannerGoodMorningKissAction,
                    PlannerGoodbyeKissAction,
                    PlannerUnpromptedKissAction
                }.Any(
                    kissAliasActionId => DailyPresent(other, kissAliasActionId)));

        AddCoefficientRowIf(coefficientRows, 226, loverHasNoAcceptedKissOrKissAliasToday);
        bool loverHasNoAcceptedTouchToday = lovers.Any(
            other => !DailyAccepted(other, (int)CampusAction.Touch));

        AddCoefficientRowIf(coefficientRows, 227, loverHasNoAcceptedTouchToday);
        bool loverHasNoContactCount = lovers.Any(
            other => social.EncounterTargetState(actorSeat, other).ContactCount == 0);

        AddCoefficientRowIf(coefficientRows, 228, loverHasNoContactCount);
        bool loverHasNoAcceptedPeriodAffectionOrKissAlias = lovers.Any(
            other => !PeriodAccepted(other, (int)CampusAction.Hug) && !PeriodAccepted(other, (int)CampusAction.Kiss) && !PeriodAccepted(other, (int)CampusAction.Touch) && !PeriodAccepted(other, requestKissAction) &&
            !new[]
            {
                PlannerGoodMorningKissAction,
                PlannerGoodbyeKissAction,
                PlannerUnpromptedKissAction
            }.Any(
                kissAliasActionId => social.HasRecentAction(actorSeat, other, kissAliasActionId) || social.HasRecentAction(other, actorSeat, kissAliasActionId)));

        AddCoefficientRowIf(coefficientRows, 229, loverHasNoAcceptedPeriodAffectionOrKissAlias);
        bool eveningHasPairEncounterWithoutContactCount = period == CampusPeriod.Evening && roster.Any(
            other => social.EncounterTargetState(actorSeat, other) is var pair && pair.PairCount != 0 && pair.ContactCount == 0);

        AddCoefficientRowIf(coefficientRows, 230, eveningHasPairEncounterWithoutContactCount);
        bool pervertedActorHasNoRosterContactCountInEvening = period == CampusPeriod.Evening && social.HasTrait(actorSeat, 13) && !roster.Any(
            other => social.EncounterTargetState(actorSeat, other).ContactCount != 0);

        AddCoefficientRowIf(coefficientRows, 231, pervertedActorHasNoRosterContactCountInEvening);
        bool hasPeriodEncounterInterruptionWithRosterMember = roster.Any(
            other => social.HasRecentAction(actorSeat, other, encounterInterruptionAction) || social.HasRecentAction(other, actorSeat, encounterInterruptionAction));

        AddCoefficientRowIf(coefficientRows, 232, hasPeriodEncounterInterruptionWithRosterMember);
        bool tsundereActorHasNoStrongMatrixLove = social.HasTrait(actorSeat, 5) && !Enumerable.Range(0, GameSession.SeatCount).Any(
            other => social.OrdinaryMatrixLevel(actorSeat, other, 0) == 0);

        AddCoefficientRowIf(coefficientRows, 237, tsundereActorHasNoStrongMatrixLove);
        bool hasPeriodClassCompatibilityThresholdCrossing = social.History(actorSeat, compatibilityDeltaHistoryType).Any(
            entry => entry.Class < shortHistoryMaximumClassExclusive && entry.RuntimeValue == 1);

        AddCoefficientRowIf(coefficientRows, 250, hasPeriodClassCompatibilityThresholdCrossing);
        bool actorHasNoConcernOpinionOfRosterMember = !roster.Any(
            other => social.HasOpinionFlag(actorSeat, other, concernOpinionOffset));

        AddCoefficientRowIf(coefficientRows, 251, actorHasNoConcernOpinionOfRosterMember);

        bool DailyAccepted(int counterpartSeat, int action)
        {
            return social.DailyConversation(actorSeat, counterpartSeat, action).Acceptances != 0 || social.DailyConversation(counterpartSeat, actorSeat, action).Acceptances != 0;
        }

        bool DailyPresent(int counterpartSeat, int action)
        {
            return social.DailyConversation(actorSeat, counterpartSeat, action).Total != 0 || social.DailyConversation(counterpartSeat, actorSeat, action).Total != 0;
        }

        bool PeriodAccepted(int counterpartSeat, int action)
        {
            return social.RecentAcceptances(actorSeat, counterpartSeat, action) != 0 || social.RecentAcceptances(counterpartSeat, actorSeat, action) != 0;
        }

    }
}
