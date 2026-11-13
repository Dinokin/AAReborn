public partial class CampusPopulation
{
    // Preserve the native gesture index already selected by the controller.
    internal int? NativeGesture(int seat)
    {
        return _motions.TryGetValue(seat, out var motion) &&
        motion.Gesture is { } gesture ? (int)gesture : null;
    }

    internal (bool Walking, bool Running, float Rate) ControllerMotion(int seat)
    {
        return _motions.TryGetValue(seat, out var motion) ? (motion.Walking, motion.Running, motion.Rate) : (false, false, 1);
    }
}
