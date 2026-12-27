using AAReborn.AssetLoading;
using AAReborn.Settings;
using AAReborn.Ui;
using AAReborn.Ui.Campus;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private AudioStream? _cancelSound;
    private AudioStreamPlayer _clickSound = null!;
    private AudioStream? _confirmSound;
    private AudioStream? _listSound;
    private AudioStream? _selectSound;

    private bool LoadMenuSounds()
    {
        _selectSound = Sound(MenuSound.Select);
        _confirmSound = Sound(MenuSound.Confirm);
        _cancelSound = Sound(MenuSound.Cancel);
        _listSound = Sound(MenuSound.List);

        return _selectSound is not null && _confirmSound is not null && _cancelSound is not null && _listSound is not null;
    }

    private static AudioStream? Sound(MenuSound cue) => Assets.Instance.Sound($"dse_00_{(int)cue:00}.wav");

    private void PlayPageSound(bool back)
    {
        PlayClick(back ? _cancelSound : _confirmSound);
    }

    private void PlayMenuCue(MenuSound cue)
    {
        PlayClick(cue switch
        {
            MenuSound.List => _listSound,
            MenuSound.Select => _selectSound,
            MenuSound.Confirm => _confirmSound,
            MenuSound.Cancel => _cancelSound,
            _ => throw new ArgumentOutOfRangeException(nameof(cue))
        });
    }

    private void PlayCampusCue(CampusCue cue)
    {
        PlayClick(cue switch
        {
            CampusCue.Open => _listSound,
            CampusCue.Confirm => _confirmSound,
            CampusCue.Back => _cancelSound,
            _ => _cancelSound
        });
    }

    private void ApplySoundSettings(string group, string key)
    {
        if (group == "additional" && key == "custom_bgm_enabled")
            _music.RefreshSources();

        if (group != "sound")
            return;

        _music.ApplyGain();
        _clickSound.VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects");
    }

    private void PlayClick(AudioStream? stream)
    {
        _clickSound.Stop();
        _clickSound.Stream = stream;
        _clickSound.Play();
    }
}