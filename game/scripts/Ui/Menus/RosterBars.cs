using AAReborn.AssetLoading;
using Godot;
using static AAReborn.Ui.Menus.ClassSetupScreen;

namespace AAReborn.Ui.Menus;

internal sealed class RosterBars
{
    internal const int SideInset = 64;
    internal const int ButtonGap = 22;
    internal const int FooterButtonWidth = 184;
    internal const int FooterButtonHeight = 56;
    internal const int RightColumn = 1280 - SideInset - FooterButtonWidth;
    private const int CloseWidth = 42;
    internal const int MenuWidth = FooterButtonWidth - ButtonGap - CloseWidth;
    internal const int HeaderHeight = 68;
    internal const int FooterTop = 634;
    private const int FooterEdge = 2;
    private readonly ShaderMaterial _closeFill = RoomFill(Colors.White, 0);
    private readonly bool _includeFooter;
    private readonly Control _root;

    internal RosterBars(Control root)
    {
        _root = root;
        Font font = root.GetThemeDefaultFont();

        Lettering = root is RosterScreen && font is SystemFont system
            ? new SystemFont
            {
                FontNames = system.FontNames,
                FontWeight = 600,
                Hinting = TextServer.Hinting.Normal
            }
            : new FontVariation
            {
                BaseFont = font,
                VariationEmbolden = 1.15f
            };
    }

    internal RosterBars(Control root, TextureButton back, bool includeFooter = true, bool showBackArrow = false) : this(root)
    {
        _includeFooter = includeFooter;

        var header = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/class_menu.gdshader")
        };

        var strip = new ColorRect
        {
            Name = "Header",
            Material = header
        };

        root.AddChild(strip);
        strip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        strip.OffsetBottom = HeaderHeight;
        RoomLabel(root, "Star", new Rect2(SideInset, 0, 26, HeaderHeight), 24).Text = "★";
        RoomLabel(root, "Heading", new Rect2(SideInset + 35, 0, RightColumn - SideInset - 55, HeaderHeight), 24);

        if (includeFooter)
        {
            var footer = new ColorRect
            {
                Name = "Footer"
            };

            root.AddChild(footer);
            footer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
            footer.OffsetTop = FooterTop - UiLayout.Frame.Y;

            var edge = new ColorRect
            {
                Name = "Edge"
            };

            root.AddChild(edge);
            edge.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
            edge.OffsetTop = footer.OffsetTop;
            edge.OffsetBottom = footer.OffsetTop + FooterEdge;
        }

