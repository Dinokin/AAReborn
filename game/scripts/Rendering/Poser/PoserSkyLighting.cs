using AAReborn.Poser;
using AAReborn.Settings;
using Godot;
using Environment = Godot.Environment;

namespace AAReborn.Rendering.Poser;

internal sealed class PoserSkyLighting
{
    private const float OvercastLight = 0.14f;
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
    private DirectionalLight3D? _celestialLight;
    private Image? _cloudDensity;
    private double _starPhase;

    internal void SetShadows(bool enabled)
    {
        if (_celestialLight is not null)
            _celestialLight.ShadowEnabled = enabled;
    }

    internal void AdvanceStars(double delta)
    {
        _starPhase += delta;
        RenderingServer.GlobalShaderParameterSet(PoserStarPhase, (float)_starPhase);
    }

    internal static DirectionalLight3D CreateDirectionalLight() =>
        // Keep the first cascades on the cast and set even in shots with a distant background.
        new()
        {
            DirectionalShadowMaxDistance = PoserItem.CameraFarDistance,
            DirectionalShadowSplit1 = 48f / PoserItem.CameraFarDistance,
            DirectionalShadowSplit2 = 256f / PoserItem.CameraFarDistance,
            DirectionalShadowSplit3 = 1_500f / PoserItem.CameraFarDistance,
            DirectionalShadowBlendSplits = true,
            DirectionalShadowFadeStart = 0.98f
        };

    internal void Apply(SubViewport stage, PoserEnvironment settings, PoserEnvironment current, bool skyChanged)
    {
        Environment environment = stage.World3D.Environment;
        Sky? background = environment.Sky;
        float rotation = Mathf.DegToRad(settings.RotationDegrees);
        environment.BackgroundMode = background is null ? Environment.BGMode.Color : Environment.BGMode.Sky;
        environment.BackgroundEnergyMultiplier = background is null ? 1 : settings.Brightness;
        environment.SkyRotation = new Vector3(0, rotation, 0);

        if (!settings.IsPreset || background?.SkyMaterial is not ShaderMaterial sky)
        {
            if (_celestialLight is not null)
            {
                stage.RemoveChild(_celestialLight);
                _celestialLight.QueueFree();
                _celestialLight = null;
            }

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
            stage.AddChild(_celestialLight);
        }

        float azimuth = Mathf.DegToRad(body.Azimuth);
        float elevation = Mathf.DegToRad(body.Elevation);
        var horizontal = new Vector3(Mathf.Sin(azimuth), 0, -Mathf.Cos(azimuth));
        var right = new Vector3(-horizontal.Z, 0, horizontal.X);
        Vector3 direction = horizontal * Mathf.Cos(elevation) + Vector3.Up * Mathf.Sin(elevation);
        float radius = 2 * Mathf.Sin(Mathf.DegToRad(body.Diameter) / 4);

        // Updating a sky material invalidates its radiance map, even for a camera-only edit.
        PoserCelestialSettings previous = current.Celestial;

        if (skyChanged || body.Azimuth != previous.Azimuth || body.Elevation != previous.Elevation)
            sky.SetShaderParameter(DiscDirection, direction);

        if (skyChanged || body.Azimuth != previous.Azimuth)
            sky.SetShaderParameter(DiscRight, right);

        if (skyChanged || body.Diameter != previous.Diameter)
            sky.SetShaderParameter(DiscRadius, radius);

        if (skyChanged || body.Cover != previous.Cover)
            sky.SetShaderParameter(CloudCover, body.Cover);

        if (skyChanged || settings.StarTwinkle != current.StarTwinkle)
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