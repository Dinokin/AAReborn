using AAReborn.Characters.Creator;
using AAReborn.Content.Original;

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
            string name = choice.TanMasks is null ? "" : choice.Name;
            Change(document => document.SetTanPattern(name, choice.TanMasks is null ? id : 0));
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
            void Apply(CreatorDocument document)
            {
                document.Set(field, (uint)slot);

                if (field == "nippleType" && choices.Find(choice => choice.Id == slot).NippleColor is { } color)
                    document.Set("nippleColor", color);
            }

            Change(Apply, field is "nippleColor" or "nippleType");
        }
    }
}