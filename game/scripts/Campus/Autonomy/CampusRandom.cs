// 68A02F uses one CRT state on the simulation thread for planning, social effects and timers.
internal sealed class CampusRandom(uint seed)
{
    internal static CampusRandom Shared
    {
        get;
    } =
        new(unchecked((uint)Random.Shared.NextInt64(1L << 32)));

    private uint _state = seed;

    internal int Draw()
    {
        _state = unchecked(_state * 0x343fdu + 0x269ec3u);

        return (int)((_state >> 16) & 0x7fff);
    }
}
