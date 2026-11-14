using Godot;

public partial class CharacterPreview
{
    // Owners select their native profile explicitly. Null keeps the previous
    // material defaults and 20-degree shadow pass, including for L00 rollback.
    internal int? LightingProfile
    {
        get; set;
    }
    private readonly DirectionalLight3D _lightingPass = CharacterShadows.CreateLight();
    private CharacterLightingState? _lighting;
    private int? _loadedLightingProfile;

    private CharacterLightingBinding? PrepareLighting(bool freshSpawn)
    {
        if (LightingProfile is not { } selector)
        {
            _lighting = null;
            _loadedLightingProfile = null;
            _lightingPass.Transform = new Transform3D(new Basis(Vector3.Right, Mathf.DegToRad(-20)),
                new Vector3(0, 0.34202006f, 0.93969256f) * 30);
            _lightingPass.ShadowEnabled = GameSettings.Instance?.GetValue("system", "show_shadows").AsBool() ?? true;

            return null;
        }

        // Native Show performs a fresh Spawn; wardrobe Update retains the XL
        // state even when our renderer rebuilds meshes for the changed outfit.
        if (freshSpawn || _lighting is null || _loadedLightingProfile != selector)
        {
            _lighting = CharacterLightingState.Load(selector);
            _loadedLightingProfile = selector;
        }
        var direction = _lighting.ShadowDirection;
        _lightingPass.ShadowEnabled = direction.LengthSquared() > 0.5f &&
            (GameSettings.Instance?.GetValue("system", "show_shadows").AsBool() ?? true);
        if (direction.LengthSquared() > 0.5f)
        {
            _lightingPass.Transform = new Transform3D(Basis.LookingAt(-direction, Vector3.Up), direction * 30);
        }

        return new(_lighting, _lighting);
    }
}
