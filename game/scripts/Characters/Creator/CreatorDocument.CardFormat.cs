using AAReborn.Characters.Appearance;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    internal static CreatorDocument Import(byte[] cardBytes, string name)
    {
        var snapshot = RosterCard.ReadCreator(cardBytes, name, Fields);

        return new CreatorDocument
        {
            Family = snapshot.Member.Family,
            Given = snapshot.Member.Given,
            Gender = snapshot.Member.Gender,
            Appearance = snapshot.Member.Appearance,
            ImportedCard = cardBytes.ToArray(),
            EmbedCharacterAssets = RosterCard.HasEmbeddedAssets(cardBytes),
            Cover = snapshot.Cover,
            Portrait = snapshot.Portrait,
            Wardrobe = snapshot.Member.Wardrobe!,
            Description = snapshot.Description,
            Values = snapshot.Values,
            _importedEyeTextures = snapshot.NativeEyes
        };
    }

    internal RosterMember ToMember(string filename = "")
    {
        if (Gender is not (0 or 1) || Wardrobe.Length != CharacterAppearanceState.OutfitSlotCount)
            throw new InvalidDataException("Invalid character data.");

        var member = new RosterMember(Family, Given, Gender, 0, "", filename)
        {
            Wardrobe = Wardrobe.ToArray(),
            AauStyleIndex = AauStyleIndex,
            EditedAauSliders = EditedAauSliders,
            Personality = Personality,
            EditedAauEyes = SelectedEyeEdits,
            Appearance = Appearance,
            EmbeddedAssets = EmbeddedAssets
        };
        var values = new Dictionary<string, uint>(StringComparer.Ordinal);
        foreach (var field in Fields)
        {
            if (field.Key != PersonalityField)
                values[field.Key] = Get(field.Key);
        }

        var itemEdits = new Dictionary<CreatorItem, string>();
        foreach (var item in CreatorPersonality.Items)
        {
            if (EditedItem(item.Item) is not null)
                itemEdits[item.Item] = GetItem(item.Item);
        }

        var snapshot = new RosterCard.CreatorCardSnapshot
        {
            Member = member,
            Description = Description,
            Cover = Cover.Length > 0 ? Cover : BlankPreview(),
            Portrait = Portrait,
            Values = values,
            ItemEdits = itemEdits,
            EyeEdits = new(SelectedEyeEdits?.LeftIris, SelectedEyeEdits?.Highlight)
        };

        return RosterCard.WriteCreator(snapshot, Fields, ImportedCard, ImportedCard.Length > 0 ? SelectedAauStyleData() : null);
    }
}
