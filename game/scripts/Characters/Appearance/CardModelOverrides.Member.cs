using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Appearance;

internal sealed partial class CardModelOverrides
{
    internal static CardModelOverrides? FromMember(RosterMember member)
    {
        return FromMember(member, member.ActiveAauAppearance);
    }

    internal static CardModelOverrides? FromMember(RosterMember member, AauMemberAppearance? style)
    {
        var appearance = member.Appearance;
        var overrideCardBytes = member.ImportedCardData ?? member.NativeCard;
        CardModelOverrides? overrides = null;
        if (overrideCardBytes is { Length: > 0 })
        {
            var previewByteCount = RosterCard.PreviewLength(overrideCardBytes);
            if (AauCardMetadata.Read(overrideCardBytes, previewByteCount, styleIndex: style?.Index) is { } metadata)
            {
                if (member.ExtendedHairPieces?.GetValueOrDefault(style?.Index ?? 0) is { } extendedPieces)
                    metadata.ApplyExtendedHairPieces(extendedPieces);

                overrides = new(metadata);
            }
        }

        if (appearance is not null)
        {
            overrides ??= new CardModelOverrides();
            overrides.SetAppearance(appearance);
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
            overrides.WithEmbeddedAssets(member.EmbeddedAssets);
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
