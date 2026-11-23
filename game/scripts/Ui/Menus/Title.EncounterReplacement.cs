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

namespace AAReborn.Ui.Menus;

public partial class Title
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
            saves.Social.RecordInterruptedEncounterExit(oldRequest, oldScreen.Session);
            saves.Social.ApplyEncounterInterruption(interruptionResult, oldRequest);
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
        if (interruptionResult.Interruption.ActionId != (int)CampusAction.JoinThreeCharacterEncounter && campus.CompleteSpecialWitness(interruptionResult.Interruption))
        {
            return;
        }

        var saves = GameSession.Instance;
        var details = saves.ActiveDetails();
        if (details is not null && interruptionResult.Interruption.ActionId == (int)CampusAction.ContestEncounter && interruptionResult.WinnerSeat is { } winner &&
            winner != interruptionResult.Interruption.OtherSeat && details.Roster.TryGetValue(winner, out var winnerMember) &&
            details.Roster.TryGetValue(interruptionResult.Interruption.OtherSeat, out var partnerMember))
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

            bool originalPair = (winner == oldRequest.InitiatorSeat && interruptionResult.Interruption.OtherSeat == oldRequest.RecipientSeat) ||
                (winner == oldRequest.RecipientSeat && interruptionResult.Interruption.OtherSeat == oldRequest.InitiatorSeat);
            bool preserveForcedRoute = originalPair && oldRequest.ActionId == (int)CampusAction.ForceEncounter;
            int continuationActionId = preserveForcedRoute ? (int)CampusAction.ForceEncounter : (int)CampusAction.InviteToEncounter;
            int winnerSeat = winner;
            int partnerSeat = interruptionResult.Interruption.OtherSeat;
            int encounterRoom = oldRequest.EncounterRoom;
            global::AAReborn.Gameplay.Encounters.CampusEncounterRoute continuationRoute = preserveForcedRoute ? oldRequest.Route : CampusEncounterRoute.Invitation;
            var continuationRequest = new CampusEncounterRequest(
                continuationActionId,
                winnerSeat,
                partnerSeat,
                encounterRoom,
                continuationRoute);
            bool playerPair = winner == details.PlayerSeat || interruptionResult.Interruption.OtherSeat == details.PlayerSeat;
            if (!playerPair || CampusSocialRules.AdditionalFlag("pc_auto_mode"))
            {
                campus.BeginNpcEncounter(continuationRequest, styles);
            }
            else if (winnerMember.Gender == 0 && partnerMember.Gender == 0 ||
                CampusSocialRules.AdditionalFlag("skip_intimate_scene"))
            {
                if (interruptionResult.Restart)
                {
                    saves.Social.SimulateRestartedEncounter(continuationRequest, details.CycleDay, styles);
                }
                else
                {
                    saves.Social.SimulateEncounter(continuationRequest, details.CycleDay, styles);
                }
            }
            else if (interruptionResult.Restart && saves.Social.BeginRestartedEncounter(continuationRequest, details.CycleDay) is { } session)
            {
                ShowEncounter(
                    campus,
                    continuationRequest,
                    winnerMember,
                    partnerMember,
                    details.PlayerSeat,
                    session,
                    styles,
                    coveredByFade: true);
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
