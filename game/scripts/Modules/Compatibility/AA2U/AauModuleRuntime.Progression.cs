internal sealed partial class AauModuleRuntime
{
    private enum ProgressAction
    {
        SetStamina = 106,
        SetPartnerCount = 127,
        SetEncounterPartnerCount = 128,
        SetFightVictories = 129,
        SetClassesSkipped = 130,
        SetWinsOverOthers = 131,
        SetRejections = 132,
        SetAcademicGrade = 133,
        SetSportsGrade = 134,
        SetClubGrade = 135
    }

    private enum ProgressInteger
    {
        PartnerCount = 38,
        Rejections = 57,
        WinsOverOthers = 58,
        FightVictories = 59,
        ClassesSkipped = 60,
        Stamina = 119,
        SportsGrade = 141,
        AcademicGrade = 142,
        ClubGrade = 143,
        EncounterPartnerCount = 144,
        ClubType = 145
    }

    private enum StatusField
    {
        FightVictories = 0x1dc,
        ClassesSkipped = 0x1e0,
        WinsOverOthers = 0x1e4,
        PartnerCount = 0x1e8,
        Rejections = 0x1ec,
        AcademicGrade = 0x1f0,
        SportsGrade = 0x1f4,
        ClubGrade = 0x1f8,
        EncounterPartnerCount = 0x208
    }

    private static bool SupportsProgressAction(int id)
    {
        return (ProgressAction)id is ProgressAction.SetStamina or >= ProgressAction.SetPartnerCount and <= ProgressAction.SetClubGrade;
    }

    private static bool SupportsProgressExpression(AauValueType type, int id)
    {
        return type == AauValueType.Integer && (ProgressInteger)id is ProgressInteger.PartnerCount or ProgressInteger.Stamina
            or >= ProgressInteger.Rejections and <= ProgressInteger.ClassesSkipped or >= ProgressInteger.SportsGrade and <= ProgressInteger.ClubType;
    }

    private sealed partial class AauInvocation
    {
        private void ExecuteProgressAction(ProgressAction action, AauValue[] arguments)
        {
            int seat = arguments[0].Integer;
            if (runtime.CardActor(seat) is not { } actor)
                return;

            int amount = arguments[1].Integer;
            if (action == ProgressAction.SetStamina)
            {
                actor.Stamina = amount;
                return;
            }

            StatusField field = action switch
            {
                ProgressAction.SetPartnerCount => StatusField.PartnerCount,
                ProgressAction.SetEncounterPartnerCount => StatusField.EncounterPartnerCount,
                ProgressAction.SetFightVictories => StatusField.FightVictories,
                ProgressAction.SetClassesSkipped => StatusField.ClassesSkipped,
                ProgressAction.SetWinsOverOthers => StatusField.WinsOverOthers,
                ProgressAction.SetRejections => StatusField.Rejections,
                ProgressAction.SetAcademicGrade => StatusField.AcademicGrade,
                ProgressAction.SetSportsGrade => StatusField.SportsGrade,
                ProgressAction.SetClubGrade => StatusField.ClubGrade,
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
            if (field == StatusField.EncounterPartnerCount)
                amount = (actor.Status.EncounterWord((int)field) & ~ushort.MaxValue) | unchecked((ushort)amount);

            actor.Status.SetEncounterWord((int)field, amount);
        }

        private int ReadProgressExpression(ProgressInteger expression, int subject)
        {
            if (expression == ProgressInteger.ClubType)
                return runtime.Social?.AauClubType(unchecked((byte)subject)) ?? -1;

            if (runtime.CardActor(subject) is not { } actor)
                return expression is >= ProgressInteger.Rejections and <= ProgressInteger.ClassesSkipped or ProgressInteger.Stamina ? 0 : -1;

            return expression switch
            {
                ProgressInteger.PartnerCount => actor.Status.EncounterWord((int)StatusField.PartnerCount),
                ProgressInteger.Rejections => actor.Status.EncounterWord((int)StatusField.Rejections),
                ProgressInteger.WinsOverOthers => actor.Status.EncounterWord((int)StatusField.WinsOverOthers),
                ProgressInteger.FightVictories => actor.Status.EncounterWord((int)StatusField.FightVictories),
                ProgressInteger.ClassesSkipped => actor.Status.EncounterWord((int)StatusField.ClassesSkipped),
                ProgressInteger.AcademicGrade => actor.Status.EncounterWord((int)StatusField.AcademicGrade),
                ProgressInteger.SportsGrade => actor.Status.EncounterWord((int)StatusField.SportsGrade),
                ProgressInteger.ClubGrade => actor.Status.EncounterWord((int)StatusField.ClubGrade),
                ProgressInteger.EncounterPartnerCount => unchecked((ushort)actor.Status.EncounterWord((int)StatusField.EncounterPartnerCount)),
                ProgressInteger.Stamina => actor.Stamina,
                _ => throw new ArgumentOutOfRangeException(nameof(expression))
            };
        }
    }
}
