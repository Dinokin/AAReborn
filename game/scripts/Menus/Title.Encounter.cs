using Godot;

public partial class Title
{
    private const string EncounterMusic = "Bgm09.ogg";

    private void OpenEncounter(IReadOnlyList<CampusEncounterRequest> requests)
    {
        var saves = ClassSaves.Instance;
        if (_campus is not { } campus || (!campus.Visible && !campus.HasActiveEncounter) ||
            !campus.CanProcess() || saves.ActiveDetails() is not { } details)
        {
            return;
        }

        IReadOnlyList<EncounterStyle> styles;
        try
        {
            styles = EncounterStyle.Load();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            GD.PushWarning($"Could not load the original encounter tables. {error.Message}");
            campus.ShowEncounterNotice("This encounter scene is unavailable.");
            foreach (var request in requests)
            {
                campus.EncounterFinished(request);
            }

            return;
        }

        bool skip = GameSettings.Instance.GetValue("additional", "skip_intimate_scene").AsBool();
        foreach (var request in requests)
        {
            if (!details.Roster.TryGetValue(request.InitiatorSeat, out var initiator) ||
                !details.Roster.TryGetValue(request.RecipientSeat, out var recipient))
            {
                campus.EncounterFinished(request);
                continue;
            }
            bool playerPair = request.InitiatorSeat == details.PlayerSeat || request.RecipientSeat == details.PlayerSeat;
            // 0x47A170 runs the simulator when skipped or both cards use the male rig.
            if (!playerPair || skip || (initiator.Gender == 0 && recipient.Gender == 0))
            {
                saves.Social.SimulateEncounter(request, details.CycleDay, styles);
                campus.EncounterFinished(request);
            }
            else if (!campus.HasActiveEncounter && !_fade.Visible && saves.Social.BeginEncounter(request, details.CycleDay) is { } session)
            {
                ShowEncounter(
                    campus,
                    request,
                    initiator,
                    recipient,
                    details.PlayerSeat,
                    session,
                    styles);
            }
            else
            {
                campus.EncounterFinished(request);
            }
        }
    }

    private void ShowEncounter(
        CampusScreen campus,
        CampusEncounterRequest request,
        RosterMember initiator,
        RosterMember recipient,
        int playerSeat,
        CampusEncounterSession session,
        IReadOnlyList<EncounterStyle> styles,
        bool coveredByFade = false)
    {
        if (!campus.BeginEncounterWorld(request))
        {
            return;
        }

        void LoadEncounter()
        {
            EncounterScreen screen;
            try
            {
                screen = EncounterScreen.Build(
                    request,
                    initiator,
                    recipient,
                    playerSeat,
                    campus.EncounterBackdrop(request),
                    session,
                    styles,
                    campus.EncounterPeriod);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                GD.PushWarning($"Could not load the original encounter data. {error.Message}");
                campus.EndEncounterWorld(request);
                campus.ShowEncounterNotice("This encounter scene is unavailable.");
                campus.EncounterFinished(request);

                return;
            }

            campus.Hide();
            FadeEncounterMusic(request.Action == 38 && request.InitiatorSeat == playerSeat ? "Bgm08.ogg" : EncounterMusic);
            screen.SelectCueRequested += () => PlayClick(_listSound);
            screen.PositionChanged += campus.UpdateEncounterStyle;
            bool closing = false;
            campus.EncounterInterruptionRequested += PresentInterruption;

            void PresentInterruption(CampusEncounterInterruption interruption)
            {
                if (closing || _fade.Visible || !screen.PrepareForInterruption())
                {
                    campus.CompleteEncounterInterruption();

                    return;
                }
                // 43BDA0 covers the old renderer before entering the original
                // three-person dialogue; keep the campus scheduler running.
                FadeTo(
                    () =>
                {
                    if (!screen.PresentInterruption(
                        interruption,
                        ClassSaves.Instance.ActiveDetails()!,
                        campus.EncounterPeriod,
                        result =>
                        {
                            if (closing)
                            {
                                return;
                            }

                            closing = true;
                            campus.EncounterInterruptionRequested -= PresentInterruption;
                            FinishEncounterInterruption(
                                campus,
                                screen,
                                request,
                                result,
                                styles);
                        }))
                    {
                        campus.CompleteEncounterInterruption();
                    }
                },
                    null,
                    duration: 0.5);
            }
            screen.EndRequested += () =>
            {
                if (closing)
                {
                    return;
                }

                closing = true;
                campus.EncounterInterruptionRequested -= PresentInterruption;
                FadeTo(
                    () =>
                {
                    ClassSaves.Instance.Social.RecordEncounterExit(request, screen.Session);
                    screen.Hide();
                    screen.QueueFree();
                    campus.EndEncounterWorld(request);
                    campus.Show();
                    campus.EncounterFinished(request);
                    campus.RefreshMusic();
                },
                    _cancelSound,
                    revealDuration: 0.8);
            };
            AddChild(screen);
            screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            campus.EnableEncounterInterruptions(
                () => !_fade.Visible);
        }
        if (coveredByFade)
        {
            LoadEncounter();
        }
        else
        {
            FadeTo(LoadEncounter, null);
        }
    }

}
