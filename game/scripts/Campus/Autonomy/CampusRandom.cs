// 68A02F uses one CRT state on the simulation thread for planning, social effects and timers.
internal sealed class CampusRandom(uint seed)
{
    private const uint NativeMultiplier = 0x343fdu;
    private const uint NativeIncrement = 0x269ec3u;
    private const int NativeOutputShift = 16;
    private const uint NativeOutputMask = 0x7fff;
    private const long NativeSeedRange = 1L << 32;
    internal static CampusRandom Shared
    {
        get;
    } =
        CreateShared();

    private uint _state = seed;

    private static CampusRandom CreateShared()
    {
        long random = Random.Shared.NextInt64(NativeSeedRange);
        uint seed = unchecked((uint)random);

        return new(seed);
    }

    internal int Draw()
    {
        _state = unchecked(_state * NativeMultiplier + NativeIncrement);

        return (int)((_state >> NativeOutputShift) & NativeOutputMask);
    }
}
