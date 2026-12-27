using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;
using AAReborn.Settings;
using Godot;
using static AAReborn.Ui.Editors.EditorTheme;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private Button _nextPose = null!;
    private Label _poseNumber = null!;
    private Button _previousPose = null!;

    private void BuildPreviewMotionControls(HBoxContainer footer)
    {
        var controls = new HBoxContainer
        {
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };

        controls.AddThemeConstantOverride("separation", ToolbarGap);
        footer.AddChild(controls);
        Label poseLabel = Text(controls, "Pose");
        poseLabel.Modulate = Muted;
        _poseNumber = Text(controls, "");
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
                CustomMinimumSize = Mobile ? new Vector2(ToolbarButtonSize, EditorRowHeight) : new Vector2(ToolbarIconSize, EditorControlHeight / 2)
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
                bool focused = button.HasFocus(true);
                _preview.ApplyEditorPose(_preview.AdjacentEditorPose(next), false);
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
        _nextPose.Disabled = number == _preview.AdjacentEditorPose(true);
    }

    private void RefreshClothingStates()
    {
        List<CreatorCatalog.Choice> states = CreatorCatalog.ClothingStates(Document, (WardrobeSlot)_useCase);
        int selectedIndex = states.FindIndex(clothingState => clothingState.Id == _clothingState);

        if (selectedIndex < 0)
        {
            selectedIndex = 0;
            _clothingState = states[selectedIndex].Id;
            QueuePreview();
        }

        bool changed = _clothingStatePicker.ItemCount != states.Count;

        for (var itemIndex = 0; !changed && itemIndex < states.Count; itemIndex++)
            changed = _clothingStatePicker.GetItemId(itemIndex) != states[itemIndex].Id || _clothingStatePicker.GetItemText(itemIndex) != states[itemIndex].Name;

        if (changed)
        {
            _clothingStatePicker.Clear();

            foreach (CreatorCatalog.Choice state in states)
                _clothingStatePicker.AddItem(state.Name, state.Id);
        }

        if (_clothingStatePicker.Selected != selectedIndex)
            _clothingStatePicker.Select(selectedIndex);
    }

    private void PlayVoicePreview()
    {
        _voicePreview.Stop();
        var personalityId = (int)Document.Get("personality");

        if (Assets.Instance.VoicePreview(personalityId) is not { } voice)
            return;

        GameSettings? settings = GameSettings.Instance;
        float gain = settings?.PersonalityVoiceGain(personalityId) ?? 1f;

        if (gain <= 0f)
            return;

        _voicePreview.Stream = voice;
        var voicePitch = (int)Document.Get("voicePitch");
        _voicePreview.PitchScale = CharacterVoice.PitchScale(voicePitch);
        _voicePreview.VolumeDb = settings?.ChannelVolumeDb("voice", gain) ?? 0;
        _voicePreview.Play();
    }
}