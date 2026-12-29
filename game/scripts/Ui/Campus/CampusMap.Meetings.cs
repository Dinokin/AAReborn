using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Rendering.Characters;
using Godot;
using static AAReborn.Ui.UiStyle;
using static System.Numerics.BitOperations;

namespace AAReborn.Ui.Campus;

internal readonly record struct MeetingRoster(ClassData Details, CampusSocialState Social);

public partial class CampusMap
{
    private const int BadgeSize = 36;
    private const int BadgeStep = 28;
    private const int VisibleFaces = 3;
    private const int ClockSize = 17;
    private const int PopupWidth = 274;
    private const int TitleHeight = 50;
    private const int RowHeight = 58;
    private const int MaxRows = 6;
    private const int PopupMargin = 14;
    private const int PointerSize = 12;
    private const int PortraitSize = 44;
    private readonly Portrait?[] _portraits = new Portrait?[ClassData.SeatCount];
    private TextureButton? _activeBadge;
    private RosterBars _bars = null!;
    private ClassData _class = null!;
    private Texture2D? _clock;
    private Control? _meetingOverlay;
    private ScrollContainer? _meetingScroll;
    private ShaderMaterial? _portraitMask;
    private Panel? _selection;

    private void RefreshRoomPeople(MeetingRoster roster, CampusWorld world)
    {
        _class = roster.Details;
        int player = _class.PlayerSeat;
        Span<uint> scheduled = stackalloc uint[_rooms.Length];
        scheduled.Clear();
        roster.Social.CollectPendingMeetings(player, scheduled);

        foreach (RoomTile tile in _rooms)
            tile.Seats = 0;

        uint classmates = 0;

        foreach (int seat in _class.Roster.Keys)
        {
            if (seat == player)
                continue;

            uint bit = 1u << seat;
            classmates |= bit;

            if (world.Location(seat) is { } location && (uint)location.Room < _rooms.Length)
                _rooms[location.Room].Seats |= bit;
        }

        for (var room = 0; room < _rooms.Length; room++)
        {
            RoomTile tile = _rooms[room];
            tile.Scheduled = scheduled[room] & classmates;
            tile.Seats |= tile.Scheduled;

            if (tile.Seats == 0)
            {
                tile.Badge?.Hide();

                continue;
            }

            UpdateBadge(tile, room);
        }
    }

    private void UpdateBadge(RoomTile tile, int room)
    {
        TextureButton? badge = tile.Badge;

        if (badge is null)
        {
            badge = new TextureButton
            {
                Name = "Meeting",
                FocusMode = FocusModeEnum.All,
                IgnoreTextureSize = true,
                AccessibilityName = tile.Caption.Text
            };

            // The portrait strip can overlap a multiline room caption.
            if (tile.Caption.GetParent() != tile.Button)
                tile.Caption.Reparent(tile.Button);

            tile.Button.AddChild(badge);
            tile.Badge = badge;

            if (OS.HasFeature("mobile"))
            {
                tile.Button.GuiInput += OnRoomInput;
                badge.GuiInput += OnRoomInput;
                badge.Pressed += SelectRoom;
            }
            else
            {
                badge.Pressed += ShowList;
            }

            badge.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, BadgeSize / 2, Colors.White));

