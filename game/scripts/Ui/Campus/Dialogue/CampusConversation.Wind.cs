using AAReborn.Characters.Rendering.Shared;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using Godot;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const float WindVerticalRange = 0.2f;
    private const float GustOpeningWindStrength = 3f;
    private Vector3 _windDirection;
    private NativePlayback.Wind _wind;
    private float _windStrength;

    private bool AmbientWindActive => CampusConversationSession.IsOutdoorWindRoom(RoomId) && _session.Action != (int)CampusAction.GustOfWind;

    private void InitializeWind()
    {
        var direction = new Vector3(CampusRandom.DrawUnit() * 2 - 1, CampusRandom.DrawUnit() * (2 * WindVerticalRange) - WindVerticalRange, CampusRandom.DrawUnit() * 2 - 1);
        _windDirection = direction == Vector3.Zero ? Vector3.Back : direction.Normalized();
        // AA2 consumes a fourth draw with zero amplitude before seeding both strength endpoints.
        CampusRandom.Draw();
        _wind.Target = CampusRandom.DrawUnit();
        _wind.Previous = _wind.Target;
    }

    private void UpdateWind(double delta)
    {
        // DEVIATION: original counted integer frame milliseconds. Use Godot delta to stay on the scene clock.
        _windStrength = _wind.Advance(delta);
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