using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int ThreeCharacterJoinAction = (int)CampusAction.JoinThreeCharacterEncounter;
    private const int NativeThreeCharacterControllerAction = (int)CampusAction.ThreeCharacterEncounter;
    private const int ThreeCharacterBackdropLayer = 1;

    private enum ThreeCharacterEncounterStep
    {
        Opening = 0,
        Reply = 1,
        Begin = 2,
        Outro = 3,
    }
    private string _encounterPhaseCaption = "";

    private void AdvanceThreeCharacterEncounter(int step, Action<int, int> say, Action complete)
    {
        const int npcJoinOpeningRow = 371;
        const int npcJoinReplyRow = 372;
        const int playerJoinReplyRow = 373;
        const int playerJoinOtherRow = 374;
        const int additionalOutroRow = 451;
        const int partnerOutroRow = 498;
        var task = _encounterInterruption!;
        bool playerJoins = task.ObserverSeat == _details.PlayerSeat;
        int additional = playerJoins ? task.OtherSeat : task.ObserverSeat;
        switch ((ThreeCharacterEncounterStep)step)
        {
            case ThreeCharacterEncounterStep.Opening:
                int firstSpeaker = playerJoins ? task.TargetSeat : task.ObserverSeat;
                int firstRow = playerJoins ? playerJoinReplyRow : npcJoinOpeningRow;
                say(firstSpeaker, firstRow);
                break;
            case ThreeCharacterEncounterStep.Reply:
                int secondSpeaker = playerJoins ? task.OtherSeat : task.TargetSeat;
                int secondRow = playerJoins ? playerJoinOtherRow : npcJoinReplyRow;
                say(secondSpeaker, secondRow);
                break;
            case ThreeCharacterEncounterStep.Begin:
                BeginThreeCharacterEncounter(
                    additional,
                    say,
                    additionalOutroRow);
                break;
            case ThreeCharacterEncounterStep.Outro:
                say(task.TargetSeat, partnerOutroRow);
                break;
            default:
                complete();
                break;
        }
    }

    private void BeginThreeCharacterEncounter(
        int additional,
        Action<int, int> say,
        int additionalOutroRow)
    {
        int initiatorSeat = _details.PlayerSeat;
        int recipientSeat = _encounterInterruption!.TargetSeat;
        var encounter = new CampusThreeCharacterEncounter(
            initiatorSeat,
            recipientSeat,
            additional,
            RoomId);
        ThreeCharacterEncounterStarted?.Invoke(encounter);
        _social.CompleteThreeCharacterEncounter(encounter);
        _session.Action = NativeThreeCharacterControllerAction;
        var backdrop = new ColorRect
        {
            Name = "ThreeCharacterBackdrop",
            Color = Colors.Black,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MoveChild(backdrop, ThreeCharacterBackdropLayer);
        _preview.Hide();
        _interruptionPreview?.Hide();
        say(additional, additionalOutroRow);
    }

    private void SayEncounterInterruptionPhase(int speakerSeat, int scriptRow, int? contestWinner = null, bool contestChallenge = false)
    {
        if (speakerSeat == _details.PlayerSeat)
        {
            AdvanceEncounterInterruption();

            return;
        }

        int personality = _details.Roster[speakerSeat].Personality;
        var script = ReadEncounterPhaseScript(personality, scriptRow);
        if (script.Lines.Length == 0)
        {
            AdvanceEncounterInterruption();

            return;
        }

        if (contestWinner is { } winner)
        {
            ApplyContestDecisionPresentation(
                speakerSeat,
                winner,
                _encounterInterruption!.TargetSeat,
                script.Lines);
        }
        if (contestChallenge)
            SetContestGaze(script.Lines);

        var captions = script.Captions.TakeWhile(
            caption => caption is not ("" or "-1"));
        _encounterPhaseCaption = string.Join('\n', captions);
        _encounterInterruptionSpeaker = speakerSeat;
        _phase = Phase.EncounterInterruptionReply;
        _lineIndex = 0;
        _lines = script.Lines;
        _categories.Hide();
        _actions.Hide();
        DisplayEncounterInterruptionLine();
    }

    private void DisplayEncounterInterruptionLine()
    {
        DisplayLine(_lineIndex);
        _caption.Text = _encounterPhaseCaption;
        int speakerSeat = _encounterInterruptionSpeaker;
        var member = _details.Roster[speakerSeat];
        if (CharacterVoice.LoadClip(Assets.Instance, _lines[_lineIndex].Voice(member.Personality)) is not { } voice)
            return;

        _remaining = 0;
        PlayConversationVoice(voice, member, member.Personality);
        var preview = speakerSeat == _session.InterruptedPartner ? _interruptionPreview! : _preview;
        preview.SetConversationVoice(_voice);
    }

    private void TickEncounterInterruptionVoices(double delta)
    {
        if (_encounterInterruptionComplete || _voice.Playing)
        {
            return;
        }

        _remaining -= delta;
        if (_remaining > 0)
            return;

        if (_lineIndex + 1 < _lines.Length)
        {
            _lineIndex++;
            DisplayEncounterInterruptionLine();
        }
        else
        {
            AdvanceEncounterInterruptionMessage();
        }
    }

    private void AdvanceEncounterInterruptionMessage()
    {
        if (_waitingForManualContestDecision && _remaining > 0)
            return;

        _voice.Stop();
        AdvanceEncounterInterruption();
    }
}
