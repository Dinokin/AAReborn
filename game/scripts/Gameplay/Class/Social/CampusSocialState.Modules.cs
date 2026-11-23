using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct AauRelationshipDelta(int TargetSeat, AauRelationshipAxis Axis, int Points);

internal sealed partial class CampusSocialState
{
    internal sealed partial class Actor
    {
        internal bool AauCardChanged
        {
            get; set;
        }
    }

    internal int AauPlayerSeat => _playerSeat;

    internal Actor? AauActor(int seat)
    {
        return _actors.GetValueOrDefault(seat);
    }

    internal int AauRelationshipPoints(int owner, int target, AauRelationshipAxis axis)
    {
        return _relationships.GetValueOrDefault((owner, target))?.TotalPoints(axis) ?? 0;
    }

    internal void ReplaceAauRelationshipPoints(int owner, int target, ReadOnlySpan<int> points, Func<int>? draw = null)
    {
        if (!_relationships.TryGetValue((owner, target), out var relationship))
            return;

        var ownerActor = _actors[owner];
        relationship.ReplacePoints(points, draw ?? Draw, () => ownerActor.RecordEvent(70, 0, target));
        if (relationship.TokenCount != 0)
            RefreshRelationshipOpinions(ownerActor, _actors[target]);
    }

    internal void AddAauRelationshipPoints(int owner, AauRelationshipDelta delta, Func<int> draw)
    {
        if (!_relationships.TryGetValue((owner, delta.TargetSeat), out var relationship))
            return;

        // The AA2U add-points actions bypass the stock relationship-change event.
        var ownerActor = _actors[owner];
        var targetActor = _actors[delta.TargetSeat];
        Span<int> points = [0, 0, 0, 0];
        points[(int)delta.Axis] = delta.Points;
        relationship.Apply(points, draw, () => ownerActor.RecordEvent(70, 0, delta.TargetSeat));
        RefreshRelationshipOpinions(ownerActor, targetActor);
    }
}
