public partial class CampusPopulation
{
    // Preserve the native gesture index already selected by the controller.
    internal int? NativeGesture(int actorSeat)
    {
        return _motions.TryGetValue(actorSeat, out var motion) &&
        motion.Gesture is { } gesture ? (int)gesture : null;
    }

    internal CampusControllerMotion ControllerMotion(int actorSeat)
    {
        return _motions.TryGetValue(actorSeat, out var motion) ? new(motion.Walking, motion.Running, motion.Rate) : new(false, false, 1);
    }
}
