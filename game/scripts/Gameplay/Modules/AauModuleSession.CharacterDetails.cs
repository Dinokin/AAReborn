using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Modules.Triggers;
using Actor = AAReborn.Gameplay.Class.Social.CampusSocialState.Actor;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private const int PreferenceCount = 13;
    private const int MoodAxes = 9;

    private static void RegisterCharacterDetails(Operations operations)
    {
        operations.Action(AauActionOpcode.SetCardTrait, SetTrait);
        operations.Action(AauActionOpcode.SetCardPreference, SetPreference);
        operations.Action(AauActionOpcode.SetCardSexExperience, static (context, p) => SetExperience(context, p, false));
        operations.Action(AauActionOpcode.SetCardAnalSexExperience, static (context, p) => SetExperience(context, p, true));
        operations.Action(AauActionOpcode.SetStamina, SetStamina);
        operations.Action(AauActionOpcode.SetPregnancyRisk, SetRisk);
        operations.Action(AauActionOpcode.SetCardSexCompatibility, SetCompatibility);
        operations.Action(AauActionOpcode.SetCardOpinion, SetOpinion);
        operations.Action(AauActionOpcode.SetCherryStatus, SetCherry);
        operations.Action(AauActionOpcode.AddMood, AddMood);
        operations.Action(AauActionOpcode.ReplaceMood, ReplaceMood);

        operations.Expression(AauBooleanOpcode.GetCardTrait, Trait);
        operations.Expression(AauBooleanOpcode.GetCardPreference, Preference);
        operations.Expression(AauBooleanOpcode.GetSexExperience, static (context, p) => Experience(context, p, false));
        operations.Expression(AauBooleanOpcode.GetAnalSexExperience, static (context, p) => Experience(context, p, true));
        operations.Expression(AauIntegerOpcode.GetCardGender, static (context, p) => new AauValue(GetActor(context, p)?.Gender ?? -1));
        operations.Expression(AauIntegerOpcode.GetHeight, static (context, p) => CardField(context, p, OriginalCardFields.Height));
        operations.Expression(AauIntegerOpcode.GetCardFigure, static (context, p) => CardField(context, p, OriginalCardFields.Figure));
        operations.Expression(AauIntegerOpcode.GetCardBreastSize, BreastSize);
        operations.Expression(AauIntegerOpcode.GetStamina, static (context, p) => new AauValue(GetActor(context, p)?.Stamina ?? 0));
        operations.Expression(AauIntegerOpcode.GetPregnancyRisk, Risk);
        operations.Expression(AauIntegerOpcode.GetCardOpinion, Opinion);
        operations.Expression(AauIntegerOpcode.GetCherryStatus, Cherry);
        operations.Expression(AauIntegerOpcode.GetSexCompatibility, Compatibility);
        operations.Expression(AauIntegerOpcode.GetMoodStrength, MoodStrength);
        operations.Expression(AauIntegerOpcode.GetStrongestMood, static (context, p) => new AauValue(GetActor(context, p)?.Mood.StrongestModuleMood() ?? -1));
        operations.Expression(AauIntegerOpcode.GetLoverDays, LoverDays);
        operations.Expression(AauIntegerOpcode.GetClubType, static (context, p) => new AauValue(context.Session._game.ModuleClubType((byte)p[0].Integer)));
        operations.Expression(AauFloatOpcode.GetCardOrientationMultiplier, static (context, p) => Orientation(context, p, false));
        operations.Expression(AauFloatOpcode.GetCardLikeOrientationMultiplier, static (context, p) => Orientation(context, p, true));
        operations.Expression(AauStringOpcode.GetCardFullName, static (context, p) => new AauValue(FullName(GetActor(context, p))));
        operations.Expression(AauIntegerOpcode.FindSeat, FindSeat);
    }

    private static AauValue Trait(Invocation context, AauValue[] p) => new(GetActor(context, p)?.HasTrait(p[1].Integer) == true);

    private static void SetTrait(Invocation context, AauValue[] p)
    {
        if ((uint)p[1].Integer >= TraitCount || GetActor(context, p) is not { } actor)
            return;

        actor.SetTrait(p[1].Integer, p[2].Boolean);
        PublishCard(context, actor);
    }

    private static AauValue Preference(Invocation context, AauValue[] p) => new((uint)p[1].Integer < PreferenceCount && GetActor(context, p) is { } actor && RosterCard.ReadEncounterPreference(actor.Card, p[1].Integer));

    private static void SetPreference(Invocation context, AauValue[] p)
    {
        if ((uint)p[1].Integer >= PreferenceCount || GetActor(context, p) is not { } actor)
            return;

        actor.SetCardPreference(p[1].Integer, p[2].Boolean);
        PublishCard(context, actor);
    }

    private static AauValue Experience(Invocation context, AauValue[] p, bool anal)
    {
        if (GetActor(context, p) is not { } actor)
            return new AauValue(0);

        return new AauValue(anal ? actor.HasAnalExperience : actor.HasEncounterExperience);
    }

    private static void SetExperience(Invocation context, AauValue[] p, bool anal)
    {
        if (GetActor(context, p) is not { } actor)
            return;

        actor.SetCardExperience(anal, p[1].Boolean);
        PublishCard(context, actor);
    }

    private static void SetStamina(Invocation context, AauValue[] p)
    {
        if (GetActor(context, p) is { } actor)
            actor.Stamina = p[1].Integer;
    }

    private static void AddMood(Invocation context, AauValue[] p)
    {
        GetActor(context, p)?.Mood.AppendCurrentMood(p[1].Integer, p[2].Integer);
    }

    private static void ReplaceMood(Invocation context, AauValue[] p)
    {
        GetActor(context, p)?.Mood.ReplaceCurrentMood(p[1].Integer, p[2].Integer, p[3].Integer);
    }

    private static AauValue MoodStrength(Invocation context, AauValue[] p)
    {
        int axis = p[1].Integer % MoodAxes;

        return new AauValue(axis < 0 ? -1 : GetActor(context, p)?.Mood.ModuleStrength(axis) ?? -1);
    }

    private static AauValue Risk(Invocation context, AauValue[] p)
    {
        int day = p[1].Integer % RosterCard.CycleRiskDayCount;

        return new AauValue(day >= 0 && GetActor(context, p) is { } actor ? RosterCard.ReadCycleRisk(actor.Card, day) : 3);
    }

    private static void SetRisk(Invocation context, AauValue[] p)
    {
        int day = p[1].Integer % RosterCard.CycleRiskDayCount;

        if (day < 0 || GetActor(context, p) is not { } actor)
            return;

        actor.SetCycleRisk(day, p[2].Integer);
        PublishCard(context, actor);
    }

    private static AauValue Cherry(Invocation context, AauValue[] p) => new((uint)p[1].Integer < GameSession.SeatCount ? GetActor(context, p)?.Status.EncounterCounter(EncounterCounterKind.VaginalRefusals, p[1].Integer) ?? -1 : -1);

    private static void SetCherry(Invocation context, AauValue[] p)
    {
        if ((uint)p[1].Integer < GameSession.SeatCount)
            GetActor(context, p)?.Status.SetEncounterCounter(EncounterCounterKind.VaginalRefusals, p[2].Integer, p[1].Integer);
    }

    private static AauValue CardField(Invocation context, AauValue[] p, int offset) => new(GetActor(context, p) is { } actor ? RosterCard.NativeFields(actor.Card)[offset] : -1);

    private static AauValue BreastSize(Invocation context, AauValue[] p)
    {
        return new AauValue(CardField(context, p, OriginalCardFields.ChestSize).Integer switch
        {
            < 0 => -1,
            <= 33 => 0,
            <= 66 => 1,
            _ => 2
        });
    }

    private static string FullName(Actor? actor) => actor == null ? "" : RosterCard.ReadModuleText(actor.Card, CampusCardText.Family) + " " + RosterCard.ReadModuleText(actor.Card, CampusCardText.Given);

    private static AauValue FindSeat(Invocation context, AauValue[] p)
    {
        for (var seat = 0; seat < GameSession.SeatCount; seat++)
        {
            if (context.Session._game.Social.ActorAt(seat) is { } actor && FullName(actor) == p[0].String)
                return new AauValue(seat);
        }

        return new AauValue(-1);
    }
}