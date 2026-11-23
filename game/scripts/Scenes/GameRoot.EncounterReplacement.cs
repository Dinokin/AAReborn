using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Ui.Campus;
using AAReborn.Ui.Encounter;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const double InterruptionRevealSeconds = 0.8;
    private const float InterruptionCoveredAlpha = 0.999f;

    private void FinishEncounterInterruption(
        CampusScreen campus,
        EncounterScreen oldScreen,
        CampusEncounterRequest oldRequest,
        CampusEncounterInterruptionResult interruptionResult,
        IReadOnlyList<EncounterStyle> styles)
    {
        // 44DC90/44E7B0 may construct a new scene for winner + the original
        // partner. Do this within one covered transition; nested FadeTo calls
        // would otherwise be rejected while the existing fade is visible.
        void ReplaceScene()
        {
            var saves = GameSession.Instance;
            saves.Social.CommitRenderedEncounterInterruption(oldRequest, oldScreen.Session, interruptionResult);
            oldScreen.Hide();
            oldScreen.QueueFree();
            campus.EndEncounterWorld(oldRequest);
            campus.EncounterFinished(oldRequest);
            campus.CompleteEncounterInterruptionResult(interruptionResult);
            ContinueEncounterInterruption(
                campus,
                oldRequest,
                interruptionResult,
                styles);
        }
        TransitionEncounterInterruption(
            ReplaceScene);
    }

    private void TransitionEncounterInterruption(Action replaceScene)
    {
        if (!_fade.Visible)
        {
            FadeTo(
                replaceScene,
                _cancelSound,
                revealDuration: InterruptionRevealSeconds);
        }
        else if (_fade.Color.A >= InterruptionCoveredAlpha)
        {
            replaceScene();
        }
        else
        {
            // Missing/empty original dialogue can complete synchronously during
            // a reveal. Never leave its completed scene stranded behind a fade.
            void WhenRevealed()
            {
                if (_fade.Visible)
                {
                    return;
                }

                _fade.VisibilityChanged -= WhenRevealed;
                FadeTo(
                    replaceScene,
                    _cancelSound,
                    revealDuration: InterruptionRevealSeconds);
            }
            _fade.VisibilityChanged += WhenRevealed;
        }
    }

    private void ContinueCampusEncounterInterruption(CampusEncounterRequest oldRequest, CampusEncounterInterruptionResult interruptionResult)
    {
        if (_campus is not { } campus)
        {
            return;
        }

        TransitionEncounterInterruption(
            () => ContinueEncounterInterruption(
                campus,
                oldRequest,
                interruptionResult,
                null));
    }

    private void ContinueEncounterInterruption(
        CampusScreen campus,
        CampusEncounterRequest oldRequest,
        CampusEncounterInterruptionResult interruptionResult,
        IReadOnlyList<EncounterStyle>? styles)
    {
        if (campus.CompleteSpecialWitness(interruptionResult.Interruption))
        {
            return;
        }

        var saves = GameSession.Instance;
        if (saves.PlanEncounterContinuation(oldRequest, interruptionResult) is { } continuation)
        {
            if (styles is null)
            {
                try
                {
                    styles = OriginalEncounterCatalog.LoadStyles(Assets.Instance.ReadMember);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
                {
                    string tableLoadWarning = $"Could not load the original encounter tables. {error.Message}";
                    GD.PushWarning(tableLoadWarning);
                    campus.Show();
                    campus.ShowNotice("This encounter scene is unavailable.");
                    campus.RefreshMusic();

                    return;
                }
            }

            if (saves.ContinueCampusEncounter(continuation, styles, campus.Autonomy) is { } session)
            {
                ShowEncounter(campus, new(continuation.Request, session, continuation.Actors, styles), coveredByFade: true);
                if (campus.HasActiveEncounter)
                {
                    return;
                }
            }
        }

        campus.Show();
        campus.RefreshMusic();
    }
}
