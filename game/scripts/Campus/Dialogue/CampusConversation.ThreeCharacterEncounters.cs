using Godot;

internal sealed partial class CampusConversation
{
    private const int ThreeCharacterJoinAction = (int)CampusAction.JoinThreeCharacterEncounter;
    private const int NativeThreeCharacterControllerAction = (int)CampusAction.ThreeCharacterEncounter;
    private const int ThreeCharacterBackdropLayer = 1;
    private const float EncounterVoiceVolumePercent = 100;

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
        _actionId = NativeThreeCharacterControllerAction;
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

    private void SayEncounterInterruptionPhase(int speakerSeat, int scriptRow, int? contestWinner = null)
    {
        if (speakerSeat == _details.PlayerSeat)
        {
            AdvanceEncounterInterruption();

            return;
        }

        int personality = EncounterDialoguePersonality(speakerSeat);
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
        int personality = EncounterDialoguePersonality(speakerSeat);
        string file = _lines[_lineIndex].File;
        string? code = CampusLowTalk.VoiceCode(personality);
        if (code is null || Assets.Instance.VoiceMember(code, personality, file) is not { } voice)
        {
            return;
        }

        var member = _details.Roster[speakerSeat];
        var card = member.NativeCard!;
        int previewLength = RosterCard.PreviewLength(card);
        var voiceData = card.AsSpan(previewLength);
        float pitch = CharacterVoice.PitchScale(voiceData);
        var settings = GameSettings.Instance;
        if ((uint)personality >= GameSettings.Personalities.Length)
        {
            return;
        }

        string personalityKey = GameSettings.Personalities[personality].ToLowerInvariant();
        string volumeKey = personalityKey + "_volume";
        float gain = settings.GetValue("sound", volumeKey).AsSingle() / EncounterVoiceVolumePercent;
        float volume = settings.ChannelVolumeDb("voice", gain);
        var voiceOwner = _voice;
        string enabledKey = personalityKey + "_enabled";
        voiceOwner.VolumeDb = settings.GetValue("sound", enabledKey).AsBool() ? volume : EncounterPhaseMutedVolumeDb;
        _voice.Stream = voice;
        _voice.PitchScale = pitch;
        _voice.Play();
        var preview = speakerSeat == _interruptedPartner ? _interruptionPreview! : _preview;
        preview.SetConversationVoice(_voice);
    }

    private void TickEncounterInterruptionVoices()
    {
        if (_encounterInterruptionComplete || _voice.Playing)
        {
            return;
        }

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
        _voice.Stop();
        AdvanceEncounterInterruption();
    }
}
