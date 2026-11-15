using Godot;

public partial class CreatorScreen
{
    private const uint DefaultCustomTanColor = 0xff8c4b2a;

    private void BuildAppearance()
    {
        var overrides = Document.GetAppearanceOverrides();
        string skinTable = overrides.GetSkinTable(Document.Gender);
        AppearanceCatalog(
            "Skin resolution",
            CreatorAppearanceKind.SkinTable,
            skinTable);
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
