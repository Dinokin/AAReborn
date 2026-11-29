using Godot;
using AAReborn.AssetLoading;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const int SkipClassLineRow = 52;
    private const int SkipClassEncounterLineRow = 53;
    private const double SkipClassResultHoldSeconds = 2;
    private const double SkipClassCaptionSecondsPerCharacter = 0.045;
    private const double SkipClassMinimumCaptionSeconds = 0.8;
    private const double SkipClassMaximumCaptionSeconds = 4;

    private enum SkipClassPhase
    {
        Opening = 0,
        Speech = 1,
        Result = 2,
    }

    private sealed class SkipClassActivity(CampusSocialOutcome outcome)
    {
        internal readonly CampusSocialOutcome Outcome = outcome;
        internal SkipClassPhase Phase;
        internal double Remaining;
        internal CampusVoicePlayback? Voice;
    }

    private SkipClassActivity? _skipClassActivity;
    private CampusEncounterRequest? _skipClassEncounter;

    private void BeginSkipClassActivity(CampusSocialOutcome outcome)
    {
        _skipClassActivity = new(outcome);
        BeginActivityPresentation();
        if (Assets.Instance.Sound("dse_00_04.wav") is { } bell)
        {
            var player = new AudioStreamPlayer
            {
                Name = "SkipClassBell",
                Stream = bell,
                VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects"),
            };
            _activityPresentation!.AddChild(player);
            player.Play();
        }
    }

    private bool ProcessSkipClassActivity(double delta)
    {
        if (_skipClassActivity is not { } activity)
        {
            return false;
        }

        var outcome = activity.Outcome;
        switch (activity.Phase)
        {
            case SkipClassPhase.Opening:
                int speaker = outcome.InitiatorSeat == _details.PlayerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
                int personality = _details.Roster[speaker].Personality;
                int speechRow = outcome.Action == (int)CampusAction.SkipClassWithEncounter ? SkipClassEncounterLineRow : SkipClassLineRow;
                var line = CampusConversationLines.GroupLine(
                    _details,
                    personality,
                    speechRow,
                    null);
                if (line is { } authored)
                {
                    double captionSeconds = authored.Caption.Length * SkipClassCaptionSecondsPerCharacter;
                    activity.Remaining = Math.Clamp(captionSeconds, SkipClassMinimumCaptionSeconds, SkipClassMaximumCaptionSeconds);
                    activity.Voice = PreparePlayerGroupLine(speaker, authored.Caption, authored.Voice(personality));
                    StartVoice();
                }
                activity.Phase = SkipClassPhase.Speech;
                break;
            case SkipClassPhase.Speech:
                if (!StartVoice())
                    break;

                activity.Remaining -= delta;
                if (activity.Remaining <= 0)
                {
                    GameSession.Instance.Social.RecordSkipClass(outcome.InitiatorSeat, outcome.RecipientSeat, Period);
                    activity.Remaining = SkipClassResultHoldSeconds;
                    activity.Phase = SkipClassPhase.Result;
                }
                break;
            case SkipClassPhase.Result:
                activity.Remaining -= delta;
                if (activity.Remaining <= 0)
                {
                    _skipClassActivity = null;
                    ClearPlayerGroupLine();
                    RevealActivity(
                        () => CompleteSkipClassActivity(outcome));
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(activity.Phase));
        }

        return true;

        bool StartVoice()
        {
            if (activity.Voice is not { } voice)
                return true;

            if (voice.Remaining(_autonomy?.Clock ?? 0) is not { } duration)
                return false;

            activity.Voice = null;
            activity.Remaining = Math.Max(activity.Remaining, duration);

            return true;
        }
    }

    private void CompleteSkipClassActivity(CampusSocialOutcome outcome)
    {
        _playerActivity = false;
        var continuation = _autonomy!.CompleteSkipClass(outcome, _currentRoom, _periodClock);
        if (continuation.ImmediateEncounter is { } encounter)
        {
            RequestEncounters([encounter]);

            return;
        }

        _skipClassEncounter = continuation.DeferredEncounter ?? _skipClassEncounter;
        BeginPeriodTransition(false);
    }

    private CampusPeriod NextRequestedPeriod()
    {
        return _periodClock.NextPeriod(_details, _world.SchoolDay.IsAbsentFromOuting(_details.PlayerSeat));
    }
}
