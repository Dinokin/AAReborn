using Godot;

public partial class CreatorScreen
{
    private const int VoiceVolumePercentageScale = 100;
    private const int DefaultEditorPoseId = CharacterPose.ClipCount;
    private const int PosePickerWidth = 150;
    private const int StylePickerWidth = 130;
    private OptionButton _posePicker = null!;
    private OptionButton _stylePicker = null!;

    private void BuildPreviewStylePicker(HBoxContainer footer)
    {
        var label = Text(footer, "Style", ChromeLabelFontSize);
        label.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        label.Modulate = Muted;
        _stylePicker = new OptionButton
        {
            CustomMinimumSize = new(StylePickerWidth, CreatorControlHeight),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            FitToLongestItem = false,
            AccessibilityName = "Card style"
        };
        _stylePicker.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
        footer.AddChild(_stylePicker);
        _stylePicker.ItemSelected += index =>
        {
            int style = _stylePicker.GetItemId((int)index);
            Change(
                document => document.SelectAauStyle(style),
                rebuild: true);
        };
    }

    private void RefreshPreviewStyles()
    {
        var styles = Document.AauStyles();
        _stylePicker.Clear();
        string defaultName = styles.Count > 0 ? styles[0].Name : CardModelOverrides.DefaultStyle;
        _stylePicker.AddItem(defaultName, 0);
        bool canSwitchStyles = Document.CanSelectAauStyle(0);
        for (int index = 1; index < styles.Count; index++)
        {
            _stylePicker.AddItem(styles[index].Name, index);
            bool unavailable = !canSwitchStyles || !Document.CanSelectAauStyle(index);
            _stylePicker.SetItemDisabled(index, unavailable);
        }

        int selected = _stylePicker.GetItemIndex(Document.AauStyleIndex);
        _stylePicker.Select(selected);
        _stylePicker.TooltipText = _stylePicker.GetItemText(selected);
        _stylePicker.Disabled = _saving || _stylePicker.ItemCount <= 1;
    }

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
        _posePicker.ItemSelected += itemIndex =>
        {
            int poseId = _posePicker.GetItemId((int)itemIndex);
            int? clip = poseId == DefaultEditorPoseId ? null : poseId;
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
        RefreshEditorPoses();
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
            AccessibilityName = label
        };
        toggle.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
        footer.AddChild(toggle);
        toggle.Toggled += changed.Invoke;
    }

    private void RefreshEditorPoses()
    {
        var poses = _preview.EditorPoses;
        bool changed = _posePicker.ItemCount != poses.Count + 1;
        for (int poseIndex = 0; !changed && poseIndex < poses.Count; poseIndex++)
        {
            changed = _posePicker.GetItemId(poseIndex + 1) != poses[poseIndex].Clip || _posePicker.GetItemText(poseIndex + 1) != poses[poseIndex].Name;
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
        int selectedPoseId = _preview.EditorPoseClip ?? DefaultEditorPoseId;
        int selected = _posePicker.GetItemIndex(selectedPoseId);
        _posePicker.Select(Math.Max(0, selected));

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
            clothingState => clothingState.Id == _clothingState))
        {
            _clothingState = (int)ClothingPreviewState.Dressed;
            QueuePreview();
        }
        bool changed = _clothingStatePicker.ItemCount != states.Count;
        for (int itemIndex = 0; !changed && itemIndex < states.Count; itemIndex++)
        {
            changed = _clothingStatePicker.GetItemId(itemIndex) != states[itemIndex].Id || _clothingStatePicker.GetItemText(itemIndex) != states[itemIndex].Name;
        }
        if (changed)
        {
            _clothingStatePicker.Clear();
            foreach (var state in states)
            {
                _clothingStatePicker.AddItem(state.Name, state.Id);
            }
        }

        global::Godot.OptionButton clothingStatePicker = _clothingStatePicker;
        int selectedItemIndex = states.FindIndex(
            clothingState => clothingState.Id == _clothingState);
        if (_clothingStatePicker.Selected != selectedItemIndex)
        {
            clothingStatePicker.Select(selectedItemIndex);
        }
    }

    private readonly Dictionary<(int Gender, int Height, int Slot), List<CreatorCatalog.Choice>> _clothingStatesCache = [];

    private List<CreatorCatalog.Choice> ClothingStates()
    {
        var clothingStates = new List<CreatorCatalog.Choice>
        {
            new((int)ClothingPreviewState.Dressed, "Dressed")
        };
        string prefix = Document.Gender == 0 ? "S00" : "A00";
        string heightKey = Document.Gender == 0 ? "maleHeight" : "height";
        int bodyType = (int)Document.Get(heightKey);
        int slot = WardrobeFile.StyleId(Document.Wardrobe, _useCase);
        var outfitKey = (Document.Gender, bodyType, slot);
        if (_clothingStatesCache.TryGetValue(outfitKey, out var cached))
        {
            return cached;
        }

        foreach (var state in new CreatorCatalog.Choice[]
        {
            new((int)ClothingPreviewState.PartlyUndressed, "Partly undressed"),
            new((int)ClothingPreviewState.Underwear, "Underwear")
        })
        {
            string file = $"{prefix}_{slot:00}_{bodyType:00}_{state.Id:00}.xx";
            if (Assets.Instance.ReadMember("jg2p01_00_00", file) is not null || Assets.Instance.ReadRegisteredMember("jg2p01_", file) is not null)
            {
                clothingStates.Add(state);
            }
        }
        var nakedState = new CreatorCatalog.Choice((int)ClothingPreviewState.Naked, "Naked");
        clothingStates.Add(nakedState);

        return _clothingStatesCache[outfitKey] = clothingStates;
    }

    private void PlayVoicePreview()
    {
        _voicePreview.Stop();
        int personalityId = (int)Document.Get("personality");
        if (CampusLowTalk.VoiceCode(personalityId) is not { } code || Assets.Instance.Voice(code, "") is not { } voice)
        {
            return;
        }

        var settings = GameSettings.Instance;
        float volume = 1;
        if (settings is not null && (uint)personalityId < GameSettings.Personalities.Length)
        {
            string personalityKey = GameSettings.Personalities[personalityId].ToLowerInvariant();
            string enabledKey = personalityKey + "_enabled";
            if (!settings.GetValue("sound", enabledKey).AsBool())
            {
                return;
            }

            string volumeKey = personalityKey + "_volume";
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
