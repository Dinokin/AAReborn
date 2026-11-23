using AAReborn.Content.Original;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial record AauTriggerEvent
{
    internal AauEncounterPosition? EncounterPosition
    {
        get; init;
    }

    internal AauEncounterRoles? EncounterRoles
    {
        get; init;
    }
}

internal readonly record struct AauEncounterRoles(int Active, int Passive);

internal readonly record struct AauEncounterActorSlots(int First, int Second)
{
    internal int SeatAt(int index)
    {
        return index switch
        {
            0 => First,
            1 => Second,
            _ => -1
        };
    }
}

internal sealed class AauEncounterPosition(int nativeOrder)
{
    internal int NativeOrder { get; set; } = nativeOrder;
}

internal sealed partial class AauModuleRuntime
{
    private const int MissingEncounterValue = -1;
    private AauEncounterRoles? _encounterRoles;
    private AauEncounterActorSlots? _encounterActorSlots;
    private bool _encounterSwapQueued;
    internal bool EncounterAiRequested
    {
        get; private set;
    }
    internal bool EncounterExitLocked { get; private set; } = true;

    private enum EncounterAction
    {
        ScriptedStart = 51,
        ScriptedCleanup = 61,
        SetRouteFlags = 76,
        ActivateAi = 90,
        LockAiExit = 102,
        SwapRoles = 105,
        ReplacePosition = 121,
        SetProtectionOverride = 141,
        SetProtection = 142
    }

    private enum EncounterExpression
    {
        PendingPosition = 105,
        Active = 107,
        Passive = 108,
        Dominant = 117,
        Submissive = 118
    }

    private enum EncounterBoolean
    {
        ProtectionOverride = 53,
        Protection = 54
    }

    internal void SetEncounterActorSlots(AauEncounterActorSlots? actors)
    {
        _encounterActorSlots = actors;
    }

    internal void StartEncounter(AauEncounterRoles roles, CampusEncounterSession encounter)
    {
        _encounterSession = encounter;
        _encounterRoles = roles;
        Dispatch(new(AauEventId.EncounterStarted, PlayerSeat())
        {
            EncounterRoles = roles
        });
    }

    internal void UpdateEncounterRoles(AauEncounterRoles roles)
    {
        if (_encounterRoles.HasValue)
            _encounterRoles = roles;
    }

    internal void EndEncounter(bool usesRouteAi, bool started)
    {
        var endingRoles = _encounterRoles;
        _encounterRoles = null;
        _encounterActorSlots = null;
        _encounterSwapQueued = false;
        if (started)
        {
            Dispatch(new(AauEventId.EncounterEnded, PlayerSeat())
            {
                EncounterRoles = endingRoles
            });
        }

        _encounterSession = null;
        if (EncounterAiOptions.MasterEnabled && (usesRouteAi || EncounterAiRequested))
        {
            EncounterAiRequested = false;
            EncounterExitLocked = true;
        }
    }

    internal bool ConsumeEncounterSwap()
    {
        bool queued = _encounterSwapQueued;
        _encounterSwapQueued = false;

        return queued;
    }

    internal EncounterStyle ResolveEncounterPosition(EncounterStyle candidate, IReadOnlyList<EncounterStyle> styles, int pairMode, AauEncounterRoles roles)
    {
        if (!HasSubscribers(AauEventId.EncounterPositionChanged))
            return candidate;

        var selection = new AauEncounterPosition(candidate.NativeOrder);
        Dispatch(new(AauEventId.EncounterPositionChanged, PlayerSeat())
        {
            EncounterPosition = selection,
            EncounterRoles = roles
        });

        // DEVIATION: original indexes the replacement directly; now retains the candidate for invalid or unavailable rows. Reason: keep playback valid for the current pair.
        if ((uint)selection.NativeOrder >= (uint)styles.Count)
            return candidate;

        var resolved = styles[selection.NativeOrder];

        return resolved.NativeOrder == selection.NativeOrder && resolved.IsAvailableForPair(pairMode) ? resolved : candidate;
    }

