namespace AAReborn.Characters.Appearance;

internal sealed record AauExtraHair(byte Slot, byte Flip, byte Adjustment);

internal sealed partial class CardModelOverrides
{
    internal IReadOnlyList<AauExtraHair> ExtraHair(int kind)
    {
        return _metadata.ExtraHair(kind);
    }
}
