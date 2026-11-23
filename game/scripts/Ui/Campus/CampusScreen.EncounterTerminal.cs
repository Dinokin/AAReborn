using Godot;
using AAReborn.AssetLoading;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Events;
using AAReborn.Ui.Campus.Dialogue;

namespace AAReborn.Ui.Campus;

internal enum CampusEndingKind
{
    PregnancyExpulsion = 12,
    TeacherAbsence = 13,
    TeacherWitness = 14,
}

public partial class CampusScreen
{
    private const int TeacherDismissalReason = 2;
    private const int PlayerTeacherDismissalRow = 80;
    private const double PlayerTeacherDismissalSeconds = 5;
    private const int PlayerTeacherAbsenceRow = 218;
    private const int PregnancyExpulsionRow = 215;
    private bool _encounterTerminalActive;
    private bool _encounterTerminalReturnsTitle;
    private bool _encounterTerminalComplete;
    private double _encounterTerminalElapsed;
    private bool _encounterTerminalText;
    private bool _pregnancyExpulsionPending = true;
    private int? _initialPregnancyExpulsion;

    internal event Action<bool>? EncounterTerminalFinished;

    private void BeginEncounterTerminal(bool returnToTitle, CampusEndingKind endingKind = CampusEndingKind.TeacherWitness, int? subject = null)
    {
        if (!LockEncounterTerminal(returnToTitle))
        {
            return;
        }

        _encounterTerminalText = returnToTitle;
        if (returnToTitle)
        {
            BeginPlayerEnding(endingKind, subject);
        }
        else
        {
            BeginNpcTeacherDismissal();
        }
    }

    private bool LockEncounterTerminal(bool returnToTitle)
    {
        if (_encounterTerminalActive)
        {
            return false;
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
        if (_conversation is { } previousConversation)
        {
            StopPairedGesture();
            previousConversation.StopForManualIntervention();
            previousConversation.Hide();
            previousConversation.QueueFree();
            _conversation = null;
        }

        _hud.Hide();
        _map.Hide();
        PauseRoomActors(true);
        _room.ActorRoot!.Hide();
        Show();

        return true;
    }

    private void BeginPlayerEnding(CampusEndingKind endingKind, int? subject)
    {
        // 448930 also shuffles the newcomer vector before the plain player-ending message.
        GameSession.Instance.SelectTeacherDismissalTableSeat(_details);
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
        int endingTextRow = endingKind switch
        {
            CampusEndingKind.TeacherWitness => PlayerTeacherDismissalRow,
            CampusEndingKind.TeacherAbsence => PlayerTeacherAbsenceRow,
            CampusEndingKind.PregnancyExpulsion => PregnancyExpulsionRow,
            _ => throw new ArgumentOutOfRangeException(nameof(endingKind)),
        };
        string name = subject is { } seat ? $"{_details.Roster[seat].Family} {_details.Roster[seat].Given}".Trim() : "";
        var selection = new CampusHomeroomSelection(endingTextRow, [], new(), name);
        string[] lines = table is null ? [] : CampusScheduledDialogue.Read(table, selection);
        ShowScheduledMessage(lines);
    }

    private bool TryBeginCalendarEnding()
    {
        if (!CanCommitEncounterTerminal() || _playerActivity)
        {
            return false;
        }

        var social = GameSession.Instance.Social;
        if (_pregnancyExpulsionPending)
        {
            _pregnancyExpulsionPending = false;
            int? subject = _initialPregnancyExpulsion ?? social.PregnancyExpulsionSubject();
            if (subject is { } mother)
            {
                BeginEncounterTerminal(true, CampusEndingKind.PregnancyExpulsion, mother);

                return true;
            }
        }
        if (social.TeacherAbsenceEnding(Period))
        {
            BeginEncounterTerminal(true, CampusEndingKind.TeacherAbsence);

            return true;
        }

        return false;
    }

    private void BeginNpcTeacherDismissal()
    {
        var conversation = new CampusConversation
        {
            Name = "TeacherDismissal",
            RoomId = _currentRoom,
            Period = Period,
        };
        var social = GameSession.Instance.Social;
        conversation.Configure(_details, social, GameSession.TeacherSeat);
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

        ProcessSpecialAttack(delta);
        if (_encounterTerminalText && !_encounterTerminalComplete)
        {
            _encounterTerminalElapsed += delta;
            double duration = AutoPlayer ? CampusEvents.AutomaticResultSeconds : PlayerTeacherDismissalSeconds;
            if (_encounterTerminalElapsed >= duration)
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
            if (_encounterTerminalText)
            {
                FinishEncounterTerminal();
            }
            else
            {
                _conversation?.AdvanceTerminalMessage();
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
        var removal = new CampusSpecialRemoval(GameSession.TeacherSeat, TeacherDismissalReason);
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
