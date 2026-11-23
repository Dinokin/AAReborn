using System.Globalization;
using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Ui.Menus;

namespace AAReborn.Ui.Campus;

public partial class CampusMap : Control
{
    private const int ShiftJisCodePage = 932;
    private const string RoomSpritePrefix = "MAP_";
    private const int RoomSpriteKeyLength = 6;
    private const int TextureDefinitionFieldCount = 3;
    private const int SpriteFieldCount = 6;
    private const int TextureLabelColumn = 0;
    private const int TextureFileColumn = 2;
    private const int SpriteNameColumn = 0;
    private const int SpriteTextureColumn = 1;
    private const int SpriteWidthColumn = 2;
    private const int SpriteHeightColumn = 3;
    private const int SpriteXColumn = 4;
    private const int SpriteYColumn = 5;
    private const int TextureLabelPartCount = 3;
    private const int FallbackBackX = 1200;
    private const int FallbackBackY = 664;
    private const int FallbackBackWidth = 72;
    private const int FallbackBackHeight = 48;
    private const float MarkerInitialScale = 0.5f;
    private const float MarkerPivotFraction = 0.5f;
    private const float MarkerPulseAmplitude = 0.25f;
    private const float MarkerPulseFrequency = 5.0f;
    private static readonly Color UnavailableRoomShade = new(
        0,
        0,
        0,
        0.55f);
    private static readonly Color UnavailableRoomName = new(0.5f, 0.5f, 0.5f);
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

    private sealed record Sprite(string File, string Label, Rect2 Bounds);
    private sealed record RoomTile(TextureButton Button, ColorRect Shade, Sprite Sprite);

    private readonly Dictionary<int, RoomTile> _rooms = [];
    private readonly Dictionary<int, TextureRect> _meetingMarkers = [];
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

    internal void Open(int currentRoomId, Func<int, bool> canNavigate, Func<int, bool> hasMeeting, bool allowCurrent = false)
    {
        if (!_built)
        {
            Build();
        }

        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        foreach (var (room, tile) in _rooms)
        {
            bool isCurrentRoom = room == currentRoomId;
            bool unavailable = (!isCurrentRoom || allowCurrent) && !canNavigate(room);
            tile.Button.Disabled = (isCurrentRoom && !allowCurrent) || unavailable;
            tile.Button.TooltipText = unavailable ? "Unavailable" : "";
            tile.Button.AccessibilityName = isCurrentRoom ? $"{tile.Sprite.Label} (current location)" : tile.Sprite.Label;
            tile.Shade.Visible = unavailable;
        }

        foreach (var (room, marker) in _meetingMarkers)
            marker.Visible = hasMeeting(room);

        if (_marker is not null)
        {
            _markerTime = 0;
            _marker.Visible = _rooms.TryGetValue(currentRoomId, out var tile);
            if (tile is not null)
            {
                _marker.Position = tile.Sprite.Bounds.GetCenter() - _marker.PivotOffset;
            }

            _marker.Scale = Vector2.One * MarkerInitialScale;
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

    public override void _Input(InputEvent inputEvent)
    {
        if (MenuShortcuts.IsQuitShortcut(inputEvent))
        {
            return;
        }

        if (!IsVisibleInTree() || (!inputEvent.IsActionPressed("menu_back") && !inputEvent.IsActionPressed("ui_cancel")))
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
        var marker = _marker!;
        var scale = Vector2.One;
        float phase = _markerTime * MarkerPulseFrequency;
        float pulse = 1.0f + MarkerPulseAmplitude * Mathf.Sin(phase);
        marker.Scale = scale * pulse;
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
                Position = new Vector2(FallbackBackX, FallbackBackY),
                Size = new Vector2(FallbackBackWidth, FallbackBackHeight)
            };
            AddChild(close);
            close.Pressed += Cancel;

            return;
        }

        AddArt("Background", background.Bounds).Texture = backgroundTexture;
        foreach (var (name, sprite) in sprites)
        {
            if (name.Length != RoomSpriteKeyLength || !name.StartsWith(RoomSpritePrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var roomText = name.AsSpan(RoomSpritePrefix.Length);
            if (!int.TryParse(roomText, CultureInfo.InvariantCulture, out int room))
            {
                continue;
            }

            var button = AddButton(name, sprite.Bounds);
            var shade = new ColorRect
            {
                Color = UnavailableRoomShade,
                Size = sprite.Bounds.Size,
                MouseFilter = MouseFilterEnum.Ignore,
                Visible = false,
            };
            button.AddChild(shade);
            var rooms = _rooms;
            var tile = new RoomTile(button, shade, sprite);
            rooms.Add(room, tile);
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

        var emptyBounds = new Rect2();
        _focusBackground = AddArt("FocusBackground", emptyBounds);
        _roomName = AddArt("RoomName", emptyBounds);
        _focusGlow = AddArt("FocusGlow", emptyBounds);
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
            _marker.PivotOffset = now.Bounds.Size * MarkerPivotFraction;
        }

        // 4B9B20 shows the authored COMEHERE sprite for each active reservation room.
        foreach (int room in _rooms.Keys)
        {
            string markerName = $"COMEHERE_{room:D2}";
            if (!sprites.TryGetValue(markerName, out var sprite))
                continue;

            var marker = AddArt(markerName, sprite.Bounds);
            marker.Texture = Assets.Instance.Texture(sprite.File);
            _meetingMarkers.Add(room, marker);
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
        _roomName.Modulate = tile.Shade.Visible ? UnavailableRoomName : Colors.White;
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
        var layoutBytes = Assets.Instance.ReadMember("jg2p00_00_00", "2DMap.lst");
        if (layoutBytes is null)
        {
            return sprites;
        }

        var textures = new List<(string Label, string File)>();
        bool spriteRows = false;
        string layout = ShiftJis.GetString(layoutBytes);
        using var reader = new StringReader(layout);
        while (reader.ReadLine() is { } line)
        {
            if (line == "SP")
            {
                spriteRows = true;
            }

            var layoutColumns = line.Split('\t');
            if (!spriteRows && layoutColumns.Length >= TextureDefinitionFieldCount)
            {
                textures.Add((layoutColumns[TextureLabelColumn], layoutColumns[TextureFileColumn]));
            }
            else if (spriteRows && layoutColumns.Length >= SpriteFieldCount &&
                int.TryParse(layoutColumns[SpriteTextureColumn], CultureInfo.InvariantCulture, out int texture) &&
                texture >= 0 && texture < textures.Count &&
                int.TryParse(layoutColumns[SpriteWidthColumn], CultureInfo.InvariantCulture, out int width) &&
                int.TryParse(layoutColumns[SpriteHeightColumn], CultureInfo.InvariantCulture, out int height) &&
                int.TryParse(layoutColumns[SpriteXColumn], CultureInfo.InvariantCulture, out int spriteX) &&
                int.TryParse(layoutColumns[SpriteYColumn], CultureInfo.InvariantCulture, out int spriteY))
            {
                var (label, file) = textures[texture];
                var name = layoutColumns[SpriteNameColumn].StartsWith("BG_", StringComparison.Ordinal) ? "BG" : layoutColumns[SpriteNameColumn];
                var roomLabel = label.Split('_', TextureLabelPartCount).Last();
                var bounds = new Rect2(
                    spriteX,
                    spriteY,
                    width,
                    height);
                sprites[name] = new Sprite(file, roomLabel, bounds);
            }
        }

        return sprites;
    }
}
