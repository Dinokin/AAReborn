using Godot;

public partial class CampusScreen
{
    private void QueueSpecialRemoval(CampusSpecialRemoval removal)
    {
        // An arrival can resolve while Plan is still inserting its routine.
        // Apply at the end of the frame, after the scheduler's traversal finishes.
        Callable.From(
            () =>
        {
            if (GodotObject.IsInstanceValid(this) && IsInsideTree())
            {
                if (removal.Seat == ClassSaves.TeacherSeat && removal.Reason == TeacherDismissalReason)
                {
                    BeginEncounterTerminal(returnToTitle: false);
                }
                else
                {
                    ApplySpecialRemoval(removal);
                }
            }
        }).CallDeferred();
    }

    private void ApplySpecialRemoval(CampusSpecialRemoval removal)
    {
        if (!ClassSaves.Instance.CompleteSpecialRemoval(removal))
        {
            return;
        }

        _autonomy?.ForgetRemovedClassmate(removal.Seat);
        _population.RemoveClassmate(removal.Seat);
        _details.Roster.Remove(removal.Seat);
        if (_npcVoices.Remove(removal.Seat, out var voice))
        {
            voice.Stop();
            voice.QueueFree();
        }
        if (_pursuitSeat == removal.Seat)
        {
            StopWalking();
        }

        if (_queuedSeat == removal.Seat)
        {
            _queuedSeat = null;
        }

        _hud.Configure(_details.Weekday, _details.Roster.Count);
        RefreshHud();
    }

    internal bool CompleteSpecialWitness(CampusEncounterInterruption interruption)
    {
        var social = ClassSaves.Instance.Social;
        if (!social.IsEncounterTeacherDismissal(
            interruption.Action,
            interruption.ObserverSeat,
            interruption.TargetSeat,
            interruption.OtherSeat))
        {
            return false;
        }

        bool returnToTitle = _details.PlayerSeat == ClassSaves.TeacherSeat;
        if (!returnToTitle)
        {
            social.CompleteTeacherDismissal(
                interruption.Action,
                interruption.ObserverSeat,
                interruption.TargetSeat,
                interruption.OtherSeat);
        }

        BeginEncounterTerminal(returnToTitle);

        return true;
    }
}
