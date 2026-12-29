using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters.HighDetail;
using Godot;
using Phase = AAReborn.Gameplay.Actions.Conversations.CampusDialoguePhase;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int NoInterruptionClip = -1;
    private const float InterruptionModelOffset = 3.5f;
    private const float InterruptionModelYawDegrees = 30;
    private const int ContestDecisionGaze = 17;

    private readonly Queue<CampusInterruptionReply> _interruptionReplies = [];
    private Control? _interruptionChoices;
    private CharacterPreview? _interruptionPreview;
    private int _interruptionSpeaker;

    internal int? ResolvedInterruptionPartner => _session.ResolvedInterruptionPartner;

    internal void ConfigureInterruption(int otherParticipantSeat, CampusEncounterRequest? encounter = null)
    {
        _session.ConfigureObservedInterruption(otherParticipantSeat, encounter);
    }

    private void AddInterruptionPreview()
    {
        _interruptionPreview = new CharacterPreview(_preview)
        {
            Name = "InterruptionCloseup",
            LightingProfile = _preview.LightingProfile,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Size = _preview.Size
        };

        AddChild(_interruptionPreview);
        _interruptionPreview.SetAnchorsAndOffsetsPreset(LayoutPreset.HcenterWide, LayoutPresetMode.KeepHeight);
    }

    private bool StartInterruption()
    {
        if (_session.InterruptedPartner is not { } otherParticipantSeat)
            return false;

        _categories.Hide();
        _actions.Hide();
        DisplayParticipant(_preview, _session.Partner, NoInterruptionClip);
        DisplayParticipant(_interruptionPreview!, otherParticipantSeat, NoInterruptionClip);
        // 0x449810 spaces the two models at +/-3.5 units and 0x45BF50 turns them inward by 30 degrees.
        float leftModelOffset = -InterruptionModelOffset;
        _preview.PlaceConversationModel(leftModelOffset, InterruptionModelYawDegrees);
        float rightModelYaw = -InterruptionModelYawDegrees;
        _interruptionPreview!.PlaceConversationModel(InterruptionModelOffset, rightModelYaw);
        _phase = Phase.InterruptionChoice;

        _session.BeginObservedInterruption();

        _interruptionChoices = new Control
        {
            Name = "InterruptionChoices",
            MouseFilter = MouseFilterEnum.Ignore
        };

        AddChild(_interruptionChoices);
        UiLayout.CenterFrame(_interruptionChoices);
        // Native menu mode 4 uses the Contest and Whatdo buttons from TriSelect.lst.
        CampusChoices.Answer(_interruptionChoices, DialogueAnswer.Argue).Pressed += () => _session.QueueInterruption(true);
        CampusChoices.Answer(_interruptionChoices, DialogueAnswer.WhatDoing).Pressed += () => _session.QueueInterruption(false);

        if (_session.CanJoinInterruptedEncounter())
            CampusChoices.Answer(_interruptionChoices, DialogueAnswer.Join).Pressed += _session.QueueJoinEncounter;

        return true;
    }

    private bool TickInterruption(double delta)
    {
        if (_phase != Phase.InterruptionChoice)
            return false;

        if (_session.TickInterruption(delta) is { } response)
        {
            if (_session.InterruptedEncounter is not null)
                BeginPlayerEncounterResponse((int)response);
            else
                ResolveInterruption(response);
        }

        return true;
    }

    private void ResolveInterruption(CampusAction response)
    {
        _interruptionChoices!.Hide();
        CueRequested?.Invoke(CampusCue.Confirm);

        foreach (CampusInterruptionReply reply in _session.ResolveConversationInterruption(response))
            _interruptionReplies.Enqueue(reply);

        AdvanceInterruption();
    }

    private void BeginPlayerEncounterResponse(int responseActionId)
    {
        _interruptionChoices!.Hide();
        CueRequested?.Invoke(CampusCue.Confirm);
        CampusEncounterInterruption task = _session.PreparePlayerEncounterInterruption(responseActionId);

        ConfigureEncounterInterruption(task, _session.InterruptedEncounter!, interruptionResult =>
        {
            EncounterResult = interruptionResult;
            Closed?.Invoke();
        });

        AdvanceEncounterInterruption();
    }

    private void AdvanceInterruption()
    {
        while (_interruptionReplies.TryDequeue(out CampusInterruptionReply reply))
        {
            _session.AdvanceInterruptionTalk();
            CampusConversationLine[] lines = _dialogue.Interruption(reply.SpeakerSeat, reply.DialogueRow);

            if (lines.Length == 0)
                continue;

            if (reply.WinnerSeat is { } winner)
                ApplyContestDecisionPresentation(reply.SpeakerSeat, winner, _session.Partner, lines);

            _interruptionSpeaker = reply.SpeakerSeat;
            BeginLines(Phase.InterruptionReply, lines);

            return;
        }

        Closed?.Invoke();
    }

    private void ApplyContestDecisionPresentation(int decider, int winner, int approached, CampusConversationLine[] lines)
    {
        // 44D210 changes only the first decision record. Its approached-winner
        // branch applies the turn; the intervenor-winner branch never multiplies its matrix.
        if (winner == _session.Partner)
        {
            if (winner == approached)
            {
                CharacterPreview preview = decider == _session.Partner ? _preview : _interruptionPreview!;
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
            lines[0] = lines[0] with
            {
                Face = face with
                {
                    Gaze = ContestDecisionGaze
                }
            };
    }
}