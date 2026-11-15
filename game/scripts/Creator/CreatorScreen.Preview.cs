using Godot;

public partial class CreatorScreen
{
    private const int VoiceVolumePercentageScale = 100;
    private const int DefaultEditorPoseId = CharacterPose.ClipCount;
    private const int PosePickerWidth = 150;
    private OptionButton _posePicker = null!;
    private Button _facePreviewButton = null!;
    private static readonly Vector2 FacePreviewPopoverSize = new(260, 180);

    private void BuildPreviewMotionControls(HBoxContainer footer)
    {
        var label = Text(footer, "Pose", ChromeLabelFontSize);
        label.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        label.Modulate = Muted;
        _posePicker = new OptionButton
        {
            CustomMinimumSize = new(PosePickerWidth, CreatorControlHeight),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            FitToLongestItem = false,
            AccessibilityName = "Preview pose and animation",
            TooltipText = "Preview pose and animation"
        };
        _posePicker.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
        footer.AddChild(_posePicker);
        _posePicker.ItemSelected += index =>
        {
            int id = _posePicker.GetItemId((int)index);
            int? clip = id == DefaultEditorPoseId ? null : id;
            _preview.SetEditorPose(clip);
        };
        AddPreviewToggle(
            footer,
            "Breathing",
            true,
            _preview.SetEditorBreathing);
        AddPreviewToggle(
            footer,
            "Look at camera",
            false,
            _preview.SetEditorLookAtCamera);
        AddPreviewToggle(
            footer,
            "Pause",
            false,
            _preview.SetEditorAnimationPaused);
        _facePreviewButton = new Button
        {
            Text = "Face",
            ToggleMode = true,
            CustomMinimumSize = new(0, CreatorControlHeight),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            AccessibilityName = "Test facial animations"
        };
        _facePreviewButton.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
        footer.AddChild(_facePreviewButton);
        _facePreviewButton.Pressed += OpenFacePreview;
        RefreshEditorPoses();
    }

