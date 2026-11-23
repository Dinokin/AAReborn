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
    }

    private CampusSocialOutcome? _skipClassOutcome;
    private SkipClassActivity? _skipClassActivity;
    private CampusPeriod? _skipClassNextPeriod;
    private CampusEncounterRequest? _skipClassEncounter;
    private Vector3? _skipClassPlayerPosition;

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
                    var voice = authored.LoadVoice(personality);
                    ShowPlayerGroupLine(speaker, authored.Caption, voice);
                    double captionSeconds = authored.Caption.Length * SkipClassCaptionSecondsPerCharacter;
                    double captionDuration = Math.Clamp(captionSeconds, SkipClassMinimumCaptionSeconds, SkipClassMaximumCaptionSeconds);
                    double voiceDuration = voice?.GetLength() ?? 0;
                    activity.Remaining = Math.Max(captionDuration, voiceDuration);
                }
                activity.Phase = SkipClassPhase.Speech;
                break;
            case SkipClassPhase.Speech:
                activity.Remaining -= delta;
                if (activity.Remaining <= 0)
                {
                    GameSession.Instance.Social.RecordSkipClass(outcome.InitiatorSeat, outcome.RecipientSeat, _period);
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
    }

    private void CompleteSkipClassActivity(CampusSocialOutcome outcome)
    {
        _playerActivity = false;
        if (outcome.Action == (int)CampusAction.SkipClassWithEncounter)
        {
            var request = new CampusEncounterRequest(
                outcome.Action,
                outcome.InitiatorSeat,
                outcome.RecipientSeat,
                _currentRoom,
                CampusEncounterRoute.SkipClass);
            CampusEncounterRequest[] requests = [request];
            RequestEncounters(requests);

            return;
        }

        _skipClassNextPeriod = _period switch
        {
            CampusPeriod.BeforeClass => CampusPeriod.Lunch,
            CampusPeriod.Lunch => CampusPeriod.BeforeClubs,
            CampusPeriod.BeforeClubs or CampusPeriod.Evening or CampusPeriod.Homeroom or CampusPeriod.MorningLessons or CampusPeriod.AfternoonLessons or CampusPeriod.ClubActivity or CampusPeriod.Home or CampusPeriod.Exam => CampusPeriod.Evening,
            _ => throw new ArgumentOutOfRangeException(nameof(_period)),
        };
        int partner = outcome.InitiatorSeat == _details.PlayerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
        _autonomy!.PreserveSkipClassPose(partner);
        _skipClassPlayerPosition = _actor.Position;
        if (outcome.Action == (int)CampusAction.SkipClassSurpriseEncounter)
        {
            _skipClassEncounter = new(
                outcome.Action,
                outcome.InitiatorSeat,
                outcome.RecipientSeat,
                _currentRoom,
                CampusEncounterRoute.SkipClassSurprise);
        }
        BeginPeriodTransition(false);
    }

    private CampusPeriod NextRequestedPeriod()
    {
        return _skipClassNextPeriod ?? CampusSchedule.NextPeriod(_period, _details.Weekday, _details.CycleDay, _world.SchoolDay.IsAbsentFromOuting(_details.PlayerSeat));
    }
}
