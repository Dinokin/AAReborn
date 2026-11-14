internal sealed partial class CampusAutonomy
{
    //5959F0 resolves literal seat24 through416A00. It summons the teacher
    //to the observer's room; the observer's escape is a separate command.
    private bool PrepareFightTeacherSummons(
        int observer,
        int room,
        NpcReactionChoice choice,
        out Routine? teacher)
    {
        teacher = null;
        if (observer == 24 || choice.TargetSeat == 24 || choice.OtherSeat == 24 ||
            !_class.Roster.ContainsKey(24) || IsManualPlayer(24))
        {
            return true;
        }

        var activity = ReadAiActivity(24);
        if (activity.CanBeContacted == false)
        {
            return true;
        }
        //595310 admits normal0/1/2, explicitly exempts106 from its task4
        //exclusion, and allows107's look-only task8. Typed eligibility retains
        //the independently verified physical/desired-state and flag gates.
        bool supported = activity.State is 0 or 1 or 2 ||
            activity is { State: 4, Action: 106 } or { State: 8, Action: 107 };
        if (activity.CanBeContacted != true || !supported || activity.F79)
        {
            return false;
        }

        teacher = new Routine(24, new NpcPlan(-1, null, room), running: true);
        _social.RecordFightTeacherSummons();

        return true;
    }
}
