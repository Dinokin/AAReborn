using AAReborn.Characters.Rendering.Shared;
using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using Godot;
using Environment = Godot.Environment;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const uint OpticsLayer = 1u << 17;
    private DirectionalLight3D? _celestialLight;
    private Image? _cloudDensity;
    private MeshInstance3D? _lensFlare;
    private double _starPhase;

    private void SkyEffectFields()
    {
        if (_environment.IsPreset)
        {
            PoserCelestialSettings body = _environment.Celestial;
            bool night = _environment.Sky == PoserSkyKind.Night;
            Wrapped(night ? "Moon" : "Sun");
            PropertyKey(SliderField("Azimuth (°)", body.Azimuth, new NumberRange(0, 360, 0.1), SetAzimuth), night ? SequenceChannel.MoonAzimuth : SequenceChannel.SunAzimuth);
            PropertyKey(SliderField("Elevation (°)", body.Elevation, new NumberRange(0, 90, 0.1), SetElevation), night ? SequenceChannel.MoonElevation : SequenceChannel.SunElevation);
            PropertyKey(SliderField("Angular diameter (°)", body.Diameter, new NumberRange(0.1, PoserCelestialSettings.MaximumDiameter, 0.1), SetDiameter), night ? SequenceChannel.MoonDiameter : SequenceChannel.SunDiameter);
            PropertyKey(SliderField(night ? "Moonlight strength" : "Sunlight strength", body.Strength, new NumberRange(0, PoserCelestialSettings.MaximumStrength, 0.01), SetLightStrength), night ? SequenceChannel.MoonStrength : SequenceChannel.SunStrength);
            PropertyKey(SliderField("Cloud cover (%)", body.Cover * 100, new NumberRange(0, 100, 1), SetClouds), night ? SequenceChannel.MoonCover : SequenceChannel.SunCover);

            if (night)
                PropertyKey(SliderField("Star twinkle (%)", _environment.StarTwinkle * 100, new NumberRange(0, 100, 1), SetTwinkle), SequenceChannel.StarTwinkle);

            PropertyKey(SliderField("Lens flare", _environment.LensFlare, new NumberRange(0, 1, 0.01), SetFlare), SequenceChannel.LensFlare);
        }

        PropertyKey(SliderField("Bloom", _environment.Bloom, new NumberRange(0, 1, 0.01), SetBloom), SequenceChannel.Bloom);

        void SetAzimuth(double degrees)
        {
            EditCelestial(_environment.Celestial with
            {
                Azimuth = (float)degrees
            });
        }

        void SetElevation(double degrees)
        {
            EditCelestial(_environment.Celestial with
            {
                Elevation = (float)degrees
            });
        }

        void SetDiameter(double degrees)
        {
            EditCelestial(_environment.Celestial with
            {
                Diameter = (float)degrees
            });
        }

        void SetLightStrength(double energy)
        {
            EditCelestial(_environment.Celestial with
            {
                Strength = (float)energy
            });
        }

        void SetClouds(double percent)
        {
            EditCelestial(_environment.Celestial with
            {
                Cover = (float)(percent / 100)
            });
        }

        void SetTwinkle(double percent)
        {
            EditEnvironment(_environment with
            {
                StarTwinkle = (float)(percent / 100)
            });
        }

        void SetFlare(double strength)
        {
            EditEnvironment(_environment with
            {
                LensFlare = (float)strength
            });
        }

        void SetBloom(double strength)
        {
            EditEnvironment(_environment with
            {
                Bloom = (float)strength
            });
        }
    }

    private void EditCelestial(PoserCelestialSettings body)
    {
        EditEnvironment(_environment.Sky == PoserSkyKind.Night
            ? _environment with
            {
                Moon = body
            }
            : _environment with
            {
                Sun = body
            });
    }

    private unsafe void ApplySkyLighting(PoserEnvironment settings, Environment environment, bool skyChanged)
    {
        NativeSequence.Runtime->Background(environment.GetInstanceId(), new NativeSequence.SkySettings(settings.Brightness, settings.RotationDegrees, settings.Bloom));

        if (!settings.IsPreset || environment.Sky?.SkyMaterial is not ShaderMaterial sky)
        {
            if (_celestialLight is not null)
            {
                _stage.RemoveChild(_celestialLight);
                _celestialLight.QueueFree();
                _celestialLight = null;
            }

            if (_lensFlare is not null)
                _lensFlare.Visible = false;

            return;
        }

        PoserCelestialSettings body = settings.Celestial;

        if (body.Cover != 0)
            _cloudDensity ??= GD.Load<Texture2D>(PoserSky.CloudTexturePath).GetImage();

        if (_celestialLight is null)
        {
            _celestialLight = CreateDirectionalLight();
            _celestialLight.Name = "CelestialLight";
            _celestialLight.SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly;
            _stage.AddChild(_celestialLight);
        }

        if (_lensFlare is null && settings.LensFlare > 0)
        {
            _lensFlare = new MeshInstance3D
            {
                Name = "LensFlare",
                Layers = OpticsLayer,
                Mesh = new QuadMesh
                {
                    Size = new Vector2(2, 2)
                },
                MaterialOverride = new ShaderMaterial
                {
                    Shader = GD.Load<Shader>("res://game/shaders/poser_lens_flare.gdshader"),
                    RenderPriority = (int)Material.RenderPriorityMax
                },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                CustomAabb = new Aabb(new Vector3(-100000, -100000, -100000), new Vector3(200000, 200000, 200000))
            };

            _stage.AddChild(_lensFlare);
        }

        var lighting = new NativeSequence.Celestial
        {
            Sky = sky.GetInstanceId(),
            Light = _celestialLight.GetInstanceId(),
            Density = _cloudDensity?.GetInstanceId() ?? 0,
            Flare = _lensFlare?.GetInstanceId() ?? 0,
            Azimuth = body.Azimuth,
            Elevation = body.Elevation,
            Diameter = body.Diameter,
            Cover = body.Cover,
            Strength = body.Strength,
            Rotation = settings.RotationDegrees,
            Brightness = settings.Brightness,
            Twinkle = settings.StarTwinkle,
            LensFlare = settings.LensFlare,
            Night = settings.Sky == PoserSkyKind.Night,
            Shadows = GameSettings.ShadowsEnabled,
            UpdateDisc = skyChanged || body != _environment.Celestial,
            UpdateTwinkle = skyChanged || settings.StarTwinkle != _environment.StarTwinkle
        };

        NativeSequence.Runtime->CelestialLight(&lighting);
    }
}