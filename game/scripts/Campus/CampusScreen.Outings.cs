using System.Text;
using Godot;

public partial class CampusScreen
{
    private const double OutingResultHoldSeconds = 2;
    private const double KaraokeOutroSeconds = 2;
    private const int MaximumKaraokeCompanions = 5;
    private const int GroupOutingResultBaseRow = 182;
    private const int PairOutingResultBaseRow = 150;
    private const int OutingTextCodePage = 932;
    private const int OutingResultFontSize = 23;
    private const int OutingResultOutlineSize = 3;
    private const int PromisedDateResultSoundOffset = 8;
    private static readonly Vector2 OutingResultPosition = new(280, 630);
    private static readonly Vector2 OutingResultSize = new(984, 72);

    private sealed record StationDeparture(int Action, int Initiator, IReadOnlyList<int> Participants);
    private enum OutingPhase
    {
        Departing = 0,
        Karaoke = 1,
        Returning = 2,
        Result = 3
    }

    private StationDeparture? _outing;
    private OutingPhase _outingPhase;
    private double _outingRemaining;
    private Control? _outingResult;
    private Transform3D _stationPlayerPose;
    private readonly Dictionary<int, Transform3D> _stationCompanionPoses = [];
    private CampusSocialOutcome? _homeActivityOutcome;
    private CampusEncounterRequest? _homeEncounterReturn;
    private int? _promisedDateOutcome;

