using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int GustChance = 10;
    private const int GustDrawRange = 100;
    private const int GustDelayChoices = 1001;
    private const int GustMinimumDelayMilliseconds = 1000;
    private const double GustMillisecondsPerSecond = 1000;
    private const double GustMinimumOpeningSeconds = 1;
    private const double GustMaximumOpeningSeconds = 3;
    private const int GustOpeningClip = 14;
    private const int GustQuestionRow = 406;
    private const int GustChoiceSprite = 0;
    private double? _gustDelay;
    private double _gustElapsed;
    private double _gustStageElapsed;
    private bool _gustAdvanceRequested;
    private bool? _moduleGust;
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

        _moduleGust = enabled;
        _gustDelay = enabled ? 0d : null;
        _gustElapsed = 0;
    }

    private bool TryArmGust(Func<int> draw)
    {
        int roll = draw() % GustDrawRange;
        if (_moduleGust is { } forced)
            return forced;

        var member = _details.Roster[_partner];
        int outfitSlot = _social.SchoolDay?.Outfit(_partner) ?? (int)WardrobeSlot.Uniform;
        if (roll >= GustChance || _actionId is < (int)CampusAction.Encourage or > (int)CampusAction.GoToKaraoke || !IsOutdoorWindRoom || member.Gender == 0 || _social.GustOccurred(_partner) || !CharacterAppearanceState.HasSkirt(member, outfitSlot))
        {
            return false;
        }

        _gustDelay = (GustMinimumDelayMilliseconds + draw() % GustDelayChoices) / GustMillisecondsPerSecond;
        _gustElapsed = 0;

        return true;
    }

    private bool TryStartGust()
    {
        if (_gustDelay is not { } delay || _gustElapsed < delay || _voice.Playing)
        {
            return false;
        }

        _gustDelay = null;
        _moduleGust = null;
        _gustStageElapsed = 0;
        _gustAdvanceRequested = false;
        _actionId = (int)CampusAction.GustOfWind;
        _social.MarkGustOccurred(_partner);
        string? prefix = CampusLowTalk.VoiceCode(_details.Roster[_partner].Personality);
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

        return true;
    }

    private bool AdvanceGust(double delta)
    {
        if (_gustDelay.HasValue && (_phase == Phase.IncomingQuestion || _moduleGust == true && _phase == Phase.Reply))
        {
            _gustElapsed += delta;
            if (_remaining <= 0 && TryStartGust())
            {
                return true;
            }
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
                if (_gustStageElapsed >= IncomingTimeout)
                {
                    int choice = _social.HasTrait(_details.PlayerSeat, DeafInterruptionTrait) ? 2 : 1;
                    ResolveGustChoice(choice);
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
                BeginLines(Phase.GustQuestion, _dialogue.Interruption(_partner, GustQuestionRow));
                break;
            case Phase.GustQuestion:
                OpenGustChoices();
                break;
            case Phase.GustReply:
                if (_manualTerminalCompleted)
                {
                    return;
                }

                _manualTerminalCompleted = true;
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
        AddGustChoice("Yes", 0, InterruptionFirstChoiceGroup, InterruptionFirstChoiceBounds);
        AddGustChoice("No", 1, InterruptionSecondChoiceGroup, InterruptionSecondChoiceBounds);
        if (_social.HasTrait(_details.PlayerSeat, DeafInterruptionTrait))
        {
            AddGustChoice("Pardon", 2, InterruptionThirdChoiceGroup, InterruptionThirdChoiceBounds);
        }
    }

    private void AddGustChoice(string name, int choice, int group, Rect2 bounds)
    {
        AddDialogueChoice(
            _gustChoices!,
            name,
            group,
            GustChoiceSprite,
            bounds).Pressed += () => ResolveGustChoice(choice);
    }

    private void ResolveGustChoice(int choice)
    {
        if (_phase != Phase.GustChoice)
        {
            return;
        }

        int response = choice switch
        {
            0 => (int)CampusResponse.Accepted,
            1 => (int)CampusResponse.Refused,
            2 => (int)CampusResponse.Pardon,
            _ => throw new ArgumentOutOfRangeException(nameof(choice))
        };
        _gustChoices!.Hide();
        _outcome = _social.ResolveConflict(
            (int)CampusAction.GustOfWind,
            _partner,
            _details.PlayerSeat,
            conversationRoom: RoomId,
            cycleDay: _details.CycleDay,
            playerResponse: response);
        GustReaction = response == (int)CampusResponse.Accepted && _social.RelationshipLevel(_partner, _details.PlayerSeat, 0) == 2 && _social.RelationshipLevel(_partner, _details.PlayerSeat, 1) == 2;
        if (GustReaction)
        {
            GustReactionRequested?.Invoke(_partner);
        }

        var reply = _dialogue.GustReply(_partner, response);
        BeginLines(Phase.GustReply, reply);
    }
}
