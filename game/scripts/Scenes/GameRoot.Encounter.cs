using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Encounter;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const int EncounterMusic = 9;
    private const int ForcedEncounterMusic = 8;
    private const double EncounterRevealSeconds = 0.8;
    private const double IncomingSpecialDoorFadeSeconds = 0.6;
    private const double EncounterInterruptionFadeSeconds = 0.5;
    private const double EncounterInterruptionRevealSeconds = 0.8;

    private void OpenModuleEncounter(CampusEncounterRequest request)
    {
        OpenEncounter([request]);
    }

    private void OpenEncounter(IReadOnlyList<CampusEncounterRequest> requests)
    {
        var saves = GameSession.Instance;
        if (_campus is not { } campus || (!campus.Visible && !campus.HasActiveEncounter) ||
            !campus.CanProcess() || saves.ActiveDetails() is not { } details)
            return;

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
                campus.EncounterFinished(request);
            }

            return;
        }

        bool skip = GameSettings.Instance.GetValue("additional", "skip_intimate_scene").AsBool();
        foreach (var request in requests)
        {
            var launch = saves.LaunchCampusEncounter(request, new(details, styles, skip, !campus.HasActiveEncounter && !campus.HasPrivateDoorConversation && !_fade.Visible), campus.Autonomy);
            switch (launch)
            {
                case { Mode: null or CampusEncounterMode.Npc }:
                    campus.EncounterFinished(request);
                    break;
                case { Mode: CampusEncounterMode.Skipped, Session: { } simulated }:
                    campus.EncounterFinished(request, completed: true);
                    campus.ShowEncounterEnding(simulated);
                    break;
                case { Mode: CampusEncounterMode.Interactive, Session: { } session, Actors: { } actors }:
                    ShowEncounter(campus, new(session, actors, styles));
                    break;
                default:
                    throw new InvalidOperationException("Campus encounter preparation returned an incomplete result.");
            }
        }
    }

    private sealed record EncounterPresentation(CampusEncounterSession Session, CampusEncounterActors Actors, IReadOnlyList<EncounterStyle> Styles);

    private void ShowEncounter(CampusScreen campus, EncounterPresentation presentation, bool coveredByFade = false)
    {
        var session = presentation.Session;
        var request = session.Request;
        var actors = presentation.Actors;
        var styles = presentation.Styles;
        var saves = GameSession.Instance;
        if (campus.BeginEncounterWorld(request) is not { } appearances)
        {
            saves.Modules?.EndRenderedEncounter(session);
            return;
        }

        var assets = Assets.Instance;
        int assetGeneration = assets.ClassCacheGeneration;
        CancellationTokenSource? preparationCancellation = null;
        EncounterMotion.PreparingPair? preparation = null;

        void LoadEncounter()
        {
            var preparedModels = assets.ClassCacheGeneration == assetGeneration ? preparation?.ReadyModels() : null;
            preparation = null;
            preparationCancellation?.Cancel();
            preparationCancellation?.Dispose();
            preparationCancellation = null;
            if (!saves.Social.IsCurrentEncounter(session))
            {
                saves.Modules?.EndRenderedEncounter(session);
                campus.EndEncounterWorld(request);
                campus.EncounterFinished(request);

                return;
            }

            Control encounterBackdrop;
            EncounterScreen screen;
            try
            {
                encounterBackdrop = campus.EncounterBackdrop(request);
                screen = EncounterScreen.Build(
                    actors,
                    appearances,
                    encounterBackdrop,
                    new(session, styles, campus.Period) { PreparedModels = preparedModels });
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                saves.Modules?.EndRenderedEncounter(session);
                string encounterLoadWarning = $"Could not load the original encounter data. {error.Message}";
                GD.PushWarning(encounterLoadWarning);
                campus.EndEncounterWorld(request);
                campus.ShowNotice("This encounter scene is unavailable.");
                campus.EncounterFinished(request);

                return;
            }

            PresentCampusIntro();
            campus.Hide();
            int encounterTrack = request.ActionId == (int)CampusAction.ForceEncounter ? ForcedEncounterMusic : EncounterMusic;
            RequestMusic(encounterTrack, EncounterMusicFadeMilliseconds);
            screen.SelectCueRequested += () => PlayClick(_listSound);
            screen.IntroRolesSwapped += PresentCampusIntro;
            screen.PositionChanged += PresentCampusPosition;
            screen.ThreeCharacterEncounterStarted += campus.BeginThreeCharacterEncounter;
            screen.PublicReactionStopsEncounter = delta => !_fade.Visible && campus.PublicReactionStopsEncounter(session, delta);
            bool closing = false;
            campus.EncounterInterruptionRequested += PresentInterruption;

            void PresentInterruption(CampusEncounterInterruption interruption)
            {
                var observer = saves.Social.ActorAt(interruption.ObserverSeat);
                if (closing || _fade.Visible || observer is null || !saves.CanPresentRenderedInterruption(session, observer) || !screen.PrepareForInterruption())
                {
                    campus.Autonomy?.CompleteEncounterInterruption();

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

                    var encounterPeriod = campus.Period;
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
                        campus.Autonomy?.CompleteEncounterInterruption();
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
                var appearance = screen.PartnerAppearanceForDialogue();
                FadeTo(
                    () =>
                {
                    saves.CommitRenderedEncounterExit(screen.Session, deferModuleClose: true);
                    CloseScreen(completed: true);
                    campus.ShowEncounterEnding(screen.Session, appearance);
                },
                    _cancelSound,
                    revealDuration: EncounterRevealSeconds);
            };
            AddChild(screen);
            screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            campus.AttachEncounterSpeechBubbles(encounterBackdrop);
            campus.EnableEncounterInterruptions(
                () => !_fade.Visible);

            void PresentCampusIntro()
            {
                if (saves.Social.IsCurrentEncounter(session))
                    campus.UpdateEncounterIntro(session.InitiatorPlaysFirstCampusClip);
            }

            void PresentCampusPosition(EncounterStyle style)
            {
                if (!saves.Social.IsCurrentEncounter(session))
                    return;

                campus.UpdateEncounterStyle(style, session.InitiatorPlaysFirstCampusClip);
                campus.ApplyEncounterStyleCost(style, session);
            }

            void CloseScreen(bool completed = false)
            {
                screen.Hide();
                screen.QueueFree();
                campus.EndEncounterWorld(request);
                campus.Show();
                campus.EncounterFinished(request, completed);
                campus.RefreshMusic();
            }
        }
        if (coveredByFade)
        {
            LoadEncounter();
        }
        else
        {
            if (!_fade.Visible)
            {
                preparationCancellation = new();
                preparation = EncounterMotion.PreparePair(assets,
                    new(actors.Initiator, actors.Initiator.ActiveAauAppearance, appearances.Initiator.Outfit, (int)appearances.Initiator.Clothing),
                    new(actors.Recipient, actors.Recipient.ActiveAauAppearance, appearances.Recipient.Outfit, (int)appearances.Recipient.Clothing),
                    preparationCancellation.Token);
            }

            // DEVIATION: original 5ABE90 reveals the transferred pair in the private campus room before the encounter; now the same fade reveals the private backdrop in the encounter view. Reason: the private rooms are loaded by the shared encounter controller.
            bool incomingSpecialDoor = request.ActionId == (int)CampusAction.SpecialDoorEncounter && request.RecipientSeat == actors.PlayerSeat;
            FadeTo(
                LoadEncounter,
                null,
                duration: incomingSpecialDoor ? IncomingSpecialDoorFadeSeconds : FadeSeconds);
        }
    }

}
