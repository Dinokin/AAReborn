using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const double GustMinimumOpeningSeconds = 1;
    private const double GustMaximumOpeningSeconds = 3;
    private const int GustOpeningClip = 14;
    private const int GustQuestionRow = 406;
    private const int GustChoiceSprite = 0;
    private double _gustStageElapsed;
    private bool _gustAdvanceRequested;
    private AudioStreamPlayer? _gustEffect;
    private Control? _gustChoices;

    internal bool GustReaction
    {
        get; private set;
    }
    internal event Action<int>? GustReactionRequested;

    internal void SetModuleGust(bool enabled)
    {
        if (_phase is Phase.GustOpening or Phase.GustQuestion or Phase.GustChoice or Phase.GustReply)
            return;

        _session.SetModuleGust(enabled);
    }

    private void StartGust()
    {
        _gustStageElapsed = 0;
        _gustAdvanceRequested = false;
        string? prefix = CampusLowTalk.VoiceCode(_details.Roster[_session.Partner].Personality);
        var opening = new CampusConversationLine("", prefix is null ? "" : prefix + "_k0_110_00_00.wav", GustOpeningClip)
        {
            CameraMode = 6
        };
        BeginLines(Phase.GustOpening, [opening]);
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
        if (_session.AdvancePendingGust(delta, _phase == Phase.IncomingQuestion, _phase == Phase.Reply, _remaining <= 0 && !_voice.Playing))
        {
            StartGust();

            return true;
        }

        if (_phase is not (Phase.GustOpening or Phase.GustQuestion or Phase.GustChoice or Phase.GustReply))
        {
            return false;
        }

        switch (_phase)
        {
            case Phase.GustOpening:
                if (!_voice.Playing)
                {
                    _gustStageElapsed += delta;
                    if (_gustStageElapsed >= GustMaximumOpeningSeconds || _gustStageElapsed >= GustMinimumOpeningSeconds && _gustAdvanceRequested)
                    {
                        AdvanceGustLine();
                    }
                }
                break;
            case Phase.GustChoice:
                _gustStageElapsed += delta;
                if (_gustStageElapsed >= CampusConversationSession.IncomingTimeout)
                {
                    ResolveGustChoice(_session.DefaultGustResponse());
                }
                break;
            case Phase.GustQuestion:
            case Phase.GustReply:
                _remaining -= delta;
                if (_remaining <= 0)
                {
                    AdvanceLine();
                }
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
                if (_voice.Playing || _gustStageElapsed < GustMinimumOpeningSeconds)
                {
                    return;
                }

                _gustEffect?.Stop();
                _gustEffect?.QueueFree();
                _gustEffect = null;
                BeginLines(Phase.GustQuestion, _dialogue.Interruption(_session.Partner, GustQuestionRow));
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
        _voice.Stop();
        _phase = Phase.GustChoice;
        _gustStageElapsed = 0;
        _gustChoices = new Control
        {
            Name = "GustChoices",
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_gustChoices);
        AddGustChoice("Yes", CampusResponse.Accepted, InterruptionFirstChoiceGroup, InterruptionFirstChoiceBounds);
        AddGustChoice("No", CampusResponse.Refused, InterruptionSecondChoiceGroup, InterruptionSecondChoiceBounds);
        if (_session.CanPardon)
        {
            AddGustChoice("Pardon", CampusResponse.Pardon, InterruptionThirdChoiceGroup, InterruptionThirdChoiceBounds);
        }
    }

    private void AddGustChoice(string name, CampusResponse choice, int group, Rect2 bounds)
    {
        AddDialogueChoice(
            _gustChoices!,
            name,
            group,
            GustChoiceSprite,
            bounds).Pressed += () => ResolveGustChoice(choice);
    }

    private void ResolveGustChoice(CampusResponse response)
    {
        if (_phase != Phase.GustChoice)
        {
            return;
        }

        _gustChoices!.Hide();
        var answer = _session.ResolveGust(response, RoomId);
        GustReaction = answer.WantsReaction;
        if (GustReaction)
        {
            GustReactionRequested?.Invoke(_session.Partner);
        }

        var reply = _dialogue.GustReply(_session.Partner, (int)answer.Response);
        BeginLines(Phase.GustReply, reply);
    }
}
