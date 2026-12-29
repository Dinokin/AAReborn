using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Modules;
using AAReborn.Settings;

namespace AAReborn.Gameplay;

public partial class GameSession
{
    internal AauModuleSession? Modules { get; private set; }
    internal int ModulePlayerSeat => _active is { Roster.Count: > 0 } active ? active.PlayerSeat : -1;
    internal int ModuleCycleDay => _active?.CycleDay ?? 1;
    internal static bool EffectiveAutoPlayer => Instance?.Modules?.AutoPlayer ?? GameSettings.StoredAutoPlayer;

    internal event Action<string, bool>? ModuleNotice;
    internal event Action<int, RosterMember>? ModuleCharacterChanged;

    internal bool ToggleAutoPlayer()
    {
        bool enabled = !EffectiveAutoPlayer;
        bool clearedModuleOverride = Modules?.ClearAutoPlayer() == true;

        return GameSettings.Instance.SetValue("additional", GameSettings.AutoPlayerKey, enabled) || clearedModuleOverride;
    }

    private void OpenModules(AauModuleSave? saved, AauModuleSession.PreparedRoster? prepared = null)
    {
        var runtime = new AauModuleSession(this, Assets.DataDirectory, saved);
        Modules = runtime;
        Social.Modules = runtime;
        runtime.OpenRoster(_active!, prepared);
    }

    private void CloseModules()
    {
        Modules?.Close();
        Modules = null;
        Social.Modules = null;
        _moduleRosterChanges.Clear();
    }

    private bool PrepareModuleRemoval(int seat, Guid characterId)
    {
        AauModuleSession? runtime = Modules;

        if (runtime?.Retire(seat, characterId) == false)
            return false;

        return runtime == Modules && ModuleMemberAt(seat)?.CharacterId == characterId;
    }

    internal RosterMember? ModuleMemberAt(int seat) => _active?.Roster.GetValueOrDefault(seat);

    internal void ShowModuleNotice(string message, bool important)
    {
        ModuleNotice?.Invoke(message, important);
    }

    internal void PublishModuleCharacter(int seat, RosterMember updated)
    {
        if (_active?.Roster.GetValueOrDefault(seat)?.CharacterId != updated.CharacterId)
            return;

        _active.Roster[seat] = updated;
        ModuleCharacterChanged?.Invoke(seat, updated);
    }

    internal int ModuleClubType(byte club) => _active is { } details && club < ClassData.ClubCount && club < details.Clubs.Count ? details.Clubs[club].Category : -1;
}