using Godot;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Modules.Compatibility.AA2U;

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
        var activity = _autonomy?.ReadAiActivity(removal.Seat);
        int target = activity?.ControllerTargetSeat is { } seat && _details.Roster.ContainsKey(seat) ? seat : -1;
        var expulsion = new AauCardExpulsion(target, activity?.ActionId ?? (int)CampusAction.None);
        if (!GameSession.Instance.CompleteSpecialRemoval(removal, expulsion))
        {
            return;
        }

        RemoveCampusMember(removal.Seat);
    }

    private void QueueModuleMemberRemoval(int seat, Guid character, bool playerRemoved)
    {
        Callable.From(Complete).CallDeferred();

        void Complete()
        {
            if (!IsInsideTree() || _details.Roster.GetValueOrDefault(seat)?.CharacterId != character)
                return;

            if (!playerRemoved)
            {
                RemoveCampusMember(seat);
                return;
            }

            if (!_goingHome)
            {
                // DEVIATION: original clears the live player pointer; now closes the campus view. Reason: its movement controller requires a player.
                _goingHome = true;
                HomeRequested?.Invoke();
            }
        }
    }

    private void RemoveCampusMember(int seat)
    {
        _details.Roster.Remove(seat);
        _autonomy?.ForgetRemovedClassmate(seat);
        _world.SchoolDay.Remove(seat);
        _world.Remove(seat);
        _population.RemoveClassmate(seat);
        if (_stationDeparture is { } departure && departure.Initiator == seat && CampusGroupRules.IsOuting(departure.ActionId))
        {
            _stationDeparture = null;
            FinishPlayerActivity(departure.ActionId, departure.Initiator, departure.Participants, false, null);
        }

        if (_npcVoices.Remove(seat, out var voice))
        {
            voice.Player.Stop();
            voice.Player.QueueFree();
        }
        if (_pursuitTargetSeat == seat)
        {
            StopWalking();
        }

        if (_queuedPursuitSeat == seat)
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
