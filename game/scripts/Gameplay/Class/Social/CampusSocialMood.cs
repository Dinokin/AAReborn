using System.Runtime.InteropServices;

namespace AAReborn.Gameplay.Class.Social;

internal sealed class CampusSocialMood
{
    private const int MoodAxisCount = 9;
    private const int BaselineTokenCount = 3;
    private const int RemovedTokenThreshold = 100;
    private const int DefaultMoodAxis = 8;

    private static readonly int[] DefaultMoodTokens =
    [
        DefaultMoodAxis,
        DefaultMoodAxis,
        DefaultMoodAxis
    ];

    private static readonly (int Trait, int Axis)[] BaselineTraits =
    [
        (9, 0),
        (10, 1),
        (11, 2),
        (12, 4),
        (13, 6),
        (14, 7),
        (15, 8),
        (17, 5),
        (18, 3)
    ];

    private readonly List<int> _baseline = new();

    private readonly List<int> _currentTokens =
    [
        0,
        1,
        2,
        3,
        4,
        5,
        6,
        7,
        8
    ];

    private readonly List<int> _removed = new();

    internal CampusSocialMood(CampusSocialState.Actor actor, MoodProgress? saved)
    {
        if (saved is null)
        {
            foreach ((int trait, int axis) in BaselineTraits)
            {
                if (actor.HasTrait(trait))
                {
                    int[] initialTokens =
                    [
                        axis,
                        axis
                    ];

                    _baseline.AddRange(initialTokens);
                }
            }

            if (_baseline.Count == 0)
            {
                _baseline.AddRange(DefaultMoodTokens);
            }
            else if (_baseline.Count == 2)
            {
                _baseline.Add(_baseline[0]);
            }
            else
            {
                CampusRandom.Shuffle(_baseline, CampusRandom.Draw);
                List<int> baselineTokens = _baseline;
                int excessBaselineTokenCount = _baseline.Count - BaselineTokenCount;
                baselineTokens.RemoveRange(BaselineTokenCount, excessBaselineTokenCount);
            }
        }
        else
        {
            _currentTokens = new List<int>(saved.Current);
            _baseline = new List<int>(saved.Baseline);
        }

        Mode = SelectMode(_currentTokens, CampusRandom.Draw, _baseline);
    }

    internal CampusSocialMood(CampusSocialMood source)
    {
        Mode = source.Mode;
        _currentTokens = [.. source._currentTokens];
        _baseline = [.. source._baseline];
        _removed = [.. source._removed];
    }

    internal int Mode { get; private set; }

    internal void AppendCurrentMood(int axis, int strength)
    {
        if ((uint)axis >= MoodAxisCount)
            return;

        int replaced = Math.Clamp(strength, 0, Math.Min(MoodAxisCount, _currentTokens.Count));

        if (replaced == 0)
            return;

        _currentTokens.RemoveRange(0, replaced);

        for (var index = 0; index < replaced; index++)
            _currentTokens.Add(axis);
    }

    internal void ReplaceCurrentMood(int source, int replacement, int count)
    {
        if ((uint)source >= MoodAxisCount || (uint)replacement >= MoodAxisCount)
            return;

        for (int index = _currentTokens.Count - 1; index >= 0 && count > 0; index--)
        {
            if (_currentTokens[index] != source)
                continue;

            _currentTokens[index] = replacement;
            count--;
        }
    }

    internal int ModuleStrength(int axis)
    {
        // AAU builds twelve tokens but indexes the first nine modulo nine, counting the first three twice.
        int current = CurrentCount(axis);

        for (var index = 0; index < Math.Min(BaselineTokenCount, _currentTokens.Count); index++)
        {
            if (_currentTokens[index] == axis)
                current++;
        }

        return current;
    }

    internal int StrongestModuleMood()
    {
        Span<int> strengths = stackalloc int[MoodAxisCount];
        strengths.Clear();

        for (var index = 0; index < _currentTokens.Count; index++)
        {
            int axis = _currentTokens[index];

            if ((uint)axis < MoodAxisCount)
                strengths[axis] += index < BaselineTokenCount ? 2 : 1;
        }

        var strongest = 0;

        for (var axis = 1; axis < MoodAxisCount; axis++)
        {
            if (strengths[axis] > strengths[strongest])
                strongest = axis;
        }

        return strongest;
    }

    internal int CurrentCount(int axis)
    {
        var count = 0;

        foreach (int token in _currentTokens)
        {
            if (token == axis)
                count++;
        }

        return count;
    }

    internal float CurrentAverage(IReadOnlyList<int> weights)
    {
        return _currentTokens.Count == 0 ? 0 : (float)_currentTokens.Sum(axis => (uint)axis < weights.Count ? weights[axis] : 0) / _currentTokens.Count;
    }

    internal void Apply(ReadOnlySpan<int> points, Func<int> draw)
    {
        var count = 0;

        for (var axis = 0; axis < MoodAxisCount; axis++)
            count = checked(count + Math.Max(points[axis], 0));

        if (count == 0)
            return;

        Span<int> generated = count <= RemovedTokenThreshold ? stackalloc int[count] : new int[count];
        var cursor = 0;

        for (var axis = 0; axis < MoodAxisCount; axis++)
        {
            if (points[axis] <= 0)
                continue;

            generated.Slice(cursor, points[axis]).Fill(axis);
            cursor += points[axis];
        }

        CampusRandom.ShuffleSpan(generated, draw);
        int addedTokenCount = Math.Min(MoodAxisCount, count);

        if (count > MoodAxisCount)
        {
            CampusRandom.ShuffleSpan(generated, draw);
            _removed.AddRange(generated[addedTokenCount..]);
        }

        int replaced = Math.Min(_currentTokens.Count, addedTokenCount);
        _removed.AddRange(CollectionsMarshal.AsSpan(_currentTokens)[..replaced]);
        _currentTokens.RemoveRange(0, replaced);
        _currentTokens.AddRange(generated[..addedTokenCount]);

        if (_removed.Count >= RemovedTokenThreshold)
        {
            if (_baseline.Count >= BaselineTokenCount)
                _baseline.RemoveAt(0);

            int replacementBaselineAxis = SelectMode(_removed, draw);
            _baseline.Add(replacementBaselineAxis);
            _removed.Clear();
        }

        Mode = SelectMode(_currentTokens, draw, _baseline);
    }

    internal MoodProgress Snapshot() => new(_currentTokens.ToArray(), _baseline.ToArray());

    private static int SelectMode(List<int> tokens, Func<int> draw, List<int>? baseline = null)
    {
        Span<int> counts = stackalloc int[MoodAxisCount];
        counts.Clear();

        foreach (int token in tokens)
        {
            if ((uint)token < MoodAxisCount)
                counts[token]++;
        }

        if (baseline is not null)
            foreach (int token in baseline)
            {
                if ((uint)token < MoodAxisCount)
                    counts[token]++;
            }

        var maximum = 0;

        foreach (int count in counts)
            maximum = Math.Max(count, maximum);

        if (maximum == 0)
            return DefaultMoodAxis;

        var ties = 0;

        for (var axis = 0; axis < MoodAxisCount; axis++)
        {
            if (counts[axis] == maximum)
                counts[ties++] = axis;
        }

        return counts[CampusRandom.FirstShuffledIndex(ties, draw)];
    }
}