namespace AAReborn.Characters.Rendering.Shared;

internal sealed class CharacterSkinLiquidState
{
    private const int RegionCount = 5;
    private const int HitsPerTier = 3;
    private readonly byte[] _tiers = new byte[RegionCount];

    internal event Action<CharacterLiquidRegion?>? Changed;

    internal byte this[CharacterLiquidRegion region] => _tiers[(int)region];

    internal bool HasDecals => Array.Exists(_tiers, static tier => tier != 0);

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
        int regionIndex = (int)region;
        if (_tiers[regionIndex] == tier)
        {
            return;
        }

        _tiers[regionIndex] = tier;
        Changed?.Invoke(region);
    }

    internal void Clear()
    {
        Array.Clear(_tiers);
        Changed?.Invoke(null);
    }
}
