using System.Numerics;
using AAReborn.AssetLoading;
using AAReborn.Gameplay.Campus;
using Godot;
using static AAReborn.Ui.UiStyle;
using Vector2 = Godot.Vector2;

namespace AAReborn.Ui.Campus;

public partial class CampusMap : Control
{
    private const int StarSize = 30;
    private const int AtlasColumns = 8;
    private const float MarkerPulseAmplitude = .14f;
    private const float MarkerPulseFrequency = 5;
    private static readonly Vector2 AtlasPhotoSize = new(348, 210);
    private static readonly Vector2 TileSize = new(116, 70);
    private static readonly Color CurrentColor = new("ffe363");
    private static readonly Color BorderColor = new("bddfff");

    // DEVIATION: the original map uses baked links and hover labels. Space the rooms by campus ID for permanent captions and draw the actual exits.
    private static readonly Vector2[] Centers =
    [
        new(927, 531),
        new(1205, 445),
        new(362, 577),
        new(1205, 531),
        new(216, 448),
        new(216, 539),
        new(75, 448),
        new(75, 539),
        new(782, 448),
        new(782, 577),
        new(530, 343),
        new(782, 343),
        new(782, 174),
        new(362, 448),
        new(216, 343),
        new(216, 174),
        new(782, 671),
        new(927, 671),
        new(928, 398),
        new(928, 288),
        new(458, 257),
        new(602, 257),
        new(620, 117),
        new(923, 174),
        new(1064, 174),
        new(530, 448),
        new(366, 343),
        new(460, 174),
        new(216, 671),
        new(1205, 231),
        new(1205, 338),
        new(499, 671),
        new(362, 671),
        new(75, 231),
        new(75, 117),
        new(75, 343),
        new(638, 671),
        new(530, 577),
        new(1205, 117),
        new(1112, 646)
    ];

    private readonly RoomTile[] _rooms = new RoomTile[Centers.Length];
    private TextureRect _marker = null!;
    private float _markerTime;
    private CampusRoomRoutes? _routes;
    private int _styledRoom = -1;

