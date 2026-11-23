using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Appearance;

internal sealed partial class CardModelOverrides
{
    internal static CardModelOverrides? FromMember(RosterMember member)
    {
        CharacterAppearanceSettings? appearance = member.Appearance;
        byte[]? overrideCardBytes = member.ImportedCardData ?? member.NativeCard;
        CardModelOverrides? overrides = null;
        if (overrideCardBytes is { Length: > 0 })
        {
            int previewByteCount = RosterCard.PreviewLength(overrideCardBytes);
            overrides = CardModelOverrides.ReadStyle(overrideCardBytes, previewByteCount, member.AauStyleIndex);
        }
        if (appearance is not null)
        {
            overrides ??= new CardModelOverrides();
            overrides.WithAppearance(appearance);
        }
        if (member.EditedAauSliders is { } sliders)
        {
            overrides ??= new CardModelOverrides();
            overrides.ApplySliderValues(sliders);
        }
        if (member.EditedAauEyes is { } eyeEdits)
        {
            overrides ??= new CardModelOverrides();
            overrides.ApplyEyeEdits(eyeEdits);
        }
        if (member.EmbeddedAssets.Length > 0)
        {
            overrides ??= new CardModelOverrides();
            overrides.WithEmbeddedAssets(member.EmbeddedAssets);
        }

        return overrides;
    }
}
