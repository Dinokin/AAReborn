internal sealed partial class CampusAutonomy
{
    private readonly record struct TeacherSummonsResult(bool Accepted, Routine? Teacher);

    //5959F0 resolves literal seat24 through416A00. It summons the teacher
    //to the observer's room; the observer's escape is a separate command.
    private TeacherSummonsResult PrepareFightTeacherSummons(int observer, int room, NpcReactionChoice choice)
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
        bool supported = activity.State is (int)CampusAiState.Idle or (int)CampusAiState.LocalRoute or (int)CampusAiState.RoomTravel ||
            activity is { State: (int)CampusAiState.NativeTask4, Action: NativeObserverAction106 } or { State: (int)CampusAiState.LookOnly, Action: NativeOperation107 };
        if (activity.CanBeContacted != true || !supported || activity.F79)
        {
            return new(false, null);
        }

        var plan = new NpcPlan((int)CampusAction.None, null, room);
        var teacher = new Routine(ClassSaves.TeacherSeat, plan, running: true);
        _social.RecordFightTeacherSummons();

        return new(true, teacher);
    }
}