    internal event Action<int>? RoomSelected;
    internal event Action<bool>? Closed;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        Close();
    }

    internal void Open(int currentRoomId, CampusWorld world, MeetingRoster roster, bool allowCurrent = false)
    {
        if (_routes is null)
        {
            _routes = world.Routes;
            Build(currentRoomId);
        }
        else if (_styledRoom != currentRoomId)
        {
            if ((uint)_styledRoom < _rooms.Length)
                _rooms[_styledRoom].SetCurrent(false);

            if ((uint)currentRoomId < _rooms.Length)
                _rooms[currentRoomId].SetCurrent(true);
        }

        _styledRoom = currentRoomId;

        GetViewport().GuiGetFocusOwner()?.ReleaseFocus();
        _markerTime = 0;
        _marker.Scale = Vector2.One;
        _marker.Visible = false;
        RefreshRoomPeople(roster, world);

        for (var room = 0; room < _rooms.Length; room++)
        {
            RoomTile tile = _rooms[room];
            bool current = room == currentRoomId;
            tile.Button.Disabled = current ? !allowCurrent : world.Routes.GetRoute(currentRoomId, room).Count == 0;

            if (current)
            {
                _marker.Position = tile.Button.Position + (tile.Badge is { Visible: true } ? new Vector2(-10, 16) : -Vector2.One * 7);
                _marker.Show();
            }
        }

        Show();
        SetProcess(_marker.Visible);
        SetProcessInput(true);
    }

    internal void FitViewport()
    {
        Size = GetViewportRect().Size;
        Position = (UiLayout.Frame - Size) / 2;
    }

    internal void Close()
    {
        DismissMeetings();
        Hide();
        SetProcess(false);
        SetProcessInput(false);
    }

    public override void _Input(InputEvent inputEvent)
    {
        if (MenuShortcuts.IsQuitShortcut(inputEvent))
            return;

        ScrollMeetings(inputEvent);

        if (!IsVisibleInTree() || (!inputEvent.IsActionPressed("menu_back") && !inputEvent.IsActionPressed("ui_cancel")))
            return;

        GetViewport().SetInputAsHandled();
        Back(inputEvent is InputEventMouse);
    }

    internal void Back(bool hideFocus)
    {
        if (_meetingOverlay is not null)
        {
            DismissMeetings();

            return;
        }

        Cancel(hideFocus);
    }

    public override void _Process(double delta)
    {
        _markerTime += (float)delta;
        _marker.Scale = Vector2.One * (1 + MarkerPulseAmplitude * Mathf.Sin(_markerTime * MarkerPulseFrequency));
    }

    public override void _Draw()
    {
        if (_routes is null)
            return;

        DrawSetTransform((Size - UiLayout.Frame) / 2);

        for (var origin = 0; origin < Centers.Length; origin++)
        {
            IReadOnlyList<int> exits = _routes.GetExits(origin);

            for (var index = 0; index < exits.Count; index++)
            {
                int destination = exits[index];

                if (destination > origin && destination < Centers.Length)
                    DrawLink((CampusRoom)origin, (CampusRoom)destination);
            }
        }
    }

    private void DrawLink(CampusRoom origin, CampusRoom destination)
    {
        Vector2 start = Centers[(int)origin];
        Vector2 end = Centers[(int)destination];

        Vector2 bend = destination switch
        {
            CampusRoom.Courtyard when origin == CampusRoom.MainGate => new Vector2(658, start.Y),
            CampusRoom.CafeteriaFront when origin == CampusRoom.BuildingEntrance => new Vector2(end.X, start.Y),
            CampusRoom.Station when origin == CampusRoom.CampusRoute => new Vector2(start.X, end.Y),
            _ => end
        };

        Color line = origin == CampusRoom.FemaleLockerRoom || destination == CampusRoom.FemaleRestroom ? new Color("ffa0e8") : new Color("88e3ff");
        const int stroke = 5;
        const int outline = 10;
        Color edge = new("0b305c");
        DrawLine(start, bend, edge, outline, true);

        if (bend != end)
            DrawLine(bend, end, edge, outline, true);

        DrawLine(start, bend, line, stroke, true);

        if (bend != end)
        {
            DrawLine(bend, end, line, stroke, true);
            DrawCircle(bend, stroke * .5f, line);
        }
    }

    private void Build(int currentRoomId)
    {
        var backdrop = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/campus_map.gdshader")
        };

        backdrop.SetShaderParameter("header", Assets.Instance.Appearance.Header);
        backdrop.SetShaderParameter("accent", Assets.Instance.Appearance.Primary);

        var background = new ColorRect
        {
            Name = "Background",
            Material = backdrop,
            ShowBehindParent = true,
            MouseFilter = MouseFilterEnum.Ignore
        };

        AddChild(background);
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var frame = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore
        };

        AddChild(frame);
        UiLayout.CenterFrame(frame);

        var back = new TextureButton
        {
            Name = "Back",
            AccessibilityName = Assets.Instance.Strings.Get("common.close", "Close")
        };

        AddChild(back);
        _bars = new RosterBars(this, back, BarLayout.Close);
        _bars.Refresh(Assets.Instance.Strings.Get("campus.map", "Map"));
        back.Pressed += CancelFromButton;

        Dictionary<string, OriginalCampusSprite> sprites = OriginalCampusLayouts.ReadMap(Assets.Instance.ReadMember);
        Texture2D? customMap = null;

        if (sprites.TryGetValue("BG", out OriginalCampusSprite? art))
            customMap = art.File.Equals("sp_12_00_00.bmp", StringComparison.OrdinalIgnoreCase) ? Assets.Instance.MapOverride(art.File) : Assets.Instance.Texture(art.File);

        Texture2D atlas = customMap ?? GD.Load<Texture2D>("res://game/textures/campus_rooms.png");

        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/campus_tile.gdshader")
        };

        material.SetShaderParameter("extent", TileSize);
        var focus = new StyleBoxEmpty();

        // Keep the atlas bound across tiles. Mirrored captions can overlap adjacent tiles and need their original draw order.
        Control? captions = null;

        if (!frame.IsLayoutRtl())
        {
            captions = new Control
            {
                MouseFilter = MouseFilterEnum.Ignore
            };

            frame.AddChild(captions);
            captions.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }

        for (var room = 0; room < Centers.Length; room++)
        {
            var name = $"MAP_{room:00}";

            var button = new TextureButton
            {
                Name = name,
                FocusMode = FocusModeEnum.All,
                IgnoreTextureSize = true,
                StretchMode = TextureButton.StretchModeEnum.Scale,
                Material = material
            };

            if (customMap is null)
                button.TextureNormal = new AtlasTexture
                {
                    Atlas = atlas,
                    Region = new Rect2(new Vector2(room % AtlasColumns, room / AtlasColumns) * AtlasPhotoSize, AtlasPhotoSize)
                };
            else if (sprites.TryGetValue(name, out OriginalCampusSprite? sprite))
                button.TextureNormal = new AtlasTexture
                {
                    Atlas = atlas,
                    Region = sprite.Bounds.Grow(-4)
                };

            button.AddThemeStyleboxOverride("focus", focus);
            Vector2 origin = Centers[room] - TileSize / 2;
            Place(frame, button, new Rect2(origin, TileSize));
            Vector2 captionOrigin = new Vector2(5, 8) + (captions is null ? Vector2.Zero : origin);
            Label caption = _bars.RoomLabel(captions ?? button, name, new Rect2(captionOrigin, TileSize - new Vector2(10, 13)), 13);
            caption.VerticalAlignment = VerticalAlignment.Bottom;
            caption.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            caption.MaxLinesVisible = 3;
            caption.AddThemeConstantOverride("line_spacing", -1);
            caption.AddThemeConstantOverride("outline_size", 2);
            caption.AddThemeColorOverride("font_outline_color", new Color("071935"));
            caption.Text = CampusIndicator.RoomName(room);
            _rooms[room] = new RoomTile(button, caption);
            _rooms[room].SetCurrent(room == currentRoomId);
            BindRoom(button, room);
        }

        if (captions is not null)
            frame.MoveChild(captions, -1);

        _marker = Icon(frame, GD.Load<Texture2D>("res://game/textures/svgs/current.svg"), new Rect2(0, 0, StarSize, StarSize));
        _marker.Name = "CurrentRoom";
        _marker.PivotOffset = _marker.Size / 2;
    }

    private void BindRoom(TextureButton button, int room)
    {
        button.MouseEntered += Highlight;
        button.MouseExited += Highlight;
        button.FocusEntered += Highlight;
        button.FocusExited += Highlight;
        button.Pressed += SelectRoom;

        void Highlight()
        {
            button.SelfModulate = !button.Disabled && (button.IsHovered() || button.HasFocus(true)) ? new Color(1.4f, 1.4f, 1.4f) : Colors.White;
        }

        void SelectRoom()
        {
            TrySelectRoom(room);
        }
    }

    private void TrySelectRoom(int room)
    {
        if (_meetingOverlay is null && IsVisibleInTree() && !_rooms[room].Button.Disabled)
            RoomSelected?.Invoke(room);
    }

    private static TextureRect Icon(Control parent, Texture2D texture, Rect2 bounds)
    {
        var icon = new TextureRect
        {
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = MouseFilterEnum.Ignore,
            CustomMinimumSize = bounds.Size
        };

        Place(parent, icon, bounds);

        return icon;
    }

    private void CancelFromButton()
    {
        Cancel(GetViewport().GuiGetFocusOwner()?.HasFocus(true) != true);
    }

    private void Cancel(bool hideFocus)
    {
        if (!IsVisibleInTree())
            return;

        Close();
        Closed?.Invoke(hideFocus);
    }

    private sealed record RoomTile(TextureButton Button, Label Caption)
    {
        internal TextureButton? Badge { get; set; }
        internal uint Seats { get; set; }
        internal uint Scheduled { get; set; }

        internal void SetCurrent(bool current)
        {
            Button.AccessibilityName = current ? $"{Caption.Text} ({Assets.Instance.Strings.Get("campus.current", "current location")})" : Caption.Text;
            Button.SetInstanceShaderParameter("border", current ? CurrentColor : BorderColor);
            Caption.Modulate = current ? CurrentColor : Colors.White;
        }

        internal int NextSeat(uint remaining)
        {
            uint meetings = remaining & Scheduled;

            return BitOperations.TrailingZeroCount(meetings != 0 ? meetings : remaining);
        }
    }
}