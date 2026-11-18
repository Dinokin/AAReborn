using Godot;

internal sealed partial class CampusConversation
{
    private const double IncomingTimeout = 10;
    private const int NormalIncomingChoiceSpriteIndex = 0;
    private const int IncomingChoiceFallbackFontSize = 25;
    private Control? _incomingChoices;
    private bool _incoming;
    private int? _pendingIncomingAnswer;
    private int _defaultIncomingAnswer;
    private double _incomingElapsed;

    internal void ConfigureIncoming(int actionId, int initiator, int? subject)
    {
        _incoming = true;
        _actionId = actionId;
        _partner = initiator;
        _subject = subject;
    }

    private bool StartIncoming()
    {
        if (!_incoming)
        {
            return false;
        }

        _social.RecordConversationContact(_partner, _details.PlayerSeat);
        if (CampusSocialState.IsForcedConversation(_actionId))
        {
            _social.BeginManualForcedConversation(_actionId, _partner, _details.PlayerSeat);
        }
        else if (_actionId != (int)CampusAction.NeverMind)
        {
            TryArmGust(CampusSocialState.Draw);
        }
        var question = _dialogue.Opening(
            _actionId,
            _partner,
            _details.PlayerSeat,
            _subject);
        global::CharacterPreview openingPreview = _preview;
        var partnerMember = _details.Roster[_partner];
        global::CharacterCard initiatorCard = RosterCard.PreviewMember(partnerMember);
        int? openingClip;
        if (question.Length > 0)
        {
            int questionClip = question[0].Clip;
            openingClip = PresentationClip(questionClip);
        }
        else
        {
            openingClip = NoInterruptionClip;
        }
        openingPreview.Display(initiatorCard,
            conversationClip: openingClip);
        BeginLines(Phase.IncomingQuestion, question);

        return true;
    }

    private void AdvanceIncoming()
    {
        if (_phase == Phase.IncomingQuestion && TryStartGust())
        {
            return;
        }

        _gustDelay = null;
        if (_phase == Phase.IncomingReply)
        {
            CompleteManualTerminal();
            Closed?.Invoke();

            return;
        }

        if (_actionId == (int)CampusAction.NeverMind || CampusSocialState.IsForcedConversation(_actionId))
        {
            CompleteManualTerminal();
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
        bool deaf = _social.HasTrait(_details.PlayerSeat, DeafInterruptionTrait);
        _defaultIncomingAnswer = deaf ? (int)CampusResponse.Pardon : (int)CampusResponse.Refused;
        _incomingChoices = new Control
        {
            Name = "IncomingChoices",
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_incomingChoices);

        // The option layout and original textures come from TriSelect.lst and 0x46e470.
        bool isFight = _actionId == (int)CampusAction.Fight;
        string acceptChoiceName = isFight ? "Fight" : "Yes";
        int acceptChoiceArtIndex = isFight ? FightInterruptionChoiceSpriteIndex : NormalIncomingChoiceSpriteIndex;
        AddIncomingChoice(
            acceptChoiceName,
            (int)CampusResponse.Accepted,
            InterruptionFirstChoiceGroup,
            acceptChoiceArtIndex,
            InterruptionFirstChoiceBounds);
        string refuseChoiceName = isFight ? "Avoid" : "No";
        int refuseChoiceArtIndex = isFight ? FightInterruptionChoiceSpriteIndex : NormalIncomingChoiceSpriteIndex;
        AddIncomingChoice(
            refuseChoiceName,
            (int)CampusResponse.Refused,
            InterruptionSecondChoiceGroup,
            refuseChoiceArtIndex,
            InterruptionSecondChoiceBounds);
        if (deaf)
        {
            AddIncomingChoice(
                "Pardon",
                (int)CampusResponse.Pardon,
                InterruptionThirdChoiceGroup,
                NormalIncomingChoiceSpriteIndex,
                InterruptionThirdChoiceBounds);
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
        global::Assets normalTextureAssets = Assets.Instance;
        global::System.FormattableString normalTextureFormat = $"sp_05_{artGroup:D2}_{artIndex:D2}.tga";
        string normalTextureFile = FormattableString.Invariant(normalTextureFormat);
        var normal = normalTextureAssets.Texture(normalTextureFile);
        global::Assets highlightTextureAssets = Assets.Instance;
        global::System.FormattableString highlightTextureFormat = $"sp_05_{artGroup:D2}_{artIndex + 1:D2}.tga";
        string highlightTextureFile = FormattableString.Invariant(highlightTextureFormat);
        var highlight = highlightTextureAssets.Texture(highlightTextureFile);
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
            var labelBounds = new Rect2(Vector2.Zero, bounds.Size);
            var label = AddLabel(
                button,
                "Text",
                labelBounds,
                IncomingChoiceFallbackFontSize);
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
        if (_actionId == (int)CampusAction.Fight && _outcome?.Response == (int)CampusResponse.Accepted)
        {
            // 0x458d70 switches to the fight controller on acceptance.
            Closed?.Invoke();

            return;
        }
        global::CampusConversationLine[] replyLines = _dialogue.IncomingReply(
            _actionId,
            _partner,
            _subject,
            response,
            outcome: _outcome);
        BeginLines(Phase.IncomingReply, replyLines);
    }

    private CampusSocialOutcome? ResolveIncomingOutcome(int response)
    {
        switch (_actionId)
        {
            case (int)CampusAction.Confess:
                return _social.ResolveRomance(
                    (int)CampusAction.Confess,
                    _partner,
                    _details.PlayerSeat,
                    _details,
                    RoomId,
                    playerResponseOverride: response);
            // Reaction tokens14/15 emit native GoAway50/direct Insult33. These
            // use the same original response/effect family as the player menu.
            case (int)CampusAction.Insult:
            case (int)CampusAction.GoAway:
            case >= (int)CampusAction.Caress and <= (int)CampusAction.Kiss:
            case var actionId when CampusSocialState.IsEncounterConversation(actionId) || CampusSocialState.IsRequestConversation(actionId):
                return _social.ResolveConflict(
                    _actionId,
                    _partner,
                    _details.PlayerSeat,
                    subject: _subject,
                    playerResponse: response,
                    conversationRoom: RoomId,
                    cycleDay: _details.CycleDay,
                    roomOccupants: RoomOccupants,
                    details: _details,
                    period: Period);
            default:
                return _social.ResolveIncomingConversation(
                    _actionId,
                    _partner,
                    _subject,
                    response,
                    _details,
                    Period);
        }
    }
}
