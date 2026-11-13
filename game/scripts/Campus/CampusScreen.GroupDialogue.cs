using Godot;

public partial class CampusScreen
{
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

    private void ShowPlayerGroupLine(int seat, string caption, AudioStream? voice)
    {
        ClearPlayerGroupLine();
        if (!_details.Roster.TryGetValue(seat, out var member))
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
        AddArt("CaptionBand", "sp_06_01_02.tga", new(
            0,
            624,
            1280,
            96));
        AddArt("SpeakerPlate", "sp_06_01_01.tga", new(
            0,
            592,
            320,
            32));
        AddLabel(
            "Speaker",
            $"{member.Family} {member.Given}".Trim(),
            new(
                8,
                592,
                304,
                32),
            22)
            .TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        var text = AddLabel(
            "Caption",
            caption,
            new(
                280,
                630,
                984,
                84),
            23);
        text.VerticalAlignment = VerticalAlignment.Top;
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        if (voice is not null && (uint)member.Personality < GameSettings.Personalities.Length)
        {
            var settings = GameSettings.Instance;
            string key = GameSettings.Personalities[member.Personality].ToLowerInvariant();
            if (settings.GetValue("sound", key + "_enabled").AsBool())
            {
                float gain = settings.GetValue("sound", key + "_volume").AsSingle() / 100;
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
            panel.AddChild(new TextureRect
            {
                Name = name,
                Position = bounds.Position,
                Size = bounds.Size,
                Texture = Assets.Instance.Texture(file),
                MouseFilter = MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            });
        }

        Label AddLabel(
            string name,
            string value,
            Rect2 bounds,
            int fontSize)
        {
            var label = new Label
            {
                Name = name,
                Text = value,
                Position = bounds.Position,
                Size = bounds.Size,
                MouseFilter = MouseFilterEnum.Ignore,
                VerticalAlignment = VerticalAlignment.Center,
            };
            label.AddThemeFontSizeOverride("font_size", fontSize);
            label.AddThemeConstantOverride("outline_size", 3);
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
