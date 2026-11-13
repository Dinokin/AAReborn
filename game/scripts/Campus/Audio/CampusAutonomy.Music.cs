internal sealed partial class CampusAutonomy
{
    internal (int Stage, int Action) MusicActivity(int seat)
    {
        // Native major state7 means an executing interaction. Our Stage enum
        // has a different order; waiting/travel must not trigger fight music.
        var active = ActiveConversation(seat);
        if (active is not null)
        {
            return (7, active.MotionAction);
        }

        if (_routines.TryGetValue(seat, out var routine))
        {
            return (routine.Stage == Stage.Acting ? 7 : 0, routine.MotionAction);
        }

        return (0, -1);
    }
}
