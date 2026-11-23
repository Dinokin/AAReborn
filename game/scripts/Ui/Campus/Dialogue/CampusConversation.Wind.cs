using Godot;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const float WindVerticalRange = 0.2f;
    private const float WindStrengthScale = 0.5f;
    private const float WindStrengthStep = 0.025f;
    private const double WindIntervalSeconds = 0.5;
    private Vector3 _windDirection;
    private float _previousWindStrength;
    private float _targetWindStrength;
    private float _windStrength;
    private double _windElapsed;

    private bool IsOutdoorWindRoom => (CampusRoom)RoomId is CampusRoom.MainGate or CampusRoom.BackStreet or CampusRoom.GymnasiumFront or CampusRoom.CampusRoute
        or CampusRoom.Rooftop or CampusRoom.CafeteriaFront or CampusRoom.Courtyard or CampusRoom.ThirdFloorWalkway or CampusRoom.Pool
        or CampusRoom.AthleticField or CampusRoom.BallSportsFacility or CampusRoom.MartialArtsHallBack or CampusRoom.MartialArtsHallFront or CampusRoom.Station;

    private bool AmbientWindActive => IsOutdoorWindRoom && _session.Action != (int)CampusAction.GustOfWind;

    private void InitializeWind()
    {
        // DEVIATION: original used CRT rand; now the draws use CampusRandom. Reason: the remake shares its gameplay random stream.
        var direction = new Vector3(
            CampusRandom.DrawUnit() * 2 - 1,
            CampusRandom.DrawUnit() * (2 * WindVerticalRange) - WindVerticalRange,
            CampusRandom.DrawUnit() * 2 - 1);
        _windDirection = direction == Vector3.Zero ? Vector3.Back : direction.Normalized();
        // AA2 consumes a fourth draw with zero amplitude before seeding both strength endpoints.
        CampusRandom.Draw();
        _targetWindStrength = CampusRandom.DrawUnit();
        _previousWindStrength = _targetWindStrength;
    }

    private void UpdateWind(double delta)
    {
        if (_windElapsed >= WindIntervalSeconds)
        {
            _previousWindStrength = _targetWindStrength;
            _targetWindStrength = NextWindStrength(_previousWindStrength);
            _windElapsed = 0;
        }

        _windStrength = WindStrengthScale * Mathf.Lerp(_previousWindStrength, _targetWindStrength, (float)(_windElapsed / WindIntervalSeconds));
        // DEVIATION: original counted integer frame milliseconds; now the timer uses Godot's frame delta. Reason: keep wind on the scene clock.
        _windElapsed += delta;
    }

    private static float NextWindStrength(float strength)
    {
        const float midpoint = 0.5f;
        double remaining = 1d - strength;
        double next = strength >= midpoint ? strength - 2 * remaining * remaining : (2d * strength + 1) * strength;
        if (Math.Abs(next - strength) < WindStrengthStep)
            next = (float)next + (double)((CampusRandom.Draw() & 1) == 0 ? -WindStrengthStep : WindStrengthStep);
        if (next >= 1f - WindStrengthStep)
            next -= WindStrengthStep;
        if (next < WindStrengthStep)
            next += WindStrengthStep;

        return (float)next;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (!AmbientWindActive || IsQueuedForDeletion())
            return;

        _preview.ApplyConversationWind(_windDirection, _windStrength);
        // AA2 distributes one wind sample across the scene. Interrupted conversations use two Godot preview worlds.
        _interruptionPreview?.ApplyConversationWind(_windDirection, _windStrength);
    }
}
