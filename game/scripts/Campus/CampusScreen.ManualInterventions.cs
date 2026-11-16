using Godot;

public partial class CampusScreen
{
    private AudioStreamPlayer? _manualFightEffect;

    private bool OpenManualIntervention(int observer, NpcPlan plan)
    {
        if (plan.Action is not ((int)CampusAction.ConversationIntervention or (int)CampusAction.FightIntervention) || plan.TargetSeat is not { } selected || plan.AboutSeat is not { } other ||
            _autonomy is null || _map.Visible || InDoorway || HasActiveEncounter ||
            !_population.TryGetLocation(observer, out var actor) || actor.Room != _currentRoom ||
            !ClassSaves.Instance.Social.CanBeginManualIntervention(
                plan.Action,
                observer,
                selected,
                other))
        {
            return false;
        }

        int npc = selected == _details.PlayerSeat ? other : selected;
        if (!_population.TryGetLocation(npc, out var partner) || partner.Room != _currentRoom)
        {
            return false;
        }

        bool oldConversation = plan.Action == (int)CampusAction.ConversationIntervention && _conversation is { ManualIntervention: null } current &&
            current.PartnerSeat == npc && current.SimulationOther is null && current.SimulationAction != (int)CampusAction.PublicSlap;
        bool oldFight = plan.Action == (int)CampusAction.FightIntervention && _fight is { } fight && _fightStep < (int)ManualFightPhase.FadeIn && _fightPartnerWon is null &&
            (fight.InitiatorSeat == selected && fight.RecipientSeat == other || fight.InitiatorSeat == other && fight.RecipientSeat == selected);
        if (!oldConversation && !oldFight)
        {
            return false;
        }

        //5712D0→44A480(...,0)→44AFD0 destroys the existing chat before
        //4EB830 starts stream6. Do not run its normal completion callback.
        if (_conversation is { } previous)
        {
            StopPairedGesture();
            previous.Closed -= CloseConversation;
            previous.ActionResolved -= ApplyConversationCost;
            previous.StopForManualIntervention();
            _conversation = null;
            RemoveChild(previous);
            previous.QueueFree();
        }
        if (_fight is { } stopped)
        {
            ClassSaves.Instance.Social.CancelManualPendingFight(stopped);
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
            _population.SetMotion(npc, false);
            _playerActivity = false;
        }
        StopNpcVoice();
        var task = ClassSaves.Instance.Social.BeginManualIntervention(
            plan.Action,
            observer,
            selected,
            other,
            _autonomy.SetManualInterventionContext)!;
        _conversation = new CampusConversation
        {
            Name = "Conversation",
            Room = _currentRoom,
            Period = _period,
            RoomOccupants = _autonomy.RoomOccupants(_currentRoom)
        };
        _conversation.Configure(_details, ClassSaves.Instance.Social, observer);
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
            ClassSaves.Instance.Social.CancelManualIntervention(task);
        }

        _autonomy?.CompleteManualInterventionPrompt(task.Observer);

        return true;
    }

    private void CancelManualIntervention(int observer)
    {
        if (_conversation is { ManualIntervention: { } task } && task.Observer == observer)
        {
            ClassSaves.Instance.Social.CancelManualIntervention(task);
            CloseConversation();
        }
    }
}
