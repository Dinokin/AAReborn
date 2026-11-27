using Godot;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Ui.Campus;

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

        RemoveCampusMember(removal.Seat);
    }

    private void RemoveCampusMember(int seat)
    {
        var removal = GameSession.RemoveLiveCampusMember(_world, _autonomy, _activities, seat);
        _population.RemoveClassmate(seat);
        if (removal.Departure is { } departure)
        {
            FinishPlayerActivity(departure.ActionId, departure.Initiator, departure.Participants, false, null);
        }

        if (_npcVoices.Remove(seat, out var voice))
        {
            voice.Player.Stop();
            _speechBubbles?.Clear(voice.Player);
            voice.Player.QueueFree();
        }
        if (removal.StopPursuit)
        {
            StopWalking();
        }

        _hud.Configure(_details.Weekday, _details.Roster.Count);
        RefreshHud();
    }

    internal bool CompleteSpecialWitness(CampusEncounterInterruption interruption)
    {
        if (GameSession.Instance.Social.CompleteRenderedEncounterWitness(interruption, _details.PlayerSeat) is not { } returnToTitle)
            return false;

        BeginEncounterTerminal(returnToTitle);

        return true;
    }
}
