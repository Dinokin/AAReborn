using AAReborn.Characters.Rendering;
using Godot;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const double InterruptionChoiceTimeoutSeconds = 10;
    private const int NoInterruptionClip = -1;
    private const float InterruptionModelOffset = 3.5f;
    private const float InterruptionModelYawDegrees = 30;
    private const int ContestDecisionGaze = 17;
    private const int InterruptionFirstChoiceGroup = 10;
    private const int InterruptionSecondChoiceGroup = 11;
    private const int InterruptionThirdChoiceGroup = 12;
    private const int InterruptionChoiceSpriteIndex = 6;
    private static readonly Rect2 InterruptionFirstChoiceBounds = new(
        112,
        312,
        192,
        88);
    private static readonly Rect2 InterruptionSecondChoiceBounds = new(
        928,
        312,
        280,
        88);
    private static readonly Rect2 InterruptionThirdChoiceBounds = new(
        544,
        528,
        192,
        72);

    private readonly Queue<CampusInterruptionReply> _interruptionReplies = [];
    private CharacterPreview? _interruptionPreview;
    private Control? _interruptionChoices;
    private int _interruptionSpeaker;
    private AauPlayerConversationPhase _interruptionDialoguePhase;
    private bool? _pendingContest;
    private double _interruptionElapsed;
    private bool _pendingJoinEncounter;

    internal int? ResolvedInterruptionPartner => _session.ResolvedInterruptionPartner;

    internal void ConfigureInterruption(int otherParticipantSeat, CampusEncounterRequest? encounter = null)
    {
        _session.ConfigureObservedInterruption(otherParticipantSeat, encounter);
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
        if (_session.InterruptedPartner is not { } otherParticipantSeat)
        {
            return false;
        }

        _categories.Hide();
        _actions.Hide();
        CharacterPreview partnerPreview = _preview;
        CharacterRenderCard partnerCard = GameplayCard(partnerPreview, _session.Partner);
        partnerPreview.Display(partnerCard, conversationClip: NoInterruptionClip);
        var interruptionMember = GameplayCard(_interruptionPreview!, otherParticipantSeat);
        _interruptionPreview!.Display(interruptionMember, conversationClip: NoInterruptionClip);
        // 0x449810 spaces the two models at +/-3.5 units and 0x45BF50 turns them inward by 30 degrees.
        float leftModelOffset = -InterruptionModelOffset;
        _preview.PlaceConversationModel(leftModelOffset, InterruptionModelYawDegrees);
        float rightModelYaw = -InterruptionModelYawDegrees;
        _interruptionPreview.PlaceConversationModel(InterruptionModelOffset, rightModelYaw);
        _preview.SetConversationPartner(_interruptionPreview);
        _interruptionPreview.SetConversationPartner(_preview);
        _phase = Phase.InterruptionChoice;
        if (_session.InterruptedEncounter is null)
        {
            _session.Action = (int)CampusAction.EndInterruptedConversation;
            PublishAauPlayerDialogue(AauPlayerConversationPhase.Opening, 0);
        }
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
            InterruptionFirstChoiceGroup,
            InterruptionChoiceSpriteIndex,
            InterruptionFirstChoiceBounds).Pressed +=
            () => _pendingContest ??= true;
        AddDialogueChoice(
            _interruptionChoices,
            "What are you doing?",
            InterruptionSecondChoiceGroup,
            InterruptionChoiceSpriteIndex,
            InterruptionSecondChoiceBounds).Pressed +=
            () => _pendingContest ??= false;

        if (_session.CanJoinInterruptedEncounter())
        {
            AddDialogueChoice(
                _interruptionChoices,
                "Join them",
                InterruptionThirdChoiceGroup,
                InterruptionChoiceSpriteIndex,
                InterruptionThirdChoiceBounds).Pressed += () => _pendingJoinEncounter = true;
        }

        return true;
    }

    private bool TickInterruption(double delta)
    {
        if (_phase != Phase.InterruptionChoice)
        {
            return false;
        }

        _interruptionElapsed += delta;
        if (_interruptionElapsed >= InterruptionChoiceTimeoutSeconds)
        {
            ResolveInterruption(contest: false);
        }
        else if (_pendingJoinEncounter)
        {
            BeginPlayerEncounterResponse((int)CampusAction.JoinThreeCharacterEncounter);
        }
        else if (_pendingContest is { } contest)
        {
            ResolveInterruption(contest);
        }

        return true;
    }

    private void ResolveInterruption(bool contest)
    {
        if (_session.InterruptedEncounter is not null)
        {
            int responseActionId = (int)(contest ? CampusAction.ContestEncounter : CampusAction.EncounterObserved);
            BeginPlayerEncounterResponse(responseActionId);

            return;
        }

        _interruptionChoices!.Hide();
        CueRequested?.Invoke(CampusCue.Confirm);
        foreach (var reply in _session.ResolveConversationInterruption(contest))
            _interruptionReplies.Enqueue(reply);

        AdvanceInterruption();
    }

    private void BeginPlayerEncounterResponse(int responseActionId)
    {
        _interruptionChoices!.Hide();
        CueRequested?.Invoke(CampusCue.Confirm);
        var task = _session.PreparePlayerEncounterInterruption(responseActionId);
        ConfigureEncounterInterruption(
            task,
            _session.InterruptedEncounter!,
            interruptionResult =>
            {
                EncounterResult = interruptionResult;
                Closed?.Invoke();
            });
        AdvanceEncounterInterruption();
    }

    private void AdvanceInterruption()
    {
        while (_interruptionReplies.TryDequeue(out var reply))
        {
            _interruptionDialoguePhase++;
            var lines = _dialogue.Interruption(reply.SpeakerSeat, reply.DialogueRow);
            if (lines.Length == 0)
            {
                continue;
            }

            if (reply.WinnerSeat is { } winner)
            {
                ApplyContestDecisionPresentation(
                    reply.SpeakerSeat,
                    winner,
                    _session.Partner,
                    lines);
            }
            _interruptionSpeaker = reply.SpeakerSeat;
            BeginLines(Phase.InterruptionReply, lines);

            return;
        }

        Closed?.Invoke();
    }

    private void ApplyContestDecisionPresentation(
        int decider,
        int winner,
        int approached,
        CampusConversationLine[] lines)
    {
        // 44D210 changes only the first decision record. Its approached-winner
        // branch applies the turn; the intervenor-winner branch never multiplies its matrix.
        if (winner == _session.Partner)
        {
            if (winner == approached)
            {
                var preview = decider == _session.Partner ? _preview : _interruptionPreview!;
                float turn = -InterruptionModelYawDegrees;
                preview.TurnConversationModel(turn);
            }

            return;
        }
        SetContestGaze(lines);
    }

    private static void SetContestGaze(CampusConversationLine[] lines)
    {
        if (lines[0].Face is { } face)
        {
            lines[0] = lines[0] with
            {
                Face = face with
                {
                    Gaze = ContestDecisionGaze
                }
            };
        }
    }
}
