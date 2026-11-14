using Godot;

internal sealed partial class CampusAutonomy
{
    private const float IdleTurnStepDegrees = 45f;
    private const float IdleRadiansPerDegree = 0.017453292f;
    private readonly Dictionary<int, int> _idleSecondaryMilliseconds = [];

    private double IdleDelay(int seat, bool fallen = false, bool suppressTurn = false)
    {
        global::System.Func<int> computedDraw = Draw;
        bool computedAllowTurn = !IsManualPlayer(seat) && !suppressTurn;
        var choice = CampusIdleRules.Select(
            computedDraw,
            computedAllowTurn,
            fallen);
        _idleSecondaryMilliseconds[seat] = choice.SecondaryMs;
        if (choice.TurnStep is > 0 and var step && _actors.TryGetLocation(seat, out var location))
        {
            // 577460 uses float32 degrees[0,45,..315] * float32(7364A8),
            // and retains translation when composing the character matrix.
            float radians = step * IdleTurnStepDegrees * IdleRadiansPerDegree;
            var basis = location.Pose.Basis * new Basis(Vector3.Up, radians);
            var actors = _actors;
            var pose = new Transform3D(basis, location.Pose.Origin);
            actors.Move(seat, location.Room, pose);
        }

        return choice.DurationMs / CampusMillisecondsPerSecond;
    }
}
