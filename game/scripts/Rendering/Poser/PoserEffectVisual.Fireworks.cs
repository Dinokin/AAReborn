using AAReborn.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserEffectVisual
{
    private const string FireworkShader = "res://game/shaders/poser_fireworks.gdshader";
    private const float LaunchFraction = .29f;
    private const float InitialShotFraction = .51f;
    private static readonly StringName ShotPhaseUniform = "shot_phase";
    private static readonly StringName ShotIndexUniform = "shot_index";
    private int _quadsPerSpark;
    private MeshInstance3D? _sparklerWire;
    private MeshInstance3D? _sparklerCoating;

    private static int QuadsPerSpark(PoserEffectKind kind)
    {
        return kind switch
        {
            PoserEffectKind.Embers => 1,
            PoserEffectKind.HandheldSparkler => 3,
            PoserEffectKind.Fountain => 5,
            PoserEffectKind.Peony or PoserEffectKind.Ring => 6,
            PoserEffectKind.Willow => 10,
            PoserEffectKind.Rain or PoserEffectKind.Fire or PoserEffectKind.Sparkles or PoserEffectKind.Snow or PoserEffectKind.Fireflies or PoserEffectKind.Fog or PoserEffectKind.Mist or PoserEffectKind.Smoke => 0,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private void BuildSparklerWire()
    {
        var cylinder = new CylinderMesh { Height = 1, TopRadius = 1, BottomRadius = 1, RadialSegments = 8, Rings = 0 };
        _sparklerWire = new MeshInstance3D { Mesh = cylinder, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("aeb2b8"), Metallic = .55f, Roughness = .43f } };
        _sparklerCoating = new MeshInstance3D { Mesh = cylinder, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("655d57"), Roughness = .91f } };
        AddChild(_sparklerWire);
        AddChild(_sparklerCoating);
    }

    private void FitSparklerWire(float height)
    {
        const float wireRadius = .022f;
        const float coatedFraction = .55f;
        float coatedLength = height * coatedFraction;
        _sparklerWire!.Scale = new(wireRadius, height, wireRadius);
        _sparklerWire.Position = Vector3.Up * (height * .5f);
        _sparklerCoating!.Scale = new(wireRadius * 2, coatedLength, wireRadius * 2);
        _sparklerCoating.Position = Vector3.Up * (height - coatedLength * .5f);
    }

    private void UpdateFireworkFrame(float motion)
    {
        var settings = _settings;
        float strength;
        float lightHeight;
        switch (settings.Kind)
        {
            case PoserEffectKind.Embers:
                strength = .72f + .12f * Mathf.Sin(motion * 2.1f) + .10f * Mathf.Sin(motion * 5.47f);
                lightHeight = settings.Height * .23f;
                break;
            case PoserEffectKind.HandheldSparkler:
                strength = .8f + .13f * Mathf.Sin(motion * 41) + .07f * Mathf.Sin(motion * 67);
                lightHeight = settings.Height;
                break;
            case PoserEffectKind.Fountain:
                strength = .82f + .11f * Mathf.Sin(motion * 7) + .07f * Mathf.Sin(motion * 19.3f);
                lightHeight = settings.Height * .19f;
                break;
            case PoserEffectKind.Peony:
            case PoserEffectKind.Ring:
            case PoserEffectKind.Willow:
                float cycle = settings.Lifetime + settings.Pulse;
                float shotTime = motion + settings.Lifetime * InitialShotFraction;
                int shot = Mathf.FloorToInt(shotTime / cycle);
                float shotPhase = (shotTime - shot * cycle) / settings.Lifetime;
                float launch = Mathf.Min(1, shotPhase / LaunchFraction);
                float burst = Mathf.Clamp((shotPhase - LaunchFraction) / (1 - LaunchFraction), 0, 1);
                int quads = shotPhase switch
                {
                    < LaunchFraction => _quadsPerSpark,
                    < 1 => settings.Count * _quadsPerSpark + 1,
                    _ => 0
                };
                ShowQuads(quads);
                lightHeight = settings.Height * launch * (1.6f - .6f * launch);
                strength = shotPhase < LaunchFraction ? .20f : (1.7f * Mathf.Exp(-12 * burst) + .5f * (1 - burst)) * (1 - burst);
                _material.SetShaderParameter(ShotPhaseUniform, shotPhase);
                _material.SetShaderParameter(ShotIndexUniform, shot);
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
        if (!_lights[0].Visible)
            return;
        _lights[0].Position = Vector3.Up * lightHeight;
        _lights[0].LightEnergy = settings.LightEnergy * strength;
    }
}