    private static bool SupportsEncounterAction(int id)
    {
        return SupportsEncounterStateAction(id) || (EncounterAction)id is EncounterAction.ScriptedStart or EncounterAction.ScriptedCleanup or EncounterAction.SetRouteFlags
            or EncounterAction.ActivateAi or EncounterAction.LockAiExit or EncounterAction.SwapRoles or EncounterAction.ReplacePosition
            or EncounterAction.SetProtectionOverride or EncounterAction.SetProtection;
    }

    private static bool SupportsEncounterExpression(AauValueType type, int id)
    {
        if (SupportsEncounterStateExpression(type, id))
            return true;

        return type switch
        {
            AauValueType.Integer => (EncounterExpression)id is EncounterExpression.PendingPosition or EncounterExpression.Active or EncounterExpression.Passive
                or EncounterExpression.Dominant or EncounterExpression.Submissive,
            AauValueType.Boolean => (EncounterBoolean)id is EncounterBoolean.ProtectionOverride or EncounterBoolean.Protection,
            _ => false
        };
    }

    private sealed partial class AauInvocation
    {
        internal void ExecuteEncounterAction(int id, AauValue[] arguments)
        {
            if (SupportsEncounterStateAction(id))
            {
                ExecuteEncounterStateAction((EncounterStateAction)id, arguments);
                return;
            }

            switch ((EncounterAction)id)
            {
                case EncounterAction.ScriptedStart:
                    runtime.RequestScriptedEncounter(arguments[0].Integer, arguments[1].Integer);
                    break;
                case EncounterAction.ScriptedCleanup:
                    runtime.RestoreScriptedEncounterPlayer();
                    break;
                case EncounterAction.SetRouteFlags:
                    runtime.SetEncounterRoute(arguments[0].Integer);
                    break;
                case EncounterAction.ActivateAi:
                    runtime.EncounterAiRequested = arguments[0].Boolean;
                    break;
                case EncounterAction.LockAiExit:
                    runtime.EncounterExitLocked = arguments[0].Boolean;
                    break;
                case EncounterAction.SwapRoles:
                    if (triggerEvent.Id is AauEventId.EncounterStarted or AauEventId.EncounterPositionChanged)
                        runtime._encounterSwapQueued = true;
                    break;
                case EncounterAction.ReplacePosition:
                    if (triggerEvent.Id == AauEventId.EncounterPositionChanged && triggerEvent.EncounterPosition is { } selection)
                        selection.NativeOrder = arguments[0].Integer;
                    break;
                case EncounterAction.SetProtectionOverride:
                    runtime.EncounterProtectionOverride = arguments[0].Boolean;
                    break;
                case EncounterAction.SetProtection:
                    runtime.EncounterProtection = arguments[0].Boolean;
                    break;
                default:
                    throw new InvalidDataException($"AA2U encounter action {id} was not bound.");
            }
        }

        internal AauValue EvaluateEncounterExpression(AauValueType type, int id, AauValue[] arguments)
        {
            if (SupportsEncounterStateExpression(type, id))
                return EvaluateEncounterStateExpression(type, id, arguments);

            if (!SupportsEncounterExpression(type, id))
                throw new InvalidDataException($"AA2U {type} encounter expression {id} was not bound.");

            if (type == AauValueType.Boolean)
                return new((EncounterBoolean)id == EncounterBoolean.ProtectionOverride ? runtime.EncounterProtectionOverride : runtime.EncounterProtection);

            return new((EncounterExpression)id switch
            {
                EncounterExpression.PendingPosition => triggerEvent.EncounterPosition?.NativeOrder ?? MissingEncounterValue,
                EncounterExpression.Active => (runtime._encounterRoles ?? triggerEvent.EncounterRoles)?.Active ?? MissingEncounterValue,
                EncounterExpression.Passive => (runtime._encounterRoles ?? triggerEvent.EncounterRoles)?.Passive ?? MissingEncounterValue,
                EncounterExpression.Dominant => triggerEvent.EncounterRoles?.Active ?? MissingEncounterValue,
                EncounterExpression.Submissive => triggerEvent.EncounterRoles?.Passive ?? MissingEncounterValue,
                _ => throw new InvalidDataException($"AA2U encounter expression {id} was not bound.")
            });
        }
    }
}
