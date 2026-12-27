using AAReborn.Formats.AA2U.Cards;

namespace AAReborn.Characters.Appearance.Overrides;

internal sealed partial class CardModelOverrides
{
    private readonly AauCardMetadata _metadata;

    internal CardModelOverrides() : this(new AauCardMetadata())
    {
    }

    internal CardModelOverrides(AauCardMetadata metadata)
    {
        _metadata = metadata;

        if (metadata.Redirects.Count > 0)
            _redirectsByMember = metadata.Redirects.ToLookup(static redirect => redirect.Member, StringComparer.Ordinal);

        if (metadata.Rules.Count > 0)
            _rulesByMember = metadata.Rules.ToLookup(static rule => rule.Member, StringComparer.Ordinal);

        _assetReferences = new HashSet<string>(metadata.AssetReferences, StringComparer.OrdinalIgnoreCase);
        ApplySliderValues(metadata.SliderRecords);
    }

    public static CardModelOverrides? Read(byte[] card, int previewLength, bool loadAssets = true) => AauCardMetadata.Read(card, previewLength, loadAssets) is { } metadata ? new CardModelOverrides(metadata) : null;
}