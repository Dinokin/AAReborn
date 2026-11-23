using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Modules.Compatibility.AA2U;

internal sealed partial class AauModuleRuntime
{
    private CampusEncounterSession? _encounterSession;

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

    private void SetEncounterRoute(int flags)
    {
        Social?.SetEncounterRoute(_encounterSession, flags);
    }
}
