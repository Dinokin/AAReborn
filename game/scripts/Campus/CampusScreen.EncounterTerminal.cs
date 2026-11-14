using Godot;

public partial class CampusScreen
{
    private const int TeacherDismissalReason = 2;
    private const int PlayerTeacherDismissalRow = 80;
    private const double PlayerTeacherDismissalSeconds = 5;
    private bool _encounterTerminalActive;
    private bool _encounterTerminalReturnsTitle;
    private bool _encounterTerminalComplete;
    private double _encounterTerminalElapsed;

    internal event Action<bool>? EncounterTerminalFinished;

    private void BeginEncounterTerminal(bool returnToTitle)
    {
        if (_encounterTerminalActive)
        {
            return;
        }

        _encounterTerminalActive = true;
        _encounterTerminalReturnsTitle = returnToTitle;
        _encounterTerminalElapsed = 0;
        FinalizePendingEncounters();
        StopWalking();
        StopNpcVoice();
        ClearPlayerGroupLine();
        StopPeriodBell();
        ClearScheduledControls();
        _periodTransition?.Hide();
        _periodTransition?.QueueFree();
        _periodTransition = null;
        _scheduledPresentation?.Hide();
        if (_conversation is { } previous)
        {
            previous.StopForManualIntervention();
            previous.Hide();
            previous.QueueFree();
            _conversation = null;
        }

        _hud.Hide();
        _map.Hide();
        PauseRoomActors(true);
        _room.ActorRoot!.Hide();
        Show();
        if (returnToTitle)
        {
            BeginPlayerTeacherDismissal();
        }
        else
        {
            BeginNpcTeacherDismissal();
        }
    }

    private void BeginPlayerTeacherDismissal()
    {
        // 448930 also shuffles the newcomer vector before the plain player-ending message.
        CampusConversation.SelectTeacherDismissalTableSeat(_details);
        SetScheduledPresentation(true);
        _scheduledPresentation!.Show();
        _scheduledViewBlend = 1;
        UpdateScheduledPresentation();
        _periodTransition = new ColorRect
        {
            Name = "EncounterTerminalCover",
            Color = Colors.Transparent,
            MouseFilter = MouseFilterEnum.Stop,
        };
        AddChild(_periodTransition);
        _periodTransition.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var table = Assets.Instance.ReadMember("jg2p00_00_00", "jg2_00_00_03.lst");
        string[] lines = table is null ? [] : CampusScheduledMessages.Read(table, PlayerTeacherDismissalRow);
        ShowScheduledMessage(lines);
    }

    private void BeginNpcTeacherDismissal()
    {
        var conversation = new CampusConversation
        {
            Name = "TeacherDismissal",
            Room = _currentRoom,
            Period = _period,
        };
        var social = ClassSaves.Instance.Social;
        conversation.Configure(_details, social, ClassSaves.TeacherSeat);
        conversation.ConfigureTeacherDismissal(
            FinishNpcTeacherDismissal);
        _conversation = conversation;
        AddChild(conversation);
        conversation.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private bool ProcessEncounterTerminal(double delta)
    {
        if (!_encounterTerminalActive)
        {
            return false;
        }

        if (_encounterTerminalReturnsTitle && !_encounterTerminalComplete)
        {
            _encounterTerminalElapsed += delta;
            if (_encounterTerminalElapsed >= PlayerTeacherDismissalSeconds)
            {
                FinishEncounterTerminal();
            }
        }

        return true;
    }

    private bool HandleEncounterTerminalInput(InputEvent input)
    {
        if (!_encounterTerminalActive)
        {
            return false;
        }

        if (!_encounterTerminalComplete && input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        {
            GetViewport().SetInputAsHandled();
            if (_encounterTerminalReturnsTitle)
            {
                FinishEncounterTerminal();
            }
            else
            {
                _conversation!.AdvanceTeacherDismissal();
            }
        }

        return true;
    }

    private void FinishNpcTeacherDismissal()
    {
        var conversation = _conversation!;
        _conversation = null;
        conversation.Hide();
        conversation.QueueFree();
        var removal = new CampusSpecialRemoval(ClassSaves.TeacherSeat, TeacherDismissalReason);
        ApplySpecialRemoval(removal);
        FinishEncounterTerminal();
    }

    private void FinishEncounterTerminal()
    {
        if (_encounterTerminalComplete)
        {
            return;
        }

        _encounterTerminalComplete = true;
        EncounterTerminalFinished?.Invoke(_encounterTerminalReturnsTitle);
    }
}
