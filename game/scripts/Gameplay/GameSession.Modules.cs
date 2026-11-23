using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay.Class;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    internal event Action<int, Guid, bool>? AauMemberRemoved;
    internal event Action<SelectedPlayerIdentity>? AauPlayerChanged;
    internal event Action<string, bool>? AauNotification;

    private AauModuleRuntime CreateModuleRuntime(AauClassStorage storage)
    {
        return new(Assets.DataDirectory, storage, Social, new()
        {
            SelectedPlayer = ModuleSelectedPlayer,
            SwitchPlayer = SwitchModulePlayer,
            AddMember = AddModuleMember,
            RemoveMember = RemoveModuleMember,
            Notify = ShowModuleNotification
        });
    }

    private SelectedPlayerIdentity? ModuleSelectedPlayer()
    {
        return ActiveDetails()?.SelectedPlayer;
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

    internal void AddModuleMember(int seat, CharacterCard? card)
    {
        // DEVIATION: original accepts a second character at the same seat; now requires an empty seat. Reason: AAReborn uses the seat as its live character key.
        if (card is not null && _active is { } active && !active.Roster.ContainsKey(seat))
            SetMember(seat, card.Member);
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
