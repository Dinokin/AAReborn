using System.Globalization;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Ui.Menus;

namespace AAReborn.Ui.Campus;

public partial class CampusMap : Control
{
    private const string RoomSpritePrefix = "MAP_";
    private const int RoomSpriteKeyLength = 6;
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

    private sealed record RoomTile(TextureButton Button, ColorRect Shade, OriginalCampusSprite Sprite);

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
        var sprites = OriginalCampusLayouts.ReadMap(Assets.Instance.ReadMember);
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
}
