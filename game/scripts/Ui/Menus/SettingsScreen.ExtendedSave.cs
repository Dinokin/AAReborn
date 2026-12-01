using Godot;
using AAReborn.Settings;

namespace AAReborn.Ui.Menus;

public partial class SettingsScreen
{
    private const string AdditionalBoardArt = "sp_16_03_00.bmp";
    private const string SoundBoardArt = "sp_16_01_00.bmp";
    private const int SaveSettingsTitleFontSize = 28;
    private const int SaveSettingsFontSize = 20;
    private const int SavePeriodsTop = 212;
    private const int SaveLabelLeft = 110;
    private const int EncounterAiLabelLeft = 664;
    private const int SubtitlesRowTop = SavePeriodsTop + 2 * AdditionalToggleRowStep;
    private const int AssetCacheRowTop = SubtitlesRowTop + AdditionalToggleRowStep;
    private const int SaveCheckboxOffset = 462;
    private const int SaveDividerOffset = 34;
    private const int SavePanelBorder = 10;
    private const int SaveFocusWidth = 2;
    private const int SaveLabelOutline = 2;
    private const int SaveLabelTopOffset = 2;
    private const float SaveHeadingEmbolden = 0.45f;
    private const float SaveDisabledAlpha = 0.55f;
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
        AddSavePanel(page, SaveArtRegion(SoundBoardArt, SavePanelArt));

        var headingFont = new FontVariation
        {
            BaseFont = page.GetThemeFont("font"),
            VariationEmbolden = SaveHeadingEmbolden,
        };
        AddSaveLabel(page, "Additional Functions 4", SaveHeadingBounds, SaveSettingsTitleFontSize).AddThemeFontOverride("font", headingFont);

        var focusStyle = new StyleBoxFlat { DrawCenter = false, BorderColor = SaveFocusColor };
        focusStyle.SetBorderWidthAll(SaveFocusWidth);
        var divider = SaveArtRegion(AdditionalBoardArt, SaveDividerSource);
        var checkboxFrame = SaveArtRegion(AdditionalBoardArt, SaveCheckboxSource);

        for (int index = 0; index < ExtendedSaveOptions.AutosavePeriods.Length; index++)
        {
            var period = ExtendedSaveOptions.AutosavePeriods[index];
            int top = SavePeriodsTop + index * AdditionalToggleRowStep;
            AddOption(ExtendedSaveOptions.Group, ExtendedSaveOptions.AutosavePeriodSetting(period), $"Autosave: {period.ToString().Capitalize()}", new(SaveLabelLeft, top));
        }

        var master = AddOption(EncounterAiOptions.Group, EncounterAiOptions.MasterKey, "H AI", new(EncounterAiLabelLeft, SavePeriodsTop));
        var evilLovers = AddOption(EncounterAiOptions.Group, EncounterAiOptions.EvilLoversKey, "H AI: Evil lover", new(EncounterAiLabelLeft, SavePeriodsTop + AdditionalToggleRowStep));
        AddOption("additional", GameSettings.SubtitlesEnabledKey, "Subtitles", new(EncounterAiLabelLeft, SubtitlesRowTop));
        const string cacheLabel = "Asset cache size (MiB)";
        var cacheNumberPosition = new Vector2(PeriodNumberPosition.X, AssetCacheRowTop);
        AddSaveLabel(page, cacheLabel, new Rect2(EncounterAiLabelLeft, AssetCacheRowTop + SaveLabelTopOffset, SaveLabelSize.X, SaveLabelSize.Y), SaveSettingsFontSize);
        AddSprite(page, new Rect2(cacheNumberPosition, SettingsNumberSize), SaveArtRegion(AdditionalBoardArt, new Rect2(PeriodNumberPosition, SettingsNumberSize)));
        AddNumber(page, GameSettings.AssetCacheSizeKey, cacheLabel, cacheNumberPosition);
        AddSprite(page, new Rect2(EncounterAiLabelLeft, AssetCacheRowTop + SaveDividerOffset, SaveDividerSource.Size.X, SaveDividerSource.Size.Y), divider);
        Bind(EncounterAiOptions.Group, EncounterAiOptions.MasterKey, UpdateEvilLoversAvailability);

        Button AddOption(string group, string key, string label, Vector2 position)
        {
            AddSaveLabel(page, label, new Rect2(position + new Vector2(0, SaveLabelTopOffset), SaveLabelSize), SaveSettingsFontSize);
            var button = AddCheckbox(page, group, key, label, position + new Vector2(SaveCheckboxOffset, 0));
            var box = AddSprite(button, SaveCheckboxOutline, checkboxFrame);
            button.MoveChild(box, 0);
            button.AddThemeStyleboxOverride("focus", focusStyle);
            AddSprite(page, new Rect2(position + new Vector2(0, SaveDividerOffset), SaveDividerSource.Size), divider);

            return button;
        }

        void UpdateEvilLoversAvailability()
        {
            bool enabled = _settings.GetValue(EncounterAiOptions.Group, EncounterAiOptions.MasterKey).AsBool();
            if (!enabled && evilLovers.HasFocus())
                master.GrabFocus();

            evilLovers.Disabled = !enabled;
            evilLovers.FocusMode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
            evilLovers.Modulate = enabled ? Colors.White : new Color(1, 1, 1, SaveDisabledAlpha);
        }
    }

    private static void AddSavePanel(Control page, Texture2D artwork)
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
        Place(page, panel, SavePeriodsBounds);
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
