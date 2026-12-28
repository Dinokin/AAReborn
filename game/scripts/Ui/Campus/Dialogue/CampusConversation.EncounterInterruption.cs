using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Conversations;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters;
using Godot;
using Phase = AAReborn.Gameplay.Actions.Conversations.CampusDialoguePhase;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int FirstEncounterChoice = 0;
    private const int SecondEncounterChoice = 1;
    private bool? _choosingFight;
    private Action<CampusEncounterInterruptionResult>? _encounterInterruptionFinished;
    private int _encounterInterruptionSpeaker;

    internal CampusEncounterInterruptionResult? EncounterResult { get; private set; }

    internal CampusEncounterRequest? InterruptedEncounter => _session.InterruptedEncounter;
    internal event Action<CampusThreeCharacterEncounter>? ThreeCharacterEncounterStarted;

    internal CharacterModel.PreparedEncounterModels? TakeRestartPartner(CampusEncounterInterruptionResult result)
    {
        int seat = result.WinnerSeat == _details.PlayerSeat ? result.Interruption.OtherSeat : result.WinnerSeat!.Value;

        return (seat == _session.Partner ? _preview : _interruptionPreview!).TakePartnerModels();
    }

    internal void ConfigureEncounterInterruption(CampusEncounterInterruption interruption, CampusEncounterRequest request, Action<CampusEncounterInterruptionResult> finished)
    {
        _encounterInterruptionFinished = finished;
        _session.ConfigureEncounterInterruption(interruption, request);
    }

    private bool StartEncounterInterruption()
    {
        if (_session.EncounterInterruption is null)
            return false;

        _categories.Hide();
        _actions.Hide();
        bool preservePartnerLiquid = _session.Action == (int)CampusAction.ContestEncounter && _session.Partner != _session.EncounterInterruption.ObserverSeat;
        DisplayParticipant(_preview, _session.Partner, NoInterruptionClip, preservePartnerLiquid);
        bool preserveOtherLiquid = _session.Action == (int)CampusAction.ContestEncounter && _session.InterruptedPartner != _session.EncounterInterruption.ObserverSeat;
        DisplayParticipant(_interruptionPreview!, _session.InterruptedPartner!.Value, NoInterruptionClip, preserveOtherLiquid);
        float leftModelOffset = -InterruptionModelOffset;
        // 44C860 leaves both NPCs facing forward when the PC is approached.
        float leftModelYaw = _session.Action == (int)CampusAction.ContestConversation && _session.EncounterInterruption.TargetSeat == _details.PlayerSeat ? 0 : InterruptionModelYawDegrees;
        _preview.PlaceConversationModel(leftModelOffset, leftModelYaw);
        float rightModelYaw = -leftModelYaw;
        _interruptionPreview!.PlaceConversationModel(InterruptionModelOffset, rightModelYaw);

        _session.StartInterruptionDialogue();
        AdvanceEncounterInterruption();

        return true;
    }

    private bool TickEncounterInterruption(double delta)
    {
        if (_session.EncounterInterruption is null)
            return false;

        if (_choosingFight is { } fight)
        {
            if (_session.TickContestChoice(delta) is { } selection)
            {
                _choosingFight = null;
                _interruptionChoices?.Hide();

                if (!selection.TimedOut)
                    CueRequested?.Invoke(CampusCue.Confirm);

                AnswerContest(fight, selection.Choice);
            }
        }
        else
        {
            TickEncounterInterruptionVoices(delta);
        }

        return true;
    }

    private void AdvanceEncounterInterruption()
    {
        if (_session.InterruptionComplete || _session.EncounterInterruption is null)
            return;

        CampusInterruptionCue cue = _session.AdvanceInterruption(_dialogue, ThreeCharacterEncounterStarted);

        switch (cue.Kind)
        {
            case CampusInterruptionCueKind.Speech:
                SayEncounterInterruptionPhase(cue.Speaker, cue.Row, cue.Winner);

                break;
            case CampusInterruptionCueKind.Challenge:
                if (cue.Speaker != _session.ManualIntervention!.Observer)
                    PlayObserverChallenge(_session.ManualIntervention.Observer, cue.Row);

                SayEncounterInterruptionPhase(cue.Speaker, cue.Row, contestChallenge: true);

                break;
            case CampusInterruptionCueKind.Reaction:
                ShowContestReaction(cue);

                break;
            case CampusInterruptionCueKind.FightChoice:
            case CampusInterruptionCueKind.PartnerChoice:
                Choice(cue.Kind == CampusInterruptionCueKind.FightChoice);

                break;
            case CampusInterruptionCueKind.Wait:
                _lineIndex = 0;
                _lines = [];
                _remaining = _session.DecisionDelay;

                break;
            case CampusInterruptionCueKind.ThreeCharacterEncounter:
                ShowThreeCharacterBackdrop();
                SayEncounterInterruptionPhase(cue.Speaker, cue.Row);

                break;
            case CampusInterruptionCueKind.FinishManualContest:
                StopLineVoice();

                if (_session.CompleteManualContest())
                    Closed?.Invoke();

                break;
            case CampusInterruptionCueKind.Complete:
                CampusEncounterInterruptionResult result = _session.InterruptionResult();
                StopLineVoice();
                _encounterInterruptionFinished?.Invoke(result);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(cue));
        }
    }

    private void AnswerContest(bool fight, int answer)
    {
        _session.AnswerContest(fight, answer);
        AdvanceEncounterInterruption();
    }

    private void Choice(bool fight)
    {
        StopLineVoice(true);
        _phase = Phase.EncounterInterruptionChoice;
        _session.BeginContestChoice(fight);
        _caption.Text = "";
        _choosingFight = fight;
        bool deaf = _session.CanPardon;
        _interruptionChoices?.QueueFree();

        _interruptionChoices = new Control
        {
            Name = "EncounterChoices",
            MouseFilter = MouseFilterEnum.Ignore
        };

        AddChild(_interruptionChoices);
        UiLayout.CenterFrame(_interruptionChoices);
        Add(fight ? DialogueAnswer.Fight : DialogueAnswer.FirstPartner, FirstEncounterChoice);
        Add(fight ? DialogueAnswer.Avoid : DialogueAnswer.SecondPartner, SecondEncounterChoice);

        if (!fight || deaf)
            Add(deaf ? DialogueAnswer.Pardon : DialogueAnswer.Neither, _session.ThirdContestChoice(fight));

        void Add(DialogueAnswer option, int answer)
        {
            Button button = CampusChoices.Answer(_interruptionChoices, option);

            if (!fight && option is DialogueAnswer.FirstPartner or DialogueAnswer.SecondPartner)
            {
                int seat = option == DialogueAnswer.FirstPartner ? _session.Partner : _session.InterruptedPartner!.Value;
                button.AccessibilityName = _details.Roster[seat].Given;
            }

            button.Pressed += HandlePress;

            void HandlePress()
            {
                if (_choosingFight is null)
                    return;

                if (!_session.SubmitContestChoice(answer))
                    return;

                _choosingFight = null;
                _interruptionChoices.Hide();
                CueRequested?.Invoke(CampusCue.Confirm);
                AnswerContest(fight, answer);
            }
        }
    }
}