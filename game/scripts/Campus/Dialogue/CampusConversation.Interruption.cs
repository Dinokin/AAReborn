using Godot;

internal sealed partial class CampusConversation
{
    private readonly Queue<(int Seat, int Row)> _interruptionReplies = [];
    private CharacterPreview? _interruptionPreview;
    private Control? _interruptionChoices;
    private int? _interruptedPartner;
    private int _interruptionSpeaker;
    private bool? _pendingContest;
    private double _interruptionElapsed;

    internal int? ResolvedInterruptionPartner
    {
        get; private set;
    }

    internal void ConfigureInterruption(int other)
    {
        _interruptedPartner = other;
    }

    private void AddInterruptionPreview()
    {
        _interruptionPreview = new CharacterPreview
        {
            Name = "InterruptionCloseup",
            LightingProfile = _preview.LightingProfile,
            RenderSize = _preview.RenderSize,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Size = _preview.Size,
        };
        AddChild(_interruptionPreview);
    }

    private bool StartInterruption()
    {
        if (_interruptedPartner is not { } other)
        {
            return false;
        }

        _categories.Hide();
        _actions.Hide();
        _preview.Display(RosterCard.PreviewMember(_details.Roster[_partner]), conversationClip: -1);
        _interruptionPreview!.Display(RosterCard.PreviewMember(_details.Roster[other]), conversationClip: -1);
        // 0x449810 spaces the two models at +/-3.5 units and 0x45BF50 turns them inward by 30 degrees.
        _preview.PlaceConversationModel(-3.5f, 30);
        _interruptionPreview.PlaceConversationModel(3.5f, -30);
        _preview.SetConversationPartner(_interruptionPreview);
        _interruptionPreview.SetConversationPartner(_preview);
        _phase = Phase.InterruptionChoice;
        _interruptionChoices = new Control
        {
            Name = "InterruptionChoices",
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_interruptionChoices);
        // Native menu mode 4 uses the Contest and Whatdo buttons from TriSelect.lst.
        AddDialogueChoice(
            _interruptionChoices,
            "Argue",
            10,
            6,
            new(
                112,
                312,
                192,
                88)).Pressed +=
            () => _pendingContest ??= true;
        AddDialogueChoice(
            _interruptionChoices,
            "What are you doing?",
            11,
            6,
            new(
                928,
                312,
                280,
                88)).Pressed +=
            () => _pendingContest ??= false;

        return true;
    }

    private bool TickInterruption(double delta)
    {
        if (_phase != Phase.InterruptionChoice)
        {
            return false;
        }

        _interruptionElapsed += delta;
        if (_interruptionElapsed >= 10)
        {
            ResolveInterruption(contest: false);
        }
        else if (_pendingContest is { } contest)
        {
            ResolveInterruption(contest);
        }

        return true;
    }

    private void ResolveInterruption(bool contest)
    {
        _interruptionChoices!.Hide();
        CueRequested?.Invoke(CampusCue.Confirm);
        int other = _interruptedPartner!.Value;
        ResolvedInterruptionPartner = other;
        if (contest)
        {
            foreach (var reply in _social.InterruptionContest(_details.PlayerSeat, _partner, other))
            {
                _interruptionReplies.Enqueue(reply);
            }
        }
        else
        {
            var (selected, partner) = _social.InterruptionResponses(_details.PlayerSeat, _partner, other);
            _interruptionReplies.Enqueue((_partner, 351 + selected));
            _interruptionReplies.Enqueue((other, 351 + partner));
        }

        AdvanceInterruption();
    }

    private void AdvanceInterruption()
    {
        while (_interruptionReplies.TryDequeue(out var reply))
        {
            var lines = _dialogue.Interruption(reply.Seat, reply.Row);
            if (lines.Length == 0)
            {
                continue;
            }

            _interruptionSpeaker = reply.Seat;
            BeginLines(Phase.InterruptionReply, lines);

            return;
        }

        Closed?.Invoke();
    }
}
