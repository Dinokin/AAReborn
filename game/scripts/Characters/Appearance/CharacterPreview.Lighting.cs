using Godot;

public partial class CharacterPreview
{
    private const float DefaultShadowPitchDegrees = -20;
    private const float ShadowLightDistance = 30;
    private const float MinimumShadowDirectionSquared = 0.5f;
    private static readonly Vector3 DefaultShadowDirection = new(0, 0.34202006f, 0.93969256f);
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
            float shadowPitch = Mathf.DegToRad(DefaultShadowPitchDegrees);
            var shadowBasis = new Basis(Vector3.Right, shadowPitch);
            var shadowPosition = DefaultShadowDirection * ShadowLightDistance;
            _lightingPass.Transform = new Transform3D(shadowBasis, shadowPosition);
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
        _lightingPass.ShadowEnabled = direction.LengthSquared() > MinimumShadowDirectionSquared &&
            (GameSettings.Instance?.GetValue("system", "show_shadows").AsBool() ?? true);
        if (direction.LengthSquared() > MinimumShadowDirectionSquared)
        {
            var lookDirection = -direction;
            var shadowBasis = Basis.LookingAt(lookDirection, Vector3.Up);
            var shadowPosition = direction * ShadowLightDistance;
            _lightingPass.Transform = new Transform3D(shadowBasis, shadowPosition);
        }

        return new(_lighting, _lighting);
    }
}
