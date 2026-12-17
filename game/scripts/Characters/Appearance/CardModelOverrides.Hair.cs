using System.Collections.Immutable;

namespace AAReborn.Characters.Appearance;

internal sealed record AauExtraHair(byte Slot, byte Flip, byte Adjustment)
{
    internal const int PartCount = 4;
}

internal sealed partial class CardModelOverrides
{
    internal ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? EditedExtraHair { get; set; }

    internal IReadOnlyList<AauExtraHair> ExtraHair(int kind)
    {
        return EditedExtraHair is { } edits && edits.TryGetValue(kind, out var layers) ? layers : _metadata.ExtraHair(kind);
    }
}
