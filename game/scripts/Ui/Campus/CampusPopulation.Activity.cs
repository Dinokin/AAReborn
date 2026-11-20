public partial class CampusPopulation
{
    // Preserve the native gesture index already selected by the controller.
    internal int? NativeGesture(int actorSeat)
    {
        return _world.Motion(actorSeat).Gesture is { } gesture ? (int)gesture : null;
    }

    internal int? NativePairedGesture(int actorSeat, int partnerSeat, int action)
    {
        var actor = _world.Motion(actorSeat);
        var partner = _world.Motion(partnerSeat);

        return actor.Action == action && actor.Partner == partnerSeat && partner.Action == action && partner.Partner == actorSeat &&
            actor.Gesture is { } gesture ? (int)gesture : null;
    }

    internal CampusControllerMotion ControllerMotion(int actorSeat)
    {
        var motion = _world.Motion(actorSeat);

        return new(motion.Walking, motion.Running, motion.Rate);
    }
}
