using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Ui.Menus;

public partial class SettingsScreen : Control
{
    private const string Additional = "additional";
    private const string SystemGroup = "system";
    private const int NoPreviewPersonality = -1;

    private static readonly string[] PreviewVoiceSuffixes =
    [
        "_k0_000_14_00",
        "_k0_001_00_00"
    ];

    private readonly List<AudioStream> _auditions = new(PreviewVoiceSuffixes.Length + 1);
    private readonly ShaderMaterial _backdrop = new();
    private readonly Dictionary<(string Group, string Key), List<Action>> _bindings = new();

    private readonly StyleBoxFlat _selection = new()
    {
        BorderWidthLeft = 5
    };

    private readonly Dictionary<Category, Button> _tabs = [];
    private UiAppearance _appearance = null!;
    private int _auditionGeneration;
    private int _auditionPersonality = NoPreviewPersonality;
    private Category _category;
    private ColorDialog? _colorDialog;
    private AudioStreamPlayer _cue = null!;
    private bool _customResolution;
    private AcceptDialog _errorDialog = null!;
    private MarginContainer _inset = null!;
    private Control _layout = null!;
    private SoundRow? _pendingPreview;
    private AudioStreamPlayer _preview = null!;
    private bool _previewDragging;
    private string _previewKey = "";
    private int _previewPersonalityId = NoPreviewPersonality;
    private VBoxContainer _rows = null!;
    private ScrollContainer _scroll = null!;
    private GameSettings _settings = null!;

    internal event Action? AppearanceChanged;
    public event Action<bool>? Closed;

    public override void _Ready()
    {
        Theme = MakeTheme();
        _settings = GameSettings.Instance;
        _appearance = Assets.Instance.Appearance;
        _errorDialog = GetNode<AcceptDialog>("SaveError");
        _cue = GetNode<AudioStreamPlayer>("Cue");
        _preview = GetNode<AudioStreamPlayer>("VolumePreview");
        _settings.ValueChanged += RefreshBinding;
        _backdrop.Shader = GD.Load<Shader>("res://game/shaders/ui/settings.gdshader");
        BuildLayout();
    }

    public override void _ExitTree()
    {
        _settings.ValueChanged -= RefreshBinding;
    }

    public override void _UnhandledInput(InputEvent input)
    {
        Viewport viewport = GetViewport();

        if (input.IsActionPressed("ui_cancel"))
        {
            viewport.SetInputAsHandled();
            CloseSettings();
        }
        else if (viewport.GuiGetFocusOwner() is null && input.IsActionPressed("ui_focus_next"))
        {
            _tabs[_category].GrabFocus();
            viewport.SetInputAsHandled();
        }
    }

    public bool SaveChanges()
    {
        if (GetViewport().GuiGetFocusOwner() is LineEdit focused)
            focused.ReleaseFocus();

        if (_settings.Save() == Error.Ok)
            return true;

        _errorDialog.DialogText = TextFor("save_failed", "Settings are still active but could not be saved. Try closing again.");
        ModalDialogInput.PopupCentered(_errorDialog);

        return false;
    }

    public void CloseSettings(bool confirmed = false)
    {
        // DEVIATION: menu_back bypassed the color picker. Cancel the current edit before closing settings.
        if (!confirmed && _colorDialog is { } dialog)
        {
            dialog.Back();

            return;
        }

        if (SaveChanges())
        {
            StopPreview();
            Closed?.Invoke(confirmed);
        }
    }

    private void ResetSettings()
    {
        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        _customResolution = false;
        _settings.ResetAll();
        _appearance.Reset();
        BuildLayout();
        PlayCue();
    }

    private string TextFor(string key, string fallback) => _appearance.Strings.Get("settings." + key, fallback);

    private void Navigate(Category category)
    {
        if (_category == category)
            return;

        _tabs[_category].SetPressedNoSignal(false);
        _category = category;
        BuildPage();
        PlayCue();
    }

