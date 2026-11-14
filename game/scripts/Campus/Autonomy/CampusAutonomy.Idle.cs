using Godot;

internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<int, int> _idleSecondaryMilliseconds = [];

    private double IdleDelay(int seat, bool fallen = false, bool suppressTurn = false)
    {
        var choice = CampusIdleRules.Select(Draw, !IsManualPlayer(seat) && !suppressTurn, fallen);
        _idleSecondaryMilliseconds[seat] = choice.SecondaryMs;
        if (choice.TurnStep is > 0 and var step && _actors.TryGetLocation(seat, out var location))
        {
            // 577460 uses float32 degrees[0,45,..315] * float32(7364A8),
            // and retains translation when composing the character matrix.
            float radians = step * 45f * 0.017453292f;
            var basis = location.Pose.Basis * new Basis(Vector3.Up, radians);
            _actors.Move(seat, location.Room, new Transform3D(basis, location.Pose.Origin));
        }

        return choice.DurationMs / 1000.0;
    }
}
