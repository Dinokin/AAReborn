using Godot;
using AAReborn.Gameplay;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Ui.Campus.Dialogue;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private AudioStreamPlayer? _manualFightEffect;

    private bool OpenManualIntervention(int observer, NpcPlan plan)
    {
        if (plan.Action is not (>= (int)CampusAction.ContestConversation and <= (int)CampusAction.FightIntervention) || plan.TargetSeat is not { } selected || plan.AboutSeat is not { } otherParticipantSeat ||
            _autonomy is null || _map.Visible || InDoorway || HasActiveEncounter ||
            _world.Location(observer) is not { } actor || actor.Room != _currentRoom ||
            !GameSession.Instance.Social.CanBeginManualIntervention(
                plan.Action,
                observer,
                selected,
                otherParticipantSeat))
        {
            return false;
        }

        int npc = selected == _details.PlayerSeat ? otherParticipantSeat : selected;
        if (_world.Location(npc) is not { } partner || partner.Room != _currentRoom)
        {
            return false;
        }

        bool hasInterruptibleConversation = plan.Action is (int)CampusAction.ContestConversation or (int)CampusAction.ConversationIntervention && _conversation is { ManualIntervention: null } currentConversation &&
            currentConversation.PartnerSeat == npc && currentConversation.SimulationOther is null && currentConversation.SimulationActionId != (int)CampusAction.PublicSlap;
        bool hasInterruptibleFight = plan.Action == (int)CampusAction.FightIntervention && _fight is { } fight && _fightStep < (int)ManualFightPhase.FadeIn && _fightPartnerWon is null &&
            (fight.InitiatorSeat == selected && fight.RecipientSeat == otherParticipantSeat || fight.InitiatorSeat == otherParticipantSeat && fight.RecipientSeat == selected);
        if (!hasInterruptibleConversation && !hasInterruptibleFight)
        {
            return false;
        }

        //5712D0→44A480(...,0)→44AFD0 destroys the existing chat before
        //4EB830 starts stream6. Do not run its normal completion callback.
        if (_conversation is { } previousConversation)
        {
            StopPairedGesture();
            previousConversation.Closed -= CloseConversation;
            previousConversation.ActionResolved -= ApplyConversationAction;
            previousConversation.StopForManualIntervention();
            _conversation = null;
            RemoveChild(previousConversation);
            previousConversation.QueueFree();
            if (plan.Action == (int)CampusAction.ContestConversation)
                _autonomy.RetireManualConversation(npc);
        }
        if (_fight is { } stopped)
        {
            GameSession.Instance.Social.CancelManualPendingFight(stopped);
            _fight = null;
            _fightPartnerWon = null;
            _fightStep = (int)ManualFightPhase.FadeOut;
            _fightRemaining = 0;
            _fightFade?.QueueFree();
            _fightFade = null;
            if (GodotObject.IsInstanceValid(_manualFightEffect))
            {
                _manualFightEffect!.Stop();
                _manualFightEffect.QueueFree();
            }
            _manualFightEffect = null;
            _avatar?.ClearGesture();
            _world.SetMotion(npc, new(false));
            _playerActivity = false;
        }
        StopNpcVoice();
        var task = GameSession.Instance.Social.BeginManualIntervention(
            plan.Action,
            observer,
            selected,
            otherParticipantSeat,
            _autonomy.SetManualInterventionContext)!;
        _conversation = new CampusConversation
        {
            Name = "Conversation",
            RoomId = _currentRoom,
            Period = _period,
            RoomOccupants = _autonomy.RoomOccupants(_currentRoom)
        };
        _conversation.Configure(_details, GameSession.Instance.Social, observer);
        _conversation.ConfigureManualIntervention(task);
        _conversation.Closed += CloseConversation;
        _conversation.CueRequested += cue => CueRequested?.Invoke(cue);
        _hud.Hide();
        PauseRoomActors(true);
        AddChild(_conversation);
        _conversation.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        RefreshSimulationReservations();

        return true;
    }

    private bool CloseManualIntervention(CampusConversation conversation)
    {
        if (conversation.ManualIntervention is not { } task)
        {
            return false;
        }

        if (!task.Completed)
        {
            GameSession.Instance.Social.CancelManualIntervention(task);
        }

        _autonomy?.CompleteManualInterventionPrompt(task.Observer);

        return true;
    }

    private void CancelManualIntervention(int observer)
    {
        if (_conversation is { ManualIntervention: { } task } && task.Observer == observer)
        {
            GameSession.Instance.Social.CancelManualIntervention(task);
            CloseConversation();
        }
    }
}
