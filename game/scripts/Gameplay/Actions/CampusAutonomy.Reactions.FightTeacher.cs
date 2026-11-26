using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    // 5959F0 is an optional teacher summons within 592D80's escape command.
    private Routine? PrepareFightTeacherSummons(int observer, int observerRoom, NpcReactionChoice choice)
    {
        if (observer == GameSession.TeacherSeat || choice.TargetSeat == GameSession.TeacherSeat || choice.OtherSeat == GameSession.TeacherSeat ||
            !_class.Roster.ContainsKey(GameSession.TeacherSeat) || IsManualPlayer(GameSession.TeacherSeat))
            return null;

        var activity = ReadAiActivity(GameSession.TeacherSeat);
        if (activity.CanBeContacted == false)
            return null;

        // 595310 admits task 3 under the ordinary approach interruption guards.
        bool canRedirectApproach = CanReactDuringContactPursuit(activity) && activity.RoomId is >= 0 and < PublicActivityRoomLimit;
        bool canRedirectContactableTeacher = activity.CanBeContacted == true &&
            (activity.AiState is (int)CampusAiState.Idle or (int)CampusAiState.LocalRoute or (int)CampusAiState.RoomTravel ||
             activity is { AiState: (int)CampusAiState.TargetTracking, ActionId: StalkAction } or { AiState: (int)CampusAiState.LookOnly, ActionId: StalkFromAfarAction });
        if (activity.IsEncounterActive || !(canRedirectApproach || canRedirectContactableTeacher))
            return null;

        var teacherTravelPlan = new NpcPlan((int)CampusAction.None, null, observerRoom);
        var teacher = new Routine(GameSession.TeacherSeat, teacherTravelPlan, running: true);
        _social.RecordFightTeacherSummons();

        return teacher;
    }
}
