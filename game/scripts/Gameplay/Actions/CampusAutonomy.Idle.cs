using Godot;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const float IdleTurnStepDegrees = 45f;
    private const float IdleRadiansPerDegree = 0.017453292f;
    private readonly Dictionary<int, int> _idleSecondaryMilliseconds = [];
    private const int IdlePoseArousedMood = 6;
    private const int IdlePoseAngryMoodAxis = 3;
    private const int IdlePoseCurrentMoodCount = 9;

    internal sealed record IdleGreetingPose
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
        if (!_idleGreetingPoses.TryGetValue(seat, out var pose) || pose.Phase == IdleGreetingPhase.None)
            return;

        var ownedGesture = IdleGreetingGesture(pose.Phase);
        var motion = _world.Motion(seat);
        pose.Phase = IdleGreetingPhase.None;

        if (ownedGesture.HasValue && motion is { Action: (int)CampusAction.None, Partner: NoActivitySeat } && motion.Gesture == ownedGesture)
            _world.SetMotion(seat, motion with { Gesture = null });
    }

    private bool UpdateIdleGreetingPose(int seat, bool reserved)
    {
        if (_routines.ContainsKey(seat) || IsEncounterParticipant(seat))
        {
            ClearIdleGreetingPose(seat);

            return false;
        }

        if (!reserved && _social.ActorAt(seat)?.RequestedIdlePose.HasValue == true)
        {
            var motion = _world.Motion(seat);
            var phase = _idleGreetingPoses.GetValueOrDefault(seat)?.Phase ?? IdleGreetingPhase.None;
            if (motion is (false, false) { Action: (int)CampusAction.None, Partner: NoActivitySeat } &&
                (motion.Gesture is null || motion.Gesture == IdleGreetingGesture(phase)))
            {
                var remaining = (int)(Math.Max(0, _ready.GetValueOrDefault(seat) - _clock) * CampusMillisecondsPerSecond);
                InitializeIdleGreetingPose(seat, remaining);
            }
        }

        if (!_idleGreetingPoses.TryGetValue(seat, out var pose))
            return false;

        if (pose.Phase != IdleGreetingPhase.None && _clock >= pose.Until)
            ClearIdleGreetingPose(seat);

        return pose.Phase != IdleGreetingPhase.None;
    }

    private int InitializeIdleGreetingPose(int seat, int duration)
    {
        ClearIdleGreetingPose(seat);
        if (!TryTargetLocation(seat, out var location) || IsManualPlayer(seat))
            return duration;

        if (!_idleGreetingPoses.TryGetValue(seat, out var pose))
        {
            pose = new IdleGreetingPose();
            _idleGreetingPoses.Add(seat, pose);
        }

        if (_social.ActorAt(seat) is { RequestedIdlePose: { } requested } actor)
        {
            actor.RequestedIdlePose = null;
            if (requested == IdleGreetingPhase.Observation)
                duration = CampusIdleRules.SoloPoseDuration(Draw);

            StartIdleGreetingPose(seat, location.Room, requested, duration);

            return duration;
        }

        if (pose.LastSuccessfulPoseRoom == location.Room)
            return duration;

        var view = ReadPublicPerception(seat);
        var effectiveMood = CampusSocialRules.AdditionalFlag("everyone_in_mood") || _social.MoodAxis(seat) == IdlePoseArousedMood;
        if (CampusIdleRules.SelectGreetingPose(effectiveMood && view.OtherRoomSeats.Length == 0, ReadVirtue, AngryAwayFromPlayer, Draw) is { } choice)
        {
            duration = choice.DurationMs ?? duration;
            StartIdleGreetingPose(seat, location.Room, choice.Phase, duration);
        }

        return duration;

        int ReadVirtue()
        {
            return _social.Virtue(seat);
        }

        bool AngryAwayFromPlayer()
        {
            return _social.CurrentMoodTokenCount(seat, IdlePoseAngryMoodAxis) == IdlePoseCurrentMoodCount && location.Room != _callbacks.PlayerLocation().Room;
        }
    }

    private void StartIdleGreetingPose(int seat, int room, IdleGreetingPhase phase, int duration)
    {
        if (phase == IdleGreetingPhase.None)
            return;

        var pose = _idleGreetingPoses[seat];
        pose.Phase = phase;
        pose.Started = _clock;
        pose.Until = _clock + duration / CampusMillisecondsPerSecond;
        if (IdleGreetingGesture(phase) is { } gesture)
        {
            pose.LastSuccessfulPoseRoom = room;
            _world.SetMotion(seat, new CampusActorMotion(false) { Gesture = gesture });
        }
    }

    private static CampusGesture? IdleGreetingGesture(IdleGreetingPhase phase)
    {
        return phase switch
        {
            IdleGreetingPhase.Observation => CampusGesture.SoloEncounter,
            IdleGreetingPhase.Alternative => CampusGesture.FightReceive0,
            IdleGreetingPhase.None => null,
            _ => null
        };
    }

    private double IdleDelay(int seat, bool fallen = false, bool suppressTurn = false)
    {
        var idleDraw = Draw;
        var allowIdleTurn = !IsManualPlayer(seat) && !suppressTurn;
        var choice = CampusIdleRules.Select(idleDraw, allowIdleTurn, fallen);
        _idleSecondaryMilliseconds[seat] = choice.SecondaryMs;
        if (choice.TurnStep is { } step)
            TurnActorInPlace(seat, step);

        var duration = InitializeIdleGreetingPose(seat, choice.DurationMs);

        return duration / CampusMillisecondsPerSecond;
    }

    private void TurnActorInPlace(int seat, int step)
    {
        if (step == 0 || !TryTargetLocation(seat, out var location))
            return;

        // 577460 composes the turn with the actor's current basis and keeps their position.
        var radians = step * IdleTurnStepDegrees * IdleRadiansPerDegree;
        var basis = location.Pose.Basis * new Basis(Vector3.Up, radians);
        var pose = new Transform3D(basis, location.Pose.Origin);
        if (_world.Location(seat).HasValue)
            _world.Move(seat, location.Room, pose);
        else
            _world.SetPlayerPose(pose);
    }
}
