using System.Globalization;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Characters.Rendering;
using AAReborn.Settings;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private Label _poseNumber = null!;
    private Button _nextPose = null!;
    private Button _previousPose = null!;
    private Button _faceCameraButton = null!;
    private Button _bodyCameraButton = null!;

    private void BuildPreviewMotionControls(HBoxContainer footer)
    {
        var controls = new HBoxContainer { SizeFlagsVertical = SizeFlags.ShrinkCenter };
        controls.AddThemeConstantOverride("separation", ToolbarGap);
        footer.AddChild(controls);
        var poseLabel = Text(controls, "Pose", ChromeLabelFontSize);
        poseLabel.Modulate = Muted;
        _poseNumber = Text(controls, "", ChromeControlFontSize);
        _poseNumber.Name = "PreviewPoseNumber";
        var arrows = new VBoxContainer();
        arrows.AddThemeConstantOverride("separation", 0);
        controls.AddChild(arrows);
        var arrowBackground = new StyleBoxEmpty();
        _nextPose = AddArrow(true);
        _previousPose = AddArrow(false);
        RefreshPreviewPoseControls();

        Button AddArrow(bool next)
        {
            var button = new Button
            {
                AccessibilityName = next ? "Next preview pose" : "Previous preview pose",
                Flat = true,
                Icon = arrows.GetThemeIcon(next ? "up" : "down", "SpinBox"),
                IconAlignment = HorizontalAlignment.Center,
                CustomMinimumSize = new(ToolbarIconSize, CreatorControlHeight / 2)
            };
            button.AddThemeStyleboxOverride("normal", arrowBackground);
            button.AddThemeStyleboxOverride("hover", arrowBackground);
            button.AddThemeStyleboxOverride("pressed", arrowBackground);
            button.AddThemeStyleboxOverride("disabled", arrowBackground);
            arrows.AddChild(button);
            button.Pressed += ChangePose;

            return button;

            void ChangePose()
            {
                bool focused = button.HasFocus();
                _preview.SetEditorPoseNumber(_preview.EditorPoseNumber + (next ? 1 : -1));
                PhotoChanged();
                RefreshPreviewPoseControls();
                if (focused && button.Disabled)
                    (next ? _previousPose : _nextPose).GrabFocus();
            }
        }
    }

    private void RefreshPreviewPoseControls()
    {
        int number = _preview.EditorPoseNumber;
        _poseNumber.Text = number.ToString(CultureInfo.InvariantCulture);
        _previousPose.Disabled = number == 0;
        _nextPose.Disabled = number == _preview.LastEditorPoseNumber;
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
        int selectedIndex = states.FindIndex(clothingState => clothingState.Id == _clothingState);
        if (selectedIndex < 0)
        {
            selectedIndex = 0;
            _clothingState = states[selectedIndex].Id;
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

        if (_clothingStatePicker.Selected != selectedIndex)
            _clothingStatePicker.Select(selectedIndex);
    }

    private readonly Dictionary<(int Gender, int Height, int Slot), List<CreatorCatalog.Choice>> _clothingStatesCache = [];

    private List<CreatorCatalog.Choice> ClothingStates()
    {
        string heightKey = Document.Gender == 0 ? "maleHeight" : "height";
        int bodyType = (int)Document.Get(heightKey);
        int slot = Document.Wardrobe[_useCase].Style;
        var outfitKey = (Document.Gender, bodyType, slot);
        if (_clothingStatesCache.TryGetValue(outfitKey, out var cached))
        {
            return cached;
        }

        var clothingStates = new List<CreatorCatalog.Choice>
        {
            new((int)ClothingPreviewState.Dressed, "Dressed")
        };
        string prefix = Document.Gender == 0 ? "S00" : "A00";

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
        if (Assets.Instance.VoicePreview(personalityId) is not { } voice)
            return;

        var settings = GameSettings.Instance;
        float gain = settings?.PersonalityVoiceGain(personalityId) ?? 1f;
        if (gain <= 0f)
            return;

        _voicePreview.Stream = voice;
        int voicePitch = (int)Document.Get("voicePitch");
        _voicePreview.PitchScale = CharacterVoice.PitchScale(voicePitch);
        _voicePreview.VolumeDb = settings?.ChannelVolumeDb("voice", gain) ?? 0;
        _voicePreview.Play();
    }
}
