using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Settings;
using Godot;
using Environment = Godot.Environment;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private const uint OpticsLayer = 1u << 17;
    private static readonly StringName StarPhase = "poser_star_phase";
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
            EditCelestial(_environment.Celestial with { Azimuth = (float)degrees });
        }

        void SetElevation(double degrees)
        {
            EditCelestial(_environment.Celestial with { Elevation = (float)degrees });
        }

        void SetDiameter(double degrees)
        {
            EditCelestial(_environment.Celestial with { Diameter = (float)degrees });
        }

        void SetLightStrength(double energy)
        {
            EditCelestial(_environment.Celestial with { Strength = (float)energy });
        }

        void SetClouds(double percent)
        {
            EditCelestial(_environment.Celestial with { Cover = (float)(percent / 100) });
        }

        void SetTwinkle(double percent)
        {
            EditEnvironment(_environment with { StarTwinkle = (float)(percent / 100) });
        }

        void SetFlare(double strength)
        {
            EditEnvironment(_environment with { LensFlare = (float)strength });
        }

        void SetBloom(double strength)
        {
            EditEnvironment(_environment with { Bloom = (float)strength });
        }
    }

    private void EditCelestial(PoserCelestialSettings body)
    {
        EditEnvironment(_environment.Sky == PoserSkyKind.Night ? _environment with { Moon = body } : _environment with { Sun = body });
    }

    private void ApplySkyLighting(PoserEnvironment settings, Environment environment, bool skyChanged)
    {
        environment.GlowEnabled = settings.Bloom > 0;
        environment.GlowIntensity = settings.Bloom;
        environment.GlowBlendMode = Environment.GlowBlendModeEnum.Additive;
        environment.GlowHdrThreshold = 1.12f;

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
        float azimuth = Mathf.DegToRad(body.Azimuth);
        float elevation = Mathf.DegToRad(body.Elevation);
        var horizontal = new Vector3(Mathf.Sin(azimuth), 0, -Mathf.Cos(azimuth));
        var right = new Vector3(-horizontal.Z, 0, horizontal.X);
        Vector3 direction = horizontal * Mathf.Cos(elevation) + Vector3.Up * Mathf.Sin(elevation);
        float radius = 2 * Mathf.Sin(Mathf.DegToRad(body.Diameter) * 0.25f);

        // Updating a sky material invalidates its radiance map, even for a camera-only edit.
        if (skyChanged || body != _environment.Celestial)
        {
            sky.SetShaderParameter("disc_direction", direction);
            sky.SetShaderParameter("disc_right", right);
            sky.SetShaderParameter("disc_radius", radius);
            sky.SetShaderParameter("cover", body.Cover);
        }

        if (skyChanged || settings.StarTwinkle != _environment.StarTwinkle)
            sky.SetShaderParameter("twinkle", settings.StarTwinkle);

        if (_celestialLight is null)
        {
            _celestialLight = CreateDirectionalLight();
            _celestialLight.Name = "CelestialLight";
            _celestialLight.SkyMode = DirectionalLight3D.SkyModeEnum.LightOnly;
            _stage.AddChild(_celestialLight);
        }

        float clear = 1 - CloudOpacity(direction, body.Cover);
        Basis orientation = new Basis(-right, right.Cross(direction), direction).Rotated(Vector3.Up, Mathf.DegToRad(settings.RotationDegrees));
        bool night = settings.Sky == PoserSkyKind.Night;
        Color tint = night ? new Color("bed3ff") : new Color("fff0db").Lerp(new Color("ffca9a"), 1 - Mathf.SmoothStep(0, 30, body.Elevation));
        _celestialLight.Basis = orientation;
        _celestialLight.LightColor = tint;
        _celestialLight.LightEnergy = body.Strength * Mathf.Lerp(0.14f, 1, clear);
        _celestialLight.Visible = body.Strength > 0;
        _celestialLight.ShadowEnabled = GameSettings.ShadowsEnabled;
        float flare = clear * settings.LensFlare * Mathf.Min(settings.Brightness, 1) * (night ? 0.48f : 1);
        UpdateFlare(orientation.Z, tint, radius, flare);
    }

    private float CloudOpacity(Vector3 direction, float cover)
    {
        if (cover == 0)
            return 0;

        _cloudDensity ??= GD.Load<Texture2D>(PoserSky.CloudTexturePath).GetImage();
        // Sample the sky shader's repeating density field at the centre of the disc.
        int width = _cloudDensity.GetWidth();
        int height = _cloudDensity.GetHeight();
        float planeScale = 0.115f / (0.13f + direction.Y);
        float x = direction.X * planeScale * width - 0.5f;
        float y = direction.Z * planeScale * height - 0.5f;
        int left = Mathf.PosMod(Mathf.FloorToInt(x), width);
        int top = Mathf.PosMod(Mathf.FloorToInt(y), height);
        int right = (left + 1) % width;
        int bottom = (top + 1) % height;
        float topDensity = Mathf.Lerp(_cloudDensity.GetPixel(left, top).R, _cloudDensity.GetPixel(right, top).R, x - Mathf.Floor(x));
        float bottomDensity = Mathf.Lerp(_cloudDensity.GetPixel(left, bottom).R, _cloudDensity.GetPixel(right, bottom).R, x - Mathf.Floor(x));
        float density = Mathf.Lerp(topDensity, bottomDensity, y - Mathf.Floor(y));
        float threshold = 1.02f - cover * 1.28f;

        return Mathf.SmoothStep(threshold - 0.055f, threshold + 0.19f, density) * Mathf.Lerp(Mathf.SmoothStep(0, 0.055f, direction.Y), 1, cover);
    }

    private void UpdateFlare(Vector3 direction, Color tint, float radius, float strength)
    {
        if (strength <= 0)
        {
            if (_lensFlare is not null)
                _lensFlare.Visible = false;

            return;
        }

        if (_lensFlare is null)
        {
            _lensFlare = new MeshInstance3D { Name = "LensFlare", Layers = OpticsLayer, Mesh = new QuadMesh { Size = new Vector2(2, 2) }, MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>("res://game/shaders/poser_lens_flare.gdshader"), RenderPriority = (int)Material.RenderPriorityMax }, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(new Vector3(-100000, -100000, -100000), new Vector3(200000, 200000, 200000)) };
            _stage.AddChild(_lensFlare);
        }

        var material = (ShaderMaterial)_lensFlare.MaterialOverride;
        material.SetShaderParameter("source_direction", direction);
        material.SetShaderParameter("source_radius", radius);
        material.SetShaderParameter("flare_tint", tint);
        material.SetShaderParameter("strength", strength);
        _lensFlare.Visible = true;
    }
}