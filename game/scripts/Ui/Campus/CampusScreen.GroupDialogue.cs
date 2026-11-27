using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio;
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
    private int _groupVoiceSpeakerSeat;

    private double PlayPlayerGroupCall()
    {
        PlayPlayerGesture(CampusGesture.CallGroup);

        return _avatar?.GestureDuration(CampusGesture.CallGroup) ?? 0;
    }

    private void ClearPlayerGroupCall()
    {
        _avatar?.ClearGesture();
    }

    private double ShowPlayerGroupLine(int speakerSeat, string? caption, AudioStream? voice, int? aboutSeat = null)
    {
        ClearPlayerGroupLine();
        if (!_details.Roster.TryGetValue(speakerSeat, out var member))
            return 0;

        double duration = 0;
        if (voice is not null)
        {
            float pitch = CharacterVoice.PitchScale(member);
            _groupVoiceSpeakerSeat = speakerSeat;
            _groupVoice = new AudioStreamPlayer
            {
                Name = "GroupVoice",
                PitchScale = pitch,
                Stream = voice,
            };
            AddChild(_groupVoice);
            RefreshGroupVoiceVolume();
            _groupVoice.Play();
            if (caption is null && _world.Location(speakerSeat) is { } speaker && speaker.Room == _currentRoom)
                ShowCampusSubtitle(speakerSeat, _groupVoice, aboutSeat);

            duration = voice.GetLength() / pitch;
        }

        if (caption is null)
            return duration;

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

        return duration;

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
        if (_groupVoice is not null && _details.Roster.TryGetValue(_groupVoiceSpeakerSeat, out var speaker))
            _groupVoice.VolumeDb = NpcVoiceVolume(speaker.Personality, background: false);
    }

    private void ClearPlayerGroupLine()
    {
        if (_groupVoice is { } voice)
        {
            _groupVoice = null;
            _speechBubbles?.Clear(voice);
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
