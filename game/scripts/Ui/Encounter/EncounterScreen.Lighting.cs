using Godot;

public partial class EncounterScreen
{
    private const float MinimumShadowDirectionLengthSquared = 0.5f;
    private const float ShadowLightDistance = 30;
    private EncounterLighting _lighting = null!;
    private DirectionalLight3D _lightingPass = null!;

    private void RotateLighting()
    {
        _lighting.Rotate(_prop is not null);
        ApplyShadowLight();
    }

    private void ApplyShadowLight()
    {
        var direction = _lighting.Source.ShadowDirection;
        _lightingPass.ShadowEnabled = direction.LengthSquared() > MinimumShadowDirectionLengthSquared &&
            GameSettings.Instance.GetValue("system", "show_shadows").AsBool();
        if (direction.LengthSquared() > MinimumShadowDirectionLengthSquared)
        {
            global::Godot.Vector3 shadowLookDirection = -direction;
            var basis = Basis.LookingAt(shadowLookDirection, Vector3.Up);
            var origin = direction * ShadowLightDistance;
            _lightingPass.Transform = new Transform3D(basis, origin);
        }
    }

    public override void _ExitTree()
    {
        EndModuleEncounter();
        _motion.DespawnModels();
        GameSettings.Instance.ValueChanged -= ApplyLiveSettings;
        // 483F70 unloads the actor rigs through 514810, which clears their hit effects.
        _liquidMember.Liquid.Clear();
        _lighting.Source.Changed -= ApplyShadowLight;
    }
}
