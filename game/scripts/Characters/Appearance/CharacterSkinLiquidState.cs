namespace AAReborn.Characters.Appearance;

internal enum CharacterLiquidRegion
{
    UpperFront = 0,
    UpperBack = 1,
    LowerFront = 2,
    LowerBack = 3,
    Head = 4,
    Unmapped = 99
}

internal sealed class CharacterSkinLiquidState
{
    internal const int RegionCount = (int)CharacterLiquidRegion.Head + 1;
    private const int HitsPerTier = 3;
    private readonly byte[] _tiers = new byte[RegionCount];

    internal byte this[CharacterLiquidRegion region] => _tiers[(int)region];

    internal uint Version { get; private set; }
    internal bool HasDecals => Array.Exists(_tiers, static tier => tier != 0);

    internal event Action<CharacterLiquidRegion?>? Changed;

    internal CharacterSkinLiquidState? Snapshot()
    {
        if (!HasDecals)
            return null;

        var snapshot = new CharacterSkinLiquidState();
        _tiers.CopyTo(snapshot._tiers, 0);

        return snapshot;
    }

    internal void SetHitCount(CharacterLiquidRegion region, int hits)
    {
        SetTier(region, (byte)(hits / HitsPerTier));
    }

    internal void SetTier(CharacterLiquidRegion region, byte tier)
    {
        var regionIndex = (int)region;

        if (_tiers[regionIndex] == tier)
            return;

        _tiers[regionIndex] = tier;
        Version++;
        Changed?.Invoke(region);
    }

    internal void SetBodyTier(byte tier)
    {
        _tiers.AsSpan(0, (int)CharacterLiquidRegion.Head).Fill(tier);
        Version++;
        Changed?.Invoke(null);
    }

    internal void Clear()
    {
        if (!HasDecals)
            return;

        Array.Clear(_tiers);
        Version++;
        Changed?.Invoke(null);
    }
}