using AAReborn.AssetLoading;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;
using Godot;
using Phase = AAReborn.Gameplay.Actions.Conversations.CampusDialoguePhase;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const double GustMinimumOpeningSeconds = 1;
    private const double GustMaximumOpeningSeconds = 3;
    private bool _gustAdvanceRequested;
    private Control? _gustChoices;
    private AudioStreamPlayer? _gustEffect;
    private double _gustStageElapsed;

    internal bool GustReaction => _session.GustReaction;

    internal event Action<int>? GustReactionRequested;

    private void StartGust()
    {
        _gustStageElapsed = 0;
        _gustAdvanceRequested = false;
        BeginLines(Phase.GustOpening, _dialogue.GustOpening(_session.Partner));
    }

    private void PlayGustEffect()
    {
        if (Assets.Instance.Sound("dse_00_13.wav") is { } sound)
        {
            _gustEffect = new AudioStreamPlayer
            {
                Stream = sound,
                VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects")
            };

            AddChild(_gustEffect);
            _gustEffect.Play();
        }
    }

    private bool AdvanceGust(double delta)
    {
        if (_phase == Phase.IncomingQuestion && _session.AdvancePendingGust(delta, _remaining <= 0 && !_voice.Playing))
        {
            StartGust();

            return true;
        }

        if (_phase is not (Phase.GustOpening or Phase.GustQuestion or Phase.GustChoice or Phase.GustReply))
            return false;

        switch (_phase)
        {
            case Phase.GustOpening:
                if (!_voice.Playing)
                {
                    _gustStageElapsed += delta;

                    if (_gustStageElapsed >= GustMaximumOpeningSeconds || (_gustStageElapsed >= GustMinimumOpeningSeconds && _gustAdvanceRequested))
                        AdvanceGustLine();
                }

                break;
            case Phase.GustChoice:
                if (_session.TickGustChoice(delta) is { } response)
                    ResolveGustChoice(response);

                break;
            case Phase.GustQuestion:
            case Phase.GustReply:
                _remaining -= delta;

                if (_remaining <= 0)
                    AdvanceLine();

                break;
            default:
                throw new InvalidOperationException();
        }

        return true;
    }

    private void AdvanceGustLine()
    {
        switch (_phase)
        {
            case Phase.GustOpening:
                _gustAdvanceRequested = true;

                if (LineVoiceActive || _gustStageElapsed < GustMinimumOpeningSeconds)
                    return;

                _gustEffect?.Stop();
                _gustEffect?.QueueFree();
                _gustEffect = null;
                BeginLines(Phase.GustQuestion, _dialogue.GustQuestion(_session.Partner));

                break;
            case Phase.GustQuestion:
                OpenGustChoices();

                break;
            case Phase.GustReply:
                if (_session.TryCompleteTerminal())
                    Closed?.Invoke();

                break;
            case Phase.GustChoice:
                break;
            default:
                throw new InvalidOperationException();
        }
    }

    private void OpenGustChoices()
    {
        StopLineVoice();
        _phase = Phase.GustChoice;
        _session.BeginGustChoice();

        _gustChoices = new Control
        {
            Name = "GustChoices",
            MouseFilter = MouseFilterEnum.Ignore
        };

        AddChild(_gustChoices);
        UiLayout.CenterFrame(_gustChoices);
        AddGustChoice(DialogueAnswer.Yes, CampusResponse.Accepted);
        AddGustChoice(DialogueAnswer.No, CampusResponse.Refused);

        if (_session.CanPardon)
            AddGustChoice(DialogueAnswer.Pardon, CampusResponse.Pardon);
    }

    private void AddGustChoice(DialogueAnswer answer, CampusResponse choice)
    {
        CampusChoices.Answer(_gustChoices!, answer).Pressed += () => ResolveGustChoice(choice);
    }

    private void ResolveGustChoice(CampusResponse response)
    {
        if (_phase != Phase.GustChoice)
            return;

        _gustChoices!.Hide();
        _session.ResolveGust(response, RoomId);

        if (GustReaction)
            GustReactionRequested?.Invoke(_session.Partner);

        CampusConversationLine[] reply = _dialogue.GustReply(_session.Partner, (int)response);
        BeginLines(Phase.GustReply, reply);
    }
}