using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Appearance;

internal sealed partial class CardModelOverrides
{
    internal static RosterMember ApplyMemberStyle(RosterMember member, int styleIndex, IReadOnlyList<AauStyle>? styles)
    {
        if (styles is null || member.NativeCard is not { } card)
        {
            return member.AauStyleIndex == styleIndex ? member : member with
            {
                AauStyleIndex = styleIndex
            };
        }

        if ((uint)styleIndex >= (uint)styles.Count || styles[styleIndex].Data is not { } fields)
        {
            return member with
            {
                AauStyleIndex = styleIndex
            };
        }

        byte[] native = (byte[])card.Clone();
        AauCardMetadata.ApplyStyle(fields, native.AsSpan(RosterCard.PreviewLength(native)));

        return member with
        {
            NativeCard = native,
            AauStyleIndex = styleIndex
        };
    }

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
