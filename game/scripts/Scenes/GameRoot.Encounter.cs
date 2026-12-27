using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Campus.Dialogue;
using AAReborn.Ui.Encounter;
using Godot;
using static AAReborn.Rendering.CampusRoomArt;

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

    private void OpenEncounter(IReadOnlyList<CampusEncounterRequest> requests, CharacterModel.PreparedEncounterModels? partner = null)
    {
        GameSession saves = GameSession.Instance;

        if (_campus is not { } campus || (!campus.Visible && !campus.HasActiveEncounter) || !campus.CanProcess() || saves.ActiveDetails() is not { } details)
            return;

        IReadOnlyList<EncounterStyle> styles;

        try
        {
            styles = OriginalEncounterCatalog.LoadStyles(Assets.Instance.ReadMember);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            var tableLoadWarning = $"Could not load the original encounter tables. {error.Message}";
            Assets.Log?.Warn(tableLoadWarning);
            campus.ShowNotice("This encounter scene is unavailable.");

            foreach (CampusEncounterRequest request in requests)
                campus.EncounterFinished(request);

            return;
        }

        bool skip = GameSettings.Instance.GetValue("additional", "skip_intimate_scene").AsBool();

        foreach (CampusEncounterRequest request in requests)
        {
            CampusEncounterLaunchResult launch = saves.LaunchCampusEncounter(request, new CampusEncounterLaunchContext(details, styles, skip, !campus.HasActiveEncounter && !campus.HasPrivateDoorConversation && !_fade.Visible), campus.Autonomy);

            switch (launch)
            {
                case { Mode: null or CampusEncounterMode.Npc }:
                    campus.EncounterFinished(request);

                    break;
                case { Mode: CampusEncounterMode.Skipped, Session: { } simulated }:
                    campus.EncounterFinished(request, true);
                    campus.ShowEncounterEnding(simulated);

                    break;
                case { Mode: CampusEncounterMode.Interactive, Session: { } session, Actors: { } actors }:
                    ShowEncounter(campus, new EncounterPresentation(session, actors, styles), partner: partner);

                    break;
                default:
                    throw new InvalidOperationException("Campus encounter preparation returned an incomplete result.");
            }
        }
    }

    private void ShowEncounter(CampusScreen campus, EncounterPresentation presentation, bool coveredByFade = false, CharacterModel.PreparedEncounterModels? partner = null)
    {
        CampusEncounterSession session = presentation.Session;
        CampusEncounterRequest request = session.Request;
        CampusEncounterActors actors = presentation.Actors;
        IReadOnlyList<EncounterStyle> styles = presentation.Styles;
        GameSession saves = GameSession.Instance;

        if (campus.BeginEncounterWorld(request) is not { } appearances)
        {
            saves.Modules?.EndRenderedEncounter(session);

            return;
        }

        Assets assets = Assets.Instance;
        int assetGeneration = assets.ClassCacheGeneration;
        CancellationTokenSource? preparationCancellation = null;
        EncounterMotion.PreparingPair? preparation = null;
        Node? parked = null;
        Task<EncounterScreen?>? viewport = null;
        Task<PreparedRoomArt?>? backdropRead = null;

        void CancelPreparation()
        {
            if (preparation is null)
                return;

            campus.TreeExiting -= CancelPreparation;
            parked?.QueueFree();
            parked = null;

            if (viewport is { IsCompletedSuccessfully: true })
                viewport.Result?.QueueFree();

            viewport = null;
            preparation = null;
            preparationCancellation?.Cancel();
            preparationCancellation?.Dispose();
            preparationCancellation = null;

            if (backdropRead is not null)
            {
                _ = backdropRead.ContinueWith(DisposeBackdrop, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                backdropRead = null;
            }

            static void DisposeBackdrop(Task<PreparedRoomArt?> read)
            {
                read.Result?.Dispose();
            }
        }

        void LoadEncounter()
        {
            bool current = assets.ClassCacheGeneration == assetGeneration;
            using PreparedRoomArt? room = current && backdropRead is { IsCompletedSuccessfully: true } ? backdropRead.Result : null;

            if (room is not null)
                backdropRead = null;

            EncounterScreen? preparedViewport = viewport is { IsCompletedSuccessfully: true } ? viewport.Result : null;
            viewport = null;

            if (preparation is not null)
                campus.ReleaseEncounterPlayer();

            if (!saves.Social.IsCurrentEncounter(session))
            {
                CancelPreparation();
                preparedViewport?.Free();
                saves.Modules?.EndRenderedEncounter(session);
                campus.EndEncounterWorld(request);
                campus.EncounterFinished(request);

                return;
            }

            Control encounterBackdrop;
            EncounterScreen screen;

            try
            {
                encounterBackdrop = campus.EncounterBackdrop(request, room);

                // Let workers finish model and texture preparation during backdrop upload.
                EncounterMotion.PreparedPair? preparedModels = current ? preparation?.ReadyModels() : null;
                CancelPreparation();

                screen = EncounterScreen.Build(actors, appearances, encounterBackdrop, new EncounterScreen.BuildContext(session, styles, campus.Period)
                {
                    PreparedModels = preparedModels,
                    PreparedViewport = preparedViewport
                });
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                CancelPreparation();
                saves.Modules?.EndRenderedEncounter(session);
                preparedViewport?.Free();
                var encounterLoadWarning = $"Could not load the original encounter data. {error.Message}";
                Assets.Log?.Warn(encounterLoadWarning);
                campus.EndEncounterWorld(request);
                campus.ShowNotice("This encounter scene is unavailable.");
                campus.EncounterFinished(request);

                return;
            }

            PresentCampusIntro();
            campus.Hide();
            int encounterTrack = request.GetForcedParticipants(actors.PlayerSeat).Any ? ForcedEncounterMusic : EncounterMusic;
            RequestMusic(encounterTrack, EncounterMusicFadeMilliseconds);
            screen.SelectCueRequested += () => PlayClick(_listSound);
            screen.IntroRolesSwapped += PresentCampusIntro;
            screen.PositionChanged += PresentCampusPosition;
            screen.ThreeCharacterEncounterStarted += campus.BeginThreeCharacterEncounter;
            screen.IsEncounterWatched = campus.Autonomy!.IsEncounterWatched;
            screen.PublicReactionStopsEncounter = delta => !_fade.Visible && campus.PublicReactionStopsEncounter(session, delta);
            var closing = false;
            campus.EncounterInterruptionRequested += PresentInterruption;

            void PresentInterruption(CampusEncounterInterruption interruption)
            {
                CampusSocialState.Actor? observer = saves.Social.ActorAt(interruption.ObserverSeat);

                if (closing || _fade.Visible || observer is null || !saves.CanPresentRenderedInterruption(session, observer))
                {
                    campus.Autonomy?.CompleteEncounterInterruption();

                    return;
                }

                if (!screen.PrepareForInterruption(BeginInterruption))
                    campus.Autonomy?.CompleteEncounterInterruption();

                void BeginInterruption()
                {
                    // 43BEC0 leaves the detailed view under a 500ms cover;
                    // 43B7B0 reveals the interruption dialogue over 800ms.
                    FadeTo(ShowInterruption, null, duration: EncounterInterruptionFadeSeconds, revealDuration: EncounterInterruptionRevealSeconds);
                }

                void ShowInterruption()
                {
                    if (!saves.CanPresentRenderedInterruption(session, observer) || saves.ActiveDetails() is not { } activeDetails)
                    {
                        closing = true;
                        campus.EncounterInterruptionRequested -= PresentInterruption;
                        CloseScreen();

                        return;
                    }

                    if (!screen.PresentInterruption(interruption, activeDetails, campus.Period, FinishInterruption))
                        campus.Autonomy?.CompleteEncounterInterruption();
                }

                void FinishInterruption(CampusEncounterInterruptionResult result)
                {
                    if (closing)
                        return;

                    closing = true;
                    campus.EncounterInterruptionRequested -= PresentInterruption;
                    FinishEncounterInterruption(campus, screen, new RenderedInterruption(result, observer, presentation));
                }
            }

            screen.EndRequested += () =>
            {
                if (closing)
                    return;

                closing = true;
                campus.EncounterInterruptionRequested -= PresentInterruption;
                CampusConversation.ParticipantAppearance appearance = screen.PartnerAppearanceForDialogue();

                FadeTo(() =>
                {
                    saves.CommitRenderedEncounterExit(screen.Session, true);
                    screen.SetProcess(false);
                    campus.StoreEncounterPlayer(screen.PlayerModels());
                    CloseScreen(true);
                    campus.ShowEncounterEnding(screen.Session, appearance, screen.PartnerModelsForDialogue());
                }, _cancelSound, revealDuration: EncounterRevealSeconds);
            };

            AddChild(screen);
            screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            campus.AttachEncounterSpeechBubbles(encounterBackdrop);
            campus.EnableEncounterInterruptions(() => !_fade.Visible);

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
                preparationCancellation = new CancellationTokenSource();

                bool playerInitiates = request.InitiatorSeat == actors.PlayerSeat;
                CharacterModel.EncounterModelRequest initiator = new CharacterModel.EncounterModelRequest(actors.Initiator, actors.Initiator.ActiveAauAppearance, appearances.Initiator.Outfit, (int)appearances.Initiator.Clothing).WithPartner(playerInitiates ? campus.EncounterPlayer : partner);
                CharacterModel.EncounterModelRequest recipient = new CharacterModel.EncounterModelRequest(actors.Recipient, actors.Recipient.ActiveAauAppearance, appearances.Recipient.Outfit, (int)appearances.Recipient.Clothing).WithPartner(playerInitiates ? partner : campus.EncounterPlayer);
                var intro = new EncounterMotion.IntroSetup(session.PlaybackRoles, request.UsesForcedIntro(actors.PlayerSeat));
                preparation = EncounterMotion.PreparePair(initiator, recipient, intro, preparationCancellation.Token);
                backdropRead = campus.PrepareEncounterBackdrop(request, preparationCancellation.Token);
                parked = (playerInitiates ? recipient : initiator).Partner?.Rendered?.Park();
                campus.TreeExiting += CancelPreparation;
                viewport = EncounterScreen.PrepareViewportAsync(session, preparationCancellation.Token);
            }

            // DEVIATION: original 5ABE90 reveals the transferred pair in the private campus room before the encounter; now the same fade reveals the private backdrop in the encounter view. Reason: the private rooms are loaded by the shared encounter controller.
            bool incomingSpecialDoor = request.ActionId == (int)CampusAction.SpecialDoorEncounter && request.RecipientSeat == actors.PlayerSeat;
            FadeTo(LoadEncounter, null, duration: incomingSpecialDoor ? IncomingSpecialDoorFadeSeconds : FadeSeconds);
        }
    }

    private sealed record EncounterPresentation(CampusEncounterSession Session, CampusEncounterActors Actors, IReadOnlyList<EncounterStyle> Styles);
}