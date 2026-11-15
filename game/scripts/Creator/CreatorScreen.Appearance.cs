using Godot;

public partial class CreatorScreen
{
    private const uint DefaultCustomTanColor = 0xff8c4b2a;
    private CheckBox _campusPreviewToggle = null!;

    private void BuildAppearance()
    {
        AddCampusPreviewToggle();
        var overrides = Document.GetAppearanceOverrides();
        string skinTable = overrides.GetSkinTable(Document.Gender);
        AppearanceCatalog(
            "Skin resolution",
            CreatorAppearanceKind.SkinTable,
            skinTable);
        string campusSkinTable = overrides.GetCampusSkinTable(Document.Gender);
        AppearanceCatalog(
            "Campus skin",
            CreatorAppearanceKind.CampusSkinTable,
            campusSkinTable);
        AppearanceCatalog(
            "Body textures",
            CreatorAppearanceKind.BodyStyle,
            overrides.BodyStyle);
        NumberedChoice("tanType", CreatorDocument.NativeTanChoiceCount);
        AppearanceCatalog(
            "Custom tan",
            CreatorAppearanceKind.Tan,
            overrides.CustomTan);
        FieldSlider("tanOpacity");
        uint color = overrides.CustomTanColor ?? DefaultCustomTanColor;
        ColorControl(
            "Tan color",
            color,
            value => Change(
                document => document.SetTanColor(value)));
    }

    private void AddCampusPreviewToggle()
    {
        _campusPreviewToggle = new CheckBox
        {
            Text = "Campus preview",
            ButtonPressed = _campusPreview
        };
        _properties.AddChild(_campusPreviewToggle);
        _campusPreviewToggle.Toggled += enabled =>
        {
            _campusPreview = enabled;
            QueuePreview();
            if (_category == CreatorCategory.Clothing && Section == CreatorSection.Meshes)
            {
                RefreshClothingOptions();
            }
        };
    }

    private void AppearanceCatalog(string label, CreatorAppearanceKind kind, string current)
    {
        string field = CreatorCatalog.AppearanceField(kind);
        var options = CreatorCatalog.AppearanceChoices(kind, Document.Gender, current);
        int selected = options.First(
            choice => CreatorCatalog.SameAppearanceChoice(choice.FileName!, current)).Id;
        CatalogChoices(
            label,
            field,
            options,
            selected,
            id =>
            {
                _campusPreview = kind == CreatorAppearanceKind.CampusSkinTable;
                _campusPreviewToggle.SetPressedNoSignal(_campusPreview);
                Change(
                    document =>
                    {
                        string value = options.First(
                            choice => choice.Id == id).FileName!;
                        document.SetAppearanceChoice(kind, value);
                    });
            });
    }
}
