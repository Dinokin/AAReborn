using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const double OutingResultHoldSeconds = 2;
    private const double KaraokeOutroSeconds = 2;
    private const int PromisedDateResultSoundOffset = 8;
    private bool _hideKaraokePlayer;
    private double _outingRemaining;
    private Control? _outingResult;

    private void BeginOuting(StationDeparture departure, bool returning = false)
    {
        _activities.BeginOuting(departure, returning);
        _outingRemaining = 0;
        BeginActivityPresentation();
    }

    private bool ContinuePlayerGroupStationExit(int venue)
    {
        bool walking = Travel.Walking;
        bool reached = _simulation.ContinueGroupStationExit(venue);

        if (!walking && Travel.Walking)
        {
            _avatar?.SetRunning(Travel.ManualMotion.Running);
            RefreshHud();
        }

        return reached;
    }

    private void BeginCompletedGroupOuting(int actionId, int initiator, IReadOnlyList<int> participants)
    {
        StopWalking();
        var outing = new StationDeparture(actionId, initiator, participants);
        BeginOuting(outing);
        _activityCovered = PlaceGroupAtStation;

        void PlaceGroupAtStation()
        {
            // 59EF20 moves the outing party to the station under the fade
            // even when the travel timer wins while someone is still elsewhere.
            bool playerOutsideStation = _currentRoom != (int)CampusRoom.Station;

            if (playerOutsideStation && !ShowRoom((int)CampusRoom.Station))
                return;

            Transform3D arrival = _world.OutingStationArrival(actionId, _room.SpawnTransform);

            if (playerOutsideStation)
                PlayerTransform = arrival;

            _world.PlaceOutingParticipantsAtStation(outing, arrival);
            ShowClassmates();
        }
    }

    private void BeginPromisedDateDeparture(int companion, int initiator)
    {
        BeginOuting(_activities.PromisedDateDeparture(companion, initiator, _details.PlayerSeat, _autonomy!));
    }

    private void PresentAutomaticDateReturn(int companion, Func<int?> resolve, Action release)
    {
        BeginActivityPresentation();
        _activityCovered = ReturnAtBlack;
        _releasePresentedActivity = release;

        void ReturnAtBlack()
        {
            using PeriodRoomEntry? entry = resolve() is not null ? PreparePeriodRoom(CampusPeriod.Evening) : null;

            if (entry is not null)
            {
                _world.MarkSundayDatePartyReturn(companion);
                PreparePeriodState(CampusPeriod.Evening, true);
                ApplyPeriodRoom(CampusPeriod.Evening, entry);
                StartPeriod(CampusPeriod.Evening);
            }

            RevealActivity();
        }
    }

    private void PresentDateReturn(CampusDateReturn date)
    {
        PlayActivitySound(date.Outcome + PromisedDateResultSoundOffset);
        using PeriodRoomEntry? entry = PreparePeriodRoom(CampusPeriod.Evening);
        bool ready = entry is not null;

        if (entry is not null)
        {
            _world.MarkSundayDatePartyReturn(date.Partner);
            PreparePeriodState(CampusPeriod.Evening);
            ApplyPeriodRoom(CampusPeriod.Evening, entry);
            StartPeriod(CampusPeriod.Evening);
        }

        _activities.FinishPromisedDate(_autonomy!, date.Partner, date.Outcome);
        RevealActivity(ShowDateReply);

        void ShowDateReply()
        {
            _simulation.ReleasePlayer();

            if (ready)
                OpenConversation(date.Partner, new ConversationPresentation(CampusContactKind.Incoming)
                {
                    Incoming = date.Greeting,
                    DateOutcome = date.Outcome,
                    DateInitiator = date.Initiator
                });
        }
    }

    private bool ProcessOuting(double delta)
    {
        if (_activities.Outing is not { } outing)
            return false;

        _outingRemaining -= delta;

        if (_outingRemaining > 0)
            return true;

        switch (_activities.AdvanceOuting(_currentRoom, _autonomy!))
        {
            case CampusOutingStep.Cancel:
                RevealActivity();

                break;
            case CampusOutingStep.DateResult:
                _outingRemaining = OutingResultHoldSeconds;

                break;
            case CampusOutingStep.DateReturn:
                PresentDateReturn(_activities.DateReturn(outing, _details.PlayerSeat));

                break;
            case CampusOutingStep.HomeReturn:
                ReturnFromHomeEncounter(outing.Partner(_details.PlayerSeat));

                break;
            case CampusOutingStep.HomeConversation:
                BeginHomeConversation(_activities.TakeHomeVisit(outing, _details));

                break;
            case CampusOutingStep.Study:
                ShowStudyPrompt(outing);

                break;
            case CampusOutingStep.Karaoke:
                if (ShowKaraoke(outing))
                {
                    _activities.StartKaraoke();
                    RevealActivity(static () => { }); // Keep the activity locked while the song plays.

                    break;
                }

                goto case CampusOutingStep.Result;
            case CampusOutingStep.KaraokeOutro:
                BeginActivityPresentation();

                break;
            case CampusOutingStep.KaraokeReturn:
                ReturnFromKaraoke(outing);

                goto case CampusOutingStep.Result;
            case CampusOutingStep.Result:
                _outingRemaining = OutingResultHoldSeconds;

                if (_activities.ResolveOuting(outing, _details, Period) is { } result)
                    ShowOutingResult(outing.ActionId, result);

                break;
            case CampusOutingStep.Finish:
                _outingResult?.Hide();
                _outingResult = null;

                if (!CampusPlayerActivities.AdvanceAfterOuting(_details.Weekday, Period))
                    PlaceOutingReturn(outing, true);

                RevealActivity(CompleteOutingReturn);

                break;
            default:
                throw new ArgumentOutOfRangeException();
        }

        return true;
    }

    private void ShowStudyPrompt(StationDeparture outing)
    {
        StartEffortPrompt(outing.ActionId, outing.Initiator, outing.Participants[0], ResolveStudy);

        void ResolveStudy(int choice)
        {
            if (_activities.ResolveHomeStudy(outing, choice) is not { } score || !ShowActivityResult(outing.ActionId, outing.Initiator, score))
                RevealActivity();
        }
    }

    private void BeginHomeConversation(CampusHomeVisit visit)
    {
        if (!ShowRoom(visit.Room))
        {
            RevealActivity();

            return;
        }

        _world.PlaceHomePartner(visit);
        ShowClassmates();
        RevealActivity(ShowHomeReply);

        void ShowHomeReply()
        {
            _simulation.ReleasePlayer();

            OpenConversation(visit.Partner, new ConversationPresentation(CampusContactKind.Home)
            {
                Home = visit.Outcome
            });
        }
    }

    private bool BeginHomeEncounterReturn()
    {
        if (_activities.TakeHomeEncounterReturn() is not { } departure)
            return false;

        BeginOuting(departure, true);

        return true;
    }

    private void ReturnFromHomeEncounter(int partner)
    {
        int home = _currentRoom;

        if (!ShowRoom((int)CampusRoom.Station))
        {
            RevealActivity();

            return;
        }

        _world.PlacePairedReturn((int)CampusRoom.Station, home, partner);
        _actor.Transform = _world.PlayerLocation.Pose;
        ShowClassmates();
        RevealActivity();
    }

    private void CompleteOutingReturn()
    {
        _simulation.ReleasePlayer();
        _hud.Show();

        if (CampusPlayerActivities.AdvanceAfterOuting(_details.Weekday, Period))
            Advance(false);
        else
            RefreshHud();
    }

    private bool ShowKaraoke(StationDeparture outing)
    {
        if (!_room.CampusRooms.KaraokeSeat(0).HasValue)
            return false;

        if (!ShowRoom((int)CampusRoom.Karaoke))
            return false;

        bool playerSeated = _world.PlaceKaraokeParty(outing, _room.CampusRooms.KaraokeSeat);
        _actor.Transform = _world.PlayerLocation.Pose;
        _hideKaraokePlayer = !playerSeated;
        _actor.Visible = playerSeated && !_playerVisibilityBeforeEncounter.HasValue;
        ShowClassmates();

        if (playerSeated)
            PlayPlayerGesture(CampusGesture.KaraokeSeated);

        _outingRemaining = OutingResultHoldSeconds;
        AudioStream? song = null;

        foreach (int companion in _world.KaraokeCompanions)
        {
            if (_world.Location(companion) is not { Room: (int)CampusRoom.Karaoke })
                continue;

            AudioStream? candidate = song is null ? Assets.Instance.LoadKaraokeTrack(_details.Roster[companion].Personality) : null;
            _world.StageKaraokeCompanion(companion, outing.ActionId, candidate is not null);
            song ??= candidate;
        }

        if (song is not null)
        {
            var audio = new AudioStreamPlayer
            {
                Name = "KaraokeSong",
                Stream = song,
                VolumeDb = GameSettings.Instance.ChannelVolumeDb("voice")
            };

            audio.Finished += audio.QueueFree;
            AddChild(audio);
            audio.Play();
            _outingRemaining = song.GetLength() + KaraokeOutroSeconds;
        }

        return true;
    }

    private void ReturnFromKaraoke(StationDeparture outing)
    {
        _hideKaraokePlayer = false;
        PlaceOutingReturn(outing, false);
        _avatar?.ClearGesture();
    }

    private void PlaceOutingReturn(StationDeparture outing, bool shared)
    {
        if (_currentRoom != (int)CampusRoom.Station && !ShowRoom((int)CampusRoom.Station))
            return;

        _world.PlaceOutingStationReturn(outing, shared, CampusRandom.Draw);
        _actor.Transform = _world.PlayerLocation.Pose;
        ShowClassmates();
    }

    private void ShowOutingResult(int actionId, CampusOutingResult result)
    {
        _outingResult = new Control
        {
            Name = "OutingResult",
            MouseFilter = MouseFilterEnum.Ignore
        };

        _activityPresentation!.AddChild(_outingResult);
        int resultTextRow = OriginalActivityResults.OutingRow(actionId, result);
        AddActivityResultText(_outingResult, resultTextRow);
        int resultSoundSlot = OriginalActivityResults.ResultEffect(result.Tier);
        PlayActivitySound(resultSoundSlot);
    }

    private static void AddActivityResultText(Control panel, int resultTextRow)
    {
        string? caption = OriginalActivityResults.ReadCaption(resultTextRow, Assets.Instance.ReadMember);

        if (caption is null)
            return;

        AddResultCaption(panel, [Assets.Instance.Strings.Get($"campus.result.{resultTextRow}", caption)]);
    }
}