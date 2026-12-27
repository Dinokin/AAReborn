using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.HighDetail.Encounter;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Settings;
using Godot;
using CharacterShadows = AAReborn.Rendering.Characters.Shared.Materials.CharacterShadows;

namespace AAReborn.Ui.Encounter;

public partial class EncounterScreen
{
    private EncounterLighting _lighting = null!;
    private DirectionalLight3D _lightingPass = null!;

    private void RotateLighting()
    {
        _lighting.Rotate(_prop is not null);
    }

    private void ApplyShadowLight()
    {
        Transform3D? shadowTransform = CharacterShadows.DirectionalTransform(_lighting.Source.ShadowDirection);
        _lightingPass.ShadowEnabled = shadowTransform is not null && GameSettings.ShadowsEnabled;

        if (shadowTransform is { } transform)
            _lightingPass.Transform = transform;
    }
}