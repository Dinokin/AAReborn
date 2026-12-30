using Godot;

namespace AAReborn.Ui.Editors;

internal static class EditorTheme
{
    private const int TouchMenuGap = 14;
    private const float CompactScaleWeight = 0.5f;
    private const float MobileReferenceDpi = 280;
    private const float StackedEditorHeight = 1000;
    private const float MinimumPortraitWidth = 520;
    private const float ReferenceUiHeight = 1080f;
    internal const int DefaultTextFontSize = 12;
    internal const int ThumbnailCaptionFontSize = 11;
    internal const int TitleFontSize = 15;
    private const int PanelCornerRadius = 6;
    internal const int PanelHorizontalMargin = 8;
    internal const int PanelVerticalMargin = 4;
    internal const int PanelBorderWidth = 1;
    private const string AccentHex = "e7b877";
    private const string InkHex = "eeece8";

    internal const int TouchToolbarButtonSize = 34;
    internal const int FloatingInset = 14;
    internal const int InspectorWidth = 304;
    internal const int InspectorPadding = 12;
    internal const int CategoryButtonHeight = 32;
    internal const int SectionTabHeight = 26;
    internal const int PropertiesSeparation = 6;
    internal const int ToolbarIconSize = 16;
    internal const int ToolbarButtonSize = 30;
    internal const int ToolbarGap = 3;
    private const int ThumbnailSelectedBorderWidth = 3;
    private const int ThumbnailBorderWidth = 1;
    private const int ThumbnailMargin = 2;
    private const int SliderThemeMargin = 2;
    private const int ScrollbarThemeMargin = 3;

    internal const string AccentButtonTheme = "CreatorAccentButton";
    internal const string ActiveNavigationTheme = "CreatorActiveNavigation";
    internal const string InactiveNavigationTheme = "CreatorNavigation";
    internal const string ThumbnailTheme = "CreatorThumbnail";
    internal const string SelectedThumbnailTheme = "CreatorSelectedThumbnail";
    internal const int ChoiceRowSeparation = 6;
    internal const int PopoverGap = 12;

    internal static readonly bool Mobile = OS.HasFeature("mobile");
    private static readonly float MinimumEditorHeight = Mobile ? 640 : 500;
    private static readonly float MinimumLandscapeWidth = Mobile ? 1080 : 840;
    internal static readonly Color Surface = new("242426");
    private static readonly Color ControlFill = new("303033");
    private static readonly Color SubtleBorder = new("454446");
    internal static readonly Color InputFill = new("1b1b1d");
    internal static readonly Color ControlBorder = new("585653");
    private static readonly Color SelectionFill = new("584834");
    internal static readonly Color Accent = new(AccentHex);
    internal static readonly Color Ink = new(InkHex);
    internal static readonly Color InkOnAccent = new("241d16");
    internal static readonly Color Muted = new("bdbab5");
    private static readonly Color DisabledInk = new("908e8c");
    private static readonly Color Track = new("5d5a57");
    private static readonly Color SectionHeader = new("1a191b");
    internal static readonly Color SectionBody = new("212022");
    internal static int EditorScrollDeadzone => Mobile ? 6 : 0;
    internal static int EditorControlHeight => Mobile ? ToolbarButtonSize : 26;
    internal static int EditorRowHeight => Mobile ? ToolbarButtonSize : 24;

    internal static void BindEditorLayout(Control screen, Action layout, bool desktopScale = false)
    {
        Window window = screen.GetWindow();
        float previousScale = window.ContentScaleFactor;
        Window.ContentScaleModeEnum previousMode = window.ContentScaleMode;

        if (desktopScale)
        {
            window.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
            window.DpiChanged += ResizeEditor;
        }

        UpdateUiScale(window, desktopScale);
        screen.Resized += layout;
        window.SizeChanged += ResizeEditor;
        screen.TreeExiting += RestoreWindowScale;
        layout();

        void ResizeEditor()
        {
            UpdateUiScale(window, desktopScale);
            layout();
        }

        void RestoreWindowScale()
        {
            window.SizeChanged -= ResizeEditor;
            screen.Resized -= layout;

            if (desktopScale)
            {
                window.DpiChanged -= ResizeEditor;
                window.ContentScaleMode = previousMode;
            }

            window.ContentScaleFactor = previousScale;
        }
    }

