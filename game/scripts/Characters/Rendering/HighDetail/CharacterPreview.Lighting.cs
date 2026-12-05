using Godot;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Settings;

namespace AAReborn.Characters.Rendering.HighDetail;

public partial class CharacterPreview
{
    private const float AccessoryAmbientEnergy = 0.65f;

    internal static void ConfigureAccessoryLighting(Godot.Environment environment)
    {
        environment.AmbientLightSource = Godot.Environment.AmbientSource.Color;
        environment.AmbientLightColor = Colors.White;
        environment.AmbientLightEnergy = AccessoryAmbientEnergy;
        environment.AmbientLightSkyContribution = 0;
        environment.ReflectedLightSource = Godot.Environment.ReflectionSource.Sky;
        environment.Sky = new Sky
        {
            RadianceSize = Sky.RadianceSizeEnum.Size64,
            SkyMaterial = new ProceduralSkyMaterial
            {
                SkyTopColor = Colors.White,
                SkyHorizonColor = Colors.LightGray,
                GroundHorizonColor = Colors.LightGray,
                GroundBottomColor = Colors.DimGray
            }
        };
    }

    // Owners select their native profile explicitly. Null keeps the previous
    // material defaults and 20-degree shadow pass, including for L00 rollback.
    internal int? LightingProfile
    {
        get; set;
    }
    private CharacterLightingState? _lighting;
    private int? _loadedLightingProfile;

    private CharacterLightingBinding? PrepareLighting(bool freshSpawn)
    {
        if (LightingProfile is not { } selector)
        {
            _lighting = null;
            _loadedLightingProfile = null;
            _lightingPass.Transform = CharacterShadows.DefaultDirectionalTransform();
            _lightingPass.ShadowEnabled = GameSettings.ShadowsEnabled;

            return null;
        }

        // Native Show performs a fresh Spawn; wardrobe Update retains the XL
        // state even when our renderer rebuilds meshes for the changed outfit.
        if (freshSpawn || _lighting is null || _loadedLightingProfile != selector)
        {
            _lighting = CharacterLightingState.Load(selector);
            _loadedLightingProfile = selector;
        }
        var shadowTransform = CharacterShadows.DirectionalTransform(_lighting.ShadowDirection);
        // Authored conversation receivers sample the contact map. The directional map adds a second shadow pass on Android.
        _lightingPass.ShadowEnabled = shadowTransform is not null &&
            !(_conversation && OS.HasFeature("android")) &&
            GameSettings.ShadowsEnabled;
        if (shadowTransform is { } transform)
            _lightingPass.Transform = transform;

        return new(_lighting, _lighting);
    }
}
