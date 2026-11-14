public partial class CampusPopulation
{
    // Preserve the native gesture index already selected by the controller.
    internal int? NativeGesture(int seat)
    {
        return _motions.TryGetValue(seat, out var motion) &&
        motion.Gesture is { } gesture ? (int)gesture : null;
    }

    internal CampusControllerMotion ControllerMotion(int seat)
    {
        return _motions.TryGetValue(seat, out var motion) ? new(motion.Walking, motion.Running, motion.Rate) : new(false, false, 1);
    }
}
