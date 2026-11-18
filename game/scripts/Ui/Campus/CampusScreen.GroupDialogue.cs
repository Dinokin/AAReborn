using Godot;

public partial class CampusScreen
{
    private const int GroupSpeakerFontSize = 22;
    private const int GroupCaptionFontSize = 23;
    private const int GroupLabelOutlineSize = 3;
    private const float GroupVoicePercentScale = 100;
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

    private double PlayPlayerGroupCall()
    {
        _avatar?.PlayGesture(CampusGesture.CallGroup);

        return _avatar?.GestureDuration(CampusGesture.CallGroup) ?? 0;
    }

    private void ClearPlayerGroupCall()
    {
        _avatar?.ClearGesture();
    }

    private void ShowPlayerGroupLine(int speakerSeat, string caption, AudioStream? voice)
    {
        ClearPlayerGroupLine();
        if (!_details.Roster.TryGetValue(speakerSeat, out var member))
        {
            return;
        }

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
            GroupCaptionFontSize);
        text.VerticalAlignment = VerticalAlignment.Top;
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        if (voice is not null && (uint)member.Personality < GameSettings.Personalities.Length)
        {
            var settings = GameSettings.Instance;
            string personalityKey = GameSettings.Personalities[member.Personality].ToLowerInvariant();
            string enabledKey = personalityKey + "_enabled";
            if (settings.GetValue("sound", enabledKey).AsBool())
            {
                string volumeKey = personalityKey + "_volume";
                float gain = settings.GetValue("sound", volumeKey).AsSingle() / GroupVoicePercentScale;
                var player = new AudioStreamPlayer
                {
                    Name = "GroupVoice",
                    Stream = voice,
                    VolumeDb = settings.ChannelVolumeDb("voice", gain),
                };
                panel.AddChild(player);
                player.Play();
            }
        }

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

    private void ClearPlayerGroupLine()
    {
        if (_groupDialogue is not { } panel)
        {
            return;
        }

        _groupDialogue = null;
        RemoveChild(panel);
        panel.QueueFree();
    }
}
