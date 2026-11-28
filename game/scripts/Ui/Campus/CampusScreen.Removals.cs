using Godot;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private void ApplyModuleRoster()
    {
        if (!RoomAvailable || _conversation is not null || HasActiveEncounter || _periodTransition is not null || InDoorway || _goingHome || _map.Visible ||
            _clubPicker is not null || _clothesSelector is not null || _groupSubject is not null ||
            GameSession.Instance.ApplyModuleCampusRoster() is not { } roster)
            return;

        int previousSeat = _details.PlayerSeat;
        foreach (var (seat, member) in _details.Roster.ToArray())
            if (roster.Roster.GetValueOrDefault(seat)?.CharacterId != member.CharacterId)
                RemoveCampusMember(seat);

        foreach (var (seat, member) in roster.Roster)
            if (!_details.Roster.ContainsKey(seat))
                _world.AddModuleClassmate(seat, member, Period);

        int playerSeat = roster.PlayerSeat;
        if (roster.Roster.TryGetValue(playerSeat, out var player) && (playerSeat != previousSeat || player.CharacterId != _player.CharacterId))
        {
            StopWalking();
            _world.SelectModulePlayer(previousSeat, new SelectedPlayerIdentity(playerSeat, player.CharacterId));
            _player = player;
            _population.RemoveAvatar(playerSeat);
            _autonomy?.TakeManualPlayerControl();
            RefreshPlayerAppearance(force: true);
            ProjectPlayerLocation(force: true);
        }

        ShowClassmates();
        _hud.Configure(_details.Weekday, _details.Roster.Count);
        RefreshHud();
    }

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
