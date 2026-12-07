using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using Godot;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private static readonly bool ForwardPlus = RenderingServer.GetCurrentRenderingMethod() == "forward_plus";
    private const float HazeViewDistance = 256;
    private PoserEnvironment _environment = PoserEnvironment.Default;
    private bool _editingEnvironment;
    private string _skyError = "";
    private readonly Label _environmentTitle = new() { Text = "Environment", VerticalAlignment = VerticalAlignment.Center, Visible = false };

    private void OpenEnvironment()
    {
        EndInteraction();
        Select(null, environment: true);
    }

    private void EnvironmentInspector()
    {
        var backdrop = new OptionButton { AccessibilityName = "Skybox" };
        backdrop.AddItem("Solid background", (int)PoserSkyKind.Solid);
        backdrop.AddItem("Daylight sky", (int)PoserSkyKind.Daylight);
        backdrop.AddItem("Night sky", (int)PoserSkyKind.Night);
        backdrop.AddItem("Panorama image…", (int)PoserSkyKind.Panorama);
        backdrop.AddItem("Six-face skybox…", (int)PoserSkyKind.Cubemap);
        backdrop.Select(backdrop.GetItemIndex((int)_environment.Sky));
        _properties.AddChild(backdrop);
        backdrop.ItemSelected += ChooseBackdrop;
        if (_environment.Sky == PoserSkyKind.Panorama)
        {
            Wrapped(_skyError.Length != 0 ? _skyError : _environment.PanoramaSource);
            ActionButton("Choose panorama…", ChoosePanorama);
        }
        if (_environment.Sky == PoserSkyKind.Cubemap)
        {
            if (_skyError.Length != 0)
                Wrapped(_skyError);
            ActionButton("Edit skybox faces…", ChooseCubemap);
        }
        if (_environment.Sky != PoserSkyKind.Solid)
        {
            SliderField("Sky rotation (°)", _environment.RotationDegrees, new(-180, 180, 0.1), RotateSky);
            SliderField("Sky brightness", _environment.Brightness, new(0, PoserEnvironment.MaximumBrightness, 0.01), BrightenSky);
        }

        SkyEffectFields();
        var reflections = new CheckButton { Text = "Screen-space reflections", ButtonPressed = _environment.ScreenSpaceReflections, Disabled = !ForwardPlus, TooltipText = "Reflect visible scene geometry on glossy materials (Forward+)." };
        _properties.AddChild(reflections);
        reflections.Toggled += SetReflections;

        void SetReflections(bool enabled)
        {
            EditEnvironment(_environment with { ScreenSpaceReflections = enabled });
        }

        void ChooseBackdrop(long index)
        {
            var sky = (PoserSkyKind)backdrop.GetItemId((int)index);
            if (sky is PoserSkyKind.Panorama or PoserSkyKind.Cubemap)
            {
                backdrop.Select(backdrop.GetItemIndex((int)_environment.Sky));
                if (sky == PoserSkyKind.Panorama)
                    ChoosePanorama();
                else
                    ChooseCubemap();
                return;
            }
            EditEnvironment(_environment with { Sky = sky, PanoramaSource = "", CubeSources = null });
            RefreshInspector();
        }

        void RotateSky(double degrees)
        {
            EditEnvironment(_environment with { RotationDegrees = (float)degrees });
        }

        void BrightenSky(double brightness)
        {
            EditEnvironment(_environment with { Brightness = (float)brightness });
        }
    }

    private void ChoosePanorama()
    {
        PickFile("Choose equirectangular sky panorama", SkyImageFilters, SetPanorama);
    }

    private void SetPanorama(string source)
    {
        var settings = _environment with { Sky = PoserSkyKind.Panorama, PanoramaSource = source, CubeSources = null };
        var sky = PoserSky.Create(settings);
        PoserAssetSource.RememberPick(source);
        EditEnvironment(settings, sky);
        RefreshInspector();
    }

    private void EditEnvironment(PoserEnvironment settings, Sky? replacement = null)
    {
        if (_environment != settings)
            Record(new EnvironmentEdit(_environment, settings));
        ApplyEnvironment(settings, replacement);
    }

    private void RestoreEnvironment(PoserEnvironment settings)
    {
        ApplyEnvironment(settings);
        if (_editingEnvironment)
            RefreshInspector();
        RefreshHistory();
    }

    private void ApplyEnvironment(PoserEnvironment settings, Sky? replacement = null, bool reload = false)
    {
        var stageEnvironment = _stage.World3D.Environment;
        bool skyChanged = reload || replacement is not null || _environment.Sky != settings.Sky || _environment.PanoramaSource != settings.PanoramaSource || _environment.CubeSources != settings.CubeSources;
        if (skyChanged)
        {
            _skyError = "";
            try
            {
                stageEnvironment.Sky = replacement ?? PoserSky.Create(settings);
            }
            catch (Exception error) when (IsFileError(error))
            {
                stageEnvironment.Sky = null;
                _skyError = error.Message;
                Notice($"{_skyError} Open Environment to relink the sky.");
            }
        }
        bool hasSky = stageEnvironment.Sky is not null;
        stageEnvironment.BackgroundMode = hasSky ? Godot.Environment.BGMode.Sky : Godot.Environment.BGMode.Color;
        stageEnvironment.BackgroundEnergyMultiplier = hasSky ? settings.Brightness : 1f;
        stageEnvironment.SkyRotation = new(0, Mathf.DegToRad(settings.RotationDegrees), 0);
        if (ForwardPlus)
            stageEnvironment.SsrEnabled = settings.ScreenSpaceReflections;
        ApplySkyLighting(settings, stageEnvironment, skyChanged);
        _environment = settings;
        _previewPending = true;
    }
}
