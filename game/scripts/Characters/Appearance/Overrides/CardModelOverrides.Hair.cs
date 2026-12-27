using System.Collections.Immutable;
using AAReborn.AssetLoading;

namespace AAReborn.Characters.Appearance.Overrides;

internal sealed record AauExtraHair(byte Slot, byte Flip, byte Adjustment)
{
    internal const int PartCount = 4;
}

internal sealed partial class CardModelOverrides
{
    internal const string HairHighlightDirectory = "override/hair_highlights";
    private string? _editedHairHighlight;

    internal ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? EditedExtraHair { get; set; }

    internal IReadOnlyList<AauExtraHair> ExtraHair(int kind) => EditedExtraHair is { } edits && edits.TryGetValue(kind, out ImmutableArray<AauExtraHair> layers) ? layers : _metadata.ExtraHair(kind);

    internal void ApplyHairHighlight(string? edit)
    {
        _editedHairHighlight = edit;
    }

    public AssetFile? FindHairHighlight()
    {
        string name = _editedHairHighlight ?? _metadata.HairHighlight;

        if (name.Length == 0)
            return null;

        byte[]? bytes = ReadLooseAsset($"{HairHighlightDirectory}/{name}");

        return bytes is null ? null : new AssetFile(name, bytes);
    }
}