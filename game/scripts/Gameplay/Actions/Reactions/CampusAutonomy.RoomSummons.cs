using AAReborn.Content.Original;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    // 5959F0 is an optional teacher summons within 592D80's escape command.
    private bool PrepareFightTeacherSummons(int observer, NpcReactionChoice choice)
    {
        if (observer == GameSession.TeacherSeat || choice.TargetSeat == GameSession.TeacherSeat || choice.OtherSeat == GameSession.TeacherSeat || !_class.Roster.ContainsKey(GameSession.TeacherSeat) || IsManualPlayer(GameSession.TeacherSeat))
            return false;

        CampusAiActivity activity = ReadAiActivity(GameSession.TeacherSeat);

        if (activity.CanBeContacted == false)
            return false;

        // 595310 admits task 3 under the ordinary approach interruption guards.
        bool canRedirectApproach = CanReactDuringContactPursuit(activity) && activity.RoomId is >= 0 and < CampusRoomId.PublicRoomCount;
        bool canRedirectContactableTeacher = activity.CanBeContacted == true && (activity.AiState is (int)CampusAiState.Idle or (int)CampusAiState.LocalRoute or (int)CampusAiState.RoomTravel || activity is { AiState: (int)CampusAiState.TargetTracking, ActionId: (int)CampusAction.Stalk } or { AiState: (int)CampusAiState.LookOnly, ActionId: (int)CampusAction.StalkFromAfar });

        if (activity.IsEncounterActive || !(canRedirectApproach || canRedirectContactableTeacher))
            return false;

        _social.RecordFightTeacherSummons();

        return true;
    }

    private void QueueRoomSummons(int seat, int destinationRoom, bool prepareRoute)
    {
        _encounterRoleFlags.Remove(seat);
        _encounterContinuations.Remove(seat);

        if (_world.Location(seat) is { } location && location.Room == destinationRoom)
        {
            AcceptSameRoomSummons(seat);

            return;
        }

        var routine = new Routine(seat, new NpcPlan((int)CampusAction.None, null, destinationRoom), true);

        if (!prepareRoute || !PrepareLeg(routine))
            routine.Stage = RoutineStage.PendingRoute;

        _routines[seat] = routine;
    }

    private void AcceptSameRoomSummons(int seat)
    {
        // 573E20 consumes a request for the current room without initializing a path.
        if (!_routines.TryGetValue(seat, out Routine? routine))
        {
            _ready[seat] = Clock;

            if (_idleGreetingPoses.TryGetValue(seat, out IdleGreetingPose? pose))
                pose.Until = Clock;

            return;
        }

        routine.SummonsEndsMovement = routine.Stage is RoutineStage.Local or RoutineStage.Approach or RoutineStage.Following or RoutineStage.PendingRoute || UsesPublicContactPursuit(routine) || routine.OrdinaryLink is { ActualTask: (int)OrdinaryLinkTask.Following };

        if (routine.OrdinaryLink is { ActualTask: (int)OrdinaryLinkTask.Travel } travel)
            routine.Plan = new NpcPlan((int)CampusAction.None, null, travel.Destination);
        else
            routine.Plan = new NpcPlan((int)CampusAction.None, routine.Plan.TargetSeat, routine.Plan.Room);

        routine.MotionActionId = (int)CampusAction.None;
        routine.RoomReaction = false;
        CampusActorMotion motion = _world.Motion(seat);

        if (motion.Action != (int)CampusAction.None)
            _world.SetMotion(seat, motion with
            {
                Action = (int)CampusAction.None
            });
    }
}