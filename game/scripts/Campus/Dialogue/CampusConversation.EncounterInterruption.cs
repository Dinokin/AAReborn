using Godot;

internal sealed record CampusEncounterInterruptionResult(
    CampusEncounterInterruption Interruption,
    int Response,
    int Choice,
    int? WinnerSeat,
    bool Restart);

internal sealed partial class CampusConversation
{
    private CampusEncounterInterruption? _encounterInterruption;
    private CampusEncounterRequest? _interruptedEncounter;
    private Action<CampusEncounterInterruptionResult>? _encounterInterruptionFinished;
    private int _encounterInterruptionPhase;
    private int _encounterInterruptionSpeaker;
    private int _encounterInterruptionResponse = 1;
    private int _encounterInterruptionChoice = -1;
    private int? _encounterInterruptionWinner;
    private Action<int>? _encounterChoiceHandler;
    private double _encounterChoiceElapsed;
    private int _encounterChoiceDefault;
    private bool _encounterInterruptionComplete;

    internal void ConfigureEncounterInterruption(CampusEncounterInterruption interruption,
        CampusEncounterRequest request, Action<CampusEncounterInterruptionResult> finished)
    {
        _encounterInterruption = interruption;
        _interruptedEncounter = request;
        _encounterInterruptionFinished = finished;
        _action = interruption.Action;
        var npcs = new[]
        {
            interruption.ObserverSeat,
            interruption.TargetSeat,
            interruption.OtherSeat
        }
            .Where(
                seat => seat != _details.PlayerSeat).ToArray();
        _partner = npcs[0];
        _interruptedPartner = npcs[1];
    }

    private bool StartEncounterInterruption()
    {
        if (_encounterInterruption is null)
        {
            return false;
        }

        _categories.Hide();
        _actions.Hide();
        _preview.Display(RosterCard.PreviewMember(_details.Roster[_partner]), conversationClip: -1);
        _interruptionPreview!.Display(RosterCard.PreviewMember(_details.Roster[_interruptedPartner!.Value]), conversationClip: -1);
        _preview.PlaceConversationModel(-3.5f, 30);
        _interruptionPreview.PlaceConversationModel(3.5f, -30);
        _preview.SetConversationPartner(_interruptionPreview);
        _interruptionPreview.SetConversationPartner(_preview);
        AdvanceEncounterInterruption();

        return true;
    }

    private bool TickEncounterInterruption(double delta)
    {
        if (_encounterInterruption is null)
        {
            return false;
        }

        if (_encounterChoiceHandler is { } answer)
        {
            _encounterChoiceElapsed += delta;
            if (_encounterChoiceElapsed >= 10)
            {
                _encounterChoiceHandler = null;
                _interruptionChoices?.Hide();
                answer(_encounterChoiceDefault);
            }
        }
        else if (_remaining > 0)
        {
            _remaining -= delta;
            if (_remaining <= 0)
            {
                AdvanceLine();
            }
        }

        return true;
    }

