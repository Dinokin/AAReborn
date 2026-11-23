using AAReborn.Formats.AA2U;
using AAReborn.Modules.Compatibility.AA2U.Language;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial class AauModuleRuntime
{
    private enum HostAction
    {
        AddLovePoints = 12,
        AddLikePoints = 13,
        AddDislikePoints = 14,
        AddHatePoints = 15,
        AddPoints = 16,
        SetNormalResponseSuccess = 18,
        SetNormalResponseChance = 19,
        SetCardInteger = 24,
        SetCardFloat = 25,
        SetCardString = 26,
        SetCardBoolean = 27,
        RemoveCardInteger = 28,
        RemoveCardFloat = 29,
        RemoveCardString = 30,
        RemoveCardBoolean = 31,
        SetNormalPlayerResponse = 80,
        SetNormalResponse = 89,
        ChangePlayerTarget = 91,
        SetStrongPlayerResponse = 92,
        SetAbsolutePlayerResponse = 93,
        SetStrongResponseSuccess = 94,
        SetStrongResponseChance = 95,
        SetAbsoluteResponseChance = 96,
        SetAbsoluteResponseSuccess = 97,
        CallLua = 109,
        SetClassInteger = 110,
        SetClassFloat = 111,
        SetClassString = 112,
        SetClassBoolean = 113,
        SetRelationshipChange = 136
    }

    private enum IntegerExpression
    {
        Random = 4,
        TriggeringCard = 9,
        OwningCard = 10,
        ResponseTarget = 11,
        Conversation = 12,
        LovePoints = 19,
        LikePoints = 20,
        DislikePoints = 21,
        HatePoints = 22,
        CardStorage = 24,
        Virtue = 25,
        IntelligenceValue = 32,
        IntelligenceRank = 33,
        StrengthValue = 35,
        StrengthRank = 36,
        Sociability = 37,
        OriginalChance = 39,
        NormalChance = 40,
        Gender = 46,
        PlayerConversationPhase = 52,
        PlayerConversationActor = 53,
        PlayerConversationNpcResponse = 54,
        Player = 55,
        OriginalPlayerResponse = 61,
        PlayerConversationAction = 62,
        Event = 63,
        PlayerAnswerAction = 69,
        PlayerCurrentlyAnswering = 70,
        PlayerConversationLine = 96,
        PlayerTalkAbout = 98,
        NormalResponse = 101,
        EffectivePlayerResponse = 109,
        EffectiveChance = 110,
        ClassStorage = 121,
        PlayerTarget = 122,
        StrongResponse = 134,
        AbsoluteResponse = 135,
        ChangedLovePoints = 146,
        ChangedLikePoints = 147,
        ChangedDislikePoints = 148,
        ChangedHatePoints = 149,
        KeyPressed = 102,
        RelationshipChangeTarget = 150,
        CallLua = 152
    }

    private enum BooleanExpression
    {
        OriginalResponseSucceeded = 14,
        NormalResponseSucceeded = 15,
        SeatFilled = 16,
        IsLover = 17,
        CardStorage = 24,
        Trait = 25,
        RollFloat = 33,
        RollInteger = 34,
        HasLovers = 37,
        EffectiveResponseSucceeded = 44,
        ClassStorage = 46,
        CallLua = 52
    }

    private enum FloatExpression
    {
        Random = 4,
        CardStorage = 10,
        ClassStorage = 13,
        CallLua = 15
    }

    private enum StringExpression
    {
        CardStorage = 7,
        ClassStorage = 22,
        CallLua = 25
    }

    internal static bool SupportsEvent(AauEventId id)
    {
        return id is AauEventId.CardInitialized or AauEventId.CardDestroyed or AauEventId.CardAdded or AauEventId.CardExpelled or AauEventId.KeyPressed
            or AauEventId.NpcResponse or AauEventId.NpcAfterResponse or AauEventId.RelationshipPointsChanged
            or AauEventId.NpcMovesToRoom or AauEventId.NpcSoloIntent or AauEventId.NpcTalkIntent or AauEventId.NpcTalkAboutIntent
            or AauEventId.PeriodEnded or AauEventId.CardChangedRoom or AauEventId.DelayedExecution
            or AauEventId.HighDetailInitializing or AauEventId.HighDetailLoaded or AauEventId.HighDetailDespawning
            or AauEventId.ConversationEnded or AauEventId.EncounterPositionChanged or AauEventId.PlayerResponse or AauEventId.PlayerAfterResponse
            or AauEventId.PlayerConversationState or AauEventId.PlayerConversationLine or AauEventId.EncounterStarted or AauEventId.EncounterEnded;
    }

    private string? MissingOperation(AauTrigger trigger)
    {
        foreach (var entry in trigger.Events)
        {
            if (!SupportsEvent((AauEventId)entry.Id))
                return DescribeOperation("event", entry.Id, AauOperationCatalog.Event(entry.Id));

            if (MissingExpression(entry.Parameters) is { } eventExpression)
                return eventExpression;
        }

        foreach (var local in trigger.Locals)
            if (MissingExpression(local.Default) is { } initializer)
                return initializer;

        try
        {
            return MissingAction(AauTriggerLanguage.Lower(trigger.Actions));
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private string? MissingAction(IReadOnlyList<AauAction> actions)
    {
        foreach (var action in actions)
        {
            if (!AauTriggerLanguage.HandlesAction(action.Id) && !SupportsHostAction(action.Id))
            {
                if ((HostAction)action.Id == HostAction.CallLua)
                    return LuaIssue(action.Parameters);
                if ((AppearanceAction)action.Id == AppearanceAction.SetPose)
                    return "Set Pose routes to the original native Poser mod.";

                return DescribeOperation("action", action.Id, AauOperationCatalog.Action(action.Id));
            }

            if (MissingExpression(action.Parameters) is { } parameter)
                return parameter;
        }

        return null;
    }

    private bool SupportsHostAction(int id)
    {
        return SupportsAppearanceAction(id) || SupportsIntentAction(id) || SupportsTimingAction(id) || SupportsEncounterAction(id) || SupportsCharacterAction(id) || SupportsSocialAction(id)
            || SupportsProgressAction(id) || SupportsRosterAction(id) || SupportsWorldAction(id)
            || (_lua is not null && (HostAction)id == HostAction.CallLua)
            || (HostAction)id is HostAction.SetNormalResponseSuccess or HostAction.SetNormalResponseChance or HostAction.SetNormalResponse
            or >= HostAction.AddLovePoints and <= HostAction.AddHatePoints
            or HostAction.AddPoints
            or >= HostAction.SetStrongResponseSuccess and <= HostAction.SetAbsoluteResponseSuccess
            or >= HostAction.SetCardInteger and <= HostAction.RemoveCardBoolean
            or >= HostAction.SetClassInteger and <= HostAction.SetClassBoolean
            or HostAction.SetRelationshipChange
            or HostAction.SetNormalPlayerResponse or HostAction.SetStrongPlayerResponse or HostAction.SetAbsolutePlayerResponse or HostAction.ChangePlayerTarget;
    }

    private string? MissingExpression(IReadOnlyList<AauExpression> expressions)
    {
        foreach (var expression in expressions)
            if (MissingExpression(expression) is { } unsupported)
                return unsupported;

        return null;
    }

    private string? MissingExpression(AauExpression expression)
    {
        if (expression is AauNamedConstantExpression named && AauOperationCatalog.NamedConstant(named.Type, named.ConstantId) is null)
            return $"Unknown {named.Type} named constant {named.ConstantId}.";
        if (expression is not AauCallExpression call)
            return null;
        if (AauTriggerLanguage.HandlesExpression(call.Type, call.Id) || AauPrimitiveOperations.Supports(call.Type, call.Id) || SupportsHostExpression(call.Type, call.Id))
            return MissingExpression(call.Parameters);
        if (IsLuaExpression(call.Type, call.Id))
            return _lua is null ? LuaIssue(call.Parameters) : MissingExpression(call.Parameters);

        return DescribeOperation($"{call.Type} expression", call.Id, AauOperationCatalog.Expression(call.Type, call.Id));
    }

    private static bool SupportsHostExpression(AauValueType type, int id)
    {
        if (SupportsAppearanceExpression(type, id) || SupportsIntentExpression(type, id) || SupportsTimingExpression(type, id) || SupportsEncounterExpression(type, id)
            || SupportsCharacterExpression(type, id) || SupportsSocialExpression(type, id) || SupportsProgressExpression(type, id) || SupportsWorldExpression(type, id))
            return true;

        return type switch
        {
            AauValueType.Integer => (IntegerExpression)id is IntegerExpression.Random or IntegerExpression.TriggeringCard
                or IntegerExpression.OwningCard or IntegerExpression.ResponseTarget or IntegerExpression.Conversation
                or IntegerExpression.CardStorage or IntegerExpression.OriginalChance or IntegerExpression.NormalChance
                or IntegerExpression.NormalResponse or IntegerExpression.EffectiveChance or IntegerExpression.ClassStorage
                or IntegerExpression.StrongResponse or IntegerExpression.AbsoluteResponse
                or IntegerExpression.Virtue or IntegerExpression.Sociability or IntegerExpression.Gender
                or IntegerExpression.IntelligenceValue or IntegerExpression.IntelligenceRank or IntegerExpression.StrengthValue or IntegerExpression.StrengthRank
                or IntegerExpression.Player or IntegerExpression.Event or IntegerExpression.KeyPressed or IntegerExpression.OriginalPlayerResponse or IntegerExpression.EffectivePlayerResponse
                or IntegerExpression.PlayerConversationAction or IntegerExpression.PlayerConversationActor or IntegerExpression.PlayerTalkAbout or IntegerExpression.PlayerTarget
                or IntegerExpression.PlayerAnswerAction or IntegerExpression.PlayerCurrentlyAnswering or IntegerExpression.PlayerConversationPhase
                or IntegerExpression.PlayerConversationNpcResponse or IntegerExpression.PlayerConversationLine
                or >= IntegerExpression.LovePoints and <= IntegerExpression.HatePoints
                or >= IntegerExpression.ChangedLovePoints and <= IntegerExpression.RelationshipChangeTarget,
            AauValueType.Boolean => (BooleanExpression)id is BooleanExpression.OriginalResponseSucceeded or BooleanExpression.NormalResponseSucceeded
                or BooleanExpression.CardStorage or BooleanExpression.RollFloat or BooleanExpression.RollInteger or BooleanExpression.ClassStorage
                or BooleanExpression.EffectiveResponseSucceeded or BooleanExpression.SeatFilled or BooleanExpression.Trait
                or BooleanExpression.IsLover or BooleanExpression.HasLovers,
            AauValueType.Float => (FloatExpression)id is FloatExpression.Random or FloatExpression.CardStorage or FloatExpression.ClassStorage,
            AauValueType.String => (StringExpression)id is StringExpression.CardStorage or StringExpression.ClassStorage,
            AauValueType.Invalid => false,
            _ => false
        };
    }

    private static bool IsLuaExpression(AauValueType type, int id)
    {
        return type switch
        {
            AauValueType.Integer => (IntegerExpression)id == IntegerExpression.CallLua,
            AauValueType.Boolean => (BooleanExpression)id == BooleanExpression.CallLua,
            AauValueType.Float => (FloatExpression)id == FloatExpression.CallLua,
            AauValueType.String => (StringExpression)id == StringExpression.CallLua,
            AauValueType.Invalid => false,
            _ => false
        };
    }

    private string LuaIssue(IReadOnlyList<AauExpression> arguments)
    {
        if (_luaStartupProblem is not null)
            return _luaStartupProblem;

        if (arguments.Count != 0)
        {
            AauExpression expression = arguments[0];
            while (expression is AauCallExpression { Parameters.Count: 2 } call && AauPrimitiveOperations.AppendsLuaParameter(call))
                expression = call.Parameters[0];

            if (expression is AauLiteralExpression { Constant.Type: AauValueType.String } procedure)
            {
                string name = AauClassStorage.Narrow(procedure.Constant.String);
                int end = name.IndexOf('\n');

                return $"Lua call {(end < 0 ? name : name[..end])} requires an AA2U scripting host.";
            }
        }

        return "This program requires an AA2U scripting host.";
    }

    private static string DescribeOperation(string kind, int id, AauOperationDefinition? definition)
    {
        return definition is null ? $"Unknown {kind} {id}." : $"Unsupported {kind} {id} ({definition.Name}).";
    }
}
