using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const float IdleTurnStepDegrees = 45f;
    private const float IdleRadiansPerDegree = 0.017453292f;
    private const int IdlePoseArousedMood = 6;
    private const int IdlePoseAngryMoodAxis = 3;
    private const int IdlePoseCurrentMoodCount = 9;

    private readonly Dictionary<int, IdleGreetingPose> _idleGreetingPoses = [];
    private readonly Dictionary<int, int> _idleSecondaryMilliseconds = [];

    private void ClearIdleGreetingPose(int seat)
    {
        if (!_idleGreetingPoses.TryGetValue(seat, out IdleGreetingPose? pose) || pose.Phase == IdleGreetingPhase.None)
            return;

        CampusGesture? ownedGesture = IdleGreetingGesture(pose.Phase);
        CampusActorMotion motion = _world.Motion(seat);
        pose.Phase = IdleGreetingPhase.None;

        if (ownedGesture.HasValue && motion is { Action: (int)CampusAction.None, Partner: NoActivitySeat } && motion.Gesture == ownedGesture)
            _world.SetMotion(seat, motion with
            {
                Gesture = null
            });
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
            CampusActorMotion motion = _world.Motion(seat);
            IdleGreetingPhase phase = _idleGreetingPoses.GetValueOrDefault(seat)?.Phase ?? IdleGreetingPhase.None;

            if (motion is (false, false) { Action: (int)CampusAction.None, Partner: NoActivitySeat } && (motion.Gesture is null || motion.Gesture == IdleGreetingGesture(phase)))
            {
                var remaining = (int)(Math.Max(0, _ready.GetValueOrDefault(seat) - Clock) * CampusMillisecondsPerSecond);
                InitializeIdleGreetingPose(seat, remaining);
            }
        }

        if (!_idleGreetingPoses.TryGetValue(seat, out IdleGreetingPose? pose))
            return false;

        if (pose.Phase != IdleGreetingPhase.None && Clock >= pose.Until)
            ClearIdleGreetingPose(seat);

        return pose.Phase != IdleGreetingPhase.None;
    }

    private int InitializeIdleGreetingPose(int seat, int duration)
    {
        ClearIdleGreetingPose(seat);

        if (!TryTargetLocation(seat, out CampusActorLocation location) || IsManualPlayer(seat))
            return duration;

        if (!_idleGreetingPoses.TryGetValue(seat, out IdleGreetingPose? pose))
        {
            pose = new IdleGreetingPose();
            _idleGreetingPoses.Add(seat, pose);
        }

        if (_social.ActorAt(seat) is { RequestedIdlePose: { } requested } actor)
        {
            actor.RequestedIdlePose = null;

            if (requested == IdleGreetingPhase.Observation)
                duration = CampusIdleRules.SoloPoseDuration(_draw);

            StartIdleGreetingPose(seat, location.Room, requested, duration);

            return duration;
        }

        if (pose.LastSuccessfulPoseRoom == location.Room)
            return duration;

        bool alone = !OtherRoomSeats(seat).Any();
        bool effectiveMood = CampusSocialRules.AdditionalFlag("everyone_in_mood") || _social.MoodAxis(seat) == IdlePoseArousedMood;

        if (CampusIdleRules.SelectGreetingPose(effectiveMood && alone, ReadVirtue, AngryAwayFromPlayer, _draw) is { } choice)
        {
            duration = choice.DurationMs ?? duration;
            StartIdleGreetingPose(seat, location.Room, choice.Phase, duration);
        }

        return duration;

        int ReadVirtue() => _social.Virtue(seat);

        bool AngryAwayFromPlayer() => _social.CurrentMoodTokenCount(seat, IdlePoseAngryMoodAxis) == IdlePoseCurrentMoodCount && location.Room != _callbacks.PlayerLocation().Room;
    }

    private void StartIdleGreetingPose(int seat, int room, IdleGreetingPhase phase, int duration)
    {
        if (phase == IdleGreetingPhase.None)
            return;

        IdleGreetingPose pose = _idleGreetingPoses[seat];
        pose.Phase = phase;
        pose.Started = Clock;
        pose.Until = Clock + duration / CampusMillisecondsPerSecond;

        if (IdleGreetingGesture(phase) is { } gesture)
        {
            pose.LastSuccessfulPoseRoom = room;

            _world.SetMotion(seat, new CampusActorMotion(false)
            {
                Gesture = gesture
            });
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
        bool allowIdleTurn = !IsManualPlayer(seat) && !suppressTurn;
        CampusIdleChoice choice = CampusIdleRules.Select(_draw, allowIdleTurn, fallen);
        _idleSecondaryMilliseconds[seat] = choice.SecondaryMs;

        if (choice.TurnStep is { } step)
            TurnActorInPlace(seat, step);

        int duration = InitializeIdleGreetingPose(seat, choice.DurationMs);

        return duration / CampusMillisecondsPerSecond;
    }

    private void TurnActorInPlace(int seat, int step)
    {
        if (step == 0 || !TryTargetLocation(seat, out CampusActorLocation location))
            return;

        // 577460 composes the turn with the actor's current basis and keeps their position.
        float radians = step * IdleTurnStepDegrees * IdleRadiansPerDegree;
        Basis basis = location.Pose.Basis * new Basis(Vector3.Up, radians);
        var pose = new Transform3D(basis, location.Pose.Origin);

        if (_world.Location(seat).HasValue)
            _world.Move(seat, location.Room, pose);
        else
            _world.SetPlayerPose(pose);
    }

    internal sealed record IdleGreetingPose
    {
        internal int LastSuccessfulPoseRoom = NoRoutineRoom;
        internal IdleGreetingPhase Phase = IdleGreetingPhase.None;
        internal double ReactionMilliseconds;
        internal double Started;
        internal double Until;
    }
}