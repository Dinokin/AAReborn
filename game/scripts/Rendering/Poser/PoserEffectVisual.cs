using AAReborn.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserEffectVisual : Node3D
{
    private const string LitShader = "res://game/shaders/poser_effect_lit.gdshader";
    private const string GlowShader = "res://game/shaders/poser_effect_glow.gdshader";
    private const int SwarmLightCount = 2;
    private static readonly StringName ElapsedUniform = "elapsed";
    private static readonly StringName MotionUniform = "motion_time";
    private static readonly QuadMesh Sprite = new() { Size = Vector2.One };
    private readonly MultiMesh _particles = new() { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Sprite };
    private readonly ShaderMaterial _material = new();
    private OmniLight3D[] _lights = [];
    private Vector4[] _fireflySamples = [];
    private PoserEffectSettings _settings = null!;
    private double _elapsed;
    private double _motionTime;
    private int _visibleQuads = -1;
    private float _localLightRange;
    private float _appliedLightRange;
    internal float Elapsed => (float)_elapsed;
    internal float MotionTime => (float)_motionTime;

    internal void Apply(PoserEffectSettings settings)
    {
        if (_settings is null)
        {
            _quadsPerSpark = QuadsPerSpark(settings.Kind);
            string shader = _quadsPerSpark != 0 ? FireworkShader : LitShader;
            if (settings.Kind is PoserEffectKind.Fire or PoserEffectKind.Sparkles or PoserEffectKind.Fireflies)
                shader = GlowShader;
            _material.Shader = GD.Load<Shader>(shader);
            string? sheet = settings.Kind switch
            {
                PoserEffectKind.Fire => "flame",
                PoserEffectKind.Smoke => "smoke",
                PoserEffectKind.Embers => "cinders",
                PoserEffectKind.Fog => "fog",
                PoserEffectKind.Mist => "mist",
                PoserEffectKind.Snow => "snow",
                PoserEffectKind.Rain or PoserEffectKind.Sparkles or PoserEffectKind.Fireflies or PoserEffectKind.HandheldSparkler or PoserEffectKind.Fountain or PoserEffectKind.Peony or PoserEffectKind.Ring or PoserEffectKind.Willow => null,
                _ => throw new ArgumentOutOfRangeException(nameof(settings))
            };
            if (sheet is not null)
                _material.SetShaderParameter("effect_sheet", GD.Load<Texture2D>($"res://game/textures/poser/effects/{sheet}.png"));
            AddChild(new MultiMeshInstance3D { Multimesh = _particles, MaterialOverride = _material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            CreateLights(settings.Kind);
            if (settings.Kind == PoserEffectKind.HandheldSparkler)
                BuildSparklerWire();
        }
        if (_settings is null || settings.Frozen || settings.Time != _settings.Time)
            _elapsed = settings.Time;
        if (_settings is null || settings.Frozen || settings.MotionTime != _settings.MotionTime)
            _motionTime = settings.MotionTime;
        if (settings.Kind == PoserEffectKind.Fireflies && (_settings is null || settings.Seed != _settings.Seed))
            SampleFireflies(settings.Seed);

        _settings = settings;
        int count = settings.Count;
        if (settings.Kind == PoserEffectKind.Sparkles)
            count = Mathf.CeilToInt(settings.Count * settings.Lifetime);
        else if (_quadsPerSpark > 1)
            count = settings.Count * _quadsPerSpark + 1;
        if (count > _particles.InstanceCount)
        {
            int capacity = Mathf.NearestPo2(count);
            _particles.InstanceCount = capacity;
            _visibleQuads = -1;
            for (int index = 0; index < capacity; index++)
                _particles.SetInstanceTransform(index, Transform3D.Identity);
        }
        if (settings.Kind is not (PoserEffectKind.Peony or PoserEffectKind.Ring or PoserEffectKind.Willow))
            ShowQuads(count);
        _particles.CustomAabb = Bounds(settings);
        _material.SetShaderParameter("kind", (int)settings.Kind);
        _material.SetShaderParameter("layout_seed", settings.Seed);
        _material.SetShaderParameter("particle_size", settings.Size);
        _material.SetShaderParameter("spread", settings.Spread);
        _material.SetShaderParameter("height", settings.Height);
        _material.SetShaderParameter("wind", settings.Wind);
        _material.SetShaderParameter("lifetime", settings.Lifetime);
        if (_quadsPerSpark == 0)
        {
            _material.SetShaderParameter("motion_speed", settings.Speed);
            _material.SetShaderParameter("pulse_rate", settings.Pulse);
            _material.SetShaderParameter("flicker", settings.Flicker);
        }
        else
        {
            _material.SetShaderParameter("spark_count", settings.Count);
            _material.SetShaderParameter("quads_per_spark", _quadsPerSpark);
            if (_sparklerWire is not null)
                FitSparklerWire(settings.Height);
        }
        _material.SetShaderParameter("tint", settings.Tint);
        if (_lights.Length != 0)
            _material.SetShaderParameter("glow_brightness", settings.GlowBrightness);
        SetProcess(Animating);
        if (_lights.Length != 0)
        {
            _localLightRange = settings.Kind switch
            {
                PoserEffectKind.Fire => Mathf.Max(4, settings.Height * 2 + settings.Spread * 2),
                PoserEffectKind.Sparkles => Mathf.Max(3, settings.Spread + settings.Height * 0.6f),
                PoserEffectKind.Fireflies => Mathf.Max(3, settings.Size * 9),
                PoserEffectKind.Embers => Mathf.Max(3, settings.Spread + settings.Height * 0.5f),
                PoserEffectKind.HandheldSparkler => Mathf.Max(3, settings.Spread * 2.5f),
                PoserEffectKind.Fountain => Mathf.Max(4, settings.Height * 1.15f),
                PoserEffectKind.Peony or PoserEffectKind.Ring or PoserEffectKind.Willow => Mathf.Max(6, settings.Spread * 2 + settings.Height * 0.5f),
                _ => throw new InvalidOperationException()
            };
            ApplyLightRange(IsInsideTree() ? GlobalBasis : Basis.Identity);
            for (int index = 0; index < _lights.Length; index++)
            {
                _lights[index].LightColor = settings.Tint;
                _lights[index].Visible = settings.LightEnergy > 0 && count > index;
            }
        }
        UpdateFrame();
    }

    private void ShowQuads(int count)
    {
        if (_visibleQuads == count)
            return;
        _particles.VisibleInstanceCount = count;
        _visibleQuads = count;
    }

    public override void _Ready()
    {
        // Godot enables overridden process callbacks when the visual enters the tree.
        SetProcess(Animating);
        if (_lights.Length != 0)
        {
            SetNotifyTransform(true);
            ApplyLightRange(GlobalBasis);
        }
    }

    public override void _Notification(int what)
    {
        if ((long)what == NotificationTransformChanged && _localLightRange > 0 && IsInsideTree())
            ApplyLightRange(GlobalBasis);
    }

    private void ApplyLightRange(Basis basis)
    {
        // Omni lights stay spherical. RMS stretch is independent of rotations within a scaled group.
        float range = _localLightRange * Mathf.Sqrt((basis.X.LengthSquared() + basis.Y.LengthSquared() + basis.Z.LengthSquared()) / 3);
        if (Mathf.IsEqualApprox(_appliedLightRange, range))
            return;
        _appliedLightRange = range;
        foreach (var light in _lights)
            light.OmniRange = range;
    }

    private bool Animating => !_settings.Frozen && _settings.Count > 0 && (_settings.Speed != 0 || _settings.Kind switch
    {
        PoserEffectKind.Rain or PoserEffectKind.Snow or PoserEffectKind.Fog or PoserEffectKind.Mist => _settings.Wind != 0,
        PoserEffectKind.Fire => _settings.Pulse != 0 && _settings.Flicker != 0,
        PoserEffectKind.Fireflies => _settings.Pulse != 0,
        PoserEffectKind.Sparkles => true,
        PoserEffectKind.Smoke or PoserEffectKind.Embers or PoserEffectKind.HandheldSparkler or PoserEffectKind.Fountain or PoserEffectKind.Peony or PoserEffectKind.Ring or PoserEffectKind.Willow => false,
        _ => throw new ArgumentOutOfRangeException()
    });

    private static Aabb Bounds(PoserEffectSettings settings)
    {
        float radius = settings.Spread;
        float top = settings.Height;
        float bottom = 0;
        float margin = settings.Size * 2;
        switch (settings.Kind)
        {
            case PoserEffectKind.Rain:
                margin = settings.Size * 8;
                break;
            case PoserEffectKind.Snow:
                margin += 0.6f;
                break;
            case PoserEffectKind.Fire:
                top *= 1.35f;
                margin += settings.Height * 0.3f;
                break;
            case PoserEffectKind.Sparkles:
            case PoserEffectKind.Fog:
            case PoserEffectKind.Mist:
                break;
            case PoserEffectKind.Fireflies:
                radius *= 1.16f;
                break;
            case PoserEffectKind.Smoke:
                radius += Mathf.Abs(settings.Wind) * 7;
                top *= 1.07f;
                break;
            case PoserEffectKind.Embers:
                radius += Mathf.Abs(settings.Wind) * settings.Lifetime + settings.Spread * 0.30f;
                margin = settings.Size * 2.5f;
                break;
            case PoserEffectKind.HandheldSparkler:
                top += settings.Spread;
                bottom = Mathf.Min(0, settings.Height - settings.Spread * 1.5f);
                margin *= 2;
                break;
            case PoserEffectKind.Fountain:
                margin *= 2;
                break;
            case PoserEffectKind.Peony:
            case PoserEffectKind.Ring:
            case PoserEffectKind.Willow:
                bottom = Mathf.Min(0, settings.Height - settings.Spread * 1.6f);
                top += settings.Spread * 1.2f;
                radius *= 1.2f;
                margin *= 3;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(settings));
        }
        float halfWidth = radius + margin;

        return new Aabb(new(-halfWidth, bottom - margin, -halfWidth), new(2 * halfWidth, top - bottom + 2 * margin, 2 * halfWidth));
    }

    private void CreateLights(PoserEffectKind kind)
    {
        int count = kind switch
        {
            PoserEffectKind.Fire or PoserEffectKind.Sparkles or PoserEffectKind.Embers or PoserEffectKind.HandheldSparkler or PoserEffectKind.Fountain or PoserEffectKind.Peony or PoserEffectKind.Ring or PoserEffectKind.Willow => 1,
            PoserEffectKind.Fireflies => SwarmLightCount,
            PoserEffectKind.Rain or PoserEffectKind.Snow or PoserEffectKind.Fog or PoserEffectKind.Mist or PoserEffectKind.Smoke => 0,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        if (count == 0)
            return;
        _lights = new OmniLight3D[count];
        for (int index = 0; index < count; index++)
        {
            _lights[index] = new OmniLight3D { OmniAttenuation = 0.75f };
            AddChild(_lights[index]);
        }
        if (kind == PoserEffectKind.Fireflies)
            _fireflySamples = new Vector4[count];
    }

    public override void _Process(double delta)
    {
        if (!IsVisibleInTree())
            return;
        _elapsed += delta;
        _motionTime += delta * _settings.Speed;
        UpdateFrame();
    }

    private void UpdateFrame()
    {
        float elapsed = Elapsed;
        float motion = MotionTime;
        _material.SetShaderParameter(MotionUniform, motion);
        if (_quadsPerSpark != 0)
        {
            UpdateFireworkFrame(motion);
            return;
        }
        _material.SetShaderParameter(ElapsedUniform, elapsed);
        if (_lights.Length == 0 || !_lights[0].Visible)
            return;

        var settings = _settings;
        switch (settings.Kind)
        {
            case PoserEffectKind.Fire:
                float cycle = elapsed * settings.Pulse * Mathf.Tau + UnitRandom((uint)settings.Seed) * Mathf.Tau;
                float flicker = 0.16f * Mathf.Sin(cycle) + 0.09f * Mathf.Sin(cycle * 2.73f) + 0.055f * Mathf.Sin(cycle * 5.19f);
                _lights[0].Position = Vector3.Up * settings.Height * 0.35f;
                _lights[0].LightEnergy = settings.LightEnergy * (1 + settings.Flicker * flicker);
                break;
            case PoserEffectKind.Sparkles:
                _lights[0].Position = Vector3.Up * settings.Height * 0.5f;
                _lights[0].LightEnergy = settings.LightEnergy * (0.87f + 0.13f * Mathf.Sin(elapsed * Mathf.Tau / settings.Lifetime));
                break;
            case PoserEffectKind.Fireflies:
                for (int index = 0; index < _lights.Length; index++)
                {
                    if (!_lights[index].Visible)
                        break;
                    var sample = _fireflySamples[index];
                    float angle = sample.X * Mathf.Tau;
                    float phase = sample.W * Mathf.Tau;
                    float radius = Mathf.Sqrt(sample.Y) * settings.Spread;
                    float wander = settings.Spread * 0.16f;
                    _lights[index].Position = new(
                        Mathf.Cos(angle) * radius + Mathf.Sin(motion * 0.64f + phase) * wander,
                        settings.Height * (0.12f + 0.72f * sample.Z + 0.1f * Mathf.Sin(motion * 0.71f + angle)),
                        Mathf.Sin(angle) * radius + Mathf.Cos(motion * 0.47f + angle) * wander);
                    float swell = 0.5f + 0.5f * Mathf.Sin(elapsed * settings.Pulse * Mathf.Tau * (0.8f + sample.Y * 0.4f) + phase);
                    _lights[index].LightEnergy = settings.LightEnergy * (0.08f + 0.92f * swell * swell);
                }
                break;
            default:
                throw new InvalidOperationException();
        }
    }

    private void SampleFireflies(int seed)
    {
        for (uint index = 0; index < _fireflySamples.Length; index++)
        {
            uint sequence = Scramble(index ^ (uint)seed);
            _fireflySamples[index] = new(UnitRandom(sequence), UnitRandom(sequence + 1), UnitRandom(sequence + 2), UnitRandom(sequence + 3));
        }
    }

    private static float UnitRandom(uint bits)
    {
        return (Scramble(bits) >> 8) * (1f / 16777216);
    }

    private static uint Scramble(uint bits)
    {
        bits = (bits ^ (bits >> 16)) * 0x7feb352d;
        bits = (bits ^ (bits >> 15)) * 0x846ca68b;

        return bits ^ (bits >> 16);
    }
}
