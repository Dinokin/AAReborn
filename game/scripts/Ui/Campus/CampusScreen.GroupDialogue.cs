using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Ui.Campus.Dialogue;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const int GroupSpeakerFontSize = 22;
    private const int GroupLabelOutlineSize = 3;
    private static readonly Rect2 GroupSpeakerLabelBounds = new(
        8,
        592,
        304,
        32);
    private static readonly Rect2 GroupCaptionBounds = new(
        280,
        630,
        984,
        84);
    private Control? _groupDialogue;
    private AudioStreamPlayer? _groupVoice;
    private int _groupVoicePersonality;

    private double PlayPlayerGroupCall()
    {
        _avatar?.PlayGesture(CampusGesture.CallGroup);

        return _avatar?.GestureDuration(CampusGesture.CallGroup) ?? 0;
    }

    private void ClearPlayerGroupCall()
    {
        _avatar?.ClearGesture();
    }

    private void ShowPlayerGroupLine(int speakerSeat, string? caption, AudioStream? voice)
    {
        ClearPlayerGroupLine();
        if (!_details.Roster.TryGetValue(speakerSeat, out var member))
            return;

        if (voice is not null)
        {
            _groupVoicePersonality = member.Personality;
            _groupVoice = new AudioStreamPlayer
            {
                Name = "GroupVoice",
                Stream = voice,
            };
            AddChild(_groupVoice);
            RefreshGroupVoiceVolume();
            _groupVoice.Play();
        }

        if (caption is null)
            return;

        var panel = new Control
        {
            Name = "GroupDialogue",
            MouseFilter = MouseFilterEnum.Ignore
        };
        _groupDialogue = panel;
        AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        // 59C940 installs these two sprites at the same positions as the original conversation UI.
        AddArt("CaptionBand", "sp_06_01_02.tga", ActivityCaptionBounds);
        AddArt("SpeakerPlate", "sp_06_01_01.tga", ActivitySpeakerBounds);
        string speakerName = $"{member.Family} {member.Given}".Trim();
        AddLabel(
            "Speaker",
            speakerName,
            GroupSpeakerLabelBounds,
            GroupSpeakerFontSize)
            .TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        var text = AddLabel(
            "Caption",
            caption,
            GroupCaptionBounds,
            CampusConversation.CaptionFontSize);
        text.VerticalAlignment = VerticalAlignment.Top;
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        text.AddThemeConstantOverride("line_spacing", CampusConversation.CaptionLineSpacing);

        void AddArt(string name, string file, Rect2 bounds)
        {
            global::Godot.Control dialoguePanel = panel;
            global::Godot.Node artNode = new TextureRect
            {
                Name = name,
                Position = bounds.Position,
                Size = bounds.Size,
                Texture = Assets.Instance.Texture(file),
                MouseFilter = MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            };
            dialoguePanel.AddChild(artNode);
        }

        Label AddLabel(
            string name,
            string labelText,
            Rect2 bounds,
            int fontSize)
        {
            var label = new Label
            {
                Name = name,
                Text = labelText,
                Position = bounds.Position,
                Size = bounds.Size,
                MouseFilter = MouseFilterEnum.Ignore,
                VerticalAlignment = VerticalAlignment.Center,
            };
            label.AddThemeFontSizeOverride("font_size", fontSize);
            label.AddThemeConstantOverride("outline_size", GroupLabelOutlineSize);
            panel.AddChild(label);

            return label;
        }
    }

    private void RefreshGroupVoiceVolume()
    {
        if (_groupVoice is not null)
            _groupVoice.VolumeDb = NpcVoiceVolume(_groupVoicePersonality, background: false);
    }

    private void ClearPlayerGroupLine()
    {
        if (_groupVoice is { } voice)
        {
            _groupVoice = null;
            RemoveChild(voice);
            voice.QueueFree();
        }

        if (_groupDialogue is not { } panel)
            return;

        _groupDialogue = null;
        RemoveChild(panel);
        panel.QueueFree();
    }
}
