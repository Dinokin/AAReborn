using AAReborn.AssetLoading;
using AAReborn.Audio.Music;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters;
using AAReborn.Rendering.Characters.HighDetail.Encounter;
using AAReborn.Rendering.Rooms;
using AAReborn.Settings;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Encounter;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const string EncounterUnavailableNotice = "This encounter scene is unavailable.";
    private static readonly FadeTiming IncomingSpecialDoorFade = new(0.6, 0.6);

    private static IReadOnlyList<EncounterStyle>? LoadEncounterStyles()
    {
        try
        {
            return OriginalEncounterCatalog.LoadStyles(Assets.Instance.ReadMember);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            var tableLoadWarning = $"Could not load the original encounter tables. {error.Message}";
            Assets.Log?.Warn(tableLoadWarning);

            return null;
        }
    }

    private void OpenModuleEncounter(CampusEncounterRequest request)
    {
        OpenEncounter([request]);
    }

    private void OpenEncounter(IReadOnlyList<CampusEncounterRequest> requests, CharacterModel.PreparedEncounterModels? partner = null)
    {
        GameSession saves = GameSession.Instance;

        if (_campus is not { } campus || (!campus.Visible && !campus.HasActiveEncounter) || !campus.CanProcess() || saves.ActiveDetails() is not { } details)
            return;

        if (LoadEncounterStyles() is not { } styles)
        {
            campus.ShowNotice(EncounterUnavailableNotice);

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
                    ShowEncounter(campus, new EncounterScreen.Presentation(session, actors, styles), partner: partner);

                    break;
                default:
                    throw new InvalidOperationException("Campus encounter preparation returned an incomplete result.");
            }
        }
    }

    private void ShowEncounter(CampusScreen campus, EncounterScreen.Presentation presentation, EncounterMotion.PreparedPair? restart = null, CharacterModel.PreparedEncounterModels? partner = null)
    {
        CampusEncounterSession session = presentation.Session;
        CampusEncounterRequest request = session.Request;
        CampusEncounterActors actors = presentation.Actors;
        GameSession saves = GameSession.Instance;

        if (campus.BeginEncounterWorld(request) is not { } appearances)
        {
            saves.Modules?.EndRenderedEncounter(session);

            return;
        }

        EncounterScreen.Preparation? preparation = null;

        void LoadEncounter()
        {
            EncounterScreen.PreparedAssets prepared = preparation?.TakeReady() ?? default;
            using PreparedRoomArt? room = prepared.Room;

            if (!saves.Social.IsCurrentEncounter(session))
            {
                preparation?.Cancel();
                prepared.Viewport?.Free();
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
                EncounterMotion.PreparedPair? preparedModels = restart ?? preparation?.TakeModels();

                screen = EncounterScreen.Build(actors, appearances, encounterBackdrop, new EncounterScreen.BuildContext(session, presentation.Styles, campus.Period)
                {
                    PreparedModels = preparedModels,
                    PreparedViewport = prepared.Viewport
                });
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                saves.Modules?.EndRenderedEncounter(session);
                prepared.Viewport?.Free();
                var encounterLoadWarning = $"Could not load the original encounter data. {error.Message}";
                Assets.Log?.Warn(encounterLoadWarning);
                campus.EndEncounterWorld(request);
                campus.ShowNotice(EncounterUnavailableNotice);
                campus.EncounterFinished(request);

                return;
            }
            finally
            {
                preparation?.Cancel();
            }

            AttachEncounter(campus, screen, encounterBackdrop, presentation);
        }

        if (restart is not null)
        {
            LoadEncounter();
        }
        else
        {
            if (!_fade.Visible)
            {
                preparation = new EncounterScreen.Preparation(campus, presentation, appearances, partner);
                MusicPlayer.PrepareTrack(EncounterTrack(request, actors.PlayerSeat));
            }

            // DEVIATION: original 5ABE90 reveals the transferred pair in the private campus room before the encounter; now the same fade reveals the private backdrop in the encounter view. Reason: the private rooms are loaded by the shared encounter controller.
            bool incomingSpecialDoor = request.ActionId == (int)CampusAction.SpecialDoorEncounter && request.RecipientSeat == actors.PlayerSeat;
            FadeTo(LoadEncounter, null, timing: incomingSpecialDoor ? IncomingSpecialDoorFade : null);
        }
    }

    private void AttachEncounter(CampusScreen campus, EncounterScreen screen, Control backdrop, EncounterScreen.Presentation presentation)
    {
        GameSession saves = GameSession.Instance;
        CampusEncounterSession session = screen.Session;
        PresentCampusIntro();
        campus.Hide();
        _music.Request(EncounterTrack(session.Request, presentation.Actors.PlayerSeat), EncounterMusicFadeMilliseconds);
        screen.SelectCueRequested += () => PlayClick(_listSound);
        screen.IntroRolesSwapped += PresentCampusIntro;
        screen.PositionChanged += PresentCampusPosition;
        screen.ThreeCharacterEncounterStarted += campus.BeginThreeCharacterEncounter;
        screen.IsEncounterWatched = campus.Autonomy!.IsEncounterWatched;
        screen.PublicReactionStopsEncounter = PublicReactionStopsEncounter;
        ConnectEncounterExit(campus, screen, presentation.Styles);
        AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        campus.AttachEncounterSpeechBubbles(backdrop);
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

        bool PublicReactionStopsEncounter(double delta) => !_fade.Visible && campus.PublicReactionStopsEncounter(session, delta);
    }
}