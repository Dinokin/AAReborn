using System.Numerics;
using AAReborn.Characters;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private const int PlannerRecommendationCount = 3;
    private const int PlannerPhysicalClubCategoryCount = 5;
    private const int PlannerLastPhysicalClubCategory = 4;
    private const int PlannerLastClubCategory = 7;

    private NpcPlan? PlanPassive(PlanningInputs inputs, int sociability, int moodAxis, PlanningWork work)
    {
        // 585C00/585D80: prepare, wander, train, or leave. Readiness is reset each period.
        ChoiceWeight[]? operationWeights = work.PassiveWeights;

        if (operationWeights is null)
        {
            uint rows = PassiveOperationRows(inputs, moodAxis);

            operationWeights =
            [
                Weight(PassiveOperation.Prepare, schoolDay is not null),
                Weight(PassiveOperation.Wander, true),
                Weight(PassiveOperation.Train, !Setting("disable_training_study_and_clubs")),
                Weight(PassiveOperation.GoHome, schoolDay is not null && !Setting("prevent_npc_going_home"))
            ];

            work.PassiveWeights = operationWeights;

            ChoiceWeight Weight(PassiveOperation operation, bool enabled) => new((int)operation, enabled ? OperationWeight((int)operation, rows) : 0);
        }

        int selectedOperation = Pick(operationWeights);

        if (selectedOperation < 0)
            return null;

        (NpcCandidate actor, _, ClassData details, CampusSocialState social) = inputs;
        RosterMember member = details.Roster[actor.Seat];

        switch ((PassiveOperation)selectedOperation)
        {
            case PassiveOperation.Prepare:
                int preparationRoom = (int)CampusRoom.MaleLockerRoom + member.Gender;

                return new NpcPlan((int)CampusAction.ChangeClothes, null, preparationRoom);
            case PassiveOperation.GoHome:
                int homeRoom = (int)CampusRoom.MaleHome + member.Gender;

                return new NpcPlan((int)CampusAction.None, null, homeRoom);
            case PassiveOperation.Train:
                int trainingClubRoom = CampusSchedule.ActivityRoomId(CampusPeriod.ClubActivity, details, member) ?? (int)CampusRoom.AthleticField;

                return PlanPassiveTraining(actor.Seat, details, social, trainingClubRoom);
            case PassiveOperation.Wander:
            default:
                return PlanPassiveWander(inputs, sociability, moodAxis);
        }
    }

    private NpcPlan PlanPassiveTraining(int actorSeat, ClassData details, CampusSocialState social, int trainingClubRoom)
    {
        Span<ChoiceWeight> choices = stackalloc ChoiceWeight[PlannerRecommendationCount];
        var count = 0;

        for (var kind = 0; kind < choices.Length; kind++)
        {
            float weight = TrainingWeight(kind, actorSeat, details, social);

            if (weight > 0)
                choices[count++] = new ChoiceWeight(kind, weight);
        }

        int exercise = PickMaterializedWeights(choices[..count]).Id;

        // 585C00 uses the final else for selector result2 and failure-1 alike.
        int trainingActionId = (PassiveTrainingDestination)exercise switch
        {
            PassiveTrainingDestination.Library => (int)CampusAction.TrainIntelligence,
            PassiveTrainingDestination.AthleticField => (int)CampusAction.TrainStrength,
            PassiveTrainingDestination.ClubRoom => (int)CampusAction.TrainClubAbility,
            _ => (int)CampusAction.TrainClubAbility
        };

        int trainingDestinationRoom = (PassiveTrainingDestination)exercise switch
        {
            PassiveTrainingDestination.Library => (int)CampusRoom.Library,
            PassiveTrainingDestination.AthleticField => (int)CampusRoom.AthleticField,
            PassiveTrainingDestination.ClubRoom => trainingClubRoom,
            _ => trainingClubRoom
        };

        return new NpcPlan(trainingActionId, null, trainingDestinationRoom);
    }

    private uint PassiveOperationRows(PlanningInputs inputs, int moodAxis)
    {
        ((int actorSeat, int actorRoom), CampusPeriod period, ClassData details, CampusSocialState social) = inputs;
        IReadOnlyList<NpcCandidate> population = inputs.Subjects ?? inputs.Candidates;
        RosterMember member = details.Roster[actorSeat];
        int clubCategory = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        const int completedDateHistoryType = 20;
        const int operationHistoryMaximumClassExclusive = 3;
        bool ready = UniformReady(actorSeat, period, details);
        bool sunday = details.Weekday == DayOfWeek.Sunday;
        bool evening = period == CampusPeriod.Evening;
        uint rows = (1u << (1 + moodAxis)) | (1u << (ready ? 14 : 13));

        IncludeRow(10, social.HasTrait(actorSeat, 14));
        IncludeRow(11, social.HasTrait(actorSeat, 29));
        IncludeRow(12, !evening);
        IncludeRow(16, social.HasAnyRoomReservation(actorSeat));
        IncludeRow(17, HasSundayMorningDatePromise(inputs));

        if (evening)
        {
            var atHomeCount = 0;
            var hasPositiveContact = false;
            var hasStrongContactAway = false;
            var hasModerateContactAway = false;

            foreach (NpcCandidate candidate in population)
            {
                int love = social.RelationshipLevel(actorSeat, candidate.Seat, 0);
                int like = social.RelationshipLevel(actorSeat, candidate.Seat, 1);
                bool strong = love == 0 || like == 0;
                bool moderate = love == 1 || like == 1;
                hasPositiveContact |= strong || moderate;

                if (candidate.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)
                {
                    atHomeCount++;
                }
                else
                {
                    hasStrongContactAway |= strong;
                    hasModerateContactAway |= moderate;
                }
            }

            IncludeRow(18, !sunday && atHomeCount >= details.Roster.Count / 2);
            IncludeRow(19, hasPositiveContact && !hasStrongContactAway && !hasModerateContactAway);
            IncludeRow(20, hasStrongContactAway);
            IncludeRow(21, hasModerateContactAway);
        }

        IncludeRow(22, actorRoom == (int)CampusRoom.MaleLockerRoom + member.Gender || actorRoom == (int)CampusRoom.MaleShower + member.Gender);
        bool hasRecentSundayDateOutcome = sunday && evening && social.History(actorSeat, completedDateHistoryType).Any(dateHistoryEntry => dateHistoryEntry.Class < operationHistoryMaximumClassExclusive);
        IncludeRow(23, hasRecentSundayDateOutcome);

        for (var encouragementKind = 0; encouragementKind < PlannerRecommendationCount; encouragementKind++)
        {
            if (social.DailyConversationAcceptances(actorSeat, (int)CampusAction.EncourageStudy + encouragementKind, false) != 0)
                rows |= (1u << 15) | (1u << (24 + encouragementKind));
        }

        IncludeRow(27, actorSeat == GameSession.TeacherSeat);

        if (!sunday)
            foreach (NpcCandidate candidate in population)
            {
                if (candidate.Seat == actorSeat || !social.HasLover(actorSeat, candidate.Seat) || candidate.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)
                    continue;

                IncludeRow(28, true);

                break;
            }

        int attempts = social.PeriodSentAttempts(actorSeat);

        if (evening)
        {
            IncludeRow(29, !ready && attempts >= PlannerSentAttemptThreshold);
            IncludeRow(30, ready && HasAcceptedOuting());
        }

        IncludeRow(31, clubCategory <= PlannerLastPhysicalClubCategory && !ready && attempts < PlannerSentAttemptThreshold);

        return rows;

        void IncludeRow(int row, bool enabled)
        {
            if (enabled)
                rows |= 1u << row;
        }

        bool HasAcceptedOuting()
        {
            ReadOnlySpan<CampusAction> outings =
            [
                CampusAction.HaveFun,
                CampusAction.GoEat,
                CampusAction.GoToKaraoke,
                CampusAction.GroupHaveFun,
                CampusAction.GroupGoEat,
                CampusAction.GroupGoToKaraoke
            ];

            foreach (CampusAction outing in outings)
            {
                if (social.DailyConversationAcceptances(actorSeat, (int)outing, false) != 0 || social.DailyConversationAcceptances(actorSeat, (int)outing, true) != 0)
                    return true;
            }

            return false;
        }
    }

    private float OperationWeight(int operationColumn, uint rows)
    {
        float operationWeight = Factor(_passive, 0, operationColumn);

        while (rows != 0)
        {
            int row = BitOperations.TrailingZeroCount(rows);
            operationWeight *= Factor(_passive, row, operationColumn);
            rows &= rows - 1;
        }

        return CampusAiMath.RoundWeight(operationWeight);
    }

    private float TrainingWeight(int trainingColumn, int actorSeat, ClassData details, CampusSocialState social)
    {
        // 586FF0 reads the first14 rows of the room table for training, too.
        RosterMember member = details.Roster[actorSeat];
        int clubCategory = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        float trainingWeight = Factor(_rooms, 0, trainingColumn);
        const int daysPerWeek = 7;
        const int trainingWeekStride = 2;
        int elapsedDays = details.CycleDay - 1;
        int week = Math.Max(elapsedDays, 0) / daysPerWeek;

        if (week is 1 or 3 or 5)
        {
            int weekRow = 1 + (week - 1) / trainingWeekStride;
            trainingWeight *= Factor(_rooms, weekRow, trainingColumn);
        }

        int categoryRow = clubCategory switch
        {
            < PlannerPhysicalClubCategoryCount => 4,
            < PlannerLastClubCategory => 5,
            _ => 6
        };

        trainingWeight *= Factor(_rooms, categoryRow, trainingColumn);

        for (var encouragementKind = 0; encouragementKind < PlannerRecommendationCount; encouragementKind++)
        {
            int encouragementActionId = (int)CampusAction.EncourageStudy + encouragementKind;

            if (social.DailyConversationAcceptances(actorSeat, encouragementActionId, false) != 0)
            {
                int encouragementRow = 7 + encouragementKind;
                trainingWeight *= Factor(_rooms, encouragementRow, trainingColumn);
            }
        }

        for (var recommendationKind = 0; recommendationKind < PlannerRecommendationCount; recommendationKind++)
        {
            float weightBeforeRecommendation = trainingWeight;
            int recommendationRow = 10 + recommendationKind;
            bool hasTrainingRecommendation = social.HasTrainingRecommendation(actorSeat, recommendationKind);
            trainingWeight = Apply(weightBeforeRecommendation, _rooms, recommendationRow, trainingColumn, hasTrainingRecommendation);
        }

        float weightBeforeDiligentTrait = trainingWeight;
        bool hasDiligentTrait = social.HasTrait(actorSeat, 29);
        float adjustedTrainingWeight = Apply(weightBeforeDiligentTrait, _rooms, 13, trainingColumn, hasDiligentTrait);

        return CampusAiMath.RoundWeight(adjustedTrainingWeight);
    }

    private NpcPlan PlanPassiveWander(PlanningInputs inputs, int sociability, int moodAxis)
    {
        ((int actorSeat, int actorRoom), CampusPeriod period, ClassData details, CampusSocialState social) = inputs;
        RosterMember member = details.Roster[actorSeat];
        int gender = member.Gender;
        var weekdayIndex = (int)details.Weekday;
        bool sunday = details.Weekday == DayOfWeek.Sunday;
        int weekdayRow = actorSeat == GameSession.TeacherSeat ? 11 : sunday ? 10 : period == CampusPeriod.BeforeClass ? 1 : 1 + weekdayIndex;
        bool hasDatePromise = HasSundayMorningDatePromise(inputs);
        bool hasAlwaysHungryTrait = social.HasTrait(actorSeat, 23);
        bool hasDiligentTrait = social.HasTrait(actorSeat, 29);
        bool isInOwnLockerRoom = actorRoom == (int)CampusRoom.MaleLockerRoom + gender;
        bool isInOwnShower = actorRoom == (int)CampusRoom.MaleShower + gender;
        bool isInOwnRestroom = actorRoom == (int)CampusRoom.MaleRestroom + gender;
        bool clubPeriod = period is CampusPeriod.BeforeClass or CampusPeriod.Evening;
        int clubRoom = CampusSchedule.ActivityRoomId(CampusPeriod.ClubActivity, details, member) ?? (int)CampusRoom.AthleticField;
        int clubPeriodRow = period == CampusPeriod.BeforeClass ? 23 : 24;
        bool prefersEmptyRoom = sociability <= 1;
        bool arousedInEvening = social.HasTrait(actorSeat, 31) && moodAxis == PlannerArousedMoodAxis && period == CampusPeriod.Evening;
        int genderRow = 32 + gender;
        int sweatyTraitRow = 34 + gender;
        bool hasSweatyTrait = social.HasTrait(actorSeat, 32);
        int uniformRow = -1;

        if (!sunday && clubPeriod)
        {
            int clubCategory = member.Club >= 0 && member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
            bool ready = UniformReady(actorSeat, period, details);
            int uniformBaseRow = clubCategory >= PlannerPhysicalClubCategoryCount ? 36 : !ready ? 38 : 40;
            uniformRow = uniformBaseRow + (period == CampusPeriod.Evening ? 1 : 0);
        }

        const int fightOutcomeHistoryType = 30;
        const int fightLossPayload = 1;
        const int roomHistoryMaximumClassExclusive = 2;
        bool hasRecentFightLoss = social.History(actorSeat, fightOutcomeHistoryType).Any(historyEntry => historyEntry.Class < roomHistoryMaximumClassExclusive && historyEntry.Payload == fightLossPayload);

        ulong occupiedRooms = 0;

        if (prefersEmptyRoom || arousedInEvening)
        {
            if ((uint)actorRoom < PlannerPublicRoomCount)
                occupiedRooms = 1UL << actorRoom;

            foreach (NpcCandidate candidate in inputs.Subjects ?? inputs.Candidates)
            {
                if ((uint)candidate.Room < PlannerPublicRoomCount)
                    occupiedRooms |= 1UL << candidate.Room;
            }
        }

        // 586980 weighs all40 public rooms. Gender changes04_01 factors rather
        // than hard-excluding the other changing/bathroom rooms.
        ulong reservedRooms = social.ReservedRooms(actorSeat);
        Span<ChoiceWeight> weightedRooms = stackalloc ChoiceWeight[PlannerPublicRoomCount];

        for (var room = 0; room < weightedRooms.Length; room++)
            weightedRooms[room] = new ChoiceWeight(room, RoomWeight(room));

        int destination = PickMaterializedWeights(weightedRooms).Id;

        return new NpcPlan((int)CampusAction.None, null, destination < 0 ? actorRoom : destination);

        float RoomWeight(int room)
        {
            // 586BD6 calls51A500(room,1), then selects each reserved/unreserved
            // pair by actor gender. Both request vectors1AC and1CC participate.
            int reservationRow = ((reservedRooms & (1UL << room)) != 0 ? 13 : 15) + gender;
            bool empty = (occupiedRooms & (1UL << room)) == 0;
            float weight = Factor(_rooms, 0, room) * Factor(_rooms, weekdayRow, room);
            weight *= Factor(_rooms, reservationRow, room);
            weight = Apply(weight, _rooms, 17, room, hasDatePromise);
            weight = Apply(weight, _rooms, 18, room, hasAlwaysHungryTrait);
            weight = Apply(weight, _rooms, 19, room, hasDiligentTrait);
            weight = Apply(weight, _rooms, 20, room, isInOwnLockerRoom);
            weight = Apply(weight, _rooms, 21, room, isInOwnShower);
            weight = Apply(weight, _rooms, 22, room, isInOwnRestroom);
            weight = Apply(weight, _rooms, clubPeriodRow, room, clubPeriod && room == clubRoom);
            weight = Apply(weight, _rooms, 25 + sociability, room, prefersEmptyRoom && empty);
            weight = Apply(weight, _rooms, empty ? 28 + gender : 27, room, arousedInEvening);
            weight *= Factor(_rooms, genderRow, room);
            weight = Apply(weight, _rooms, sweatyTraitRow, room, hasSweatyTrait);
            weight = Apply(weight, _rooms, uniformRow, room, uniformRow >= 0);
            weight = Apply(weight, _rooms, 42, room, hasRecentFightLoss);

            return CampusAiMath.RoundWeight(weight);
        }
    }

    private enum PassiveTrainingDestination
    {
        Library = 0,
        AthleticField = 1,
        ClubRoom = 2
    }

    private enum PassiveOperation
    {
        Prepare = 0,
        Wander = 1,
        Train = 2,
        GoHome = 3
    }
}