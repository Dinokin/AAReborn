using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.LowDetail;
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
    private const int MaximumKaraokeCompanions = 5;
    private const int GroupOutingStationExitVariant = 0;
    private const int GroupOutingResultBaseRow = 182;
    private const int PairOutingResultBaseRow = 150;
    private const int OutingTextCodePage = 932;
    private const int OutingResultFontSize = 23;
    private const int OutingResultOutlineSize = 3;
    private const int PromisedDateResultSoundOffset = 8;
    private const int SundayDateStationAnchorCount = 2;
    private static readonly Vector2 OutingResultPosition = new(280, 630);
    private static readonly Vector2 OutingResultSize = new(984, 72);

    private sealed record StationDeparture(int ActionId, int Initiator, IReadOnlyList<int> Participants);
    private enum OutingPhase
    {
        Departing = 0,
        Karaoke = 1,
        Returning = 2,
        Result = 3
    }

    private StationDeparture? _outing;
    private bool _walkingGroupOutingExit;
    private OutingPhase _outingPhase;
    private double _outingRemaining;
    private Control? _outingResult;
    private Transform3D? _stationPlayerPose;
    private readonly Dictionary<int, Transform3D> _stationCompanionPoses = [];
    private CampusSocialOutcome? _homeActivityOutcome;
    private CampusEncounterRequest? _homeEncounterReturn;
    private int? _promisedDateOutcomeTier;

    private void ShowDateReturn(int companion)
    {
        if (_currentRoom != (int)CampusRoom.Station && !ShowRoom((int)CampusRoom.Station, evening: true))
        {
            return;
        }

        if (_room.Routes.DoorExitAnchor((int)CampusRoom.Station, (int)CampusRoom.MaleHome, 0) is { } anchor)
        {
            _actor.Transform = anchor;
        }

        if (_room.Routes.DoorExitAnchor((int)CampusRoom.Station, (int)CampusRoom.MaleHome, 1) is { } companionAnchor)
        {
            _world.Move(companion, (int)CampusRoom.Station, companionAnchor);
        }

        ShowClassmates();
        PauseRoomActors(_conversation is not null);
    }

    private void BeginOuting(StationDeparture departure)
    {
        _outing = departure;
        _outingPhase = OutingPhase.Departing;
        _outingRemaining = 0;
        BeginActivityPresentation();
    }

    private bool ContinuePlayerGroupStationExit(int venue)
    {
        if (_currentRoom != (int)CampusRoom.Station || _route.Count != 0 || _waypoints.Count != 0)
            return false;
        if (_walkingGroupOutingExit)
            return true;

        var path = _room.Routes.PathToStationExit(_actor.Position, venue, GroupOutingStationExitVariant);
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
        BeginOuting(new(actionId, initiator, participants));
        _activityCovered = PlaceGroupAtStation;

        void PlaceGroupAtStation()
        {
            // 59EF20 moves the outing party to the station under the fade
            // even when the travel timer wins while someone is still elsewhere.
            bool playerOutsideStation = _currentRoom != (int)CampusRoom.Station;
            if (playerOutsideStation && !ShowRoom((int)CampusRoom.Station))
                return;

            int venue = CampusAutonomy.OutingVenueRoom(actionId);
            var arrival = _room.Routes.DoorExitAnchor((int)CampusRoom.Station, venue, GroupOutingStationExitVariant) is { } anchor ? anchor : _room.SpawnTransform;
            if (playerOutsideStation)
                _actor.Transform = arrival;

            foreach (int seat in participants.Prepend(initiator))
            {
                if (seat != _details.PlayerSeat && _world.Location(seat) is { } location && location.Room != (int)CampusRoom.Station)
                    _world.Move(seat, (int)CampusRoom.Station, arrival);
            }

            ShowClassmates();
        }
    }

    private void BeginPromisedDateDeparture(int companion, int initiator)
    {
        int recipient = initiator == _details.PlayerSeat ? companion : _details.PlayerSeat;
        int[] participants = [recipient];
        var dateDeparture = new StationDeparture((int)CampusAction.PromisedDate, initiator, participants);
        _promisedDateOutcomeTier = null;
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
            if (resolve() is not null)
            {
                // 55E800 places each marked returnee at one of their home-exit anchors.
                _world.MarkSundayDateReturn(_details.PlayerSeat, CampusSocialState.Draw() % SundayDateStationAnchorCount);
                _world.MarkSundayDateReturn(companion, CampusSocialState.Draw() % SundayDateStationAnchorCount);
                PreparePeriodState(CampusPeriod.Evening, retainAutomaticDate: true);
                ApplyPeriodRoom(CampusPeriod.Evening);
                StartPeriod(CampusPeriod.Evening);
            }

            RevealActivity();
        }
    }

    private void ProcessPromisedDate(StationDeparture outing)
    {
        if (_outingPhase == OutingPhase.Departing)
        {
            int recipient = outing.Participants[0];
            if (GameSession.Instance.Social.CompletePromisedDate(outing.Initiator, recipient, null) is not { } completedDateOutcomeTier)
            {
                _outing = null;
                RevealActivity();

                return;
            }

            _promisedDateOutcomeTier = completedDateOutcomeTier;
            _autonomy!.SetPromisedDateOutcome(completedDateOutcomeTier);
            _outingPhase = OutingPhase.Result;
            _outingRemaining = OutingResultHoldSeconds;

            return;
        }

        int storedDateOutcomeTier = _promisedDateOutcomeTier!.Value;
        int companion = outing.Initiator == _details.PlayerSeat ? outing.Participants[0] : outing.Initiator;
        int sound = storedDateOutcomeTier + PromisedDateResultSoundOffset;
        PlayActivitySound(sound);
        _world.MarkSundayDateReturn(companion);
        PreparePeriodState(CampusPeriod.Evening);
        ApplyPeriodRoom(CampusPeriod.Evening);
        StartPeriod(CampusPeriod.Evening);
        ShowDateReturn(companion);
        _autonomy!.ResumePromisedDateReturn(companion, storedDateOutcomeTier);
        _outing = null;
        _promisedDateOutcomeTier = null;
        RevealActivity(
            () =>
            {
                _playerActivity = false;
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
        if (_outing is not { } outing)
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
            _outing = null;
            BeginHomeConversation(outing);

            return true;
        }

        if (outing.ActionId == (int)CampusAction.StudyAtHome)
        {
            _outing = null;
            int partner = outing.Participants[0];
            StartEffortPrompt(
                (int)CampusAction.StudyAtHome,
                outing.Initiator,
                partner,
                choice =>
            {
                int? activityOutcomeTier = GameSession.Instance.Social.ApplyPairedActivity(
                    (int)CampusAction.StudyAtHome,
                    outing.Initiator,
                    partner,
                    CampusSocialState.Draw,
                    choice);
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

            ShowOutingResult(outing);

            return true;
        }

        _outing = null;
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
        var outcome = _homeActivityOutcome!;
        _homeActivityOutcome = null;
        if (!ShowRoom(homeRoomId))
        {
            RevealActivity();

            return;
        }

        var partnerPose = _actor.Transform;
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
        if (_homeEncounterReturn is not { } request)
        {
            return false;
        }

        _homeEncounterReturn = null;
        int[] participants = [request.RecipientSeat];
        var departure = new StationDeparture(request.ActionId, request.InitiatorSeat, participants);
        BeginOuting(departure);
        _outingPhase = OutingPhase.Returning;

        return true;
    }

    private void ReturnFromHomeEncounter(StationDeparture outing)
    {
        const int returnAnchorVariant = 0;
        int home = _currentRoom;
        int partner = outing.Initiator == _details.PlayerSeat ? outing.Participants[0] : outing.Initiator;
        _outing = null;
        if (!ShowRoom((int)CampusRoom.Station))
        {
            RevealActivity();

            return;
        }

        if (_room.Routes.DoorExitAnchor((int)CampusRoom.Station, home, returnAnchorVariant) is { } anchor)
        {
            _actor.Transform = anchor;
            _world.Move(partner, (int)CampusRoom.Station, anchor);
        }
        ShowClassmates();
        RevealActivity();
    }

    private void CompleteOutingReturn()
    {
        _playerActivity = false;
        _hud.Show();
        if (_details.Weekday != DayOfWeek.Sunday && _period != CampusPeriod.Evening)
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
        if (!_room.TryKaraokeSeat(0, out var playerSeat))
        {
            return false;
        }

        _stationPlayerPose = _currentRoom == (int)CampusRoom.Station ? _actor.Transform : null;
        _stationCompanionPoses.Clear();
        foreach (int companion in outing.Participants.Prepend(outing.Initiator).Where(
            seat => seat != _details.PlayerSeat))
        {
            if (_world.Location(companion) is { } location && location.Room == (int)CampusRoom.Station &&
                _stationCompanionPoses.Count < MaximumKaraokeCompanions)
            {
                _stationCompanionPoses.Add(companion, location.Pose);
            }
        }

        if (!ShowRoom((int)CampusRoom.Karaoke))
        {
            return false;
        }

        _actor.Transform = playerSeat;
        int nextKaraokeSeatIndex = 1;
        foreach (int companion in _stationCompanionPoses.Keys)
        {
            var layout = _room;
            int seatIndex = nextKaraokeSeatIndex++;
            if (layout.TryKaraokeSeat(seatIndex, out var seat))
            {
                _world.Move(companion, (int)CampusRoom.Karaoke, seat);
            }
        }

        ShowClassmates();
        _avatar?.PlayGesture(CampusGesture.KaraokeSeated);
        _outingRemaining = OutingResultHoldSeconds;
        AudioStream? song = null;
        foreach (int companion in _stationCompanionPoses.Keys)
        {
            var candidate = song is null ? Assets.Instance.Karaoke(_details.Roster[companion].Personality) : null;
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
        if (!ShowRoom((int)CampusRoom.Station))
        {
            return;
        }

        if (_stationPlayerPose is { } stationPlayerPose)
            _actor.Transform = stationPlayerPose;
        else if (_room.Routes.DoorExitAnchor((int)CampusRoom.Station, (int)CampusRoom.Karaoke, GroupOutingStationExitVariant) is { } anchor)
            _actor.Transform = anchor;

        _avatar?.ClearGesture();
        foreach (var (companion, pose) in _stationCompanionPoses)
        {
            _world.Move(companion, (int)CampusRoom.Station, pose);
            _world.SetMotion(companion, new(false));
        }
        _stationCompanionPoses.Clear();
        ShowClassmates();
    }

    private void ShowOutingResult(StationDeparture outing)
    {
        _outingPhase = OutingPhase.Result;
        _outingRemaining = OutingResultHoldSeconds;
        var social = GameSession.Instance.Social;
        bool isGroupOuting = outing.ActionId >= (int)CampusAction.GroupHaveFun;
        int? outingOutcomeTier = isGroupOuting
            ? social.CompletePlayerGroupOuting(
                outing.ActionId,
                outing.Initiator,
                outing.Participants,
                _details,
                _period)
            : social.CompletePlayerOuting(
                outing.ActionId,
                outing.Initiator,
                outing.Participants[0],
                _details,
                _period);
        if (outingOutcomeTier is not { } outcome)
        {
            return;
        }

        int resultBaseRow = isGroupOuting ? GroupOutingResultBaseRow + (outing.ActionId - (int)CampusAction.GroupHaveFun) * ActivityResultRowsPerAction : PairOutingResultBaseRow + (outing.ActionId - (int)CampusAction.HaveFun) * ActivityResultRowsPerAction;
        _outingResult = new Control
        {
            Name = "OutingResult",
            MouseFilter = MouseFilterEnum.Ignore
        };
        _activityPresentation!.AddChild(_outingResult);
        global::Godot.Control resultPanel = _outingResult;
        int resultTextRow = resultBaseRow + outcome;
        AddActivityResultText(resultPanel, resultTextRow);
        int resultSoundSlot = outcome + CampusEvents.ActivityResultEffectBaseSlot;
        PlayActivitySound(resultSoundSlot);
    }

    private static void AddActivityResultText(Control panel, int resultTextRow)
    {
        if (Assets.Instance.ReadMember("jg2p00_00_00", "jg2_00_00_03.lst") is not { } table)
        {
            return;
        }

        string decodedTable = CodePagesEncodingProvider.Instance.GetEncoding(OutingTextCodePage)!.GetString(table);
        using var reader = new StringReader(decodedTable);
        for (int skippedRowCount = 0; skippedRowCount < resultTextRow; skippedRowCount++)
        {
            reader.ReadLine();
        }

        var caption = reader.ReadLine()?.Split('\t')[0];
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
