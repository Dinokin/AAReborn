using AAReborn.Storage.Cards;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay.Class;
using AAReborn.Modules.Compatibility.AA2U;
using AAReborn.Settings;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    private bool? _classAutoPlayer;

    internal static bool EffectiveAutoPlayer => Instance?._classAutoPlayer ?? GameSettings.StoredAutoPlayer;
    internal event Action? EffectiveAutoPlayerChanged;
    internal event Action<int, Guid, bool>? AauMemberRemoved;
    internal event Action<SelectedPlayerIdentity>? AauPlayerChanged;
    internal event Action<string, bool>? AauNotification;

    internal void SetClassAutoPlayer(bool? enabled)
    {
        bool wasEnabled = EffectiveAutoPlayer;
        _classAutoPlayer = enabled;
        if (wasEnabled != EffectiveAutoPlayer)
            EffectiveAutoPlayerChanged?.Invoke();
    }

    private void ClearAutoPlayerOverride(bool previousPreference)
    {
        bool wasEnabled = _classAutoPlayer ?? previousPreference;
        _classAutoPlayer = null;
        if (wasEnabled != EffectiveAutoPlayer)
            EffectiveAutoPlayerChanged?.Invoke();
    }

    private AauModuleRuntime CreateModuleRuntime(AauClassStorage storage)
    {
        return new(Assets.DataDirectory, storage, Social, new()
        {
            SwitchPlayer = SwitchModulePlayer,
            AddMember = AddModuleMember,
            RemoveMember = RemoveModuleMember,
            Notify = ShowModuleNotification,
            StartEncounter = RequestScriptedEncounter,
            RestoreEncounterPlayer = RestoreScriptedPlayer
        });
    }

    internal void SwitchModulePlayer(int seat)
    {
        if (_active?.PlayerSeat != seat && SelectPlayer(seat) && _active?.SelectedPlayer is { } player)
            AauPlayerChanged?.Invoke(player);
    }

    internal void ShowModuleNotification(string message, bool important)
    {
        AauNotification?.Invoke(message, important);
    }

    internal void AddModuleMember(int seat, RosterMember? member)
    {
        // DEVIATION: original accepts a second character at the same seat; now requires an empty seat. Reason: AAReborn uses the seat as its live character key.
        if (member is not null && _active is { } active && !active.Roster.ContainsKey(seat))
            SetMember(seat, member);
    }

    internal void RemoveModuleMember(int seat)
    {
        if (_active is not { } active || !active.Roster.TryGetValue(seat, out var member) || Modules?.IsRemovingMember(seat) == true)
            return;

        bool playerRemoved = active.PlayerSeat == seat;
        RemoveMember(seat);
        if (playerRemoved && _active is { } remaining)
        {
            var next = remaining.Roster.FirstOrDefault();
            _active = remaining with
            {
                SelectedPlayer = next.Value is { } replacement ? new(next.Key, replacement.CharacterId) : null
            };
            Social.SyncRoster(_active);
        }

        AauMemberRemoved?.Invoke(seat, member.CharacterId, playerRemoved);
    }
}
