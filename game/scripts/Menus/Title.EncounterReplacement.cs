using Godot;

public partial class Title
{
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
            // 43B7B0/415B50 apply a witnessed NPC-teacher dismissal after
            // the visible interruption, before considering another scene.
            campus.CompleteSpecialWitness(result.Interruption);
            var details = saves.ActiveDetails();
            if (details is not null && result.Interruption.Action == 66 && result.WinnerSeat is { } winner &&
                winner != result.Interruption.OtherSeat && details.Roster.TryGetValue(winner, out var first) &&
                details.Roster.TryGetValue(result.Interruption.OtherSeat, out var second))
            {
                bool originalPair = (winner == oldRequest.InitiatorSeat && result.Interruption.OtherSeat == oldRequest.RecipientSeat) ||
                    (winner == oldRequest.RecipientSeat && result.Interruption.OtherSeat == oldRequest.InitiatorSeat);
                bool forced = originalPair && oldRequest.Action == 38;
                var next = new CampusEncounterRequest(
                    forced ? 38 : 48,
                    winner,
                    result.Interruption.OtherSeat,
                    oldRequest.Room,
                    forced ? oldRequest.Route : CampusEncounterRoute.Invitation);
                bool playerPair = winner == details.PlayerSeat || result.Interruption.OtherSeat == details.PlayerSeat;
                if (!playerPair || first.Gender == 0 && second.Gender == 0 ||
                    GameSettings.Instance.GetValue("additional", "skip_intimate_scene").AsBool())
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
        if (!_fade.Visible)
        {
            FadeTo(ReplaceScene, _cancelSound, revealDuration: 0.8);
        }
        else if (_fade.Color.A >= 0.999f)
        {
            ReplaceScene();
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
                FadeTo(ReplaceScene, _cancelSound, revealDuration: 0.8);
            }
            _fade.VisibilityChanged += WhenRevealed;
        }
    }
}
