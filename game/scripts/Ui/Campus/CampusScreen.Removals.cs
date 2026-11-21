using Godot;

public partial class CampusScreen
{
    private void QueueSpecialRemoval(CampusSpecialRemoval removal)
    {
        // An arrival can resolve while Plan is still inserting its routine.
        // Apply at the end of the frame, after the scheduler's traversal finishes.
        Callable.From(_events.AwaitCue(
            () =>
        {
            if (GodotObject.IsInstanceValid(this) && IsInsideTree())
            {
                if (removal.Seat == GameSession.TeacherSeat && removal.Reason == TeacherDismissalReason)
                {
                    BeginEncounterTerminal(returnToTitle: false);
                }
                else
                {
                    ApplySpecialRemoval(removal);
                }
            }
        })).CallDeferred();
    }

    private void ApplySpecialRemoval(CampusSpecialRemoval removal)
    {
        if (!GameSession.Instance.CompleteSpecialRemoval(removal))
        {
            return;
        }

        _details.Roster.Remove(removal.Seat);
        _autonomy?.ForgetRemovedClassmate(removal.Seat);
        _population.RemoveClassmate(removal.Seat);
        if (_stationDeparture is { } departure && departure.Initiator == removal.Seat && CampusGroupRules.IsOuting(departure.ActionId))
        {
            _stationDeparture = null;
            FinishPlayerActivity(departure.ActionId, departure.Initiator, departure.Participants, false, null);
        }

        if (_npcVoices.Remove(removal.Seat, out var voice))
        {
            voice.Player.Stop();
            voice.Player.QueueFree();
        }
        if (_pursuitTargetSeat == removal.Seat)
        {
            StopWalking();
        }

        if (_queuedPursuitSeat == removal.Seat)
        {
            _queuedPursuitSeat = null;
        }

        _hud.Configure(_details.Weekday, _details.Roster.Count);
        RefreshHud();
    }

    internal bool CompleteSpecialWitness(CampusEncounterInterruption interruption)
    {
        var social = GameSession.Instance.Social;
        if (!social.IsEncounterTeacherDismissal(
            interruption.ActionId,
            interruption.ObserverSeat,
            interruption.TargetSeat,
            interruption.OtherSeat))
        {
            return false;
        }

        bool returnToTitle = _details.PlayerSeat == GameSession.TeacherSeat;
        if (!returnToTitle)
        {
            social.CompleteTeacherDismissal(
                interruption.ActionId,
                interruption.ObserverSeat,
                interruption.TargetSeat,
                interruption.OtherSeat);
        }

        BeginEncounterTerminal(returnToTitle);

        return true;
    }
}
