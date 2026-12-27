using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private FaceParts? _faceParts;

    internal List<CreatorCatalog.Choice> FacePartChoices(string field)
    {
        var face = (int)Get("face");

        if (_faceParts is null || !ReferenceEquals(_faceParts.Look, CurrentLook) || _faceParts.Face != face)
        {
            var overrides = CardModelOverrides.FromMember(ToMember());
            _faceParts = new FaceParts(CurrentLook, face, CreatorCatalog.ReadFaceSlots(Gender, face, overrides));
        }

        var choices = new List<CreatorCatalog.Choice>();
        _faceParts.Slots.TryGetValue(field, out SortedSet<int>? ids);

        if (field is "eyelid" or "upperLash" or "lowerLash" && ids?.Contains(0) != true)
            choices.Add(new CreatorCatalog.Choice(0, "None")
            {
                IsEmpty = true
            });

        if (ids is not null)
        {
            string label = FieldsByKey[field].Label;

            foreach (int id in ids)
            {
                choices.Add(new CreatorCatalog.Choice(id, $"{label} {id:00}")
                {
                    FaceSlot = face
                });
            }
        }

        return choices;
    }

    private sealed record FaceParts(CreatorLook Look, int Face, Dictionary<string, SortedSet<int>> Slots);
}