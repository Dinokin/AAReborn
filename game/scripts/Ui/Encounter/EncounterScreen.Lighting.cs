using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Settings;
using Godot;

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

    public override void _ExitTree()
    {
        foreach (EncounterSpeaker speaker in _encounterSpeakers)
            DiscardQueuedEncounterVoices(speaker);

        GameSettings.Instance.ValueChanged -= ApplyLiveSettings;
        // 483F70 unloads the actor rigs through 514810, which clears their hit effects.
        _actors.Initiator.Liquid.Clear();
        _actors.Recipient.Liquid.Clear();
        _lighting.Source.Changed -= ApplyShadowLight;
    }
}