    private static void UpdateUiScale(Window window, bool desktopScale)
    {
        Vector2I windowSize = window.Size;

        if (windowSize.X <= 0 || windowSize.Y <= 0)
            return;

        float stretch = 1;
        float factor;

        if (desktopScale)
        {
            factor = DisplayServer.ScreenGetScale(window.CurrentScreen);
        }
        else
        {
            Vector2I baseSize = window.ContentScaleSize;
            stretch = Mathf.Min((float)windowSize.X / baseSize.X, (float)windowSize.Y / baseSize.Y);
            float compactFactor = Mathf.Max(1f / stretch, baseSize.Y / ReferenceUiHeight);
            factor = Mathf.Lerp(1f, compactFactor, CompactScaleWeight);

            if (Mobile)
                factor = Mathf.Max(factor, DisplayServer.ScreenGetDpi() / (MobileReferenceDpi * stretch));
        }

        float minimumWidth = Mathf.Clamp(windowSize.Aspect() * StackedEditorHeight, MinimumPortraitWidth, MinimumLandscapeWidth);
        float maximumScale = Mathf.Min(windowSize.X / minimumWidth, windowSize.Y / MinimumEditorHeight);
        factor = Mathf.Min(factor, maximumScale / stretch);

        if (!Mathf.IsEqualApprox(window.ContentScaleFactor, factor))
            window.ContentScaleFactor = factor;
    }

    internal static Label Text(Node parent, string text, int? fontSize = null)
    {
        var label = new Label
        {
            Text = text
        };

        if (fontSize is { } size)
            label.AddThemeFontSizeOverride("font_size", size);

        parent.AddChild(label);

        return label;
    }

    internal static StyleBoxFlat Box(Color color, Color? border = null)
    {
        var style = new StyleBoxFlat
        {
            BgColor = color,
            BorderColor = border ?? ControlBorder,
            CornerRadiusTopLeft = PanelCornerRadius,
            CornerRadiusTopRight = PanelCornerRadius,
            CornerRadiusBottomLeft = PanelCornerRadius,
            CornerRadiusBottomRight = PanelCornerRadius,
            ContentMarginLeft = PanelHorizontalMargin,
            ContentMarginRight = PanelHorizontalMargin,
            ContentMarginTop = PanelVerticalMargin,
            ContentMarginBottom = PanelVerticalMargin
        };

        style.SetBorderWidthAll(PanelBorderWidth);

        return style;
    }

    internal static StyleBoxFlat NavigationStyle(bool selected)
    {
        Color background = selected ? SelectionFill : Surface;

        return Box(background, background);
    }

    private static StyleBoxFlat ThumbnailStyle(Color border, int borderWidth)
    {
        StyleBoxFlat style = Box(Track, border);
        style.SetBorderWidthAll(borderWidth);
        style.ContentMarginLeft = ThumbnailMargin;
        style.ContentMarginRight = ThumbnailMargin;
        style.ContentMarginTop = ThumbnailMargin;
        style.ContentMarginBottom = ThumbnailMargin;

        return style;
    }

    internal static StyleBoxFlat Chrome()
    {
        StyleBoxFlat box = Box(Surface, SubtleBorder);
        box.SetCornerRadiusAll(10);
        box.ContentMarginTop = 6;
        box.ContentMarginBottom = 6;

        return box;
    }

