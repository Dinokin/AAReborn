using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Encounter;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const string EncounterMusic = "Bgm09.ogg";
    private const double EncounterRevealSeconds = 0.8;
    private const double IncomingSpecialDoorFadeSeconds = 0.6;
    private const double EncounterInterruptionFadeSeconds = 0.5;
    private const double EncounterInterruptionRevealSeconds = 0.8;

    private void OpenEncounter(IReadOnlyList<CampusEncounterRequest> requests)
    {
        var saves = GameSession.Instance;
        if (_campus is not { } campus || (!campus.Visible && !campus.HasActiveEncounter) ||
            !campus.CanProcess() || saves.ActiveDetails() is not { } details)
        {
            foreach (var request in requests)
            {
                saves.RejectCampusEncounter(request);
            }

            return;
        }

        IReadOnlyList<EncounterStyle> styles;
        try
        {
            styles = OriginalEncounterCatalog.LoadStyles(Assets.Instance.ReadMember);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            string tableLoadWarning = $"Could not load the original encounter tables. {error.Message}";
            GD.PushWarning(tableLoadWarning);
            campus.ShowNotice("This encounter scene is unavailable.");
            foreach (var request in requests)
            {
                RejectEncounter(campus, request);
            }

            return;
        }

        bool skip = GameSettings.Instance.GetValue("additional", "skip_intimate_scene").AsBool();
        foreach (var request in requests)
        {
            var launch = saves.LaunchCampusEncounter(request, new(details, styles, skip, !campus.HasActiveEncounter && !_fade.Visible), campus.Autonomy);
            switch (launch)
            {
                case { Mode: null or CampusEncounterMode.Npc }:
                    campus.EncounterFinished(request);
                    break;
                case { Mode: CampusEncounterMode.Skipped, Session: { } simulated }:
                    campus.EncounterFinished(request);
                    campus.ShowEncounterEnding(simulated);
                    break;
                case { Mode: CampusEncounterMode.Interactive, Session: { } session, Actors: { } actors }:
                    ShowEncounter(campus, new(request, session, actors, styles));
                    break;
                default:
                    throw new InvalidOperationException("Campus encounter preparation returned an incomplete result.");
            }
        }
    }

    private static void RejectEncounter(CampusScreen campus, CampusEncounterRequest request)
    {
        GameSession.Instance.RejectCampusEncounter(request);
        campus.EncounterFinished(request);
    }

    private sealed record EncounterPresentation(CampusEncounterRequest Request, CampusEncounterSession Session, CampusEncounterActors Actors, IReadOnlyList<EncounterStyle> Styles);

    private void ShowEncounter(CampusScreen campus, EncounterPresentation presentation, bool coveredByFade = false)
    {
        var session = presentation.Session;
        var request = presentation.Request;
        var actors = presentation.Actors;
        var styles = presentation.Styles;
        var saves = GameSession.Instance;
        if (!campus.BeginEncounterWorld(request))
        {
            if (request.AauScripted)
                RejectEncounter(campus, request);

            return;
        }

        void LoadEncounter()
        {
            if (!saves.Social.IsCurrentEncounter(session))
            {
                campus.EndEncounterWorld(request);
                RejectEncounter(campus, request);

                return;
            }

            EncounterScreen screen;
            try
            {
                global::Godot.Control encounterBackdrop = campus.EncounterBackdrop(request);
                screen = EncounterScreen.Build(
                    request,
                    actors.Initiator,
                    actors.Recipient,
                    actors.PlayerSeat,
                    encounterBackdrop,
                    session,
                    styles,
                    campus.EncounterPeriod);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                string encounterLoadWarning = $"Could not load the original encounter data. {error.Message}";
                GD.PushWarning(encounterLoadWarning);
                campus.EndEncounterWorld(request);
                campus.ShowNotice("This encounter scene is unavailable.");
                RejectEncounter(campus, request);

                return;
            }

            campus.UpdateEncounterIntro(screen.InitiatorIsPrimary);
            campus.Hide();
            string encounterTrackName = request.ActionId == (int)CampusAction.ForceEncounter ? "Bgm08.ogg" : EncounterMusic;
            FadeEncounterMusic(encounterTrackName);
            screen.SelectCueRequested += () => PlayClick(_listSound);
            screen.PositionChanged += (style, initiatorIsPrimary) =>
            {
                if (!saves.Social.IsCurrentEncounter(session))
                    return;

                campus.UpdateEncounterStyle(style, initiatorIsPrimary);
                campus.ApplyEncounterStyleCost(style, session);
            };
            screen.ThreeCharacterEncounterStarted += campus.BeginThreeCharacterEncounter;
            screen.PublicReactionStopsEncounter = delta => !_fade.Visible && campus.PublicReactionStopsEncounter(session, delta);
            bool closing = false;
            campus.EncounterInterruptionRequested += PresentInterruption;

            void PresentInterruption(CampusEncounterInterruption interruption)
            {
                var observer = saves.Social.AauActor(interruption.ObserverSeat);
                if (closing || _fade.Visible || observer is null || !saves.CanPresentRenderedInterruption(session, observer) || !screen.PrepareForInterruption())
                {
                    campus.CompleteEncounterInterruption();

                    return;
                }
                // 43BEC0 leaves the detailed view under a 500ms cover;
                // 43B7B0 reveals the interruption dialogue over 800ms.
                FadeTo(
                    () =>
                {
                    if (!saves.CanPresentRenderedInterruption(session, observer) || saves.ActiveDetails() is not { } activeDetails)
                    {
                        closing = true;
                        campus.EncounterInterruptionRequested -= PresentInterruption;
                        CloseScreen();

                        return;
                    }

                    var encounterPeriod = campus.EncounterPeriod;
                    if (!screen.PresentInterruption(
                        interruption,
                        activeDetails,
                        encounterPeriod,
                        interruptionResult =>
                        {
                            if (closing)
                            {
                                return;
                            }

                            closing = true;
                            campus.EncounterInterruptionRequested -= PresentInterruption;
                            FinishEncounterInterruption(campus, screen, new(interruptionResult, observer, presentation));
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
                    saves.CommitRenderedEncounterExit(screen.Session);
                    CloseScreen();
                    campus.ShowEncounterEnding(screen.Session);
                },
                    _cancelSound,
                    revealDuration: EncounterRevealSeconds);
            };
            AddChild(screen);
            screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            campus.EnableEncounterInterruptions(
                () => !_fade.Visible);

            void CloseScreen()
            {
                screen.Hide();
                screen.QueueFree();
                campus.EndEncounterWorld(request);
                campus.Show();
                campus.EncounterFinished(request);
                campus.RefreshMusic();
            }
        }
        if (coveredByFade)
        {
            LoadEncounter();
        }
        else
        {
            // DEVIATION: original 5ABE90 reveals the transferred pair in the private campus room before the encounter; now the same fade reveals the private backdrop in the encounter view. Reason: the private rooms are loaded by the shared encounter controller.
            bool incomingSpecialDoor = request.ActionId == (int)CampusAction.SpecialDoorEncounter && request.RecipientSeat == actors.PlayerSeat;
            FadeTo(
                LoadEncounter,
                null,
                duration: incomingSpecialDoor ? IncomingSpecialDoorFadeSeconds : FadeSeconds);
        }
    }

}
