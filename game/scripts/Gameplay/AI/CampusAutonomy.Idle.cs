using Godot;

internal sealed partial class CampusAutonomy
{
    private const float IdleTurnStepDegrees = 45f;
    private const float IdleRadiansPerDegree = 0.017453292f;
    private readonly Dictionary<int, int> _idleSecondaryMilliseconds = [];
    private const int IdlePoseArousedMood = 6;
    private const int IdlePoseMinimumMilliseconds = 30000;
    private const int IdlePoseDelayChoices = 30001;
    private const int IdlePoseVirtueRollChoices = 100;
    private const int IdlePoseAngryMoodAxis = 3;
    private const int IdlePoseCurrentMoodCount = 9;
    private const int IdlePoseAlternativeRollChoices = 10;
    private const int IdlePoseAlternativeThreshold = 3;
    private sealed class IdleGreetingPose
    {
        internal int LastSuccessfulPoseRoom = NoRoutineRoom;
        internal IdleGreetingPhase Phase = IdleGreetingPhase.None;
        internal double Started;
        internal double Until;
        internal double ReactionMilliseconds;
    }
    private readonly Dictionary<int, IdleGreetingPose> _idleGreetingPoses = [];

    private void ClearIdleGreetingPose(int seat)
    {
        if (_idleGreetingPoses.TryGetValue(seat, out var pose))
        {
            pose.Phase = IdleGreetingPhase.None;
        }
    }

    private bool UpdateIdleGreetingPose(int seat)
    {
        if (_routines.ContainsKey(seat) || IsEncounterParticipant(seat))
        {
            ClearIdleGreetingPose(seat);

            return false;
        }

        if (!_idleGreetingPoses.TryGetValue(seat, out var pose))
        {
            return false;
        }

        if (pose.Phase != IdleGreetingPhase.None && _clock >= pose.Until)
        {
            pose.Phase = IdleGreetingPhase.None;
            _actors.SetMotion(seat, false);
        }

        return pose.Phase != IdleGreetingPhase.None;
    }

    private int InitializeIdleGreetingPose(int seat, int duration)
    {
        if (!TryTargetLocation(seat, out var location))
        {
            return duration;
        }

        if (!_idleGreetingPoses.TryGetValue(seat, out var pose))
        {
            pose = new();
            _idleGreetingPoses.Add(seat, pose);
        }
        pose.Phase = IdleGreetingPhase.None;
        if (pose.LastSuccessfulPoseRoom == location.Room || IsManualPlayer(seat))
        {
            return duration;
        }

        var view = ReadPublicPerception(seat);
        bool effectiveMood = CampusSocialRules.AdditionalFlag("everyone_in_mood") || _social.MoodAxis(seat) == IdlePoseArousedMood;
        if (effectiveMood && view.OtherRoomSeats.Length == 0)
        {
            int virtue = _social.Virtue(seat);
            int roll = Draw() % IdlePoseVirtueRollChoices;
            int maximumVirtueRollInclusive = virtue switch
            {
                0 => 99,
                1 => 79,
                2 => 49,
                3 => 19,
                _ => -1,
            };
            if (roll <= maximumVirtueRollInclusive)
            {
                duration = IdlePoseMinimumMilliseconds + Draw() % IdlePoseDelayChoices;
                pose.Phase = IdleGreetingPhase.Observation;
                _actors.SetMotion(seat, false, gesture: CampusGesture.EncounterObservation);
            }
        }

        if (pose.Phase == IdleGreetingPhase.None &&
            _social.CurrentMoodTokenCount(seat, IdlePoseAngryMoodAxis) == IdlePoseCurrentMoodCount &&
            location.Room != _playerLocation().Room && Draw() % IdlePoseAlternativeRollChoices < IdlePoseAlternativeThreshold)
        {
            pose.Phase = IdleGreetingPhase.Alternative;
            _actors.SetMotion(seat, false, gesture: CampusGesture.FightReceive0);
        }

        if (pose.Phase != IdleGreetingPhase.None)
        {
            pose.LastSuccessfulPoseRoom = location.Room;
            pose.Started = _clock;
            pose.Until = _clock + duration / CampusMillisecondsPerSecond;
        }

        return duration;
    }

    private double IdleDelay(int seat, bool fallen = false, bool suppressTurn = false)
    {
        global::System.Func<int> idleDraw = Draw;
        bool allowIdleTurn = !IsManualPlayer(seat) && !suppressTurn;
        var choice = CampusIdleRules.Select(
            idleDraw,
            allowIdleTurn,
            fallen);
        _idleSecondaryMilliseconds[seat] = choice.SecondaryMs;
        if (choice.TurnStep is > 0 and var step && _actors.TryGetLocation(seat, out var location))
        {
            // 577460 uses float32 degrees[0,45,..315] * float32(7364A8),
            // and retains translation when composing the character matrix.
            float radians = step * IdleTurnStepDegrees * IdleRadiansPerDegree;
            var basis = location.Pose.Basis * new Basis(Vector3.Up, radians);
            var actors = _actors;
            var pose = new Transform3D(basis, location.Pose.Origin);
            actors.Move(seat, location.Room, pose);
        }

        int duration = InitializeIdleGreetingPose(seat, choice.DurationMs);

        return duration / CampusMillisecondsPerSecond;
    }
}
