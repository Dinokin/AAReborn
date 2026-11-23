using AAReborn.Content.Original;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Encounters;
using AAReborn.Modules.Compatibility.AA2U.Lua;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed record AauCardNames(string Family, string Given)
{
    internal string StorageKey(int seat)
    {
        return FormattableString.Invariant($"{seat} {Family} {Given}");
    }
}

internal readonly record struct AauLuaActivity(int Action, int Status, int Target, int Room);

internal sealed partial class AauModuleRuntime
{
    private AauLuaHost? _lua;
    private string? _luaStartupProblem;

    internal int LuaPeriod => _timingPeriod;

    internal void ConnectLua(AauLuaHost? host, string? startupProblem)
    {
        _lua = host;
        _luaStartupProblem = startupProblem;
        host?.Attach(this);
    }

    internal AauCardNames? LuaCharacter(int seat)
    {
        return _cards.GetValueOrDefault(seat)?.Names;
    }

    internal int LuaRoom(int seat)
    {
        return _cards.GetValueOrDefault(seat)?.TimingRoom ?? UnplacedRoom;
    }

    internal int LuaPoints(int owner, int target, AauRelationshipAxis axis)
    {
        return RelationshipPoints(owner, target, axis);
    }

    internal void SetLuaPoints(int owner, int target, ReadOnlySpan<float> points)
    {
        SetRelationshipPoints(owner, target, points);
    }

    internal AauLuaActivity LuaActivity(int seat)
    {
        var activity = social?.AiActivitySource?.Invoke(seat) ?? CampusAiActivity.Initial;
        int status = NpcStatusOverride(seat) ?? NpcActivity?.ModuleNpcStatus(seat) ??
            (activity.AiState == (int)CampusAiState.Unknown ? (int)CampusAiState.Idle : activity.AiState);

        return new(activity.ActionId, status, activity.ControllerTargetSeat ?? -1, NpcDestination(seat));
    }

    internal int? LuaTrait(int seat, int trait)
    {
        return CardActor(seat)?.AauTraitFlag(trait);
    }

    internal int? LuaLover(int seat, int target)
    {
        return (uint)target < ClassData.SeatCount ? CardActor(seat)?.OrdinaryLoverFlag(target) : null;
    }

    internal int? LuaEncounterWord(int seat, int target, EncounterCounterKind kind, int? replacement)
    {
        if ((uint)target >= ClassData.SeatCount || CardActor(seat) is not { } actor)
            return null;

        int offset = OriginalEncounterCounterIds.PairOffset(kind, target);
        if (replacement is { } write)
            actor.Status.SetEncounterWord(offset, write);

        return actor.Status.EncounterWord(offset);
    }

    internal int? LuaCompatibility(int seat, int target, int? replacement)
    {
        if ((uint)target >= ClassData.SeatCount || CardActor(seat) is not { } actor)
            return null;

        if (replacement is { } write)
            actor.SetCompatibility(target, write);

        return actor.CompatibilityWith(target);
    }

    internal AauNpcIntent? ApplyLuaMovement(int seat, AauNpcIntent intent, bool observing)
    {
        return _lua is { } host ? host.Movement(seat, intent, observing) : intent;
    }

    internal void BeforeLuaRoster(bool onCampus, bool selectingPlayer)
    {
        const int rosterEvent = 13;
        const int showRoster = 1;
        const int editableRoster = 2;
        const int playerSelection = 1;
        const int rosterFadeMilliseconds = 500;
        int kind = !onCampus && selectingPlayer ? playerSelection : editableRoster;
        _lua?.Emit("ui_event", new(rosterEvent), new(showRoster), new(kind), new(0), new(rosterFadeMilliseconds), new(rosterFadeMilliseconds), new(0));
    }

    private sealed partial class AauInvocation
    {
        internal bool CalledLua
        {
            get; private set;
        }
        internal string? LuaProblem
        {
            get; private set;
        }

        private AauValue CallLua(AauValueType type, string definition)
        {
            CalledLua = true;
            var called = runtime._lua!.Call(type, definition);
            LuaProblem ??= called.Problem;

            return called.Result;
        }
    }
}
