using AAReborn.AssetLoading;
using Godot;

namespace AAReborn.Ui;

internal static class UiStyle
{
    internal const int TileSize = 48;
    internal const int CommandGap = 6;
    internal const int CommandFontSize = 16;
    internal const int RowRadius = 9;
    internal static readonly bool Mobile = OS.HasFeature("mobile");
    internal static readonly int FooterButtonHeight = Mobile ? 50 : 44;
    internal static readonly Vector2 CommandSize = new(176, 44);
    internal static readonly AtlasTexture Star = new()
    {
        Atlas = GD.Load<Texture2D>("res://game/textures/svgs/sparkles.svg"),
        Region = new Rect2(16, 2, 16, 20)
    };

    internal static TextureRect Decoration(Texture2D icon, Color tint)
    {
        return new TextureRect
        {
            Texture = icon,
            SelfModulate = tint,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
    }

    internal static void WhiteText(Button button)
    {
        button.AddThemeColorOverride("font_color", Colors.White);
        button.AddThemeColorOverride("font_hover_color", Colors.White);
        button.AddThemeColorOverride("font_pressed_color", Colors.White);
        button.AddThemeColorOverride("font_focus_color", Colors.White);
    }

    internal static void StyleMessage(ColorRect panel)
    {
        const float messageScale = .8f;
        UiAppearance appearance = Assets.Instance.Appearance;

        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/menu_message.gdshader")
        };

        panel.PivotOffsetRatio = Vector2.One / 2;
        panel.Scale = Vector2.One * messageScale;
        material.SetShaderParameter("panel_size", panel.Size);
        material.SetShaderParameter("header", appearance.Header);
        material.SetShaderParameter("accent", appearance.Primary);
        panel.Material = material;
    }

    internal static ShaderMaterial Fill(Color accent, bool highlighted = false)
    {
        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/title_button.gdshader")
        };

        ApplyFillColors(material, accent, highlighted);

        return material;
    }

    internal static void ApplyFillColors(ShaderMaterial material, Color accent, bool highlighted = false)
    {
        material.SetShaderParameter("accent", highlighted ? accent.Lightened(.15f) : accent);
        material.SetShaderParameter("highlight", highlighted ? UiAppearance.Highlight : Colors.Transparent);
    }

    internal static StyleBoxFlat Box(Color color, int radius, Color? border = null)
    {
        var style = new StyleBoxFlat
        {
            BgColor = color
        };

        style.SetCornerRadiusAll(radius);

        if (border.HasValue)
        {
            style.BorderColor = border.Value;
            style.SetBorderWidthAll(2);
        }

        return style;
    }

    internal static void Place(Control parent, Control child, Rect2 bounds)
    {
        parent.AddChild(child);
        child.Position = bounds.Position;
        child.Size = bounds.Size;
    }

    internal static ShaderMaterial Gloss(Vector2 size, int radius, float tilt = 0)
    {
        var material = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://game/shaders/ui/campus_gloss.gdshader")
        };

        material.SetShaderParameter("extent", size);
        material.SetShaderParameter("radius", radius);
        material.SetShaderParameter("tilt", tilt);

        return material;
    }

    internal static Theme ButtonTheme(Color accent, int radius, bool gradient = false)
    {
        StyleBoxFlat normal = Box(gradient ? Colors.Transparent : accent, radius, accent.Lightened(.7f));
        normal.SetBorderWidthAll(1);
        normal.ShadowColor = new Color("06163688");
        normal.ShadowSize = gradient ? 0 : 5;
        normal.ShadowOffset = new Vector2(0, 2);
        Color hoverColor = gradient ? new Color(1, 1, 1, .15f) : accent.Lightened(.15f);
        StyleBoxFlat hover = Box(hoverColor, radius, UiAppearance.Highlight);
        hover.SetBorderWidthAll(2);
        var theme = new Theme();
        theme.SetStylebox("normal", "Button", normal);
        theme.SetStylebox("disabled", "Button", Box(new Color("405676"), radius, new Color("92a8c4")));
        theme.SetColor("font_disabled_color", "Button", Colors.White);
        theme.SetColor("icon_disabled_color", "Button", UiAppearance.DisabledTint);
        theme.SetStylebox("hover", "Button", hover);
        theme.SetStylebox("hover_pressed", "Button", hover);
        theme.SetStylebox("pressed", "Button", Box(gradient ? new Color(0, 0, 0, .12f) : hoverColor.Darkened(.18f), radius, UiAppearance.Highlight));
        theme.SetStylebox("focus", "Button", Box(Colors.Transparent, radius, UiAppearance.Highlight));

        return theme;
    }

    internal static void ApplyButtonStyle(Button button, Theme theme, ShaderMaterial gloss, Vector2? size = null)
    {
        button.Theme = theme;

        if (size.HasValue)
            button.Size = size.Value;

        var shine = new ColorRect
        {
            Name = "Gloss",
            Material = gloss,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        Place(button, shine, new Rect2(Vector2.Zero, button.Size));
    }
}