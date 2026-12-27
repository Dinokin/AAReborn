using AAReborn.Characters.Appearance;
using AAReborn.Characters.Creator;

namespace AAReborn.Ui.Creator;

public partial class CreatorScreen
{
    private void BuildAppearance()
    {
        CreatorDocument.TanSelection tan = Document.CurrentTan();
        var skin = OriginalSkinTextures.Read(Document.Gender == 0, null);
        List<CreatorCatalog.Choice> choices = CreatorCatalog.BodyChoices("tanType", Document, skin);
        Document.AddCustomTans(choices, tan.Name);
        int selected = tan.Name.Length == 0 ? (int)Document.Get("tanType") : choices.Find(choice => choice.TanMasks is not null && choice.Name.Equals(tan.Name, StringComparison.OrdinalIgnoreCase)).Id;
        CatalogChoices("Tan pattern", "tanType", choices, selected, SelectTan);
        ColorControl("Tan color", tan.Color, SelectColor);
        FieldSlider("tanOpacity");

        void SelectTan(int id)
        {
            CreatorCatalog.Choice choice = choices.Find(option => option.Id == id);
            Change(document => document.SetTanPattern(choice));
        }

        void SelectColor(uint color)
        {
            Change(document => document.SetTanColor(color));
        }
    }

    private void BodyTextureField(string field, OriginalSkinTextures skin)
    {
        List<CreatorCatalog.Choice> choices = CreatorCatalog.BodyChoices(field, Document, skin);
        CatalogChoices(CreatorDocument.FieldsByKey[field].Label, field, choices, (int)Document.Get(field), Select);

        void Select(int slot)
        {
            CreatorCatalog.Choice choice = choices.Find(option => option.Id == slot);
            Change(document => document.SelectBodyTexture(field, choice), field is "nippleColor" or "nippleType");
        }
    }
}