            for (var index = 0; index < VisibleFaces; index++)
                AddFace(badge, new Rect2(index * BadgeStep, 0, BadgeSize, BadgeSize));
        }

        uint seats = tile.Seats;
        int count = Math.Min(PopCount(seats), VisibleFaces);

        for (var index = 0; index < VisibleFaces; index++)
        {
            TextureRect face = badge.GetChild<TextureRect>(index);
            face.Visible = index < count;

            if (!face.Visible)
                continue;

            int seat = tile.NextSeat(seats);
            SetFace(face, seat, tile.Scheduled);
            seats &= ~(1u << seat);
        }

        int width = BadgeSize + (count - 1) * BadgeStep;
        badge.Size = new Vector2(width, BadgeSize);
        badge.Position = new Vector2((TileSize.X - width) / 2, -10);
        badge.Show();

        void OnRoomInput(InputEvent input)
        {
            if (input is InputEventScreenTouch { Pressed: true, LongPress: true } && tile.Seats != 0)
                ShowMeetings(tile);
        }

        void SelectRoom()
        {
            TrySelectRoom(room);
        }

        void ShowList()
        {
            ShowMeetings(tile);
        }
    }

    private TextureRect AddFace(Control parent, Rect2 bounds)
    {
        _portraitMask ??= new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/meeting_portrait.gdshader")
        };

        var face = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore,
            Material = _portraitMask
        };

        Place(parent, face, bounds);

        return face;
    }

    private void SetFace(TextureRect face, int seat, uint scheduled)
    {
        face.Texture = PortraitFor(seat, _class.Roster[seat].PortraitImage);
        bool meeting = (scheduled & (1u << seat)) != 0;

        if (face.GetChildCount() != 0)
        {
            face.GetChild<TextureRect>(0).Visible = meeting;
        }
        else if (meeting)
        {
            _clock ??= GD.Load<Texture2D>("res://game/textures/svgs/clock.svg");
            TextureRect clock = Icon(face, _clock, new Rect2(0, face.Size.Y - ClockSize + 2, ClockSize, ClockSize));
            clock.Name = "Clock";
        }
    }

    internal void AddTouchPortrait(Control button, int seat, CardPortrait source)
    {
        TextureRect face = AddFace(button, new Rect2(Vector2.Zero, button.Size));
        face.Texture = PortraitFor(seat, source);
    }

    private Texture2D PortraitFor(int seat, CardPortrait source)
    {
        if (_portraits[seat] is { } cached && cached.Source == source)
            return cached.Texture;

        Texture2D texture = CharacterCardImages.PortraitTexture(source) ?? GD.Load<Texture2D>("res://game/textures/svgs/person.svg");
        _portraits[seat] = new Portrait(source, texture);

        return texture;
    }

    private void ShowMeetings(RoomTile tile)
    {
        if (_meetingOverlay is not null)
            return;

        _activeBadge = tile.Badge;

        _meetingOverlay = new Control
        {
            Name = "MeetingOverlay"
        };

        AddChild(_meetingOverlay);
        _meetingOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var outside = new TextureButton
        {
            Name = "Dismiss",
            FocusMode = FocusModeEnum.None,
            SelfModulate = Colors.Transparent
        };

        _meetingOverlay.AddChild(outside);
        outside.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        outside.Pressed += DismissMeetings;

        var shade = new ColorRect
        {
            Color = new Color("03122c38"),
            MouseFilter = MouseFilterEnum.Ignore
        };

        outside.AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var frame = new Control
        {
            MouseFilter = MouseFilterEnum.Ignore
        };

        _meetingOverlay.AddChild(frame);
        UiLayout.CenterFrame(frame);

        _selection = new Panel
        {
            MouseFilter = MouseFilterEnum.Ignore
        };

        _selection.AddThemeStyleboxOverride("panel", Box(Colors.Transparent, 10, Colors.White));
        Place(tile.Button, _selection, new Rect2(Vector2.Zero, TileSize).Grow(3));
        tile.Button.MoveChild(_selection, 0);

        int rows = PopCount(tile.Seats);
        int height = TitleHeight + Math.Min(rows, MaxRows) * RowHeight + PopupMargin;
        Panel panel = BuildPanel(frame, tile.Button.GetRect(), height);
        Label title = _bars.RoomLabel(panel, "Room", new Rect2(16, 0, PopupWidth - 73, TitleHeight), 16);
        title.HorizontalAlignment = HorizontalAlignment.Left;
        title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        title.MaxLinesVisible = 2;
        title.Text = tile.Caption.Text;

        var close = new TextureButton
        {
            Name = "Close",
            AccessibilityName = Assets.Instance.Strings.Get("common.close", "Close"),
            FocusMode = FocusModeEnum.All
        };

        panel.AddChild(close);
        _bars.SetupClose(close, new Vector2(PopupWidth - 51, 1));
        close.Pressed += DismissMeetings;
        close.FocusNext = close.FocusPrevious = close.FocusNeighborTop = close.FocusNeighborBottom = close.FocusNeighborLeft = close.FocusNeighborRight = new NodePath(".");
        close.GrabFocus(!_activeBadge!.HasFocus(true));

        _meetingScroll = new ScrollContainer
        {
            Name = "People",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };

        Place(panel, _meetingScroll, new Rect2(4, TitleHeight + PopupMargin / 2, PopupWidth - 8, height - TitleHeight - PopupMargin));

        var list = new Control
        {
            CustomMinimumSize = new Vector2(0, rows * RowHeight),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };

        _meetingScroll.AddChild(list);
        var top = 0;
        uint remaining = tile.Seats;

        while (remaining != 0)
        {
            int seat = tile.NextSeat(remaining);
            remaining &= ~(1u << seat);
            RosterMember member = _class.Roster[seat];

            if (top > 0)
                Place(list, new ColorRect
                {
                    Color = new Color("ffffff26"),
                    MouseFilter = MouseFilterEnum.Ignore
                }, new Rect2(12, top, PopupWidth - 40, 1));

            TextureRect face = AddFace(list, new Rect2(12, top + (RowHeight - PortraitSize) / 2, PortraitSize, PortraitSize));
            SetFace(face, seat, tile.Scheduled);
            Label label = _bars.RoomLabel(list, $"Name{seat}", new Rect2(66, top, PopupWidth - 96, RowHeight), 16);
            label.HorizontalAlignment = HorizontalAlignment.Left;
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.MaxLinesVisible = 2;
            label.Text = $"{member.Family} {member.Given}".Trim();
            top += RowHeight;
        }
    }

    private static Panel BuildPanel(Control frame, Rect2 room, int height)
    {
        bool onRight = room.GetCenter().X < UiLayout.Frame.X / 2;
        float left = onRight ? room.End.X + PopupMargin : room.Position.X - PopupMargin - PopupWidth;
        float top = Mathf.Clamp(room.GetCenter().Y - height / 2, PopupMargin, UiLayout.Frame.Y - height - PopupMargin);

        var panel = new Panel
        {
            Name = "MeetingList"
        };

        Place(frame, panel, new Rect2(left, top, PopupWidth, height));
        Color header = Assets.Instance.Appearance.Header;
        Color edge = Assets.Instance.Appearance.Primary.Lightened(.65f);
        Color body = header.Lightened(.07f);
        StyleBoxFlat box = Box(body, 12, edge);
        box.ShadowSize = 10;
        box.ShadowColor = new Color("0010358c");
        panel.AddThemeStyleboxOverride("panel", box);

        var strip = new Panel
        {
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(panel, strip, new Rect2(2, 2, PopupWidth - 4, TitleHeight - 2));
        StyleBoxFlat fill = Box(header, 10);
        fill.CornerRadiusBottomLeft = fill.CornerRadiusBottomRight = 0;
        strip.AddThemeStyleboxOverride("panel", fill);

        float pointerY = room.GetCenter().Y - top;

        var pointer = new Polygon2D
        {
            Position = new Vector2(onRight ? 0 : PopupWidth, pointerY),
            Scale = new Vector2(onRight ? -1 : 1, 1),
            Color = edge,
            Polygon =
            [
                new Vector2(0, -PointerSize),
                new Vector2(PointerSize, 0),
                new Vector2(0, PointerSize)
            ]
        };

        panel.AddChild(pointer);

        pointer.AddChild(new Polygon2D
        {
            Color = pointerY < TitleHeight ? header : body,
            Position = new Vector2(-2, 0),
            Polygon =
            [
                new Vector2(0, -11),
                new Vector2(11, 0),
                new Vector2(0, 11)
            ]
        });

        return panel;
    }

    private void ScrollMeetings(InputEvent input)
    {
        if (_meetingScroll is null || !IsVisibleInTree())
            return;

        if (input.IsActionPressed("ui_down", true))
            _meetingScroll.ScrollVertical += RowHeight;
        else if (input.IsActionPressed("ui_up", true))
            _meetingScroll.ScrollVertical -= RowHeight;
        else
            return;

        GetViewport().SetInputAsHandled();
    }

    private void DismissMeetings()
    {
        if (_meetingOverlay is null)
            return;

        bool hideFocus = GetViewport().GuiGetFocusOwner()?.HasFocus(true) != true;
        _selection!.QueueFree();
        _selection = null;
        _meetingOverlay.Hide();
        _meetingOverlay.QueueFree();
        _meetingOverlay = null;
        _meetingScroll = null;
        _activeBadge!.GrabFocus(hideFocus);
        _activeBadge = null;
    }

    private sealed record Portrait(CardPortrait Source, Texture2D Texture);
}