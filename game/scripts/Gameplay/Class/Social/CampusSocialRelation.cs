namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct CampusDirectedPair(int Owner, int Target);

internal sealed class CampusSocialRelation
{
    private const int Threshold = 30;
    private const int RelationshipAxisCount = 4;
    private const int StrongTokenMinimum = 21;
    private const int ModerateTokenMinimum = 11;
    private readonly CampusSocialState.Actor? _activityOpinionOwner;
    private readonly int _activityOpinionTarget;
    private readonly int[] _pending = new int[RelationshipAxisCount];
    private readonly List<int> _tokens = new();
    private int _maxCount;
    private CampusSocialRelation? _planningCopy;
    private int[] _tiedAxes = [];

    internal CampusSocialRelation(RelationProgress? saved, CampusSocialState.Actor? owner = null, int targetSeat = 0)
    {
        _activityOpinionOwner = owner;
        _activityOpinionTarget = targetSeat;

        if (saved is null)
            return;

        saved.PendingPoints.CopyTo(_pending, 0);
        _tokens.AddRange(saved.Tokens);
        saved.Counts.CopyTo(Counts, 0);
        saved.Levels.CopyTo(Levels, 0);
        _tiedAxes = (int[])saved.TiedAxes.Clone();
        _maxCount = saved.MaxCount;
    }

    private CampusSocialRelation(CampusSocialRelation source)
    {
        source._pending.CopyTo(_pending, 0);
        _tokens.AddRange(source._tokens);
        source.Counts.CopyTo(Counts, 0);
        source.Levels.CopyTo(Levels, 0);
        _tiedAxes = source._tiedAxes;
        _maxCount = source._maxCount;
        Changed = source.Changed;
    }

    internal int[] Counts { get; } = new int[RelationshipAxisCount];

    internal int[] Levels { get; } =
    [
        2,
        2,
        2,
        2
    ];

    internal int TokenCount => _tokens.Count;

    internal bool Changed { get; private set; }

    internal int? LeadingAxis => _tiedAxes.Length == 0 ? null : _tiedAxes[0];

    internal int Points(int axis) => _pending[axis] + Counts[axis] * Threshold;

    internal void ResetPoints()
    {
        _activityOpinionOwner?.InvalidateActivityOpinion(_activityOpinionTarget);
        _planningCopy = null;
        _activityOpinionOwner?.ActivityOpinionState?.InvalidateRelationships();
        _tokens.Clear();
        _tiedAxes = [];
        _maxCount = 0;
        Array.Clear(_pending);
        Array.Clear(Counts);
        Array.Fill(Levels, 2);
        Changed = true;
    }

    internal bool Dominates(int axis) => _tiedAxes.Contains(axis);

    internal void Apply(ReadOnlySpan<int> points, Func<int> draw, Action? loveToken = null)
    {
        if (points[0] == 0 && points[1] == 0 && points[2] == 0 && points[3] == 0)
            return;

        bool hadChanges = Changed;
        _planningCopy = null;
        _activityOpinionOwner?.ActivityOpinionState?.InvalidateRelationships();
        Changed = true;
        Span<int> earned = stackalloc int[RelationshipAxisCount];
        earned.Clear();
        var count = 0;

        for (var axis = 0; axis < RelationshipAxisCount; axis++)
        {
            int total = _pending[axis] + points[axis];

            if (total >= Threshold)
            {
                earned[axis] = total / Threshold;
                count += earned[axis];
                total %= Threshold;
            }

            _pending[axis] = total;
        }

        if (count == 0)
        {
            if (!hadChanges)
                _activityOpinionOwner?.InvalidateActivityOpinion(_activityOpinionTarget);

            return;
        }

        Span<int> batch = count <= Threshold ? stackalloc int[count] : new int[count];
        var cursor = 0;

        for (var axis = 0; axis < earned.Length; axis++)
        {
            batch.Slice(cursor, earned[axis]).Fill(axis);
            cursor += earned[axis];
        }

        CampusRandom.ShuffleSpan(batch, draw);
        _tokens.AddRange(batch);

        foreach (int axis in batch)
        {
            if (axis == 0)
                loveToken?.Invoke();
        }

        if (_tokens.Count > Threshold)
        {
            int excessTokenCount = _tokens.Count - Threshold;
            _tokens.RemoveRange(0, excessTokenCount);
        }

        Array.Clear(Counts);

        foreach (int token in _tokens)
        {
            if ((uint)token < RelationshipAxisCount)
                Counts[token]++;
        }

        for (var axis = 0; axis < RelationshipAxisCount; axis++)
        {
            Levels[axis] = Counts[axis] switch
            {
                >= StrongTokenMinimum => 0,
                >= ModerateTokenMinimum => 1,
                _ => 2
            };
        }

        _maxCount = Counts.Max();
        var ties = 0;

        for (var axis = 0; axis < RelationshipAxisCount; axis++)
        {
            if (Counts[axis] == _maxCount)
                earned[ties++] = axis;
        }

        _tiedAxes = earned[..ties].ToArray();
        _activityOpinionOwner?.InvalidateActivityOpinion(_activityOpinionTarget);
    }

    internal CampusSocialRelation CaptureForPlanning()
    {
        return _planningCopy ??= new CampusSocialRelation(this);
    }

    internal RelationProgress Snapshot() => new((int[])_pending.Clone(), _tokens.ToArray(), (int[])Counts.Clone(), (int[])Levels.Clone())
    {
        TiedAxes = (int[])_tiedAxes.Clone(),
        MaxCount = _maxCount
    };

    internal void RestoreChanged(bool changed)
    {
        if (Changed != changed)
            _activityOpinionOwner?.InvalidateActivityOpinion(_activityOpinionTarget);

        Changed = changed;
        _planningCopy = null;
        _activityOpinionOwner?.ActivityOpinionState?.InvalidateRelationships();
    }
}