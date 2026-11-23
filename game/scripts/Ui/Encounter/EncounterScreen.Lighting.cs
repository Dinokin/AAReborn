using Godot;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Gameplay;
using AAReborn.Settings;

namespace AAReborn.Ui.Encounter;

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
        var shadowTransform = CharacterShadows.DirectionalTransform(_lighting.Source.ShadowDirection);
        _lightingPass.ShadowEnabled = shadowTransform is not null && GameSettings.Instance.GetValue("system", "show_shadows").AsBool();
        if (shadowTransform is { } transform)
            _lightingPass.Transform = transform;
    }

    public override void _ExitTree()
    {
        GameSession.Instance.DetachRenderedEncounter(Session, _modules);
        _motion.DespawnModels();
        GameSettings.Instance.ValueChanged -= ApplyLiveSettings;
        // 483F70 unloads the actor rigs through 514810, which clears their hit effects.
        _liquidMember.Liquid.Clear();
        _lighting.Source.Changed -= ApplyShadowLight;
    }
}
