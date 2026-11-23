using Godot;
using AAReborn.AssetLoading;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Modules.Compatibility.AA2U;
using AAReborn.Settings;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const double IncomingTimeout = 10;
    private const int NormalIncomingChoiceSpriteIndex = 0;
    private const int IncomingChoiceFallbackFontSize = 25;
    private const int ExploitableTraitIndex = 35;
    private Control? _incomingChoices;
    private bool _incoming;
    private int? _pendingIncomingAnswer;
    private int _defaultIncomingAnswer;
    private double _incomingElapsed;

    internal void ConfigureIncoming(NpcPlan proposal, int initiator)
    {
        ConfigureIncoming(proposal.Action, initiator, proposal.AboutSeat);
        _meetingRoomId = proposal.OrderRoom;
        _displacedCommand = proposal.DisplacedCommand;
    }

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

        InitializeConversationContact(_partner, _details.PlayerSeat);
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
        DisplayOrdinaryPartner();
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
        PublishAauPlayerDialogue(AauPlayerConversationPhase.Choice, _lineIndex);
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
        global::AAReborn.AssetLoading.Assets normalTextureAssets = Assets.Instance;
        global::System.FormattableString normalTextureFormat = $"sp_05_{artGroup:D2}_{artIndex:D2}.tga";
        string normalTextureFile = FormattableString.Invariant(normalTextureFormat);
        var normal = normalTextureAssets.Texture(normalTextureFile);
        global::AAReborn.AssetLoading.Assets highlightTextureAssets = Assets.Instance;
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
        if (_phase != Phase.IncomingChoice)
            return false;

        _incomingElapsed += delta;
        // 0x458d70 resolves an expired prompt before processing a choice from the same frame.
        if (_incomingElapsed >= IncomingTimeout)
            ResolveIncoming(_defaultIncomingAnswer);
        else if (_pendingIncomingAnswer is { } response)
            ResolveIncoming(response);

        return true;
    }

    private void ResolveIncoming(int response)
    {
        if (_social.Modules is { } modules)
        {
            var answer = modules.ResolvePlayerResponse(new((CampusAction)_actionId, _partner, _details.PlayerSeat, _subject), (CampusResponse)response, AutoAcceptIncoming);
            response = (int)answer.Response;
            _aauPlayerChoice = answer.NativeChoice;
        }
        else if (AutoAcceptIncoming())
        {
            response = (int)CampusResponse.Accepted;
        }

        _incomingChoices!.Hide();
        _incomingElapsed = 0;
        CueRequested?.Invoke(CampusCue.Confirm);
        _outcome = ResolveIncomingOutcome(response);
        _aauOrdinaryConversation = _outcome;
        if (_actionId == (int)CampusAction.Fight && _outcome?.Response == (int)CampusResponse.Accepted)
        {
            // 0x458d70 switches to the fight controller on acceptance.
            Closed?.Invoke();

            return;
        }
        global::AAReborn.Gameplay.Actions.Dialogue.CampusConversationLine[] replyLines = _dialogue.IncomingReply(
            _actionId,
            _partner,
            _subject,
            response,
            outcome: _outcome);
        BeginLines(Phase.IncomingReply, replyLines);
    }

    private bool AutoAcceptIncoming()
    {
        return _actionId == (int)CampusAction.ForceEncounter && EncounterAiOptions.MasterEnabled && _social.HasTrait(_details.PlayerSeat, ExploitableTraitIndex);
    }

    private CampusSocialOutcome? ResolveIncomingOutcome(int response)
    {
        return _conversationActions.ResolveIncoming(new((CampusAction)_actionId, _partner, _details.PlayerSeat, _subject), ActionContext(), (CampusResponse)response,
            outcome => ActionResolved?.Invoke(outcome));
    }
}
