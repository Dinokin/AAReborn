using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using Godot;
using Environment = Godot.Environment;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const uint OpticsLayer = 1u << 17;
    private const float GlowThreshold = 1.12f;
    private const float OvercastLight = 0.14f;
    private const float MoonFlareScale = 0.48f;
    private const float WarmLightElevation = 30;
    private static readonly Color Moonlight = new(0xbed3ffffu);
    private static readonly Color Daylight = new(0xfff0dbffu);
    private static readonly Color Sunset = new(0xffca9affu);
    private static readonly StringName PoserStarPhase = "poser_star_phase";
    private static readonly StringName DiscDirection = "disc_direction";
    private static readonly StringName DiscRight = "disc_right";
    private static readonly StringName DiscRadius = "disc_radius";
    private static readonly StringName CloudCover = "cover";
    private static readonly StringName StarTwinkle = "twinkle";
    private static readonly StringName FlareDirection = "source_direction";
    private static readonly StringName FlareRadius = "source_radius";
    private static readonly StringName FlareTint = "flare_tint";
    private static readonly StringName FlareStrength = "strength";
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

    private void ApplySkyLighting(PoserEnvironment settings, Environment environment, bool skyChanged)
    {
        Sky? background = environment.Sky;
        float rotation = Mathf.DegToRad(settings.RotationDegrees);
        environment.BackgroundMode = background is null ? Environment.BGMode.Color : Environment.BGMode.Sky;
        environment.BackgroundEnergyMultiplier = background is null ? 1 : settings.Brightness;
        environment.SkyRotation = new Vector3(0, rotation, 0);
        environment.GlowEnabled = settings.Bloom > 0;
        environment.GlowIntensity = settings.Bloom;
        environment.GlowBlendMode = Environment.GlowBlendModeEnum.Additive;
        environment.GlowHdrThreshold = GlowThreshold;

        if (!settings.IsPreset || background?.SkyMaterial is not ShaderMaterial sky)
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

        float azimuth = Mathf.DegToRad(body.Azimuth);
        float elevation = Mathf.DegToRad(body.Elevation);
        var horizontal = new Vector3(Mathf.Sin(azimuth), 0, -Mathf.Cos(azimuth));
        var right = new Vector3(-horizontal.Z, 0, horizontal.X);
        Vector3 direction = horizontal * Mathf.Cos(elevation) + Vector3.Up * Mathf.Sin(elevation);
        float radius = 2 * Mathf.Sin(Mathf.DegToRad(body.Diameter) / 4);

        // Updating a sky material invalidates its radiance map, even for a camera-only edit.
        PoserCelestialSettings previous = _environment.Celestial;

        if (skyChanged || body.Azimuth != previous.Azimuth || body.Elevation != previous.Elevation)
            sky.SetShaderParameter(DiscDirection, direction);

        if (skyChanged || body.Azimuth != previous.Azimuth)
            sky.SetShaderParameter(DiscRight, right);

        if (skyChanged || body.Diameter != previous.Diameter)
            sky.SetShaderParameter(DiscRadius, radius);

        if (skyChanged || body.Cover != previous.Cover)
            sky.SetShaderParameter(CloudCover, body.Cover);

        if (skyChanged || settings.StarTwinkle != _environment.StarTwinkle)
            sky.SetShaderParameter(StarTwinkle, settings.StarTwinkle);

        float clear = 1 - CloudOpacity(direction, body.Cover);
        Basis orientation = new Basis(-right, right.Cross(direction), direction).Rotated(Vector3.Up, rotation);
        bool night = settings.Sky == PoserSkyKind.Night;
        Color tint = night ? Moonlight : Daylight.Lerp(Sunset, 1 - Mathf.SmoothStep(0, WarmLightElevation, body.Elevation));
        _celestialLight.Basis = orientation;
        _celestialLight.LightColor = tint;
        _celestialLight.LightEnergy = body.Strength * Mathf.Lerp(OvercastLight, 1, clear);
        _celestialLight.Visible = body.Strength > 0;
        _celestialLight.ShadowEnabled = GameSettings.ShadowsEnabled;

        if (_lensFlare is null)
            return;

        float strength = clear * settings.LensFlare * Math.Min(settings.Brightness, 1) * (night ? MoonFlareScale : 1);
        _lensFlare.Visible = strength > 0;

        if (strength <= 0)
            return;

        var material = (ShaderMaterial)_lensFlare.MaterialOverride;
        material.SetShaderParameter(FlareDirection, orientation.Z);
        material.SetShaderParameter(FlareRadius, radius);
        material.SetShaderParameter(FlareTint, tint);
        material.SetShaderParameter(FlareStrength, strength);
    }

    private float CloudOpacity(Vector3 direction, float cover)
    {
        if (cover == 0 || _cloudDensity is null || _cloudDensity.IsEmpty())
            return 0;

        // Match the repeating bilinear density lookup in poser_sky.gdshader at the centre of the disc.
        const float textureScale = 0.115f;
        const float horizonOffset = 0.13f;
        const float clearThreshold = 1.02f;
        const float coverScale = 1.28f;
        const float lowerFade = 0.055f;
        const float upperFade = 0.19f;
        const float horizonFade = 0.055f;
        int width = _cloudDensity.GetWidth();
        int height = _cloudDensity.GetHeight();
        float scale = textureScale / (horizonOffset + direction.Y);
        float x = direction.X * scale * width - 0.5f;
        float y = direction.Z * scale * height - 0.5f;
        int column = Mathf.FloorToInt(x);
        int row = Mathf.FloorToInt(y);
        int left = Mathf.PosMod(column, width);
        int top = Mathf.PosMod(row, height);
        int right = (left + 1) % width;
        int bottom = (top + 1) % height;
        float topDensity = Mathf.Lerp(_cloudDensity.GetPixel(left, top).R, _cloudDensity.GetPixel(right, top).R, x - column);
        float bottomDensity = Mathf.Lerp(_cloudDensity.GetPixel(left, bottom).R, _cloudDensity.GetPixel(right, bottom).R, x - column);
        float density = Mathf.Lerp(topDensity, bottomDensity, y - row);
        float threshold = clearThreshold - cover * coverScale;

        return Mathf.SmoothStep(threshold - lowerFade, threshold + upperFade, density) * Mathf.Lerp(Mathf.SmoothStep(0, horizonFade, direction.Y), 1, cover);
    }
}