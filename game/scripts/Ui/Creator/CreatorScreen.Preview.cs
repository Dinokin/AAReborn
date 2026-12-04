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
    private const int PoseArrowWidth = 26;
    private const int PoseNumberWidth = 36;
    private const int PoseControlGap = 2;
    private Button _previousPose = null!;
    private Label _poseNumber = null!;
    private Button _nextPose = null!;

    private void BuildPreviewMotionControls(HBoxContainer footer)
    {
        var poseLabel = Text(footer, "Pose", ChromeLabelFontSize);
        poseLabel.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        poseLabel.Modulate = Muted;
        var poseControls = new HBoxContainer();
        poseControls.AddThemeConstantOverride("separation", PoseControlGap);
        footer.AddChild(poseControls);
        _previousPose = AddPoseArrow(next: false);
        _poseNumber = Text(poseControls, "", ChromeControlFontSize);
        _poseNumber.Name = "PreviewPoseNumber";
        _poseNumber.CustomMinimumSize = new(PoseNumberWidth, 0);
        _poseNumber.HorizontalAlignment = HorizontalAlignment.Center;
        _poseNumber.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        _nextPose = AddPoseArrow(next: true);
        RefreshPreviewPoseControls();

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

        Button AddPoseArrow(bool next)
        {
            var button = new Button
            {
                Name = next ? "NextPreviewPose" : "PreviousPreviewPose",
                Text = next ? ">" : "<",
                CustomMinimumSize = new(PoseArrowWidth, CreatorControlHeight),
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                AccessibilityName = next ? "Next preview pose" : "Previous preview pose"
            };
            button.AddThemeFontSizeOverride("font_size", ChromeControlFontSize);
            poseControls.AddChild(button);
            button.Pressed += ChangePose;

            return button;

            void ChangePose()
            {
                bool focused = button.HasFocus();
                _preview.SetEditorPoseNumber(_preview.EditorPoseNumber + (next ? 1 : -1));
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
