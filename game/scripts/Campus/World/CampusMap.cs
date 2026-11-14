using System.Globalization;
using System.Text;
using Godot;

public partial class CampusMap : Control
{
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

    private sealed record Sprite(string File, string Label, Rect2 Bounds);
    private sealed record RoomTile(TextureButton Button, ColorRect Shade, Sprite Sprite);

    private readonly Dictionary<int, RoomTile> _rooms = [];
    private TextureRect? _focusBackground;
    private TextureRect? _roomName;
    private TextureRect? _focusGlow;
    private TextureRect? _marker;
    private bool _built;
    private float _markerTime;

    internal event Action<int>? RoomSelected;
    internal event Action? Closed;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        Close();
    }

    internal void Open(int currentRoom, Func<int, bool> canNavigate, bool allowCurrent = false)
    {
        if (!_built)
        {
            Build();
        }

        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        foreach (var (room, tile) in _rooms)
        {
            bool current = room == currentRoom;
            bool unavailable = (!current || allowCurrent) && !canNavigate(room);
            tile.Button.Disabled = (current && !allowCurrent) || unavailable;
            tile.Button.TooltipText = unavailable ? "Unavailable" : "";
            tile.Button.AccessibilityName = current ? $"{tile.Sprite.Label} (current location)" : tile.Sprite.Label;
            tile.Shade.Visible = unavailable;
        }

        if (_marker is not null)
        {
            _markerTime = 0;
            _marker.Visible = _rooms.TryGetValue(currentRoom, out var tile);
            if (tile is not null)
            {
                _marker.Position = tile.Sprite.Bounds.GetCenter() - _marker.PivotOffset;
            }

            _marker.Scale = Vector2.One * 0.5f;
        }

        Show();
        RefreshRoomPreview();
        SetProcess(_marker is { Visible: true });
    }

    internal void Close()
    {
        Hide();
        SetProcess(false);
    }

    public override void _Input(InputEvent input)
    {
        if (!IsVisibleInTree() || (!input.IsActionPressed("menu_back") && !input.IsActionPressed("ui_cancel")))
        {
            return;
        }

        GetViewport().SetInputAsHandled();
        Cancel();
    }

    public override void _Process(double delta)
    {
        // The native map pulses its location star around the center of the room tile.
        _markerTime += (float)delta;
        _marker!.Scale = Vector2.One * (1.0f + 0.25f * Mathf.Sin(_markerTime * 5.0f));
    }

    private void Build()
    {
        _built = true;
        var sprites = ReadLayout();
        if (!sprites.TryGetValue("BG", out var background) ||
            !sprites.TryGetValue("SEL_RETURN", out var back) ||
            Assets.Instance.Texture(background.File) is not { } backgroundTexture)
        {
            var notice = new Label
            {
                Text = "The campus map could not be loaded.",
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            AddChild(notice);
            notice.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            var close = new Button
            {
                Text = "Back",
                Position = new Vector2(1200, 664),
                Size = new Vector2(72, 48)
            };
            AddChild(close);
            close.Pressed += Cancel;

            return;
        }

        AddArt("Background", background.Bounds).Texture = backgroundTexture;
        foreach (var (name, sprite) in sprites)
        {
            if (name.Length != 6 || !name.StartsWith("MAP_", StringComparison.Ordinal) ||
                !int.TryParse(name.AsSpan(4), CultureInfo.InvariantCulture, out int room))
            {
                continue;
            }

            var button = AddButton(name, sprite.Bounds);
            var shade = new ColorRect
            {
                Color = new Color(
                    0,
                    0,
                    0,
                    0.55f),
                Size = sprite.Bounds.Size,
                MouseFilter = MouseFilterEnum.Ignore,
                Visible = false,
            };
            button.AddChild(shade);
            _rooms.Add(room, new RoomTile(button, shade, sprite));
            button.MouseEntered += RefreshRoomPreview;
            button.MouseExited += RefreshRoomPreview;
            button.FocusEntered += RefreshRoomPreview;
            button.FocusExited += RefreshRoomPreview;
            button.Pressed += () =>
            {
                if (IsVisibleInTree() && !button.Disabled)
                {
                    RoomSelected?.Invoke(room);
                }
            };
        }

        var backButton = AddButton("Back", back.Bounds);
        backButton.AccessibilityName = "Back";
        backButton.Pressed += Cancel;
        var glow = new CanvasItemMaterial
        {
            BlendMode = CanvasItemMaterial.BlendModeEnum.Add
        };
        var backGlow = AddArt("BackGlow", back.Bounds);
        backGlow.Texture = Assets.Instance.Texture(back.File);
        backGlow.Material = glow;
        backGlow.Hide();

        void RefreshBack()
        {
            backGlow.Visible = backButton.IsHovered() || backButton.HasFocus();
        }

        backButton.MouseEntered += RefreshBack;
        backButton.MouseExited += RefreshBack;
        backButton.FocusEntered += RefreshBack;
        backButton.FocusExited += RefreshBack;

        _focusBackground = AddArt("FocusBackground", new Rect2());
        _roomName = AddArt("RoomName", new Rect2());
        _focusGlow = AddArt("FocusGlow", new Rect2());
        _focusGlow.Material = glow;
        if (sprites.TryGetValue("FOCUSBG", out var focus))
        {
            _focusBackground.Texture = Assets.Instance.Texture(focus.File);
        }

        if (sprites.TryGetValue("SEL_MAP", out var highlight))
        {
            _focusGlow.Texture = Assets.Instance.Texture(highlight.File);
        }

        if (sprites.TryGetValue("NOW_MAP", out var now))
        {
            _marker = AddArt("CurrentRoom", now.Bounds);
            _marker.Texture = Assets.Instance.Texture(now.File);
            _marker.PivotOffset = now.Bounds.Size * 0.5f;
        }
    }

    private void Cancel()
    {
        if (!IsVisibleInTree())
        {
            return;
        }

        Close();
        Closed?.Invoke();
    }

    private void RefreshRoomPreview()
    {
        if (_roomName is null)
        {
            return;
        }

        var tile = _rooms.Values.FirstOrDefault(
            tile => tile.Button.IsHovered()) ??
            _rooms.Values.FirstOrDefault(
                tile => tile.Button.HasFocus());
        _focusBackground!.Visible = tile is not null;
        _roomName.Visible = tile is not null;
        _focusGlow!.Visible = tile is not null && !tile.Shade.Visible;
        if (tile is null)
        {
            return;
        }

        var bounds = tile.Sprite.Bounds;
        _focusBackground.Position = _roomName.Position = _focusGlow.Position = bounds.Position;
        _focusBackground.Size = _roomName.Size = _focusGlow.Size = bounds.Size;
        _roomName.Texture = Assets.Instance.Texture(tile.Sprite.File);
        _roomName.Modulate = tile.Shade.Visible ? new Color(0.5f, 0.5f, 0.5f) : Colors.White;
    }

    private TextureRect AddArt(string name, Rect2 bounds)
    {
        var art = new TextureRect
        {
            Name = name,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = MouseFilterEnum.Ignore,
            Position = bounds.Position,
            Size = bounds.Size,
        };
        AddChild(art);

        return art;
    }

    private TextureButton AddButton(string name, Rect2 bounds)
    {
        var button = new TextureButton
        {
            Name = name,
            IgnoreTextureSize = true,
            Position = bounds.Position,
            Size = bounds.Size,
        };
        AddChild(button);

        return button;
    }

    private static Dictionary<string, Sprite> ReadLayout()
    {
        var sprites = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        var data = Assets.Instance.ReadMember("jg2p00_00_00", "2DMap.lst");
        if (data is null)
        {
            return sprites;
        }

        var textures = new List<(string Label, string File)>();
        bool spriteRows = false;
        using var reader = new StringReader(ShiftJis.GetString(data));
        while (reader.ReadLine() is { } line)
        {
            if (line == "SP")
            {
                spriteRows = true;
            }

            var fields = line.Split('\t');
            if (!spriteRows && fields.Length >= 3)
            {
                textures.Add((fields[0], fields[2]));
            }
            else if (spriteRows && fields.Length >= 6 &&
                int.TryParse(fields[1], CultureInfo.InvariantCulture, out int texture) &&
                texture >= 0 && texture < textures.Count &&
                int.TryParse(fields[2], CultureInfo.InvariantCulture, out int width) &&
                int.TryParse(fields[3], CultureInfo.InvariantCulture, out int height) &&
                int.TryParse(fields[4], CultureInfo.InvariantCulture, out int x) &&
                int.TryParse(fields[5], CultureInfo.InvariantCulture, out int y))
            {
                var (label, file) = textures[texture];
                var name = fields[0].StartsWith("BG_", StringComparison.Ordinal) ? "BG" : fields[0];
                var roomLabel = label.Split('_', 3).Last();
                sprites[name] = new Sprite(file, roomLabel, new Rect2(
                    x,
                    y,
                    width,
                    height));
            }
        }

        return sprites;
    }
}