    internal static Theme MakeTheme()
    {
        FontFile face = UiFonts.CreateFace();
        face.MultichannelSignedDistanceField = true;

        var theme = new Theme
        {
            DefaultFont = UiFonts.Create(UiFonts.Weight.Regular, face),
            DefaultFontSize = DefaultTextFontSize
        };

        StringName panelStyleName = "panel";
        StringName panelControlType = "Panel";
        StyleBox panelStyle = Chrome();
        theme.SetStylebox(panelStyleName, panelControlType, panelStyle);
        theme.SetStylebox("panel", "PanelContainer", panelStyle);
        StyleBoxFlat menuPanel = Chrome();
        menuPanel.SetContentMarginAll(PanelVerticalMargin);
        theme.SetStylebox("panel", "PopupMenu", menuPanel);
        theme.SetStylebox("hover", "PopupMenu", NavigationStyle(true));
        theme.SetColor("font_color", "PopupMenu", Ink);
        theme.SetColor("font_hover_color", "PopupMenu", Ink);
        theme.SetColor("font_disabled_color", "PopupMenu", Muted);
        theme.SetFontSize("font_size", "PopupMenu", DefaultTextFontSize);
        theme.SetConstant("v_separation", "PopupMenu", Mobile ? TouchMenuGap : PropertiesSeparation);
        theme.SetConstant("item_start_padding", "PopupMenu", PanelVerticalMargin);
        theme.SetConstant("item_end_padding", "PopupMenu", PanelHorizontalMargin);
        theme.SetIcon("radio_checked", "PopupMenu", EditorIcons.Get("selected"));
        theme.SetIcon("radio_unchecked", "PopupMenu", EditorIcons.Get("empty_1"));
        theme.SetIcon("radio_unchecked_disabled", "PopupMenu", EditorIcons.Get("empty_1"));
        theme.SetIcon("arrow", "OptionButton", EditorIcons.Get("dropdown_1"));
        theme.SetConstant("arrow_margin", "OptionButton", PanelHorizontalMargin);
        StyleBoxFlat normalButton = Box(ControlFill, SubtleBorder);
        StyleBoxFlat hoveredButton = Box(ControlFill, ControlBorder);
        StyleBoxFlat pressedButton = Box(SelectionFill, Accent);
        StyleBoxFlat disabledButton = Box(SectionBody, SubtleBorder);
        StyleBoxFlat buttonFocus = Box(Colors.Transparent, Accent);
        theme.SetTypeVariation(AccentButtonTheme, "Button");
        StyleBoxFlat solidAccent = Box(Accent, Accent);
        StyleBoxFlat hoveredAccent = Box(Accent, Accent.Lightened(.25f));
        StyleBoxFlat pressedAccent = Box(Accent, InkOnAccent);
        theme.SetStylebox("normal", AccentButtonTheme, solidAccent);
        theme.SetStylebox("hover", AccentButtonTheme, hoveredAccent);
        theme.SetStylebox("pressed", AccentButtonTheme, pressedAccent);
        theme.SetStylebox("hover_pressed", AccentButtonTheme, pressedAccent);
        theme.SetStylebox("focus", AccentButtonTheme, Box(Colors.Transparent, InkOnAccent));

        foreach (string state in new[]
        {
            "font_color",
            "font_focus_color",
            "font_hover_color",
            "font_pressed_color",
            "font_hover_pressed_color"
        })
            theme.SetColor(state, AccentButtonTheme, InkOnAccent);

        theme.SetTypeVariation(InactiveNavigationTheme, "Button");
        theme.SetStylebox("normal", InactiveNavigationTheme, NavigationStyle(false));
        theme.SetTypeVariation(ActiveNavigationTheme, "Button");
        theme.SetStylebox("normal", ActiveNavigationTheme, NavigationStyle(true));
        theme.SetStylebox("hover", ActiveNavigationTheme, pressedButton);
        theme.SetStylebox("pressed", ActiveNavigationTheme, pressedButton);

        theme.SetTypeVariation(ThumbnailTheme, "Button");
        theme.SetTypeVariation(SelectedThumbnailTheme, ThumbnailTheme);
        theme.SetStylebox("normal", ThumbnailTheme, ThumbnailStyle(Track, ThumbnailBorderWidth));
        StyleBoxFlat hoveredTile = ThumbnailStyle(Muted, ThumbnailBorderWidth);
        StyleBoxFlat selectedTile = ThumbnailStyle(Accent, ThumbnailSelectedBorderWidth);
        StyleBoxFlat tileFocus = ThumbnailStyle(Ink, ThumbnailBorderWidth);
        tileFocus.DrawCenter = false;
        theme.SetStylebox("focus", ThumbnailTheme, tileFocus);

        foreach (string state in new[]
        {
            "hover",
            "pressed",
            "hover_pressed"
        })
            theme.SetStylebox(state, ThumbnailTheme, hoveredTile);

        foreach (string state in new[]
        {
            "normal",
            "hover",
            "pressed",
            "hover_pressed"
        })
            theme.SetStylebox(state, SelectedThumbnailTheme, selectedTile);

        foreach (string controlType in new[]
        {
            "Button",
            "OptionButton"
        })
        {
            theme.SetStylebox("normal", controlType, normalButton);
            theme.SetStylebox("hover", controlType, hoveredButton);
            theme.SetStylebox("pressed", controlType, pressedButton);
            theme.SetStylebox("hover_pressed", controlType, pressedButton);
            theme.SetStylebox("disabled", controlType, disabledButton);
            theme.SetStylebox("focus", controlType, buttonFocus);
            theme.SetColor("font_color", controlType, Ink);
            theme.SetColor("font_hover_color", controlType, Ink);
            theme.SetColor("font_pressed_color", controlType, Ink);
            theme.SetColor("font_hover_pressed_color", controlType, Ink);
            theme.SetColor("font_disabled_color", controlType, DisabledInk);
        }

        foreach (string controlType in new[]
        {
            "CheckBox",
            "CheckButton"
        })
        {
            var checkboxStyle = new StyleBoxEmpty();

            foreach (string state in new[]
            {
                "normal",
                "hover",
                "pressed",
                "hover_pressed",
                "disabled"
            })
                theme.SetStylebox(state, controlType, checkboxStyle);

            StyleBoxFlat focus = Box(Colors.Transparent, Accent);
            focus.ContentMarginLeft = 0;
            focus.ContentMarginRight = 0;
            focus.ContentMarginTop = 0;
            focus.ContentMarginBottom = 0;
            theme.SetStylebox("focus", controlType, focus);
            theme.SetColor("font_color", controlType, Ink);
            theme.SetColor("font_pressed_color", controlType, Ink);
            theme.SetColor("font_disabled_color", controlType, DisabledInk);
            theme.SetColor("font_hover_color", controlType, Ink);
            theme.SetColor("font_hover_pressed_color", controlType, Ink);
        }

        theme.SetColor("font_color", "Label", Ink);
        StyleBoxFlat input = Box(InputFill, ControlBorder);
        StyleBoxFlat focusedInput = Box(InputFill, Accent);

        foreach (string controlType in new[]
        {
            "LineEdit",
            "TextEdit"
        })
        {
            theme.SetStylebox("normal", controlType, input);
            theme.SetStylebox("focus", controlType, focusedInput);
            theme.SetColor("font_color", controlType, Ink);
            theme.SetColor("selection_color", controlType, SelectionFill);
        }

        StyleBoxFlat track = Box(Track, Track);
        track.ContentMarginTop = SliderThemeMargin;
        track.ContentMarginBottom = SliderThemeMargin;
        track.SetBorderWidthAll(0);
        StyleBoxFlat fill = Box(Accent, Accent);
        fill.ContentMarginTop = SliderThemeMargin;
        fill.ContentMarginBottom = SliderThemeMargin;
        fill.SetBorderWidthAll(0);
        theme.SetStylebox("slider", "HSlider", track);
        theme.SetStylebox("grabber_area", "HSlider", fill);
        theme.SetStylebox("grabber_area_highlight", "HSlider", fill);
        StringName sliderGrabberName = "grabber";
        StringName sliderGrabberControlType = "HSlider";
        Texture2D sliderGrabberIcon = EditorIcons.Get("knob");
        theme.SetIcon(sliderGrabberName, sliderGrabberControlType, sliderGrabberIcon);
        StringName sliderHighlightName = "grabber_highlight";
        StringName sliderHighlightControlType = "HSlider";
        Texture2D sliderHighlightIcon = EditorIcons.Get("knob");
        theme.SetIcon(sliderHighlightName, sliderHighlightControlType, sliderHighlightIcon);
        StyleBoxFlat scrollTrack = Box(InputFill, InputFill);
        scrollTrack.ContentMarginLeft = ScrollbarThemeMargin;
        scrollTrack.ContentMarginRight = ScrollbarThemeMargin;
        scrollTrack.SetBorderWidthAll(0);
        StyleBoxFlat thumb = Box(ControlBorder, ControlBorder);
        thumb.ContentMarginLeft = ScrollbarThemeMargin;
        thumb.ContentMarginRight = ScrollbarThemeMargin;
        thumb.SetBorderWidthAll(0);
        theme.SetStylebox("scroll", "VScrollBar", scrollTrack);
        theme.SetStylebox("grabber", "VScrollBar", thumb);
        StringName scrollbarHighlightName = "grabber_highlight";
        StringName scrollbarHighlightControlType = "VScrollBar";
        StyleBox scrollbarHighlightStyle = Box(Muted);
        theme.SetStylebox(scrollbarHighlightName, scrollbarHighlightControlType, scrollbarHighlightStyle);
        StringName scrollbarPressedName = "grabber_pressed";
        StringName scrollbarPressedControlType = "VScrollBar";
        StyleBox scrollbarPressedStyle = Box(Accent);
        theme.SetStylebox(scrollbarPressedName, scrollbarPressedControlType, scrollbarPressedStyle);

        Theme defaults = ThemeDB.GetDefaultTheme();

        foreach (string type in new[]
        {
            "HSeparator",
            "VSeparator"
        })
        {
            var separator = (StyleBoxLine)defaults.GetStylebox("separator", type).Duplicate();
            separator.Color = ControlBorder;
            theme.SetStylebox("separator", type, separator);

            if (type == "HSeparator")
                theme.SetStylebox("separator", "PopupMenu", separator);
        }

        TintPanel("FoldableContainer", "focus", Accent);
        TintPanel("FoldableContainer", "panel", SectionBody);
        TintPanel("FoldableContainer", "title_panel", SectionHeader);
        TintPanel("FoldableContainer", "title_collapsed_panel", SectionHeader);
        TintPanel("FoldableContainer", "title_hover_panel", ControlFill);
        TintPanel("FoldableContainer", "title_collapsed_hover_panel", ControlFill);
        theme.SetColor("font_color", "FoldableContainer", Ink);
        theme.SetColor("collapsed_font_color", "FoldableContainer", Ink);

        foreach (string type in new[]
        {
            "Tree",
            "ItemList"
        })
        {
            TintPanel(type, "focus", Accent);
            TintPanel(type, "cursor", Accent);
            TintPanel(type, "cursor_unfocused", ControlBorder);
            TintPanel(type, "panel", InputFill);
            TintPanel(type, "selected", SelectionFill);
            TintPanel(type, "selected_focus", SelectionFill);
            TintPanel(type, "hovered_selected", SelectionFill);
            TintPanel(type, "hovered_selected_focus", SelectionFill);
            theme.SetColor("font_color", type, Ink);
        }

        return theme;

        void TintPanel(string controlType, string styleName, Color fillColor)
        {
            var style = (StyleBoxFlat)defaults.GetStylebox(styleName, controlType).Duplicate();

            if (style.DrawCenter)
                style.BgColor = fillColor;
            else
                style.BorderColor = fillColor;

            theme.SetStylebox(styleName, controlType, style);
        }
    }
}