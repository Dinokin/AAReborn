using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Content.Original;
using AAReborn.Gameplay;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Events;
using AAReborn.Settings;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const double OutingResultHoldSeconds = 2;
    private const double KaraokeOutroSeconds = 2;
    private const int OutingResultFontSize = 23;
    private const int OutingResultOutlineSize = 3;
    private const int PromisedDateResultSoundOffset = 8;
    private static readonly Vector2 OutingResultPosition = new(280, 630);
    private static readonly Vector2 OutingResultSize = new(984, 72);

    private enum OutingPhase
    {
        Departing = 0,
        Karaoke = 1,
        Returning = 2,
        Result = 3
    }

    private bool _walkingGroupOutingExit;
    private bool _hideKaraokePlayer;
    private OutingPhase _outingPhase;
    private double _outingRemaining;
    private Control? _outingResult;

    private void ShowDateReturn(int companion)
    {
        if (_currentRoom != (int)CampusRoom.Station && !ShowRoom((int)CampusRoom.Station, evening: true))
        {
            return;
        }

        _world.PlaceDateReturn(companion);
        _actor.Transform = _world.PlayerLocation.Pose;
        ShowClassmates();
        PauseRoomActors(_conversation is not null);
    }

    private void BeginOuting(StationDeparture departure)
    {
        _activities.BeginOuting(departure);
        _outingPhase = OutingPhase.Departing;
        _outingRemaining = 0;
        BeginActivityPresentation();
    }

    private bool ContinuePlayerGroupStationExit(int venue)
    {
        if (!Travel.Arrived(_currentRoom, (int)CampusRoom.Station))
            return false;
        if (_walkingGroupOutingExit)
            return true;

        var path = _room.Routes.PathToStationExit(PlayerPosition, venue, CampusWorld.GroupOutingStationExitVariant);
        if (path.Count != 0)
        {
            _walkingGroupOutingExit = true;
            SetWaypoints(path);
            RefreshHud();
        }

        return false;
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

            var arrival = _world.GroupOutingStationArrival(actionId, _room.SpawnTransform);
            if (playerOutsideStation)
                PlayerTransform = arrival;

            _world.PlaceOutingParticipantsAtStation(outing, arrival);
            ShowClassmates();
        }
    }

    private void BeginPromisedDateDeparture(int companion, int initiator)
    {
        int recipient = initiator == _details.PlayerSeat ? companion : _details.PlayerSeat;
        int[] participants = [recipient];
        var dateDeparture = new StationDeparture((int)CampusAction.PromisedDate, initiator, participants);
        _activities.ResetPromisedDateOutcome();
        _autonomy!.BeginPromisedDateDeparture(companion);
        BeginOuting(dateDeparture);
    }

    private void PresentAutomaticDateReturn(int companion, Func<int?> resolve, Action release)
    {
        BeginActivityPresentation(showDialogueChrome: false);
        _activityCovered = ReturnAtBlack;
        _releasePresentedActivity = release;

        void ReturnAtBlack()
        {
            using var entry = resolve() is not null ? PreparePeriodRoom(CampusPeriod.Evening) : null;
            if (entry is not null)
            {
                _world.MarkAutomaticSundayDateReturn(companion);
                PreparePeriodState(CampusPeriod.Evening, retainAutomaticDate: true);
                ApplyPeriodRoom(CampusPeriod.Evening, entry);
                StartPeriod(CampusPeriod.Evening);
            }

            RevealActivity();
        }
    }

    private void ProcessPromisedDate(StationDeparture outing)
    {
        if (_outingPhase == OutingPhase.Departing)
        {
            if (!_activities.ResolvePromisedDate(outing, _autonomy!))
            {
                RevealActivity();

                return;
            }

            _outingPhase = OutingPhase.Result;
            _outingRemaining = OutingResultHoldSeconds;

            return;
        }

        int storedDateOutcomeTier = _activities.PromisedDateOutcome!.Value;
        int companion = outing.Initiator == _details.PlayerSeat ? outing.Participants[0] : outing.Initiator;
        int sound = storedDateOutcomeTier + PromisedDateResultSoundOffset;
        PlayActivitySound(sound);
        using var entry = PreparePeriodRoom(CampusPeriod.Evening);
        bool ready = entry is not null;
        if (entry is not null)
        {
            _world.MarkSundayDateReturn(companion);
            PreparePeriodState(CampusPeriod.Evening);
            ApplyPeriodRoom(CampusPeriod.Evening, entry);
            StartPeriod(CampusPeriod.Evening);
            ShowDateReturn(companion);
        }
        _activities.FinishPromisedDate(_autonomy!, companion, storedDateOutcomeTier);
        RevealActivity(
            () =>
            {
                _playerActivity = false;
                if (!ready)
                    return;

                var dateReturnPlan = new NpcPlan((int)CampusAction.PromisedDate, _details.PlayerSeat, (int)CampusRoom.Station);
                OpenConversation(
                    companion,
                    dateReturnPlan,
                    dateReturnOutcome: storedDateOutcomeTier,
                    dateInitiatorSeat: outing.Initiator);
            });
    }

    private bool ProcessOuting(double delta)
    {
        if (_activities.Outing is not { } outing)
        {
            return false;
        }

        _outingRemaining -= delta;
        if (_outingRemaining > 0)
        {
            return true;
        }

        if (outing.ActionId == (int)CampusAction.PromisedDate)
        {
            ProcessPromisedDate(outing);

            return true;
        }

        if (_outingPhase == OutingPhase.Returning && _currentRoom is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)
        {
            ReturnFromHomeEncounter(outing);

            return true;
        }

        if (outing.ActionId is (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)
        {
            _activities.EndOuting();
            BeginHomeConversation(outing);

            return true;
        }

        if (outing.ActionId == (int)CampusAction.StudyAtHome)
        {
            _activities.EndOuting();
            int partner = outing.Participants[0];
            StartEffortPrompt(
                (int)CampusAction.StudyAtHome,
                outing.Initiator,
                partner,
                choice =>
            {
                int? activityOutcomeTier = _activities.ResolveHomeStudy(outing, choice);
                if (activityOutcomeTier is not { } score || !ShowActivityResult((int)CampusAction.StudyAtHome, outing.Initiator, score))
                {
                    RevealActivity();
                }
            });

            return true;
        }

        if (_outingPhase == OutingPhase.Departing && outing.ActionId is (int)CampusAction.GoToKaraoke or (int)CampusAction.GroupGoToKaraoke && ShowKaraoke(outing))
        {
            _outingPhase = OutingPhase.Karaoke;
            RevealActivity(
                () => { }); // Keep the activity locked while the song plays.

            return true;
        }
        if (_outingPhase == OutingPhase.Karaoke)
        {
            _outingPhase = OutingPhase.Returning;
            BeginActivityPresentation();

            return true;
        }
        if (_outingPhase != OutingPhase.Result)
        {
            if (_outingPhase == OutingPhase.Returning)
            {
                ReturnFromKaraoke(outing);
            }

            _outingPhase = OutingPhase.Result;
            _outingRemaining = OutingResultHoldSeconds;
            if (_activities.ResolveOuting(outing, _details, Period) is { } result)
                ShowOutingResult(outing.ActionId, result);

            return true;
        }

        _activities.EndOuting();
        _outingResult?.Hide();
        _outingResult = null;
        RevealActivity(
            CompleteOutingReturn);

        return true;
    }

    private void BeginHomeConversation(StationDeparture outing)
    {
        int partner = outing.Initiator == _details.PlayerSeat ? outing.Participants[0] : outing.Initiator;
        int homeRoomId = (int)CampusRoom.MaleHome + _details.Roster[outing.Initiator].Gender;
        var outcome = _activities.TakeHomeActivity();
        if (!ShowRoom(homeRoomId))
        {
            RevealActivity();

            return;
        }

        var partnerPose = PlayerTransform;
        _world.Move(partner, homeRoomId, partnerPose);
        ShowClassmates();
        RevealActivity(
            () =>
            {
                _playerActivity = false;
                OpenConversation(
                    partner,
                    null,
                    null,
                    null,
                    false,
                    null,
                    outcome);
            });
    }

    private bool BeginHomeEncounterReturn()
    {
        if (_activities.TakeHomeEncounterReturn() is not { } departure)
            return false;

        BeginOuting(departure);
        _outingPhase = OutingPhase.Returning;

        return true;
    }

    private void ReturnFromHomeEncounter(StationDeparture outing)
    {
        int home = _currentRoom;
        int partner = outing.Initiator == _details.PlayerSeat ? outing.Participants[0] : outing.Initiator;
        _activities.EndOuting();
        if (!ShowRoom((int)CampusRoom.Station))
        {
            RevealActivity();

            return;
        }

        _world.PlaceHomeReturn(home, partner);
        _actor.Transform = _world.PlayerLocation.Pose;
        ShowClassmates();
        RevealActivity();
    }

    private void CompleteOutingReturn()
    {
        _playerActivity = false;
        _hud.Show();
        if (CampusPlayerActivities.AdvanceAfterOuting(_details.Weekday, Period))
        {
            Advance(false);
        }
        else
        {
            RefreshHud();
        }
    }

    private bool ShowKaraoke(StationDeparture outing)
    {
        if (!_room.CampusRooms.KaraokeSeat(0).HasValue)
        {
            return false;
        }

        _world.RememberKaraokeParty(outing, CampusRandom.Draw);
        if (!ShowRoom((int)CampusRoom.Karaoke))
        {
            return false;
        }

        bool playerSeated = _world.PlaceKaraokeParty(_room.CampusRooms.KaraokeSeat);
        _actor.Transform = _world.PlayerLocation.Pose;
        _hideKaraokePlayer = !playerSeated;
        _actor.Visible = playerSeated;
        ShowClassmates();
        if (playerSeated)
            PlayPlayerGesture(CampusGesture.KaraokeSeated);

        _outingRemaining = OutingResultHoldSeconds;
        AudioStream? song = null;
        foreach (int companion in _world.KaraokeCompanions)
        {
            if (_world.Location(companion) is not { Room: (int)CampusRoom.Karaoke })
                continue;

            var candidate = song is null ? KaraokeAudio.LoadRandomTrack(Assets.Instance, _details.Roster[companion].Personality) : null;
            var gesture = candidate is null ? CampusGesture.KaraokeSeated : CampusGesture.KaraokeSinging;
            _world.SetMotion(companion, new(false)
            {
                Action = outing.ActionId,
                Partner = _details.PlayerSeat,
                Gesture = gesture
            });
            song ??= candidate;
        }
        if (song is not null)
        {
            var audio = new AudioStreamPlayer
            {
                Name = "KaraokeSong",
                Stream = song,
                VolumeDb = GameSettings.Instance.ChannelVolumeDb("voice"),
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
        if (!ShowRoom((int)CampusRoom.Station))
        {
            return;
        }

        _world.RestoreKaraokePlayer();
        _actor.Transform = _world.PlayerLocation.Pose;
        _avatar?.ClearGesture();
        _world.RestoreKaraokeCompanions();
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
        var caption = OriginalActivityResults.ReadCaption(resultTextRow, Assets.Instance.ReadMember);
        if (caption is null)
        {
            return;
        }

        var text = new Label
        {
            Name = "ActivityResult",
            Text = caption,
            Position = OutingResultPosition,
            Size = OutingResultSize,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        text.AddThemeFontSizeOverride("font_size", OutingResultFontSize);
        text.AddThemeConstantOverride("outline_size", OutingResultOutlineSize);
        panel.AddChild(text);
    }
}
