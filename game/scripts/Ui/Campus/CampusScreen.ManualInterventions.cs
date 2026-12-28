using AAReborn.Gameplay;
using AAReborn.Gameplay.AI;
using AAReborn.Rendering.Characters;
using AAReborn.Ui.Campus.Dialogue;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private AudioStreamPlayer? _manualFightEffect;

    private bool OpenManualIntervention(int observer, NpcPlan plan)
    {
        CharacterModel.PreparedEncounterModels? partner = _conversation is { Visible: true } ? _conversation.PartnerModels : null;

        if (_map.Visible || HasActiveEncounter || _simulation.BeginManualIntervention(observer, plan, _conversation?.Reservation, StopInterventionPresentation) is not { } task)
            return false;

        _conversation = new CampusConversation
        {
            Name = "Conversation",
            // The new preview moves the actor out before the old conversation's queued deletion.
            PreparedPartner = partner,
            DialogueRoom = _room,
            RoomId = _currentRoom,
            RoomWind = _population.WindForRoom(_currentRoom),
            Period = Period,
            RoomOccupants = _autonomy!.RoomOccupants(_currentRoom)
        };

        _conversation.Configure(_details, GameSession.Instance.Social, observer);
        _conversation.ConfigureManualIntervention(task);
        StopConversationVoices(_conversation);
        _conversation.Closed += CloseConversation;
        _conversation.CueRequested += cue => CueRequested?.Invoke(cue);
        _hud.Hide();
        PauseRoomActors(true);
        AddChild(_conversation);
        RefreshSimulationReservations();

        return true;
    }

    private void StopInterventionPresentation()
    {
        if (_conversation is { } previousConversation)
        {
            StopPairedGesture();
            previousConversation.Closed -= CloseConversation;
            previousConversation.ActionResolved -= ApplyConversationAction;
            previousConversation.StopForManualIntervention();
            _conversation = null;
            RemoveChild(previousConversation);
            previousConversation.QueueFree();
        }

        if (ActiveFight is not null)
        {
            _fightStep = (int)ManualFightPhase.FadeOut;
            _fightRemaining = 0;
            _fightFade?.QueueFree();
            _fightFade = null;

            if (IsInstanceValid(_manualFightEffect))
            {
                _manualFightEffect!.Stop();
                _manualFightEffect.QueueFree();
            }

            _manualFightEffect = null;
            _avatar?.ClearGesture();
        }
    }

    private void CancelManualIntervention(int observer)
    {
        if (_conversation is { ManualIntervention: { } task } && task.Observer == observer)
            CloseConversation();
    }
}