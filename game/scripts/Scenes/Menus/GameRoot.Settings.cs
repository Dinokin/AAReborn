using AAReborn.Storage.Cache;
using AAReborn.Ui.Menus;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const string SettingsScene = "res://game/scenes/SettingsScreen.tscn";
    private Task _cacheCleanup = Task.CompletedTask;
    private SettingsScreen? _settings;
    private Control? _settingsOrigin;

    private void BeginSettings(AudioStream? cue)
    {
        if (_fade.Visible)
            return;

        SetMenuActive(false);
        FadeTo(OpenSettings, cue, timing: MenuFade);
    }

    private void OpenSettings()
    {
        _settingsOrigin = _submenuButton;
        _submenuButton = null;
        _settings = Instantiate<SettingsScreen>(SettingsScene);
        _settings.CacheCleanup = _cacheCleanup;
        _settings.ClearCachesRequested += ClearCaches;
        _settings.Closed += ReturnFromSettings;

        if (_title is not null)
            _settings.AppearanceChanged += _title.Menu.RefreshAppearance;

        AddChild(_settings);
    }

    private void ClearCaches()
    {
        _cacheCleanup = ClearCachesAsync();
        _settings!.CacheCleanup = _cacheCleanup;
    }

    private async Task ClearCachesAsync()
    {
        DiskCacheCleanup cleanup = await DiskCache.ClearAsync();

        if (!IsInstanceValid(this) || !IsInsideTree())
            return;

        _notifications.ShowNotice(SettingsScreen.CacheCleanupNotice(cleanup), !cleanup.Complete);
    }

    private void ReturnFromSettings(bool confirmed)
    {
        if (confirmed)
        {
            FadeTo(CloseSettingsToTitle, _confirmSound);

            return;
        }

        PlayClick(_cancelSound);
        CloseSettings();
    }

    private void CloseSettings()
    {
        _settings?.Hide();
        _settings?.QueueFree();
        _settings = null;
        _bedroom?.RefreshAppearance();
        _gameplayMenu?.RefreshAppearance();

        if (_bedroom is not null)
            GameplayMenu.StyleButton(_bedroom.MenuButton);

        if (_campus is not null)
            GameplayMenu.StyleButton(_campus.MenuButton);

        _roster?.RefreshRoomAppearance();
        _submenuButton = _settingsOrigin;
        _settingsOrigin = null;
        SetMenuActive(true);
        RestoreFocus();
    }

    private void CloseSettingsToTitle()
    {
        CloseSettings();

        if (_bedroom is not null)
            ReturnFromBedroom();
    }
}