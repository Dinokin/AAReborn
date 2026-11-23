using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial class AauModuleRuntime
{
    private const int ForcedEncounterRouteMask = 0x1e;
    private CampusEncounterSession? _encounterSession;
    private int? _encounterRouteOverride;

    internal bool EncounterProtectionOverride
    {
        get; private set;
    }
    internal bool EncounterProtection
    {
        get; private set;
    }

    private void RequestScriptedEncounter(int playerSeat, int partnerSeat)
    {
        if (playerSeat != partnerSeat && _cards.ContainsKey(playerSeat) && _appearanceCards.TryGetValue(partnerSeat, out var partner))
            sessionCallbacks?.StartEncounter(playerSeat, new(partnerSeat, partner.CharacterId));
    }

    private void RestoreScriptedEncounterPlayer()
    {
        sessionCallbacks?.RestoreEncounterPlayer();
    }

    internal bool HasScriptedEncounterPlayer(int seat)
    {
        return PlayerSeat() == seat;
    }

    internal bool HasScriptedEncounterCard(SelectedPlayerIdentity identity)
    {
        return _appearanceCards.GetValueOrDefault(identity.Seat)?.CharacterId == identity.CharacterId;
    }

    internal int? SetScriptedPlayerIdle()
    {
        int current = PlayerSeat();
        if (!_cards.TryGetValue(current, out var card))
            return null;

        card.NpcStatus = (int)CampusAiState.Idle;

        return current;
    }

    internal CampusEncounterRoute ScriptedEncounterRoute()
    {
        return (_encounterRouteOverride.GetValueOrDefault() & ForcedEncounterRouteMask) != 0 ? CampusEncounterRoute.Forced : CampusEncounterRoute.Invitation;
    }

    private void SetEncounterRoute(int flags)
    {
        if (_encounterSession is { } encounter)
            encounter.RouteFlags = flags;
        else
            _encounterRouteOverride = flags;
    }

    internal int? TakeEncounterRoute()
    {
        int? pending = _encounterRouteOverride;
        _encounterRouteOverride = null;

        return pending;
    }
}