    private void BuildPage()
    {
        StopPreview();
        _bindings.Clear();
        _tabs[_category].SetPressedNoSignal(true);

        if (_rows is not null)
        {
            _inset.RemoveChild(_rows);
            _rows.QueueFree();
        }

        _rows = new VBoxContainer
        {
            Name = _category.ToString(),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };

        _rows.AddThemeConstantOverride("separation", 0);
        _inset.AddChild(_rows);
        _scroll.ScrollVertical = 0;

        switch (_category)
        {
            case Category.Graphics:
                Graphics();

                break;
            case Category.Audio:
                Audio();

                break;
            case Category.Gameplay:
                GameplayOptions();

                break;
            case Category.Camera:
                CameraOptions();

                break;
            case Category.Interactions:
                Interactions();

                break;
            case Category.Appearance:
                Appearance();

                break;
            case Category.Shortcuts:
                Shortcuts();

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(_category));
        }
    }

    private void AddSound(SoundRow sound)
    {
        HBoxContainer row = Row(sound.Label);
        Toggle(row, "sound", sound.Channel + "_enabled", sound.Label);
        HSlider slider = Slider(row, "sound", sound.Channel + "_volume", sound.Label);
        bool personality = sound.PersonalityId != NoPreviewPersonality;

        if (!personality && sound.Channel is not ("effects" or "intimate_effects"))
            return;

        slider.DragStarted += BeginPreview;
        slider.DragEnded += _ => _previewDragging = false;
        slider.ValueChanged += PreviewIfIdle;

        void BeginPreview()
        {
            _previewDragging = true;
            QueuePreview(sound);
        }

        void PreviewIfIdle(double percent)
        {
            if (!_previewDragging && !(_previewKey == sound.Channel && _previewPersonalityId == sound.PersonalityId && _preview.Playing))
                QueuePreview(sound);
        }
    }

    private void PlayCue(string fileName = "dse_00_00.wav")
    {
        if (Assets.Instance.Sound(fileName) is { } sound)
        {
            _cue.Stream = sound;
            _cue.VolumeDb = _settings.ChannelVolumeDb("effects");
            _cue.Play();
        }
    }

    private void QueuePreview(SoundRow sound)
    {
        if (_pendingPreview is not null)
            return;

        _pendingPreview = sound;
        CallDeferred(MethodName.PlayVolumePreview);
    }

    private void PlayVolumePreview()
    {
        if (_pendingPreview is not { } sound)
            return;

        _pendingPreview = null;

        if (_category != Category.Audio || !IsVisibleInTree())
            return;

        Assets assets = Assets.Instance;
        AudioStream? previewStream;

        if (sound.PersonalityId != NoPreviewPersonality)
        {
            if (_auditions.Count == 0 || _auditionPersonality != sound.PersonalityId || _auditionGeneration != assets.ClassCacheGeneration)
            {
                _auditions.Clear();
                _auditionPersonality = sound.PersonalityId;
                _auditionGeneration = assets.ClassCacheGeneration;

                if (assets.VoicePreview(sound.PersonalityId) is { } audition)
                    _auditions.Add(audition);

                foreach (string suffix in PreviewVoiceSuffixes)
                {
                    if (CharacterVoice.LoadLine(assets, sound.PersonalityId, suffix) is { } voice)
                        _auditions.Add(voice);
                }
            }

            if (_auditions.Count == 0)
            {
                StopPreview();

                return;
            }

            int skip = _auditions.Count > 1 && _preview.Stream is { } stream ? _auditions.IndexOf(stream) : -1;
            int candidate = GD.RandRange(0, _auditions.Count - (skip >= 0 ? 2 : 1));
            previewStream = _auditions[skip >= 0 && candidate >= skip ? candidate + 1 : candidate];
        }
        else
        {
            string fileName = sound.Channel == "intimate_effects" ? "hse_01_00.wav" : "dse_00_01.wav";
            previewStream = assets.Sound(fileName);
        }

        if (previewStream is null)
            return;

        _preview.Stop();
        _preview.Stream = previewStream;
        _previewKey = sound.Channel;
        _previewPersonalityId = sound.PersonalityId;
        UpdatePreviewVolume();
        _preview.Play();
    }

    private void UpdatePreviewVolume()
    {
        if (_previewPersonalityId != NoPreviewPersonality)
            _preview.VolumeDb = _settings.ChannelVolumeDb("voice", _settings.PersonalityVoiceGain(_previewPersonalityId));
        else if (_previewKey.Length > 0)
            _preview.VolumeDb = _settings.ChannelVolumeDb(_previewKey);
    }

    private void StopPreview()
    {
        _pendingPreview = null;
        _auditions.Clear();
        _preview.Stop();
        _previewKey = "";
        _previewPersonalityId = NoPreviewPersonality;
        _previewDragging = false;
    }

    private void Bind(string group, string key, Action update)
    {
        (string group, string key) settingIdentity = (group, key);

        if (!_bindings.TryGetValue(settingIdentity, out List<Action>? updates))
        {
            updates = new List<Action>();
            _bindings.Add(settingIdentity, updates);
        }

        updates.Add(update);
        update();
    }

    private void RefreshBinding(string group, string key)
    {
        (string group, string key) settingIdentity = (group, key);

        if (_bindings.TryGetValue(settingIdentity, out List<Action>? updates))
            foreach (Action update in updates)
                update();

        if (group == "sound")
            UpdatePreviewVolume();
    }

    private enum Category
    {
        Graphics,
        Audio,
        Gameplay,
        Camera,
        Interactions,
        Appearance,
        Shortcuts
    }

    private readonly record struct SoundRow(string Channel, string Label, int PersonalityId = NoPreviewPersonality);
}