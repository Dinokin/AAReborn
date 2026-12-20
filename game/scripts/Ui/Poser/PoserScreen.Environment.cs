using AAReborn.Poser;
using AAReborn.Rendering.Poser;
using AAReborn.Storage.Poser;
using Godot;
using Environment = Godot.Environment;

namespace AAReborn.Ui.Poser;

public partial class PoserScreen
{
    private PoserEnvironment _environment = PoserEnvironment.Default;
    private string _skyError = "";

    private void OpenEnvironment()
    {
        EndInteraction();
        Select(null, InspectorPanel.Environment);
    }

    private void EnvironmentInspector()
    {
        ActionButton("Key sky at playhead", KeySky);
        var backdrop = new OptionButton { AccessibilityName = "Skybox" };
        backdrop.AddItem("Solid background", (int)PoserSkyKind.Solid);
        backdrop.AddItem("Daylight sky", (int)PoserSkyKind.Daylight);
        backdrop.AddItem("Night sky", (int)PoserSkyKind.Night);
        backdrop.AddItem("Panorama image…", (int)PoserSkyKind.Panorama);
        backdrop.AddItem("Six-face skybox…", (int)PoserSkyKind.Cubemap);
        backdrop.Select(backdrop.GetItemIndex((int)_environment.Sky));
        var row = new HBoxContainer();
        _properties.AddChild(row);
        backdrop.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(backdrop);
        PropertyKey(row, SequenceChannel.Backdrop);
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
            PropertyKey(SliderField("Sky rotation (°)", _environment.RotationDegrees, new NumberRange(-180, 180, 0.1), RotateSky), SequenceChannel.SkyRotation);
            PropertyKey(SliderField("Sky brightness", _environment.Brightness, new NumberRange(0, PoserEnvironment.MaximumBrightness, 0.01), BrightenSky), SequenceChannel.SkyBrightness);
        }

        SkyEffectFields();

        void KeySky()
        {
            CaptureKey(null, SequenceChannel.Sky, 1, JointBlend.Override);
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
        PoserEnvironment settings = _environment with { Sky = PoserSkyKind.Panorama, PanoramaSource = source, CubeSources = null };
        Sky? sky = PoserSky.Create(settings);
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

        if (_inspectorPanel == InspectorPanel.Environment)
            RefreshInspector();

        RefreshHistory();
    }

    private void ApplyEnvironment(PoserEnvironment settings, Sky? replacement = null, bool reload = false)
    {
        Environment stageEnvironment = _stage.World3D.Environment;
        bool skyChanged = reload || replacement is not null || _environment.Sky != settings.Sky || _environment.PanoramaSource != settings.PanoramaSource || _environment.CubeSources != settings.CubeSources;

        if (skyChanged)
        {
            _skyError = "";

            try
            {
                if (replacement is not null)
                    stageEnvironment.Sky = replacement;
                else if (!reload && _sequenceSkies.TryGetValue(new SkySource(settings), out Sky? prepared))
                    stageEnvironment.Sky = prepared;
                else
                    stageEnvironment.Sky = PoserSky.Create(settings);
            }
            catch (Exception error) when (IsFileError(error))
            {
                stageEnvironment.Sky = null;
                _skyError = error.Message;
                Notice($"{_skyError} Open Environment to relink the sky.");
            }
        }

        bool hasSky = stageEnvironment.Sky is not null;
        stageEnvironment.BackgroundMode = hasSky ? Environment.BGMode.Sky : Environment.BGMode.Color;
        stageEnvironment.BackgroundEnergyMultiplier = hasSky ? settings.Brightness : 1f;
        stageEnvironment.SkyRotation = new Vector3(0, Mathf.DegToRad(settings.RotationDegrees), 0);
        ApplySkyLighting(settings, stageEnvironment, skyChanged);
        _environment = settings;
        _previewPending = true;
    }
}