using AAReborn.Gameplay;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters.HighDetail.Encounter;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Campus.Dialogue;
using AAReborn.Ui.Encounter;
using Godot;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private static readonly FadeTiming EncounterExitFade = new(0.5, 0.8);

    private void ConnectEncounterExit(CampusScreen campus, EncounterScreen screen, IReadOnlyList<EncounterStyle> styles)
    {
        GameSession saves = GameSession.Instance;
        CampusEncounterSession session = screen.Session;
        var closing = false;
        campus.EncounterInterruptionRequested += PresentInterruption;
        screen.EndRequested += EndEncounter;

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
                FadeTo(ShowInterruption, null, timing: EncounterExitFade);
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

                if (!screen.PresentInterruption(interruption, activeDetails, campus, FinishInterruption))
                    campus.Autonomy?.CompleteEncounterInterruption();
            }

            void FinishInterruption(CampusEncounterInterruptionResult result)
            {
                if (closing)
                    return;

                closing = true;
                campus.EncounterInterruptionRequested -= PresentInterruption;
                FinishEncounterInterruption(campus, screen, new RenderedInterruption(result, observer, styles));
            }
        }

        void EndEncounter()
        {
            if (closing)
                return;

            closing = true;
            campus.EncounterInterruptionRequested -= PresentInterruption;
            CampusConversation.ParticipantAppearance appearance = screen.PartnerAppearanceForDialogue();
            FadeTo(ReturnToCampus, _cancelSound, timing: EncounterExitFade);

            void ReturnToCampus()
            {
                saves.CommitRenderedEncounterExit(screen.Session, true);
                screen.StopForDialogue();
                campus.StoreEncounterPlayer(screen.PlayerModels());
                CloseScreen(true);
                campus.ShowEncounterEnding(screen.Session, appearance, screen.PartnerModelsForDialogue());
            }
        }

        void CloseScreen(bool completed = false)
        {
            screen.Hide();
            screen.QueueFree();
            campus.EndEncounterWorld(session.Request);
            campus.Show();
            campus.EncounterFinished(session.Request, completed);
            campus.RefreshMusic();
        }
    }

    private void FinishEncounterInterruption(CampusScreen campus, EncounterScreen oldScreen, RenderedInterruption interruption)
    {
        // 44DC90/44E7B0 may construct a new scene for winner + the original
        // partner. Do this within one covered transition; nested FadeTo calls
        // would otherwise be rejected while the existing fade is visible.
        void ReplaceScene()
        {
            GameSession saves = GameSession.Instance;
            CampusEncounterRequest oldRequest = oldScreen.Session.Request;
            bool accepted = saves.CompleteRenderedEncounterInterruption(oldScreen.Session, interruption.Result, interruption.Observer);
            oldScreen.Hide();
            oldScreen.QueueFree();
            campus.EndEncounterWorld(oldRequest);
            campus.EncounterFinished(oldRequest);

            if (!accepted)
            {
                if (interruption.Result.Restart)
                    campus.ReleaseConversationPartner();

                campus.Show();
                campus.RefreshMusic();

                return;
            }

            if (interruption.Result.Restart)
                campus.StoreEncounterPlayer(oldScreen.PlayerModels());

            campus.Autonomy?.CompletePlayerEncounterInterruption(interruption.Result);
            ContinueEncounterInterruption(campus, interruption.Result, interruption.Styles, saves.PlanEncounterContinuation(oldRequest, interruption.Result));
        }

        FadeWhenReady(ReplaceScene, _cancelSound, Colors.Black, EncounterExitFade);
    }

    private void ContinueCampusEncounterInterruption(CampusEncounterRequest oldRequest, CampusEncounterInterruptionResult interruptionResult)
    {
        if (_campus is not { } campus)
            return;

        CampusEncounterContinuation? continuation = GameSession.Instance.PlanEncounterContinuation(oldRequest, interruptionResult);
        FadeWhenReady(() => ContinueEncounterInterruption(campus, interruptionResult, null, continuation), _cancelSound, Colors.Black, EncounterExitFade);
    }

    private void ContinueEncounterInterruption(CampusScreen campus, CampusEncounterInterruptionResult interruptionResult, IReadOnlyList<EncounterStyle>? styles, CampusEncounterContinuation? continuation)
    {
        EncounterMotion.PreparedPair? models = interruptionResult.Restart ? campus.TakeRestartModels(interruptionResult.WinnerSeat!.Value) : null;

        if (campus.CompleteSpecialWitness(interruptionResult.Interruption))
            return;

        GameSession saves = GameSession.Instance;

        if (continuation is not null)
        {
            styles ??= LoadEncounterStyles();

            if (styles is null)
            {
                campus.Show();
                campus.ShowNotice(EncounterUnavailableNotice);
                campus.RefreshMusic();

                return;
            }

            if (saves.ContinueCampusEncounter(continuation, styles, campus.Autonomy) is { } session)
            {
                ShowEncounter(campus, new EncounterScreen.Presentation(session, continuation.Actors, styles), models);

                if (campus.HasActiveEncounter)
                    return;
            }
        }

        campus.Show();
        campus.RefreshMusic();
    }

    private readonly record struct RenderedInterruption(CampusEncounterInterruptionResult Result, CampusSocialState.Actor Observer, IReadOnlyList<EncounterStyle> Styles);
}