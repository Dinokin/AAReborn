internal sealed partial class CampusAutonomy
{
    private readonly record struct TeacherSummonsResult(bool Accepted, Routine? Teacher);

    //5959F0 resolves literal seat24 through416A00. It summons the teacher
    //to the observer's room; the observer's escape is a separate command.
    private TeacherSummonsResult PrepareFightTeacherSummons(int observer, int observerRoom, NpcReactionChoice choice)
    {
        if (observer == ClassSaves.TeacherSeat || choice.TargetSeat == ClassSaves.TeacherSeat || choice.OtherSeat == ClassSaves.TeacherSeat ||
            !_class.Roster.ContainsKey(ClassSaves.TeacherSeat) || IsManualPlayer(ClassSaves.TeacherSeat))
        {
            return new(true, null);
        }

        var activity = ReadAiActivity(ClassSaves.TeacherSeat);
        if (activity.CanBeContacted == false)
        {
            return new(true, null);
        }
        //595310 admits normal0/1/2, explicitly exempts106 from its task4
        //exclusion, and allows107's look-only task8. Typed eligibility retains
        //the independently verified physical/desired-state and flag gates.
        bool teacherActivitySupported = activity.AiState is (int)CampusAiState.Idle or (int)CampusAiState.LocalRoute or (int)CampusAiState.RoomTravel ||
            activity is { AiState: (int)CampusAiState.TargetTracking, ActionId: StalkAction } or { AiState: (int)CampusAiState.LookOnly, ActionId: StalkFromAfarAction };
        if (activity.CanBeContacted != true || !teacherActivitySupported || activity.IsEncounterActive)
        {
            return new(false, null);
        }

        var teacherTravelPlan = new NpcPlan((int)CampusAction.None, null, observerRoom);
        var teacher = new Routine(ClassSaves.TeacherSeat, teacherTravelPlan, running: true);
        _social.RecordFightTeacherSummons();

        return new(true, teacher);
    }
}