        root.MoveChild(back, -1);
        SetupCornerClose(back, showBackArrow);
    }

    internal Font Lettering { get; }

    internal void SetupCornerClose(TextureButton back, bool showBackArrow = false)
    {
        SetupClose(back, new Vector2(1280 - SideInset - CloseWidth, (HeaderHeight - 48) / 2), showBackArrow);
        UiLayout.Anchor(back, Control.LayoutPreset.TopRight);
    }

    internal void SetupClose(TextureButton back, Vector2 position, bool showBackArrow = false)
    {
        SetupAction(back, new Rect2(position, new Vector2(CloseWidth, 48)));
        ColorRect fill = back.GetNode<ColorRect>("Fill");
        fill.Material = _closeFill;

        if (showBackArrow)
        {
            RoomLabel(back, "Close", new Rect2(0, -2, CloseWidth, 48), 30).Text = "←";

            return;
        }

        var cross = new TextureRect
        {
            Name = "Close",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Texture = Icon("close", "roster"),
            Size = new Vector2(22, 22),
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        fill.AddChild(cross);
        cross.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center, Control.LayoutPresetMode.KeepSize);
    }

    internal void Refresh(string title)
    {
        RefreshColors();
        _root.GetNode<Label>("Star").AddThemeColorOverride("font_color", new Color("ffcb43"));
        Label heading = _root.GetNode<Label>("Heading");
        heading.HorizontalAlignment = HorizontalAlignment.Left;
        heading.Text = title.ToUpperInvariant();
    }

    internal void RefreshCloseColor(Color primary)
    {
        ApplyFillColors(_closeFill, primary);
    }

    internal void RefreshColors()
    {
        UiAppearance appearance = Assets.Instance.Appearance;
        RefreshCloseColor(appearance.Primary);
        var header = (ShaderMaterial)_root.GetNode<ColorRect>("Header").Material;
        header.SetShaderParameter("header", appearance.Header);
        header.SetShaderParameter("accent", appearance.Primary);

        if (_includeFooter)
        {
            _root.GetNode<ColorRect>("Footer").Color = appearance.Header;
            _root.GetNode<ColorRect>("Edge").Color = appearance.Primary.Lightened(.55f);
        }
    }

    internal static void BindMenuFocus(Panel panel)
    {
        int count = panel.GetChildCount();

        for (var index = 0; index < count; index++)
        {
            Button command = panel.GetChild<Button>(index);
            command.FocusNeighborTop = command.FocusPrevious = command.GetPathTo(panel.GetChild((index + count - 1) % count));
            command.FocusNeighborBottom = command.FocusNext = command.GetPathTo(panel.GetChild((index + 1) % count));
            command.FocusNeighborLeft = command.FocusNeighborRight = new NodePath(".");
        }
    }

    internal static Texture2D Icon(string icon, string folder) => Assets.Instance.Appearance.Icon(icon, folder) ?? GD.Load<Texture2D>($"res://game/textures/{folder}/{icon}.svg");

    internal Label RoomLabel(Control parent, string name, Rect2 bounds, int size)
    {
        var label = new Label
        {
            Name = name,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
        };

        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeFontOverride("font", Lettering);
        label.AddThemeColorOverride("font_color", Colors.White);
        Place(parent, label, bounds);

        return label;
    }

    private static void SetupAction(TextureButton button, Rect2 bounds)
    {
        button.Position = bounds.Position;
        button.Size = bounds.Size;

        var fill = new ColorRect
        {
            Name = "Fill",
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        Place(button, fill, new Rect2(Vector2.Zero, button.Size));
        fill.PivotOffset = fill.Size / 2;
        button.MouseEntered += Highlight;
        button.MouseExited += Highlight;
        button.FocusEntered += Highlight;
        button.FocusExited += Highlight;

        void Highlight()
        {
            bool active = !button.Disabled && (button.IsHovered() || button.HasFocus());
            fill.Scale = active ? Vector2.One * 1.035f : Vector2.One;
            fill.Modulate = active ? new Color(1.36f, 1.36f, 1.36f) : Colors.White;
        }
    }

    internal void SetupFooter(TextureButton button, int left, Control.LayoutPreset anchor = Control.LayoutPreset.CenterBottom)
    {
        _root.MoveChild(button, -1);
        SetupAction(button, new Rect2(left, (FooterTop + FooterEdge + 720 - FooterButtonHeight) / 2, FooterButtonWidth, FooterButtonHeight));
        UiLayout.Anchor(button, anchor);

        var icon = new TextureRect
        {
            Name = "Icon",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        Place(button, icon, new Rect2(15, 14, 28, 28));
        Label caption = RoomLabel(button, "Caption", new Rect2(46, 0, FooterButtonWidth - 64, FooterButtonHeight), 16);
        caption.AddThemeColorOverride("font_outline_color", new Color("081d48"));
        caption.AddThemeConstantOverride("outline_size", 3);
    }

    internal static void SetFooterCaption(TextureButton button, string text)
    {
        const int iconGap = 8;
        Label caption = button.GetNode<Label>("Caption");
        TextureRect icon = button.GetNode<TextureRect>("Icon");
        button.AccessibilityName = caption.Text = text;
        float width = Mathf.Min(caption.Size.X, caption.GetThemeFont("font").GetStringSize(text, fontSize: caption.GetThemeFontSize("font_size")).X);
        float left = Mathf.Round((FooterButtonWidth - icon.Size.X - iconGap - width) / 2);
        icon.Position = new Vector2(left, icon.Position.Y);
        caption.Position = new Vector2(Mathf.Round((FooterButtonWidth + icon.Size.X + iconGap - caption.Size.X) / 2), 0);
    }

    internal static ShaderMaterial FooterFill(Color color) => RoomFill(color, 112);

    private static ShaderMaterial RoomFill(Color color, float span)
    {
        ShaderMaterial fill = Fill(color);
        fill.SetShaderParameter("half_span", span);
        fill.SetShaderParameter("show_sparkles", false);

        return fill;
    }
}