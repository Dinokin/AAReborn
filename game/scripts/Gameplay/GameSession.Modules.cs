using AAReborn.Storage.Cards;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Modules.Compatibility.AA2U;
using AAReborn.Settings;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    private bool? _classAutoPlayer;
    private SelectedPlayerIdentity? _pendingCampusPlayer;

    internal static bool EffectiveAutoPlayer => Instance?._classAutoPlayer ?? GameSettings.StoredAutoPlayer;
    internal event Action? EffectiveAutoPlayerChanged;
    internal event Action<int, Guid, bool>? AauMemberRemoved;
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
        if (ModulePlayerAt(seat) is { } selected)
            RequestModulePlayerSwitch(selected);
    }

    private SelectedPlayerIdentity? ModulePlayerAt(int seat)
    {
        return _active?.Roster.GetValueOrDefault(seat) is { NativeCard: not null } member ? new(seat, member.CharacterId) : null;
    }

    private void RequestModulePlayerSwitch(SelectedPlayerIdentity selected)
    {
        bool alreadySelected = _active?.PlayerSeat == selected.Seat;
        if (_campusClock is not null)
        {
            // DEVIATION: AAReborn applied module player changes while campus still used the old player. Now the change waits for the controller handoff. Reason: active interactions need a stable player.
            _pendingCampusPlayer = alreadySelected ? null : selected;
        }
        else if (!alreadySelected)
        {
            ApplySelectedPlayer(selected);
        }
    }

    internal RosterMember? CommitCampusPlayerSwitch(CampusPeriodClock clock, CampusWorld world)
    {
        if (!ReferenceEquals(_campusClock, clock) || _pendingCampusPlayer is not { } selected)
            return null;

        if (ModulePlayerAt(selected.Seat) != selected || world.ValidatePlayerSwitch(selected) is null)
        {
            _pendingCampusPlayer = null;

            return null;
        }

        Social.ActiveAutonomy?.PrepareModulePlayerSwitch(selected.Seat);
        if (!ReferenceEquals(_campusClock, clock) || _pendingCampusPlayer != selected)
            return null;

        _pendingCampusPlayer = null;
        if (ModulePlayerAt(selected.Seat) != selected ||
            world.ValidatePlayerSwitch(selected) is not { } playerSwitch || _active?.PlayerSeat != playerSwitch.Previous)
            return null;

        world.TransferPlayerControl(playerSwitch);
        ApplySelectedPlayer(selected);
        world.SchoolDay.EnterRoom(selected.Seat, world.PlayerLocation.Room);

        return playerSwitch.Member;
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
