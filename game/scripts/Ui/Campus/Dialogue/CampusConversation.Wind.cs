using Godot;
using AAReborn.Gameplay;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const float WindVerticalRange = 0.2f;
    private const float WindStrengthScale = 0.5f;
    private const float WindStrengthStep = 0.025f;
    private const float GustOpeningWindStrength = 3f;
    private const double WindIntervalSeconds = 0.5;
    private Vector3 _windDirection;
    private float _previousWindStrength;
    private float _targetWindStrength;
    private float _windStrength;
    private double _windElapsed;

    private bool AmbientWindActive => CampusConversationSession.IsOutdoorWindRoom(RoomId) && _session.Action != (int)CampusAction.GustOfWind;

    private void InitializeWind()
    {
        // DEVIATION: original used gameplay draws for visual wind; now it uses presentation draws. Reason: keep frame-driven effects independent of saved NPC decisions.
        var direction = new Vector3(
            CampusRandom.DrawPresentationUnit() * 2 - 1,
            CampusRandom.DrawPresentationUnit() * (2 * WindVerticalRange) - WindVerticalRange,
            CampusRandom.DrawPresentationUnit() * 2 - 1);
        _windDirection = direction == Vector3.Zero ? Vector3.Back : direction.Normalized();
        // AA2 consumes a fourth draw with zero amplitude before seeding both strength endpoints.
        CampusRandom.DrawPresentation();
        _targetWindStrength = CampusRandom.DrawPresentationUnit();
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
            next = (float)next + (double)((CampusRandom.DrawPresentation() & 1) == 0 ? -WindStrengthStep : WindStrengthStep);
        if (next >= 1f - WindStrengthStep)
            next -= WindStrengthStep;
        if (next < WindStrengthStep)
            next += WindStrengthStep;

        return (float)next;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (IsQueuedForDeletion())
            return;

        // DEVIATION: original sets the native conversation gust flag; now the flag applies the existing gust wind sample. Reason: use the managed conversation physics controller.
        if (_phase == Phase.GustOpening || GameSession.Instance.Modules?.GustEnabled == true)
        {
            // AA2's 472290 replaces the ambient wind sample with upward wind for this clip.
            _preview.ApplyConversationWind(Vector3.Up, GustOpeningWindStrength);

            return;
        }

        if (!AmbientWindActive)
            return;

        _preview.ApplyConversationWind(_windDirection, _windStrength);
        // AA2 distributes one wind sample across the scene. Interrupted conversations use two Godot preview worlds.
        _interruptionPreview?.ApplyConversationWind(_windDirection, _windStrength);
    }
}
