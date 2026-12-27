using AAReborn.Formats.AA2U.Cards;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Appearance.Overrides;

internal sealed partial class CardModelOverrides
{
    internal static CardModelOverrides? FromMember(RosterMember member) => FromMember(member, member.ActiveAauAppearance);

    internal static CardModelOverrides? FromMember(RosterMember member, AauMemberAppearance? style)
    {
        byte[]? overrideCardBytes = member.ImportedCardData ?? member.NativeCard;
        CardModelOverrides? overrides = null;

        if (overrideCardBytes is { Length: > 0 })
        {
            int previewByteCount = RosterCard.PreviewLength(overrideCardBytes);

            if (AauCardMetadata.ReadForModel(overrideCardBytes, previewByteCount, style?.Index) is { } metadata)
                overrides = new CardModelOverrides(metadata);
        }

        if (member.EditedAauSliders is { } sliders)
        {
            overrides ??= new CardModelOverrides();
            overrides.ApplySliderValues(sliders);
        }

        if (member.EditedTan != default)
        {
            overrides ??= new CardModelOverrides();
            overrides.TanEdits = member.EditedTan;
        }

        if (member.EditedAauEyes is { } eyeEdits)
        {
            overrides ??= new CardModelOverrides();
            overrides.ApplyEyeEdits(eyeEdits);
        }

        if (member.EmbeddedAssets.Length > 0)
        {
            overrides ??= new CardModelOverrides();
            overrides.AttachAssets(member.EmbeddedAssets);
        }

        if (member.EditedHairHighlight is { } hairHighlight)
        {
            overrides ??= new CardModelOverrides();
            overrides.ApplyHairHighlight(hairHighlight);
        }

        if (member.EditedExtraHair is { } extraHair)
        {
            overrides ??= new CardModelOverrides();
            overrides.EditedExtraHair = extraHair;
        }

        return overrides;
    }
}