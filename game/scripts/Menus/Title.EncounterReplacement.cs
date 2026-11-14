using Godot;

public partial class Title
{
    private const double InterruptionRevealSeconds = 0.8;
    private const float InterruptionCoveredAlpha = 0.999f;

    private void FinishEncounterInterruption(
        CampusScreen campus,
        EncounterScreen oldScreen,
        CampusEncounterRequest oldRequest,
        CampusEncounterInterruptionResult result,
        IReadOnlyList<EncounterStyle> styles)
    {
        // 44DC90/44E7B0 may construct a new scene for winner + the original
        // partner. Do this within one covered transition; nested FadeTo calls
        // would otherwise be rejected while the existing fade is visible.
        void ReplaceScene()
        {
            var saves = ClassSaves.Instance;
            saves.Social.RecordInterruptedEncounterExit(oldRequest, oldScreen.Session);
            saves.Social.ApplyEncounterInterruption(result, oldRequest);
            oldScreen.Hide();
            oldScreen.QueueFree();
            campus.EndEncounterWorld(oldRequest);
            campus.EncounterFinished(oldRequest);
            campus.CompleteEncounterInterruptionResult(result);
            ContinueEncounterInterruption(
                campus,
                oldRequest,
                result,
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

    private void ContinueCampusEncounterInterruption(CampusEncounterRequest oldRequest, CampusEncounterInterruptionResult result)
    {
        if (_campus is not { } campus)
        {
            return;
        }

        TransitionEncounterInterruption(
            () => ContinueEncounterInterruption(
                campus,
                oldRequest,
                result,
                null));
    }

    private void ContinueEncounterInterruption(
        CampusScreen campus,
        CampusEncounterRequest oldRequest,
        CampusEncounterInterruptionResult result,
        IReadOnlyList<EncounterStyle>? styles)
    {
        if (result.Interruption.Action != (int)CampusAction.JoinThreeCharacterEncounter && campus.CompleteSpecialWitness(result.Interruption))
        {
            return;
        }

        var saves = ClassSaves.Instance;
        var details = saves.ActiveDetails();
        if (details is not null && result.Interruption.Action == (int)CampusAction.ContestEncounter && result.WinnerSeat is { } winner &&
            winner != result.Interruption.OtherSeat && details.Roster.TryGetValue(winner, out var first) &&
            details.Roster.TryGetValue(result.Interruption.OtherSeat, out var second))
        {
            if (styles is null)
            {
                try
                {
                    styles = EncounterStyle.Load();
                }
                catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
                {
                    string computedMessage = $"Could not load the original encounter tables. {error.Message}";
                    GD.PushWarning(computedMessage);
                    campus.Show();
                    campus.ShowEncounterNotice("This encounter scene is unavailable.");
                    campus.RefreshMusic();

                    return;
                }
            }

            bool originalPair = (winner == oldRequest.InitiatorSeat && result.Interruption.OtherSeat == oldRequest.RecipientSeat) ||
                (winner == oldRequest.RecipientSeat && result.Interruption.OtherSeat == oldRequest.InitiatorSeat);
            bool forced = originalPair && oldRequest.Action == (int)CampusAction.ForceEncounter;
            int computedAction = forced ? (int)CampusAction.ForceEncounter : (int)CampusAction.InviteToEncounter;
            int computedInitiatorSeat = winner;
            int computedRecipientSeat = result.Interruption.OtherSeat;
            int computedRoom = oldRequest.Room;
            global::CampusEncounterRoute computedRoute = forced ? oldRequest.Route : CampusEncounterRoute.Invitation;
            var next = new CampusEncounterRequest(
                computedAction,
                computedInitiatorSeat,
                computedRecipientSeat,
                computedRoom,
                computedRoute);
            bool playerPair = winner == details.PlayerSeat || result.Interruption.OtherSeat == details.PlayerSeat;
            if (!playerPair || CampusSocialRules.AdditionalFlag("pc_auto_mode"))
            {
                campus.BeginNpcEncounter(next, styles);
            }
            else if (first.Gender == 0 && second.Gender == 0 ||
                CampusSocialRules.AdditionalFlag("skip_intimate_scene"))
            {
                if (result.Restart)
                {
                    saves.Social.SimulateRestartedEncounter(next, details.CycleDay, styles);
                }
                else
                {
                    saves.Social.SimulateEncounter(next, details.CycleDay, styles);
                }
            }
            else if (result.Restart && saves.Social.BeginRestartedEncounter(next, details.CycleDay) is { } session)
            {
                ShowEncounter(
                    campus,
                    next,
                    first,
                    second,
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
