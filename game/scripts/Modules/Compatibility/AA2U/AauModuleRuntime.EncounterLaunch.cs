using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial class AauModuleRuntime
{
    private const int ScriptedEncounterStamina = 100;
    private const int ScriptedEncounterElapsedSeconds = 1;
    private const int ForcedEncounterRouteMask = 0x1e;
    private SelectedPlayerIdentity? _scriptedReturnPlayer;
    private SelectedPlayerIdentity? _scriptedPartner;
    private CampusEncounterSession? _encounterSession;
    private int? _encounterRouteOverride;

    internal bool SuppressScriptedEncounterInterruption => _scriptedReturnPlayer.HasValue;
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
        if (playerSeat == partnerSeat || CardActor(playerSeat) is not { } player || !_appearanceCards.TryGetValue(partnerSeat, out var partner)
            || sessionCallbacks?.SelectedPlayer() is not { } original)
            return;

        sessionCallbacks.SwitchPlayer(playerSeat);
        if (PlayerSeat() != playerSeat)
            return;

        _scriptedReturnPlayer ??= original;
        _scriptedPartner = new(partnerSeat, partner.CharacterId);
        player.Stamina = unchecked(player.Stamina + ScriptedEncounterStamina);
        SetModulePeriodTimer(ScriptedEncounterElapsedSeconds);
    }

    internal CampusEncounterRequest? TakeScriptedEncounter(int playerSeat, int room)
    {
        if (_scriptedPartner is not { } partner || PlayerSeat() != playerSeat)
            return null;

        _scriptedPartner = null;
        if (partner.Seat == playerSeat || _appearanceCards.GetValueOrDefault(partner.Seat)?.CharacterId != partner.CharacterId)
        {
            RejectScriptedEncounter();
            return null;
        }

        bool forced = (_encounterRouteOverride.GetValueOrDefault() & ForcedEncounterRouteMask) != 0;
        return new((int)(forced ? CampusAction.ForceEncounter : CampusAction.InviteToEncounter), playerSeat, partner.Seat, room,
            forced ? CampusEncounterRoute.Forced : CampusEncounterRoute.Invitation)
        {
            AauScripted = true
        };
    }

    internal void RejectScriptedEncounter()
    {
        _encounterRouteOverride = null;
        RestoreScriptedPlayer();
    }

    private void RestoreScriptedPlayer()
    {
        if (_scriptedReturnPlayer is not { } original)
            return;

        _scriptedReturnPlayer = null;
        int current = PlayerSeat();
        if (_cards.TryGetValue(current, out var card))
        {
            card.NpcStatus = (int)CampusAiState.Idle;
            NpcActivity?.CancelModuleNpcAction(current);
        }

        // DEVIATION: original restores a native action target pointer; now restores the selected card through the campus controller. Reason: its scheduler owns active actions.
        if (_appearanceCards.GetValueOrDefault(original.Seat)?.CharacterId == original.CharacterId)
            sessionCallbacks?.SwitchPlayer(original.Seat);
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
