using Godot;

namespace AAReborn.Gameplay.AI;

internal readonly record struct CampusRandomState(ulong Seed, ulong State);

internal sealed class CampusRandom
{
    private const int DrawRange = 32768;
    private readonly RandomNumberGenerator _generator = new();

    internal static int Draw()
    {
        return GameSession.Instance?.GameplayRandom.Next() ?? Random.Shared.Next(DrawRange);
    }

    internal void Randomize()
    {
        _generator.Randomize();
    }

    internal CampusRandomState CaptureState()
    {
        return new(_generator.Seed, _generator.State);
    }

    internal void RestoreState(CampusRandomState snapshot)
    {
        _generator.Seed = snapshot.Seed;
        _generator.State = snapshot.State;
    }

    private int Next()
    {
        return _generator.RandiRange(0, DrawRange - 1);
    }

    internal static int DrawPresentation()
    {
        // DEVIATION: original shares the gameplay random stream with visual effects; now presentation has independent draws. Reason: frame cadence and scene reconstruction must preserve the saved gameplay stream.
        return Random.Shared.Next(DrawRange);
    }

    internal static float DrawPresentationUnit()
    {
        return ToUnit(DrawPresentation());
    }

    internal static float ToUnit(int draw)
    {
        return draw * (1f / (DrawRange - 1));
    }

    internal static void Shuffle<T>(IList<T> items, Func<int> draw)
    {
        for (int index = 1; index < items.Count; index++)
        {
            int swapIndex = draw() % (index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }
}
