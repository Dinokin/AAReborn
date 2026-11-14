using Godot;

internal sealed partial class CampusConversation
{
    private const double IncomingTimeout = 10;
    private Control? _incomingChoices;
    private bool _incoming;
    private int? _pendingIncomingAnswer;
    private int _defaultIncomingAnswer;
    private double _incomingElapsed;

    internal void ConfigureIncoming(int action, int initiator, int? subject)
    {
        _incoming = true;
        _action = action;
        _partner = initiator;
        _subject = subject;
    }

    private bool StartIncoming()
    {
        if (!_incoming)
        {
            return false;
        }

        var question = _dialogue.Opening(
            _action,
            _partner,
            _details.PlayerSeat,
            _subject);
        _preview.Display(RosterCard.PreviewMember(_details.Roster[_partner]),
            conversationClip: question.Length > 0 ? PresentationClip(question[0].Clip) : -1);
        BeginLines(Phase.IncomingQuestion, question);

        return true;
    }

    private void AdvanceIncoming()
    {
        if (_phase == Phase.IncomingReply)
        {
            Closed?.Invoke();

            return;
        }

        _voice.Stop();
        _phase = Phase.IncomingChoice;
        // 458210 -> 4582D1, category1 slot5 when the NPC finishes its question.
        if (Assets.Instance.Sound("dse_00_05.wav") is { } cue)
        {
            PlayEffect(cue);
        }

        _incomingElapsed = 0;
        bool deaf = _social.HasTrait(_details.PlayerSeat, 34);
        _defaultIncomingAnswer = deaf ? 2 : 0;
        _incomingChoices = new Control
        {
            Name = "IncomingChoices",
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_incomingChoices);

        // The option layout and original textures come from TriSelect.lst and 0x46e470.
        bool fight = _action == 34;
        AddIncomingChoice(
            fight ? "Fight" : "Yes",
            1,
            10,
            fight ? 8 : 0,
            new(
                112,
                312,
                192,
                88));
        AddIncomingChoice(
            fight ? "Avoid" : "No",
            0,
            11,
            fight ? 8 : 0,
            new(
                928,
                312,
                280,
                88));
        if (deaf)
        {
            AddIncomingChoice(
                "Pardon",
                2,
                12,
                0,
                new(
                    544,
                    528,
                    192,
                    72));
        }
    }

    private void AddIncomingChoice(
        string name,
        int response,
        int artGroup,
        int artIndex,
        Rect2 bounds)
    {
        AddDialogueChoice(
            _incomingChoices!,
            name,
            artGroup,
            artIndex,
            bounds).Pressed += () =>
        {
            if (_phase == Phase.IncomingChoice)
            {
                _pendingIncomingAnswer ??= response;
            }
        };
    }

    private static TextureButton AddDialogueChoice(
        Control parent,
        string name,
        int artGroup,
        int artIndex,
        Rect2 bounds)
    {
        var normal = Assets.Instance.Texture(FormattableString.Invariant($"sp_05_{artGroup:D2}_{artIndex:D2}.tga"));
        var highlight = Assets.Instance.Texture(FormattableString.Invariant($"sp_05_{artGroup:D2}_{artIndex + 1:D2}.tga"));
        var button = new TextureButton
        {
            Name = name,
            AccessibilityName = name,
            TextureNormal = normal,
            TextureHover = highlight,
            TextureFocused = highlight,
            IgnoreTextureSize = true,
            StretchMode = TextureButton.StretchModeEnum.Scale,
            Position = bounds.Position,
            Size = bounds.Size,
        };
        parent.AddChild(button);
        if (normal is null)
        {
            var label = AddLabel(
                button,
                "Text",
                new(Vector2.Zero, bounds.Size),
                25);
            label.Text = name;
            label.HorizontalAlignment = HorizontalAlignment.Center;
        }

        return button;
    }

    private bool TickIncoming(double delta)
    {
        if (_phase == Phase.IncomingChoice)
        {
            _incomingElapsed += delta;
            // 0x458d70 resolves an expired prompt before processing a choice from the same frame.
            if (_incomingElapsed >= IncomingTimeout)
            {
                ResolveIncoming(_defaultIncomingAnswer);
            }
            else if (_pendingIncomingAnswer is { } response)
            {
                ResolveIncoming(response);
            }

            return true;
        }
        if (_phase != Phase.IncomingReply)
        {
            return false;
        }

        if (_remaining > 0)
        {
            _remaining -= delta;
            if (_remaining > 0)
            {
                return true;
            }

            if (_lineIndex + 1 < _lines.Length)
            {
                AdvanceLine();

                return true;
            }
            delta = -_remaining;
            _remaining = 0;
        }
        _incomingElapsed += delta;
        if (_incomingElapsed >= IncomingTimeout)
        {
            AdvanceIncoming();
        }

        return true;
    }

    private void ResolveIncoming(int response)
    {
        _incomingChoices!.Hide();
        _incomingElapsed = 0;
        CueRequested?.Invoke(CampusCue.Confirm);
        _outcome = ResolveIncomingOutcome(response);
        if (_action == 34 && _outcome?.Response == 1)
        {
            // 0x458d70 switches to the fight controller on acceptance.
            Closed?.Invoke();

            return;
        }
        BeginLines(Phase.IncomingReply, _dialogue.IncomingReply(
            _action,
            _partner,
            _subject,
            response));
    }

    private CampusSocialOutcome? ResolveIncomingOutcome(int response)
    {
        return _action switch
        {
            41 => _social.ResolveRomance(
                41,
                _partner,
                _details.PlayerSeat,
                _details,
                Room,
                playerResponse: response),
            // Reaction tokens14/15 emit native GoAway50/direct Insult33. These
            // use the same original response/effect family as the player menu.
            33 or 50 => _social.ResolveConflict(
                _action,
                _partner,
                _details.PlayerSeat,
                playerResponse: response,
                conversationRoom: Room,
                cycleDay: _details.CycleDay,
                roomOccupants: RoomOccupants),
            _ when CampusSocialState.IsEncounterConversation(_action) =>
                _social.ResolveConflict(
                    _action,
                    _partner,
                    _details.PlayerSeat,
                    playerResponse: response,
                    conversationRoom: Room,
                    cycleDay: _details.CycleDay,
                    roomOccupants: RoomOccupants),
            _ => _social.ResolveIncomingConversation(
                _action,
                _partner,
                _subject,
                response,
                _details,
                Period),
        };
    }
}