    private void ShowDateReturn(int companion)
    {
        if (_currentRoom != (int)CampusRoom.Station && !ShowRoom((int)CampusRoom.Station, evening: true))
        {
            return;
        }

        if (_room.TryStationAnchor((int)CampusRoom.MaleHome, 0, out var anchor))
        {
            _actor.Transform = anchor;
        }

        if (_room.TryStationAnchor((int)CampusRoom.MaleHome, 1, out var companionAnchor))
        {
            _population.Move(companion, (int)CampusRoom.Station, companionAnchor);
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

    private void BeginPromisedDateDeparture(int companion, int initiator)
    {
        int recipient = initiator == _details.PlayerSeat ? companion : _details.PlayerSeat;
        int[] participants = [recipient];
        var departure = new StationDeparture((int)CampusAction.PromisedDate, initiator, participants);
        _promisedDateOutcome = null;
        _autonomy!.BeginPromisedDateDeparture(companion);
        BeginOuting(departure);
    }

    private void ProcessPromisedDate(StationDeparture outing)
    {
        if (_outingPhase == OutingPhase.Departing)
        {
            int recipient = outing.Participants[0];
            if (ClassSaves.Instance.Social.CompletePromisedDate(outing.Initiator, recipient, null) is not { } result)
            {
                _outing = null;
                RevealActivity();

                return;
            }

            _promisedDateOutcome = result;
            _autonomy!.SetPromisedDateOutcome(result);
            _outingPhase = OutingPhase.Result;
            _outingRemaining = OutingResultHoldSeconds;

            return;
        }

        int outcome = _promisedDateOutcome!.Value;
        int companion = outing.Initiator == _details.PlayerSeat ? outing.Participants[0] : outing.Initiator;
        int sound = outcome + PromisedDateResultSoundOffset;
        PlayActivitySound(sound);
        _population.MarkSundayDateReturn(companion);
        PreparePeriodState(CampusPeriod.Evening);
        ApplyPeriodRoom(CampusPeriod.Evening);
        _period = CampusPeriod.Evening;
        ResetPeriodClock();
        ShowDateReturn(companion);
        _autonomy!.ResumePromisedDateReturn(companion, outcome);
        _outing = null;
        _promisedDateOutcome = null;
        RevealActivity(
            () =>
            {
                _playerActivity = false;
                var incoming = new NpcPlan((int)CampusAction.PromisedDate, _details.PlayerSeat, (int)CampusRoom.Station);
                OpenConversation(
                    companion,
                    incoming,
                    dateReturnOutcome: outcome,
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

        if (outing.Action == (int)CampusAction.PromisedDate)
        {
            ProcessPromisedDate(outing);

            return true;
        }

        if (_outingPhase == OutingPhase.Returning && _currentRoom is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)
        {
            ReturnFromHomeEncounter(outing);

            return true;
        }

        if (outing.Action is (int)CampusAction.StudyAtHomeWithEncounter or (int)CampusAction.LewdReward)
        {
            _outing = null;
            BeginHomeConversation(outing);

            return true;
        }

        if (outing.Action == (int)CampusAction.StudyAtHome)
        {
            _outing = null;
            int partner = outing.Participants[0];
            StartEffortPrompt(
                (int)CampusAction.StudyAtHome,
                outing.Initiator,
                partner,
                choice =>
            {
                int? result = ClassSaves.Instance.Social.ApplyPairedActivity(
                    (int)CampusAction.StudyAtHome,
                    outing.Initiator,
                    partner,
                    CampusSocialState.Draw,
                    choice);
                if (result is not { } score || !ShowActivityResult((int)CampusAction.StudyAtHome, outing.Initiator, score))
                {
                    RevealActivity();
                }
            });

            return true;
        }

        if (_outingPhase == OutingPhase.Departing && outing.Action is (int)CampusAction.GoToKaraoke or (int)CampusAction.GroupGoToKaraoke && ShowKaraoke(outing))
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
        int home = (int)CampusRoom.MaleHome + _details.Roster[outing.Initiator].Gender;
        var outcome = _homeActivityOutcome!;
        _homeActivityOutcome = null;
        if (!ShowRoom(home))
        {
            RevealActivity();

            return;
        }

        var partnerPose = _actor.Transform;
        _population.Move(partner, home, partnerPose);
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
        var departure = new StationDeparture(request.Action, request.InitiatorSeat, participants);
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

        if (_room.TryStationAnchor(home, returnAnchorVariant, out var anchor))
        {
            _actor.Transform = anchor;
            _population.Move(partner, (int)CampusRoom.Station, anchor);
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

        _stationPlayerPose = _actor.Transform;
        _stationCompanionPoses.Clear();
        foreach (int companion in outing.Participants.Prepend(outing.Initiator).Where(
            seat => seat != _details.PlayerSeat))
        {
            if (_population.TryGetLocation(companion, out var location) && location.Room == (int)CampusRoom.Station &&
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
        int index = 1;
        foreach (int companion in _stationCompanionPoses.Keys)
        {
            var layout = _room;
            int seatIndex = index++;
            if (layout.TryKaraokeSeat(seatIndex, out var seat))
            {
                _population.Move(companion, (int)CampusRoom.Karaoke, seat);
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
            _population.SetMotion(
                companion,
                false,
                action: outing.Action,
                partner: _details.PlayerSeat,
                gesture: gesture);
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

        _actor.Transform = _stationPlayerPose;
        _avatar?.ClearGesture();
        foreach (var (companion, pose) in _stationCompanionPoses)
        {
            _population.Move(companion, (int)CampusRoom.Station, pose);
            _population.SetMotion(companion, false);
        }
        _stationCompanionPoses.Clear();
        ShowClassmates();
    }

    private void ShowOutingResult(StationDeparture outing)
    {
        _outingPhase = OutingPhase.Result;
        _outingRemaining = OutingResultHoldSeconds;
        var social = ClassSaves.Instance.Social;
        bool group = outing.Action >= (int)CampusAction.GroupHaveFun;
        int? result = group
            ? social.CompletePlayerGroupOuting(
                outing.Action,
                outing.Initiator,
                outing.Participants,
                _details,
                _period)
            : social.CompletePlayerOuting(
                outing.Action,
                outing.Initiator,
                outing.Participants[0],
                _details,
                _period);
        if (result is not { } outcome)
        {
            return;
        }

        int baseRow = group ? GroupOutingResultBaseRow + (outing.Action - (int)CampusAction.GroupHaveFun) * ActivityResultRowsPerAction : PairOutingResultBaseRow + (outing.Action - (int)CampusAction.HaveFun) * ActivityResultRowsPerAction;
        _outingResult = new Control
        {
            Name = "OutingResult",
            MouseFilter = MouseFilterEnum.Ignore
        };
        _activityPresentation!.AddChild(_outingResult);
        global::Godot.Control computedPanel = _outingResult;
        int computedRow = baseRow + outcome;
        AddActivityResultText(computedPanel, computedRow);
        int computedSlot = outcome + ActivityResultEffectBaseSlot;
        PlayActivitySound(computedSlot);
    }

    private static void AddActivityResultText(Control panel, int row)
    {
        if (Assets.Instance.ReadMember("jg2p00_00_00", "jg2_00_00_03.lst") is not { } table)
        {
            return;
        }

        string decodedTable = CodePagesEncodingProvider.Instance.GetEncoding(OutingTextCodePage)!.GetString(table);
        using var reader = new StringReader(decodedTable);
        for (int index = 0; index < row; index++)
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
