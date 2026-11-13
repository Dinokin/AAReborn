using System.Text;
using Godot;

public partial class CampusScreen
{
    private sealed record StationDeparture(int Action, int Initiator, IReadOnlyList<int> Participants);
    private enum OutingPhase
    {
        Departing, Karaoke, Returning, Result
    }

    private StationDeparture? _outing;
    private OutingPhase _outingPhase;
    private double _outingRemaining;
    private Control? _outingResult;
    private Transform3D _stationPlayerPose;
    private readonly Dictionary<int, Transform3D> _stationCompanionPoses = [];

    private void ShowDateReturn(int companion)
    {
        if (_details.Weekday == DayOfWeek.Sunday)
        {
            _population.MarkSundayDateReturn(companion);
        }

        if (!ShowRoom(Station, evening: true))
        {
            return;
        }

        if (_room.TryStationAnchor(43, 0, out var anchor))
        {
            _actor.Transform = anchor;
        }

        if (_room.TryStationAnchor(43, 1, out var companionAnchor))
        {
            _population.Move(companion, Station, companionAnchor);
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

        if (outing.Action == 31)
        {
            _outing = null;
            int partner = outing.Participants[0];
            StartEffortPrompt(
                31,
                outing.Initiator,
                partner,
                choice =>
            {
                int? result = ClassSaves.Instance.Social.ApplyPairedActivity(
                    31,
                    outing.Initiator,
                    partner,
                    CampusSocialState.Draw,
                    choice);
                if (result is not { } score || !ShowActivityResult(31, outing.Initiator, score))
                {
                    RevealActivity();
                }
            });

            return true;
        }

        if (_outingPhase == OutingPhase.Departing && outing.Action is 30 or 60 && ShowKaraoke(outing))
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
        RevealActivity(CompleteOutingReturn);

        return true;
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
            if (_population.TryGetLocation(companion, out var location) && location.Room == Station &&
                _stationCompanionPoses.Count < 5)
            {
                _stationCompanionPoses.Add(companion, location.Pose);
            }
        }

        if (!ShowRoom(40))
        {
            return false;
        }

        _actor.Transform = playerSeat;
        int index = 1;
        foreach (int companion in _stationCompanionPoses.Keys)
        {
            if (_room.TryKaraokeSeat(index++, out var seat))
            {
                _population.Move(companion, 40, seat);
            }
        }

        ShowClassmates();
        _avatar?.PlayGesture(CampusGesture.KaraokeSeated);
        _outingRemaining = 2;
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
            _outingRemaining = song.GetLength() + 2;
        }

        return true;
    }

    private void ReturnFromKaraoke(StationDeparture outing)
    {
        if (!ShowRoom(Station))
        {
            return;
        }

        _actor.Transform = _stationPlayerPose;
        _avatar?.ClearGesture();
        foreach (var (companion, pose) in _stationCompanionPoses)
        {
            _population.Move(companion, Station, pose);
            _population.SetMotion(companion, false);
        }
        _stationCompanionPoses.Clear();
        ShowClassmates();
    }

    private void ShowOutingResult(StationDeparture outing)
    {
        _outingPhase = OutingPhase.Result;
        _outingRemaining = 2;
        var social = ClassSaves.Instance.Social;
        bool group = outing.Action >= 58;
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

        int baseRow = group ? 182 + (outing.Action - 58) * 4 : 150 + (outing.Action - 28) * 4;
        _outingResult = new Control
        {
            Name = "OutingResult",
            MouseFilter = MouseFilterEnum.Ignore
        };
        _activityPresentation!.AddChild(_outingResult);
        AddActivityResultText(_outingResult, baseRow + outcome);
        PlayActivitySound(outcome + 8);
    }

    private static void AddActivityResultText(Control panel, int row)
    {
        if (Assets.Instance.ReadMember("jg2p00_00_00", "jg2_00_00_03.lst") is not { } table)
        {
            return;
        }

        using var reader = new StringReader(CodePagesEncodingProvider.Instance.GetEncoding(932)!.GetString(table));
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
            Position = new Vector2(280, 630),
            Size = new Vector2(984, 72),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        text.AddThemeFontSizeOverride("font_size", 23);
        text.AddThemeConstantOverride("outline_size", 3);
        panel.AddChild(text);
    }
}
