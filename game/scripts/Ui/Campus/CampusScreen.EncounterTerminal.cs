using AAReborn.AssetLoading;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Events;
using AAReborn.Ui.Campus.Dialogue;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const double PlayerTeacherDismissalSeconds = 5;
    private bool _encounterTerminalActive;
    private bool _encounterTerminalComplete;
    private double _encounterTerminalElapsed;
    private bool _encounterTerminalReturnsTitle;
    private bool _encounterTerminalText;
    private int? _initialPregnancyExpulsion;

    internal event Action<bool>? EncounterTerminalFinished;

    private void BeginEncounterTerminal(CampusSpecialRemoval? dismissal, CampusEndingKind endingKind = CampusEndingKind.TeacherWitness, int? subject = null)
    {
        if (!LockEncounterTerminal(dismissal is null))
            return;

        _encounterTerminalText = dismissal is null;

        if (dismissal is null)
            BeginPlayerEnding(endingKind, subject);
        else
            BeginNpcTeacherDismissal(dismissal);
    }

    private bool LockEncounterTerminal(bool returnToTitle)
    {
        if (_encounterTerminalActive)
            return false;

        _encounterTerminalActive = true;
        _encounterTerminalReturnsTitle = returnToTitle;
        _encounterTerminalElapsed = 0;
        _autonomy?.FinalizePendingEncounters();
        StopWalking();
        StopNpcVoice();
        ClearPlayerGroupLine();
        StopPeriodBell();
        ClearScheduledControls();
        _periodTransition?.Hide();
        _periodTransition?.QueueFree();
        _periodTransition = null;
        _scheduledPresentation?.Hide();

        if (_conversation is { } previousConversation)
        {
            StopPairedGesture();

            if (HasPrivateDoorConversation)
                RestoreUnstartedDoorPlacement();

            previousConversation.StopForManualIntervention();
            previousConversation.Hide();
            previousConversation.QueueFree();
            _conversation = null;
        }

        _hud.Hide();
        _map.Close();
        PauseRoomActors(true);
        _room.ActorRoot!.Hide();
        Show();

        return true;
    }

    private void BeginPlayerEnding(CampusEndingKind endingKind, int? subject)
    {
        CampusHomeroomSelection selection = CampusScheduledMessages.SelectPlayerEnding(GameSession.Instance.Social, _details, endingKind, subject);
        SetScheduledPresentation(true);
        _scheduledPresentation!.Show();
        _scheduledViewBlend = 1;
        UpdateScheduledPresentation();

        _periodTransition = new ColorRect
        {
            Name = "EncounterTerminalCover",
            Color = Colors.Transparent,
            MouseFilter = MouseFilterEnum.Stop
        };

        AddChild(_periodTransition);
        _periodTransition.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        byte[]? table = OriginalScheduledMessages.ReadTable(Assets.Instance.ReadMember);

        string[] lines = table is null ? [] : CampusScheduledDialogue.Read(table, selection);
        ShowScheduledMessage(lines);
    }

    private bool TryBeginCalendarEnding()
    {
        if (!CanCommitEncounterTerminal() || _simulation.PlayerBusy)
            return false;

        if (_events.TakeCalendarEnding(GameSession.Instance.Social, Period, _initialPregnancyExpulsion) is not { } ending)
            return false;

        BeginEncounterTerminal(null, ending.Kind, ending.Subject);

        return true;
    }

    private void BeginNpcTeacherDismissal(CampusSpecialRemoval dismissal)
    {
        var conversation = new CampusConversation
        {
            Name = "TeacherDismissal",
            RoomId = _currentRoom,
            RoomWind = _population.WindForRoom(_currentRoom),
            Period = Period
        };

        CampusSocialState social = GameSession.Instance.Social;
        conversation.Configure(_details, social, GameSession.TeacherSeat);
        conversation.ConfigureTeacherDismissal(() => FinishNpcTeacherDismissal(dismissal));
        _conversation = conversation;
        AddChild(conversation);
    }

    private bool ProcessEncounterTerminal(double delta)
    {
        if (!_encounterTerminalActive)
            return false;

        ProcessSpecialAttack(delta);

        if (_encounterTerminalText && !_encounterTerminalComplete)
        {
            _encounterTerminalElapsed += delta;
            double duration = AutoPlayer ? CampusEvents.AutomaticResultSeconds : PlayerTeacherDismissalSeconds;

            if (_encounterTerminalElapsed >= duration)
                FinishEncounterTerminal();
        }

        return true;
    }

    private bool HandleEncounterTerminalInput(InputEvent input)
    {
        if (!_encounterTerminalActive)
            return false;

        if (!_encounterTerminalComplete && input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
        {
            GetViewport().SetInputAsHandled();

            if (_encounterTerminalText)
                FinishEncounterTerminal();
            else
                _conversation?.AdvanceTerminalMessage();
        }

        return true;
    }

    private void FinishNpcTeacherDismissal(CampusSpecialRemoval dismissal)
    {
        CampusConversation conversation = _conversation!;
        _conversation = null;
        conversation.Hide();
        conversation.QueueFree();
        ApplySpecialRemoval(dismissal);
        FinishEncounterTerminal();
    }

    private void FinishEncounterTerminal()
    {
        if (_encounterTerminalComplete)
            return;

        _encounterTerminalComplete = true;
        EncounterTerminalFinished?.Invoke(_encounterTerminalReturnsTitle);
    }
}