    private void OpenFacePreview()
    {
        var content = OpenCreatorPopover(_facePreviewButton, FacePreviewPopoverSize);
        var options = _preview.EditorFaceOptions;
        var state = _preview.EditorFace;
        var parent = _properties;
        try
        {
            _properties = content;
            var eyes = options.Eyes.Select(
                id => new CreatorCatalog.Choice(id, id.ToString())).ToList();
            Choice(
                "Eyes",
                eyes,
                state.Eyes,
                id => _preview.SetEditorFace(_preview.EditorFace with { Eyes = id }));
            var mouths = options.Mouth.Select(
                id => new CreatorCatalog.Choice(id, id.ToString())).ToList();
            Choice(
                "Mouth",
                mouths,
                state.Mouth,
                id => _preview.SetEditorFace(_preview.EditorFace with { Mouth = id }));
            var brows = options.Brows.Select(
                id => new CreatorCatalog.Choice(id, id.ToString())).ToList();
            Choice(
                "Brows",
                brows,
                state.Brow,
                id => _preview.SetEditorFace(_preview.EditorFace with { Brow = id }));
        }
        finally
        {
            _properties = parent;
        }
        var play = new CheckBox
        {
            Text = "Play",
            ButtonPressed = state.Animated,
            AccessibilityName = "Play facial animation",
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        content.AddChild(play);
        play.Toggled += enabled => _preview.SetEditorFace(_preview.EditorFace with { Animated = enabled });
        var selectors = content.GetChildren().OfType<HBoxContainer>().SelectMany(
            row => row.GetChildren().OfType<OptionButton>()).ToArray();
        var eyePicker = selectors.Single(
            picker => picker.AccessibilityName == "Eyes");
        var mouthPicker = selectors.Single(
            picker => picker.AccessibilityName == "Mouth");
        var browPicker = selectors.Single(
            picker => picker.AccessibilityName == "Brows");
        var reset = new Button
        {
            Text = "Reset",
            CustomMinimumSize = new(0, CreatorControlHeight)
        };
        content.AddChild(reset);
        reset.Pressed += () =>
        {
            var defaults = new CharacterEditorFace();
            _preview.SetEditorFace(defaults);
            eyePicker.Select(eyePicker.GetItemIndex(defaults.Eyes));
            mouthPicker.Select(mouthPicker.GetItemIndex(defaults.Mouth));
            browPicker.Select(browPicker.GetItemIndex(defaults.Brow));
            play.SetPressedNoSignal(defaults.Animated);
        };
    }

    private static void AddPreviewToggle(
        HBoxContainer footer,
        string label,
        bool enabled,
        Action<bool> changed)
    {
        var toggle = new CheckBox
        {
            Text = label,
            ButtonPressed = enabled,
            CustomMinimumSize = new(0, CreatorControlHeight),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            AccessibilityName = label == "Pause" ? "Pause animation" : label
        };
        toggle.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
        footer.AddChild(toggle);
        toggle.Toggled += changed.Invoke;
    }

    private void RefreshEditorPoses()
    {
        var poses = _preview.EditorPoses;
        bool changed = _posePicker.ItemCount != poses.Count + 1;
        for (int index = 0; !changed && index < poses.Count; index++)
        {
            changed = _posePicker.GetItemId(index + 1) != poses[index].Clip || _posePicker.GetItemText(index + 1) != poses[index].Name;
        }
        if (changed)
        {
            _posePicker.Clear();
            _posePicker.AddItem("Default", DefaultEditorPoseId);
            foreach (var pose in poses)
            {
                _posePicker.AddItem(pose.Name, pose.Clip);
            }
        }
        _posePicker.Disabled = poses.Count == 0;
        int selectedId = _preview.EditorPoseClip ?? DefaultEditorPoseId;
        int selected = _posePicker.GetItemIndex(selectedId);
        _posePicker.Select(Math.Max(0, selected));
        var faceOptions = _preview.EditorFaceOptions;
        _facePreviewButton.Disabled = faceOptions.Eyes.Count == 0 && faceOptions.Mouth.Count == 0 && faceOptions.Brows.Count == 0;
        _facePreviewButton.TooltipText = _facePreviewButton.Disabled ? "Facial animations unavailable for this preview" : "Test facial expressions and animations";
    }

    // Preview state is deliberately separate from the saved outfit choice.
    private CharacterModel.EncounterOutfit? PreviewOutfit()
    {
        if (_clothingState == (int)ClothingPreviewState.Dressed)
        {
            return null;
        }

        bool hideSkirt = _clothingState is (int)ClothingPreviewState.Naked or (int)ClothingPreviewState.Underwear;
        int? socks = _clothingState == (int)ClothingPreviewState.Naked ? 0 : null;
        int? shoes = hideSkirt ? 0 : null;

        return new(
            _clothingState,
            false,
            HideSkirt: hideSkirt,
            Socks: socks,
            Shoes: shoes);
    }

    private void RefreshClothingStates()
    {
        var states = ClothingStates();
        if (!states.Any(
            s => s.Id == _clothingState))
        {
            _clothingState = (int)ClothingPreviewState.Dressed;
            QueuePreview();
        }
        bool changed = _clothingStatePicker.ItemCount != states.Count;
        for (int index = 0; !changed && index < states.Count; index++)
        {
            changed = _clothingStatePicker.GetItemId(index) != states[index].Id || _clothingStatePicker.GetItemText(index) != states[index].Name;
        }
        if (changed)
        {
            _clothingStatePicker.Clear();
            foreach (var state in states)
            {
                _clothingStatePicker.AddItem(state.Name, state.Id);
            }
        }

        global::Godot.OptionButton receiverClothingStatePicker = _clothingStatePicker;
        int computedIdx = states.FindIndex(
            s => s.Id == _clothingState);
        if (_clothingStatePicker.Selected != computedIdx)
        {
            receiverClothingStatePicker.Select(computedIdx);
        }
    }

    private readonly Dictionary<(int Gender, int Height, int Slot), List<CreatorCatalog.Choice>> _clothingStatesCache = [];

    private List<CreatorCatalog.Choice> ClothingStates()
    {
        var result = new List<CreatorCatalog.Choice>
        {
            new((int)ClothingPreviewState.Dressed, "Dressed")
        };
        string prefix = Document.Gender == 0 ? "S00" : "A00";
        string heightKey = Document.Gender == 0 ? "maleHeight" : "height";
        int height = (int)Document.Get(heightKey);
        int slot = WardrobeFile.StyleId(Document.Wardrobe, _useCase);
        var key = (Document.Gender, height, slot);
        if (_clothingStatesCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        foreach (var state in new CreatorCatalog.Choice[]
        {
            new((int)ClothingPreviewState.PartlyUndressed, "Partly undressed"),
            new((int)ClothingPreviewState.Underwear, "Underwear")
        })
        {
            string file = $"{prefix}_{slot:00}_{height:00}_{state.Id:00}.xx";
            if (Assets.Instance.ReadMember("jg2p01_00_00", file) is not null || Assets.Instance.ReadRegisteredMember("jg2p01_", file) is not null)
            {
                result.Add(state);
            }
        }
        var naked = new CreatorCatalog.Choice((int)ClothingPreviewState.Naked, "Naked");
        result.Add(naked);

        return _clothingStatesCache[key] = result;
    }

    private void PlayVoicePreview()
    {
        _voicePreview.Stop();
        int personality = (int)Document.Get("personality");
        if (CampusLowTalk.VoiceCode(personality) is not { } code || Assets.Instance.Voice(code, "") is not { } voice)
        {
            return;
        }

        var settings = GameSettings.Instance;
        float volume = 1;
        if (settings is not null && (uint)personality < GameSettings.Personalities.Length)
        {
            string key = GameSettings.Personalities[personality].ToLowerInvariant();
            string enabledKey = key + "_enabled";
            if (!settings.GetValue("sound", enabledKey).AsBool())
            {
                return;
            }

            string volumeKey = key + "_volume";
            volume = settings.GetValue("sound", volumeKey).AsSingle() / VoiceVolumePercentageScale;
        }
        _voicePreview.Stream = voice;
        var voicePreview = _voicePreview;
        int voicePitch = (int)Document.Get("voicePitch");
        voicePreview.PitchScale = CharacterVoice.PitchScale(voicePitch);
        _voicePreview.VolumeDb = settings?.ChannelVolumeDb("voice", volume) ?? 0;
        _voicePreview.Play();
    }
}
