public partial class CampusPopulation
{
    // Preserve the native gesture index already selected by the controller.
    internal int? NativeGesture(int actorSeat)
    {
        return _world.Motion(actorSeat).Gesture is { } gesture ? (int)gesture : null;
    }

    internal CampusControllerMotion ControllerMotion(int actorSeat)
    {
        var motion = _world.Motion(actorSeat);

        return new(motion.Walking, motion.Running, motion.Rate);
    }
}
