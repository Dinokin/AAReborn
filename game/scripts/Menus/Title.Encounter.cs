using Godot;

public partial class Title
{
    private const string EncounterMusic = "Bgm09.ogg";
    private Tween? _encounterMusicFade;
    private float _musicGain = 1;

    private void OpenEncounter(IReadOnlyList<CampusEncounterRequest> requests)
    {
        var saves = ClassSaves.Instance;
        if (_campus is not { Visible: true } campus || !campus.CanProcess() || saves.ActiveDetails() is not { } details)
            return;

        IReadOnlyList<EncounterStyle> styles;
        try
        {
            styles = EncounterStyle.Load();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            GD.PushWarning($"Could not load the original encounter tables. {error.Message}");
            campus.ShowEncounterNotice("This encounter scene is unavailable.");
            return;
        }

        bool skip = GameSettings.Instance.GetValue("additional", "skip_intimate_scene").AsBool();
        foreach (var request in requests)
        {
            if (!details.Roster.TryGetValue(request.InitiatorSeat, out var initiator) ||
                !details.Roster.TryGetValue(request.RecipientSeat, out var recipient))
                continue;
            bool playerPair = request.InitiatorSeat == details.PlayerSeat || request.RecipientSeat == details.PlayerSeat;
            // 0x47A170 runs the simulator when skipped or both cards use the male rig.
            if (!playerPair || skip || (initiator.Gender == 0 && recipient.Gender == 0))
                saves.Social.SimulateEncounter(request, details.CycleDay, styles);
            else if (!_fade.Visible && saves.Social.BeginEncounter(request, details.CycleDay) is { } session)
                ShowEncounter(campus, request, initiator, recipient, details.PlayerSeat, session, styles);
        }
    }

    private void ShowEncounter(CampusScreen campus, CampusEncounterRequest request, RosterMember initiator,
        RosterMember recipient, int playerSeat, CampusEncounterSession session, IReadOnlyList<EncounterStyle> styles)
    {
        var campusProcessMode = campus.ProcessMode;
        campus.ProcessMode = ProcessModeEnum.Disabled;
        FadeTo(() =>
        {
            EncounterScreen screen;
            try
            {
                screen = EncounterScreen.Build(request, initiator, recipient, playerSeat,
                    campus.EncounterBackdrop(request), session, styles);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                GD.PushWarning($"Could not load the original encounter data. {error.Message}");
                campus.ProcessMode = campusProcessMode;
                campus.ShowEncounterNotice("This encounter scene is unavailable.");
                return;
            }

            campus.Hide();
            FadeEncounterMusic(request.Action == 38 && request.InitiatorSeat == playerSeat ? "Bgm08.ogg" : EncounterMusic);
            screen.SelectCueRequested += () => PlayClick(_listSound);
            screen.EndRequested += () => FadeTo(() =>
            {
                ClassSaves.Instance.Social.RecordEncounterExit(request, screen.Session);
                screen.Hide();
                screen.QueueFree();
                FadeEncounterMusic(CampusMusic);
                campus.ProcessMode = campusProcessMode;
                campus.Show();
            }, _cancelSound, revealDuration: 0.8);
            AddChild(screen);
            screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }, null);
    }

    private void FadeEncounterMusic(string name)
    {
        if (Assets.Instance.Music(name) is not { } track)
            return;
        const double fadeSeconds = 0.3;
        _encounterMusicFade?.Kill();
        _encounterMusicFade = CreateTween();
        _encounterMusicFade.TweenMethod(Callable.From<float>(ApplyMusicGain), _musicGain, 0f, fadeSeconds);
        _encounterMusicFade.TweenCallback(Callable.From(() => PlayMusicTrack(track)));
        _encounterMusicFade.TweenMethod(Callable.From<float>(ApplyMusicGain), 0f, 1f, fadeSeconds);
    }

    private void ApplyMusicGain(float gain)
    {
        _musicGain = gain;
        _music.VolumeDb = GameSettings.Instance.ChannelVolumeDb("bgm", gain);
    }
}
