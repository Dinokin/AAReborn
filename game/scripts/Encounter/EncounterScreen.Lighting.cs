using Godot;

public partial class EncounterScreen
{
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
        _lightingPass.ShadowEnabled = direction.LengthSquared() > 0.5f &&
            GameSettings.Instance.GetValue("system", "show_shadows").AsBool();
        if (direction.LengthSquared() > 0.5f)
        {
            _lightingPass.Transform = new Transform3D(Basis.LookingAt(-direction, Vector3.Up), direction * 30);
        }
    }

    public override void _ExitTree()
    {
        _lighting.Source.Changed -= ApplyShadowLight;
    }
}
