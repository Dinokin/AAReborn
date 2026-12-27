using AAReborn.AssetLoading;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const double SkipClassResultHoldSeconds = 2;
    private const double SkipClassCaptionSecondsPerCharacter = 0.045;
    private const double SkipClassMinimumCaptionSeconds = 0.8;
    private const double SkipClassMaximumCaptionSeconds = 4;

    private SkipClassActivity? _skipClassActivity;

    private void BeginSkipClassActivity(CampusSocialOutcome outcome)
    {
        _skipClassActivity = new SkipClassActivity(outcome);
        BeginActivityPresentation();

        if (Assets.Instance.Sound("dse_00_04.wav") is { } bell)
        {
            var player = new AudioStreamPlayer
            {
                Name = "SkipClassBell",
                Stream = bell,
                VolumeDb = GameSettings.Instance.ChannelVolumeDb("effects")
            };

            _activityPresentation!.AddChild(player);
            player.Play();
        }
    }

    private bool ProcessSkipClassActivity(double delta)
    {
        if (_skipClassActivity is not { } activity)
            return false;

        CampusSocialOutcome outcome = activity.Outcome;

        switch (activity.Phase)
        {
            case SkipClassPhase.Opening:
                if (CampusConversationLines.SkipClassLine(_details, outcome) is { } speech)
                {
                    double captionSeconds = speech.Line.Caption.Length * SkipClassCaptionSecondsPerCharacter;
                    activity.Remaining = Math.Clamp(captionSeconds, SkipClassMinimumCaptionSeconds, SkipClassMaximumCaptionSeconds);
                    activity.Voice = PreparePlayerGroupLine(speech.Speaker, speech.Line.Caption, speech.Line.Voice(speech.Personality));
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
                    _simulation.RecordSkipClass(outcome);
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
                    RevealActivity(() => CompleteSkipClassActivity(outcome));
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
        _simulation.ReleasePlayer();

        if (_simulation.CompleteSkipClass(outcome, _currentRoom) is { } encounter)
        {
            RequestEncounters([encounter]);

            return;
        }

        BeginPeriodTransition();
    }

    private enum SkipClassPhase
    {
        Opening = 0,
        Speech = 1,
        Result = 2
    }

    private sealed class SkipClassActivity(CampusSocialOutcome outcome)
    {
        internal readonly CampusSocialOutcome Outcome = outcome;
        internal SkipClassPhase Phase;
        internal double Remaining;
        internal CampusVoicePlayback? Voice;
    }
}