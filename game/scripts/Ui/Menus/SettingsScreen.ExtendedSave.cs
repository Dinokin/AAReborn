using Godot;

public partial class SettingsScreen
{
    private const string AdditionalBoardArt = "sp_16_03_00.bmp";
    private const string SoundBoardArt = "sp_16_01_00.bmp";
    private const int SaveSettingsTitleFontSize = 28;
    private const int SaveSettingsFontSize = 20;
    private const int SavePeriodsTop = 212;
    private const int SaveLabelLeft = 389;
    private const int SaveCheckboxLeft = 851;
    private const int SaveDividerOffset = 34;
    private const int SavePanelBorder = 10;
    private const int SaveFocusWidth = 2;
    private const int SaveLabelOutline = 2;
    private const int SaveLabelTopOffset = 2;
    private const float SaveHeadingEmbolden = 0.45f;
    private static readonly Rect2 SaveHeadingBackground = new(566, 98, 462, 40);
    private static readonly Rect2 SaveHeadingCover = new(97, 98, 462, 40);
    private static readonly Rect2 SaveHeadingBounds = new(110, 101, 400, 40);
    private static readonly Rect2 SavePanelArt = new(63, 265, 1155, 343);
    private static readonly Rect2 SavePeriodsBounds = new(63, 140, 1155, 468);
    private static readonly Rect2 SaveDividerSource = new(107, 225, 502, 3);
    private static readonly Rect2 SaveCheckboxSource = new(403, 201, 18, 18);
    private static readonly Rect2 SaveCheckboxOutline = new(3, 10, 18, 18);
    private static readonly Vector2 SaveLabelSize = new(280, 32);
    private static readonly Color SaveLabelColor = new("#f4fcff");
    private static readonly Color SaveLabelShadow = new("#17351f");
    private static readonly Color SaveFocusColor = new("#c4efff");

    private void BuildExtendedSave(Control page)
    {
        // Use the original settings frame and blank panel artwork without its baked-in controls.
        AddSprite(page, SaveHeadingCover, SaveArtRegion(AdditionalBoardArt, SaveHeadingBackground));
        AddSavePanel(page, SavePeriodsBounds, SaveArtRegion(SoundBoardArt, SavePanelArt));

        var headingFont = new FontVariation
        {
            BaseFont = page.GetThemeFont("font"),
            VariationEmbolden = SaveHeadingEmbolden,
        };
        AddSaveLabel(page, "AUTOSAVE PERIODS", SaveHeadingBounds, SaveSettingsTitleFontSize).AddThemeFontOverride("font", headingFont);

        var focusStyle = new StyleBoxFlat { DrawCenter = false, BorderColor = SaveFocusColor };
        focusStyle.SetBorderWidthAll(SaveFocusWidth);
        var divider = SaveArtRegion(AdditionalBoardArt, SaveDividerSource);
        var checkboxFrame = SaveArtRegion(AdditionalBoardArt, SaveCheckboxSource);

        for (int index = 0; index < ExtendedSaveOptions.AutosavePeriods.Length; index++)
        {
            var period = ExtendedSaveOptions.AutosavePeriods[index];
            int top = SavePeriodsTop + index * AdditionalToggleRowStep;
            string label = period.ToString().Capitalize();
            AddSaveLabel(page, label, new Rect2(new Vector2(SaveLabelLeft, top + SaveLabelTopOffset), SaveLabelSize), SaveSettingsFontSize);
            var button = AddCheckbox(page, ExtendedSaveOptions.Group, ExtendedSaveOptions.AutosavePeriodSetting(period), label, new(SaveCheckboxLeft, top));
            var box = AddSprite(button, SaveCheckboxOutline, checkboxFrame);
            button.MoveChild(box, 0);
            button.AddThemeStyleboxOverride("focus", focusStyle);
            AddSprite(page, new Rect2(new Vector2(SaveLabelLeft, top + SaveDividerOffset), SaveDividerSource.Size), divider);
        }
    }

    private static void AddSavePanel(Control page, Rect2 bounds, Texture2D artwork)
    {
        var panel = new NinePatchRect
        {
            Texture = artwork,
            PatchMarginLeft = SavePanelBorder,
            PatchMarginTop = SavePanelBorder,
            PatchMarginRight = SavePanelBorder,
            PatchMarginBottom = SavePanelBorder,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        Place(page, panel, bounds);
    }

    private AtlasTexture SaveArtRegion(string file, Rect2 region)
    {
        var art = _textures[file];
        var scale = art.GetSize() / SettingsFrameBounds.Size;

        return new AtlasTexture
        {
            Atlas = art,
            Region = new Rect2(region.Position * scale, region.Size * scale),
            FilterClip = true,
        };
    }

    private static Label AddSaveLabel(Control page, string text, Rect2 bounds, int fontSize)
    {
        var label = new Label
        {
            Text = text,
            MouseFilter = MouseFilterEnum.Ignore,
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.AddThemeFontSizeOverride("font_size", fontSize);
        label.AddThemeColorOverride("font_color", SaveLabelColor);
        label.AddThemeColorOverride("font_outline_color", SaveLabelShadow);
        label.AddThemeConstantOverride("outline_size", SaveLabelOutline);
        Place(page, label, bounds);

        return label;
    }
}
