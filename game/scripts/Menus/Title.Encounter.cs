using Godot;

public partial class Title
{
    private const string EncounterMusic = "Bgm09.ogg";
    private const double EncounterRevealSeconds = 0.8;
    private const double EncounterInterruptionFadeSeconds = 0.5;
    private const double EncounterInterruptionRevealSeconds = 0.8;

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
            string computedMessage = $"Could not load the original encounter tables. {error.Message}";
            GD.PushWarning(computedMessage);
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
            if (!playerPair || CampusSocialRules.AdditionalFlag("pc_auto_mode"))
            {
                campus.BeginNpcEncounter(request, styles);
                campus.EncounterFinished(request);
            }
            else if (skip || (initiator.Gender == 0 && recipient.Gender == 0))
            {
                var session = saves.Social.SimulateEncounterSession(request, details.CycleDay, styles);
                campus.EncounterFinished(request);
                if (session is not null)
                {
                    campus.ShowEncounterEnding(session);
                }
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
                global::CampusEncounterRequest computedRequest = request;
                global::RosterMember computedInitiator2 = initiator;
                global::RosterMember computedRecipient2 = recipient;
                int computedPlayerSeat2 = playerSeat;
                global::Godot.Control computedBackdrop2 = campus.EncounterBackdrop(request);
                screen = EncounterScreen.Build(
                    computedRequest,
                    computedInitiator2,
                    computedRecipient2,
                    computedPlayerSeat2,
                    computedBackdrop2,
                    session,
                    styles,
                    campus.EncounterPeriod);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                string computedMessage2 = $"Could not load the original encounter data. {error.Message}";
                GD.PushWarning(computedMessage2);
                campus.EndEncounterWorld(request);
                campus.ShowEncounterNotice("This encounter scene is unavailable.");
                campus.EncounterFinished(request);

                return;
            }

            campus.UpdateEncounterIntro(screen.InitiatorIsPrimary);
            campus.Hide();
            string encounterMusic = request.Action == (int)CampusAction.ForceEncounter ? "Bgm08.ogg" : EncounterMusic;
            FadeEncounterMusic(encounterMusic);
            screen.SelectCueRequested += () => PlayClick(_listSound);
            screen.PositionChanged += (style, initiatorIsPrimary) =>
            {
                campus.UpdateEncounterStyle(style, initiatorIsPrimary);
                campus.ApplyEncounterStyleCost(style, session);
            };
            screen.ThreeCharacterEncounterStarted += campus.BeginThreeCharacterEncounter;
            bool closing = false;
            campus.EncounterInterruptionRequested += PresentInterruption;

            void PresentInterruption(CampusEncounterInterruption interruption)
            {
                if (closing || _fade.Visible || !screen.PrepareForInterruption())
                {
                    campus.CompleteEncounterInterruption();

                    return;
                }
                // 43BEC0 leaves the detailed view under a 500ms cover;
                // 43B7B0 reveals the interruption dialogue over 800ms.
                FadeTo(
                    () =>
                {
                    var activeDetails = ClassSaves.Instance.ActiveDetails()!;
                    var encounterPeriod = campus.EncounterPeriod;
                    if (!screen.PresentInterruption(
                        interruption,
                        activeDetails,
                        encounterPeriod,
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
                    duration: EncounterInterruptionFadeSeconds,
                    revealDuration: EncounterInterruptionRevealSeconds);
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
                    campus.ShowEncounterEnding(screen.Session);
                },
                    _cancelSound,
                    revealDuration: EncounterRevealSeconds);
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
            FadeTo(
                LoadEncounter,
                null);
        }
    }

}
