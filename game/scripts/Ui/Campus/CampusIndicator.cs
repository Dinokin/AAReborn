using AAReborn.AssetLoading;
using AAReborn.Gameplay.Campus;
using Godot;
using static AAReborn.Ui.Menus.ClassSetupScreen;

namespace AAReborn.Ui.Campus;

internal partial class CampusIndicator : Panel
{
    private const int Margin = 6;
    private const int CaptionSize = 14;
    private const int Height = 30;
    private const int Radius = Height / 2;
    private const int ArrowSize = 14;
    private const int ArrowWidth = ArrowSize + 4;
    private const int Padding = 10;
    private const int MinimumWidth = 76;
    private const int MaximumWidth = 320;

    private static readonly string[] RoomNames =
    [
        "Main gate",
        "Back street",
        "Gym entrance",
        "School route",
        "Boys' changing room",
        "Girls' changing room",
        "Boys' shower",
        "Girls' shower",
        "Entrance",
        "Outside staff room",
        "Outside toilet",
        "Outside classroom",
        "Stairs to rooftop",
        "Old school building 1F",
        "Old school building 2F",
        "Old school building 3F",
        "Staff room",
        "Infirmary",
        "Library",
        "Classroom",
        "Boys' toilet",
        "Girls' toilet",
        "Rooftop",
        "Outside counseling room",
        "Outside cafeteria",
        "Courtyard",
        "Connecting path 2F",
        "Connecting path 3F",
        "Pool",
        "Sports ground",
        "Ball fields",
        "Martial arts room",
        "Gym",
        "Art room",
        "Multipurpose room",
        "Japanese room",
        "Behind martial arts room",
        "Outside martial arts room",
        "Cafeteria",
        "Outside train station"
    ];

    private readonly Label _caption = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        MouseFilter = MouseFilterEnum.Ignore,
        TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
    };

    private readonly Panel _pill = new()
    {
        MouseFilter = MouseFilterEnum.Ignore
    };

    private StyleBoxFlat _body = null!;
    private ShaderMaterial _gloss = null!;
    private TextureButton? _target;

    internal static string RoomName(int room)
    {
        string fallback = (CampusRoom)room switch
        {
            CampusRoom.MaleShowerPrivateRoom or CampusRoom.FemaleShowerPrivateRoom or CampusRoom.MaleRestroomPrivateRoom or CampusRoom.FemaleRestroomPrivateRoom => "Private room",
            CampusRoom.GuidanceRoomPrivateRoom => "Counseling room",
            CampusRoom.GymnasiumPrivateRoom => "Gym storeroom",
            CampusRoom.StationPrivateRoom => "Love hotel",
            CampusRoom.AthleticFieldPrivateRoom => "Machine room",
            _ => (uint)room < RoomNames.Length ? RoomNames[room] : CampusRoomNames.Format((CampusRoom)room)
        };

        return Assets.Instance.Strings.Get($"campus.room.{room}", fallback);
    }

    public override void _Ready()
    {
        GetParent<Control>().Resized += PlaceCaption;
        MouseFilter = MouseFilterEnum.Ignore;
        Hide();
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());

        _body = Box(Colors.Transparent, Radius);
        _body.SetBorderWidthAll(1);
        _body.ShadowColor = new Color("071942ab");
        _body.ShadowOffset = new Vector2(0, 2);
        _body.ShadowSize = 4;
        _pill.AddThemeStyleboxOverride("panel", _body);
        AddChild(_pill);
        _gloss = CampusHud.Gloss(Vector2.One, Radius);

        var shine = new ColorRect
        {
            Material = _gloss,
            MouseFilter = MouseFilterEnum.Ignore
        };

        _pill.AddChild(shine);
        shine.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var arrow = new TextureRect
        {
            Texture = GD.Load<Texture2D>("res://game/textures/svgs/direction.svg"),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = MouseFilterEnum.Ignore
        };

        Place(_pill, arrow, new Rect2(Padding, (Height - ArrowSize) / 2, ArrowSize, ArrowSize));

        _caption.AddThemeFontOverride("font", new FontVariation
        {
            BaseFont = GetThemeDefaultFont(),
            VariationEmbolden = 1
        });

        _caption.AddThemeFontSizeOverride("font_size", CaptionSize);
        _caption.AddThemeColorOverride("font_color", Colors.White);
        _caption.AddThemeColorOverride("font_outline_color", new Color("102652"));
        _caption.AddThemeConstantOverride("outline_size", 1);
        _pill.AddChild(_caption);
    }

    internal void Bind(TextureButton button, string name, Func<bool>? available = null, bool requiresFollower = false)
    {
        button.AccessibilityName = name;
        button.FocusMode = FocusModeEnum.All;
        button.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        button.MouseEntered += Highlight;
        button.MouseExited += Clear;
        button.FocusEntered += Highlight;
        button.FocusExited += Clear;

        void Highlight()
        {
            if (button.Disabled || available?.Invoke() == false)
                return;

            _target = button;
            ShowCaption(name, requiresFollower);
            PlaceCaption();
        }

        void Clear()
        {
            if (_target == button && !button.IsHovered() && !button.HasFocus(true))
                Hide();
        }
    }

    internal Vector2 ShowCaption(string name, bool requiresFollower)
    {
        UiAppearance appearance = Assets.Instance.Appearance;
        Color color = requiresFollower ? appearance.Selection : appearance.Primary;
        _body.BgColor = color.Darkened(.14f);
        _body.BorderColor = color.Lightened(.7f);

        _caption.Text = name;
        float textWidth = _caption.GetThemeFont("font").GetStringSize(name, fontSize: CaptionSize).X;
        float width = Mathf.Clamp(Mathf.Ceil(textWidth) + 2 * Padding + ArrowWidth, MinimumWidth, MaximumWidth);
        _pill.Size = new Vector2(width, Height);
        _caption.Position = new Vector2(Padding + ArrowWidth, 0);
        _caption.Size = new Vector2(width - 2 * Padding - ArrowWidth, Height);
        _gloss.SetShaderParameter("extent", _pill.Size);
        Show();

        return _pill.Size;
    }

    private void PlaceCaption()
    {
        if (_target is null)
            return;

        Position = _target.Position;
        Size = _target.Size;
        Vector2 origin = _target.GetRect().GetCenter() - _pill.Size / 2;
        _pill.Position = origin.Clamp(Vector2.One * Margin, GetParent<Control>().Size - _pill.Size - Vector2.One * Margin) - Position;
    }
}