    private void AdvanceEncounterInterruption()
    {
        if (_encounterInterruptionComplete || _encounterInterruption is not { } task)
        {
            return;
        }

        int step = _encounterInterruptionPhase++;
        if (task.Action == 67)
        {
            if (step == 0)
            {
                Say(task.ObserverSeat, 367);

                return;
            }
            if (step is 1 or 2)
            {
                // 462540: H_NOTE's two response phases use the addressed
                // participant's relationship/forced-role selector.
                int row = IsReluctant(task.TargetSeat) ? 370 :
                    _social.RelationshipLevel(task.TargetSeat, task.OtherSeat, 0) == 0 ||
                    _social.RelationshipLevel(task.TargetSeat, task.OtherSeat, 1) == 0 ? 369 : 368;
                Say(step == 1 ? task.TargetSeat : task.OtherSeat, row);

                return;
            }
            Complete();

            return;
        }

        // 44CB90: roles are intervenor (+5C), approached participant (+60),
        // and that participant's original partner (+64). The PC never speaks.
        switch (step)
        {
            case 0:
                Say(task.ObserverSeat, 356);
                break;
            case 1:
                if (task.TargetSeat == _details.PlayerSeat)
                {
                    // Menu mode 5: Fight / Avoid / Pardon, with a ten-second limit.
                    Choice(
                        fight: true,
                        answer =>
                    {
                        _encounterInterruptionResponse = answer == 0 ? 1 : answer == 1 ? 0 : 2;
                        if (answer != 0)
                        {
                            _encounterInterruptionPhase = 6;
                        }

                        AdvanceEncounterInterruption();
                    });
                }
                else
                {
                    Say(task.TargetSeat, ReluctantWithoutLove(task.TargetSeat) ? 358 : 357);
                }

                break;
            case 2:
                Say(task.ObserverSeat, 359);
                break;
            case 3:
                if (task.OtherSeat == _details.PlayerSeat)
                {
                    // Mode 3 chooses the left or right NPC, or neither.
                    Choice(
                        fight: false,
                        answer =>
                    {
                        int selected = answer == 0 ? _partner : _interruptedPartner!.Value;
                        _encounterInterruptionWinner = answer < 2 ? selected : null;
                        _encounterInterruptionChoice = answer >= 2 ? answer : selected == task.TargetSeat ? 0 : 1;
                        AdvanceEncounterInterruption();
                    });
                }
                else
                {
                    int result = _social.EncounterInterruptionContestResult(task.ObserverSeat, task.TargetSeat, task.OtherSeat);
                    if (result == 2 && _social.HasTrait(task.OtherSeat, 34))
                    {
                        result = 3;
                    }

                    _encounterInterruptionChoice = result == 0 ? 1 : result == 1 ? 0 : result;
                    _encounterInterruptionWinner = result == 0 ? task.ObserverSeat : result == 1 ? task.TargetSeat : null;
                    Say(task.OtherSeat, _encounterInterruptionChoice switch
                    {
                        0 or 1 => 360,
                        2 => 361,
                        _ => 443
                    });
                }
                break;
            case 4:
                Say(task.ObserverSeat, ReactionRow(task.ObserverSeat));
                break;
            case 5:
                Say(task.TargetSeat, ReactionRow(task.TargetSeat));
                break;
            default:
                Complete();
                break;
        }

        void Say(int seat, int row)
        {
            if (seat == _details.PlayerSeat || _dialogue.Interruption(seat, row) is not { Length: > 0 } lines)
            {
                AdvanceEncounterInterruption();

                return;
            }
            _encounterInterruptionSpeaker = seat;
            BeginLines(Phase.EncounterInterruptionReply, lines);
        }

        int ReactionRow(int seat)
        {
            return _encounterInterruptionChoice switch
            {
                0 => ReluctantWithoutLove(seat) ? 363 : 362,
                1 => ReluctantWithoutLove(seat) ? 365 : 364,
                2 => 366,
                _ => 529,
            };
        }

        bool IsReluctant(int seat)
        {
            return _interruptedEncounter is { Action: 38 } original &&
            seat == original.RecipientSeat;
        }

        bool ReluctantWithoutLove(int seat)
        {
            return IsReluctant(seat) &&
            _social.RelationshipLevel(seat, _interruptedEncounter!.InitiatorSeat, 0) != 0;
        }

        void Complete()
        {
            _encounterInterruptionComplete = true;
            // 44DC90 only starts another high-detail scene for a non-null
            // winner paired with +64, and only when that new pair includes PC.
            bool restart = task.Action == 66 && _encounterInterruptionWinner is { } winner &&
                (winner == _details.PlayerSeat || task.OtherSeat == _details.PlayerSeat);
            _voice.Stop();
            _encounterInterruptionFinished?.Invoke(new(
                task,
                _encounterInterruptionResponse,
                _encounterInterruptionChoice,
                _encounterInterruptionWinner,
                restart));
        }
    }

    private void Choice(bool fight, Action<int> answered)
    {
        _voice.Stop();
        _phase = Phase.EncounterInterruptionChoice;
        _caption.Text = "";
        _encounterChoiceHandler = answered;
        _encounterChoiceElapsed = 0;
        bool deaf = _social.HasTrait(_details.PlayerSeat, 34);
        _encounterChoiceDefault = fight ? deaf ? 2 : 1 : deaf ? 3 : 2;
        _interruptionChoices?.QueueFree();
        _interruptionChoices = new Control
        {
            Name = "EncounterChoices",
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_interruptionChoices);
        Add(
            fight ? "Fight" : _details.Roster[_partner].Given,
            0,
            10,
            fight ? 8 : 4,
            new(
                112,
                312,
                192,
                88));
        Add(
            fight ? "Avoid" : _details.Roster[_interruptedPartner!.Value].Given,
            1,
            11,
            fight ? 8 : 4,
            new(
                928,
                312,
                280,
                88));
        if (!fight || deaf)
        {
            Add(
                deaf ? "Pardon" : "Neither",
                fight ? 2 : deaf ? 3 : 2,
                12,
                deaf ? 0 : 4,
                new(
                    544,
                    528,
                    192,
                    72));
        }

        void Add(
            string name,
            int answer,
            int group,
            int index,
            Rect2 bounds)
        {
            AddDialogueChoice(
                _interruptionChoices,
                name,
                group,
                index,
                bounds).Pressed += () =>
            {
                if (_encounterChoiceHandler is not { } handler)
                {
                    return;
                }

                _encounterChoiceHandler = null;
                _interruptionChoices.Hide();
                CueRequested?.Invoke(CampusCue.Confirm);
                handler(answer);
            };
        }
    }
}
