using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Class;

namespace AAReborn.Modules.Compatibility.AA2U;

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

            MemberStatusCounter counter = action switch
            {
                ProgressAction.SetPartnerCount => MemberStatusCounter.PartnerCount,
                ProgressAction.SetEncounterPartnerCount => MemberStatusCounter.EncounterPartnerCount,
                ProgressAction.SetFightVictories => MemberStatusCounter.FightVictories,
                ProgressAction.SetClassesSkipped => MemberStatusCounter.ClassesSkipped,
                ProgressAction.SetWinsOverOthers => MemberStatusCounter.WinsOverOthers,
                ProgressAction.SetRejections => MemberStatusCounter.Rejections,
                ProgressAction.SetAcademicGrade => MemberStatusCounter.AcademicGrade,
                ProgressAction.SetSportsGrade => MemberStatusCounter.SportsGrade,
                ProgressAction.SetClubGrade => MemberStatusCounter.ClubGrade,
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };

            actor.Status.SetCounter(counter, amount);
        }

        private int ReadProgressExpression(ProgressInteger expression, int subject)
        {
            if (expression == ProgressInteger.ClubType)
                return runtime.Social?.AauClubType(unchecked((byte)subject)) ?? -1;

            if (runtime.CardActor(subject) is not { } actor)
                return expression is >= ProgressInteger.Rejections and <= ProgressInteger.ClassesSkipped or ProgressInteger.Stamina ? 0 : -1;

            return expression switch
            {
                ProgressInteger.PartnerCount => actor.Status.Counter(MemberStatusCounter.PartnerCount),
                ProgressInteger.Rejections => actor.Status.Counter(MemberStatusCounter.Rejections),
                ProgressInteger.WinsOverOthers => actor.Status.Counter(MemberStatusCounter.WinsOverOthers),
                ProgressInteger.FightVictories => actor.Status.Counter(MemberStatusCounter.FightVictories),
                ProgressInteger.ClassesSkipped => actor.Status.Counter(MemberStatusCounter.ClassesSkipped),
                ProgressInteger.AcademicGrade => actor.Status.Counter(MemberStatusCounter.AcademicGrade),
                ProgressInteger.SportsGrade => actor.Status.Counter(MemberStatusCounter.SportsGrade),
                ProgressInteger.ClubGrade => actor.Status.Counter(MemberStatusCounter.ClubGrade),
                ProgressInteger.EncounterPartnerCount => actor.Status.Counter(MemberStatusCounter.EncounterPartnerCount),
                ProgressInteger.Stamina => actor.Stamina,
                _ => throw new ArgumentOutOfRangeException(nameof(expression))
            };
        }
    }
}
