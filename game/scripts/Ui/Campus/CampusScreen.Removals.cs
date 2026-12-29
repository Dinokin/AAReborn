using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private void ApplyModuleRoster()
    {
        if (!RoomAvailable || _terminalRequestPending || _conversation is not null || HasActiveEncounter || _periodTransition is not null || _activityPresentation is not null || _skipClassActivity is not null || _goingHome || _map.Visible || _clubPicker is not null || _clothesSelector is not null || _groupSubject is not null || _simulation.ApplyModuleRoster() is not { } roster)
            return;

        if (_simulation.ReconcileRoster(roster, _player, PresentRemoval, StopWalking) is { } player)
        {
            _player = player;
            _population.RemoveAvatar(roster.PlayerSeat);
            RefreshPlayerAppearance(true);
            ProjectPlayerLocation(true);
        }

        ShowClassmates();
        _hud.Configure(_details.Weekday, _details.Roster.Count);
        RefreshHud();
    }

    private void QueueSpecialRemoval(CampusSpecialRemoval removal)
    {
        // An arrival can resolve while Plan is still inserting its routine.
        // Apply at the end of the frame, after the scheduler's traversal finishes.
        _terminalRequestPending = true;
        Callable.From(_events.AwaitCue(CompleteRemoval)).CallDeferred();

        void CompleteRemoval()
        {
            _terminalRequestPending = false;

            if (!IsInstanceValid(this) || !IsInsideTree())
                return;

            if (removal.IsTeacherDismissal)
                BeginEncounterTerminal(removal);
            else
                ApplySpecialRemoval(removal);
        }
    }

    private void ApplySpecialRemoval(CampusSpecialRemoval removal)
    {
        if (_simulation.CompleteSpecialRemoval(removal) is { } result)
            PresentRemoval(removal.Seat, result);
    }

    private void PresentRemoval(int seat, CampusRosterRemoval removal)
    {
        _population.RemoveClassmate(seat);

        if (removal.Departure is { } departure)
            FinishPlayerActivity(new CampusActivityResult(departure.ActionId, departure.Initiator, departure.Participants, false));

        if (_npcVoices.Remove(seat, out NpcVoice? voice))
        {
            voice.Player.Stop();
            _speechBubbles?.Clear(voice.Player);
            voice.Player.QueueFree();
        }

        if (removal.StopPursuit)
            StopWalking();

        if (_interruptionPartnerPreparation?.Seat == seat)
        {
            _interruptionPartnerPreparation.Dispose();
            _interruptionPartnerPreparation = null;
        }

        _hud.Configure(_details.Weekday, _details.Roster.Count);
        RefreshHud();
    }

    internal bool CompleteSpecialWitness(CampusEncounterInterruption interruption)
    {
        if (GameSession.Instance.Social.CompleteRenderedEncounterWitness(interruption, _details.PlayerSeat) is not { } ending)
            return false;

        BeginEncounterTerminal(ending.TeacherDismissal);

        return true;
    }
}