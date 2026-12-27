using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private const int PlannerPredicateMaximumOrdinal = 4;
    private const int PlannerPredicateTraitCount = 39;

    private static CoefficientRows GroupCoefficientRows(PlanningInputs inputs, int actorMoodAxis, int sociability)
    {
        ((int actorSeat, int actorRoom), CampusPeriod period, ClassData details, CampusSocialState social) = inputs;
        // 57AF40 emits the shared sociability, mood, virtue, and trait flags in consecutive rows.
        int actorVirtue = social.Virtue(actorSeat);
        int virtue = Math.Clamp(actorVirtue, 0, PlannerPredicateMaximumOrdinal);

        var coefficientRows = new CoefficientRows();
        coefficientRows.Add(0);
        coefficientRows.Add(1 + sociability);
        coefficientRows.Add(6 + actorMoodAxis);
        coefficientRows.Add(15 + virtue);

        for (var traitIndex = 0; traitIndex < PlannerPredicateTraitCount; traitIndex++)
        {
            if (social.HasTrait(actorSeat, traitIndex))
            {
                int traitFactorRow = 21 + traitIndex;
                coefficientRows.Add(traitFactorRow);
            }
        }

        bool checkDate = actorRoom == (int)CampusRoom.Station && details.Weekday == DayOfWeek.Sunday && period is >= CampusPeriod.BeforeClass and <= CampusPeriod.BeforeClubs;

        foreach (int other in details.Roster.Keys)
        {
            if (other == actorSeat)
                continue;

            int love = social.RelationshipLevel(actorSeat, other, 0);
            AddCoefficientRowIf(coefficientRows, 62, social.HasLover(actorSeat, other));
            AddCoefficientRowIf(coefficientRows, 63, love == 0);
            AddCoefficientRowIf(coefficientRows, 64, love == 1);
            AddCoefficientRowIf(coefficientRows, 65, social.RelationshipLevel(actorSeat, other, 3) != 2);

            if (checkDate && social.HasDatePromise(actorSeat, other))
            {
                coefficientRows.Add(61);
                checkDate = false;
            }
        }

        AddCoefficientRowIf(coefficientRows, 60, social.HasNpcRoomReservation(actorSeat, actorRoom));

        for (var adviceIndex = 0; adviceIndex < PlannerPredicateAdviceCount; adviceIndex++)
        {
            int coefficientRow = 66 + adviceIndex;
            int adviceAction = (int)CampusAction.EncourageStudy + adviceIndex;
            bool coefficientApplies = social.HasDailyReceived(actorSeat, adviceAction, acceptedOnly: true);

            AddCoefficientRowIf(coefficientRows, coefficientRow, coefficientApplies);
        }

        if (actorSeat == GameSession.TeacherSeat)
            coefficientRows.Add(71);

        return coefficientRows;
    }
}