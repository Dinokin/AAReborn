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
    private const int NormalIncomingChoiceSpriteIndex = 0;
    private const int IncomingChoiceFallbackFontSize = 25;
    private Control? _incomingChoices;

    internal void ConfigureIncoming(NpcPlan proposal, int initiator)
    {
        ConfigureIncoming(proposal.Action, initiator, proposal.AboutSeat);
        _session.MeetingRoom = proposal.OrderRoom;
        _session.DisplacedCommand = proposal.DisplacedCommand;
    }

    internal void ConfigureIncoming(int actionId, int initiator, int? subject)
    {
        _session.Incoming = true;
        _session.Action = actionId;
        _session.Partner = initiator;
        _session.Subject = subject;
    }

    private bool StartIncoming()
    {
        if (!_session.Incoming)
        {
            return false;
        }

        InitializeConversationContact(_session.Partner, _details.PlayerSeat);
        if (CampusSocialState.IsForcedConversation(_session.Action))
        {
            _social.BeginManualForcedConversation(_session.Action, _session.Partner, _details.PlayerSeat);
        }
        else if (_session.Action != (int)CampusAction.NeverMind)
        {
            _session.TryArmGust(RoomId);
        }
        var question = _dialogue.Opening(
            _session.Action,
            _session.Partner,
            _details.PlayerSeat,
            _session.Subject);
        DisplayOrdinaryPartner();
        BeginLines(Phase.IncomingQuestion, question);

        return true;
    }

    private void AdvanceIncoming()
    {
        if (_phase == Phase.IncomingQuestion && _session.TryBeginGust(!_voice.Playing))
        {
            StartGust();

            return;
        }

        _session.CancelPendingGust();
        if (_phase == Phase.IncomingReply)
        {
            _session.CompleteManualTerminal(HomeContinuation, RoomId);
            Closed?.Invoke();

            return;
        }

        if (_session.Action == (int)CampusAction.NeverMind || CampusSocialState.IsForcedConversation(_session.Action))
        {
            _session.CompleteManualTerminal(HomeContinuation, RoomId);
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

        _session.ResetIncomingTimer();
        bool deaf = _session.CanPardon;
        _session.DefaultIncomingAnswer = deaf ? (int)CampusResponse.Pardon : (int)CampusResponse.Refused;
        _incomingChoices = new Control
        {
            Name = "IncomingChoices",
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_incomingChoices);

        // The option layout and original textures come from TriSelect.lst and 0x46e470.
        bool isFight = _session.Action == (int)CampusAction.Fight;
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
                _session.PendingIncomingAnswer ??= response;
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

        if (_session.TickIncoming(delta) is { } response)
            ResolveIncoming(response);

        return true;
    }

    private void ResolveIncoming(int response)
    {
        response = (int)_session.ChooseIncomingReply((CampusResponse)response, () => EncounterAiOptions.MasterEnabled);

        _incomingChoices!.Hide();
        _session.ResetIncomingTimer();
        CueRequested?.Invoke(CampusCue.Confirm);
        _session.ResolveIncoming(ActionContext(), (CampusResponse)response, outcome => ActionResolved?.Invoke(outcome));
        if (_session.Action == (int)CampusAction.Fight && _session.Outcome?.Response == (int)CampusResponse.Accepted)
        {
            // 0x458d70 switches to the fight controller on acceptance.
            Closed?.Invoke();

            return;
        }
        global::AAReborn.Gameplay.Actions.Dialogue.CampusConversationLine[] replyLines = _dialogue.IncomingReply(
            _session.Action,
            _session.Partner,
            _session.Subject,
            response,
            outcome: _session.Outcome);
        BeginLines(Phase.IncomingReply, replyLines);
    }

}
