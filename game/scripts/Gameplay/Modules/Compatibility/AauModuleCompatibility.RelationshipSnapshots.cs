using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Class.Social;
using Invocation = AAReborn.Gameplay.Modules.AauModuleSession.Invocation;
using ModuleMember = AAReborn.Gameplay.Modules.AauModuleSession.ModuleMember;

namespace AAReborn.Gameplay.Modules.Compatibility;

internal sealed partial class AauModuleCompatibility
{
    // Bulk snapshots store the two directions separately from the older flat, single-target snapshots.
    private const string OutgoingSnapshotPrefix = "to:";
    private const string IncomingSnapshotPrefix = "from:";

    private RelationshipSnapshotRequest? RelationshipSnapshotArguments(string[] arguments, RelationshipSnapshotScope scope)
    {
        if (SupplementalInteger(arguments, 1) is not int storageSeat || !_members.TryGetValue(storageSeat, out ModuleMember? storage))
            return null;

        int? subject = SupplementalInteger(arguments, 2);
        int? target = SupplementalInteger(arguments, 3);

        if (scope is RelationshipSnapshotScope.Target or RelationshipSnapshotScope.OutgoingTarget)
            if (!subject.HasValue || !target.HasValue || subject == target || SnapshotTargetKey(target.Value) is null)
                return null;

        int owner = subject ?? storageSeat;

        return _game.Social.ActorAt(owner) is null ? null : new RelationshipSnapshotRequest(storage, arguments[0], owner, target);
    }

    private IEnumerable<RelationshipSnapshotPair> RelationshipSnapshotPairs(RelationshipSnapshotRequest request, RelationshipSnapshotScope scope)
    {
        if (scope is RelationshipSnapshotScope.Target or RelationshipSnapshotScope.OutgoingTarget)
        {
            int target = request.Target!.Value;
            string? key = SnapshotTargetKey(target);

            if (key is not null)
                yield return new RelationshipSnapshotPair(new CampusDirectedPair(request.Subject, target), scope == RelationshipSnapshotScope.OutgoingTarget ? OutgoingSnapshotPrefix + key : key);

            yield break;
        }

        foreach (int target in _members.Keys.Order())
        {
            if (target == request.Subject || SnapshotTargetKey(target) is not { } key)
                continue;

            yield return new RelationshipSnapshotPair(new CampusDirectedPair(request.Subject, target), OutgoingSnapshotPrefix + key);

            if (scope == RelationshipSnapshotScope.BothDirections)
                yield return new RelationshipSnapshotPair(new CampusDirectedPair(target, request.Subject), IncomingSnapshotPrefix + key);
        }
    }

    private void StoreRelationshipSnapshot(string[] arguments, RelationshipSnapshotScope scope)
    {
        if (RelationshipSnapshotArguments(arguments, scope) is not { } request)
            return;

        AauStoredValue stored = request.Storage.Storage.GetValueOrDefault(request.Key);

        if (stored.List is not null || (stored.Type != AauValueKind.Invalid && (stored.Type != AauValueKind.Boolean || stored.Boolean)))
            return;

        Dictionary<string, AauStoredValue> points = scope != RelationshipSnapshotScope.BothDirections && stored.Table is { } previous ? new Dictionary<string, AauStoredValue>(previous, StringComparer.Ordinal) : new Dictionary<string, AauStoredValue>(StringComparer.Ordinal);

        if (scope == RelationshipSnapshotScope.Outgoing)
            ClearRelationshipSnapshot(points, scope);

        foreach (RelationshipSnapshotPair entry in RelationshipSnapshotPairs(request, scope))
            points[entry.Key] = AauModuleSession.ReadDirectedRelationshipPoints(_game.Social, entry.Pair).ToStoredValue();

        request.Storage.Store(request.Key, new AauStoredValue(points));
    }

    private void LoadRelationshipSnapshot(Invocation invocation, string[] arguments, RelationshipSnapshotScope scope)
    {
        if (RelationshipSnapshotArguments(arguments, scope) is not { } request)
            return;

        AauStoredValue stored = request.Storage.Storage.GetValueOrDefault(request.Key);

        if (stored.Type != AauValueKind.Invalid || stored.List is not null)
            return;

        if (stored.Table is { Count: > 0 } table && !table.Values.Any(static entry => AauRelationshipPoints.FromStoredValue(entry).HasValue))
            return;

        Dictionary<string, AauStoredValue>? points = stored.Table is { } previous ? new Dictionary<string, AauStoredValue>(previous, StringComparer.Ordinal) : null;

        foreach (RelationshipSnapshotPair entry in RelationshipSnapshotPairs(request, scope))
        {
            AauRelationshipPoints saved = default;

            if (points is not null)
            {
                if (!points.TryGetValue(entry.Key, out AauStoredValue snapshot) || AauRelationshipPoints.FromStoredValue(snapshot) is not { } original)
                    continue;

                saved = original;

                if (scope is RelationshipSnapshotScope.Target or RelationshipSnapshotScope.OutgoingTarget)
                    points[entry.Key] = new AauRelationshipPoints().ToStoredValue();
            }

            float spare = Math.Max(0, AauModuleSession.RelationshipCapacity - (float)saved.Love - saved.Like - saved.Dislike - saved.Hate);

            AauModuleSession.ReplaceRelationshipPoints(invocation, entry.Pair, [
                saved.Love,
                saved.Like,
                saved.Dislike,
                saved.Hate
            ], spare);
        }

        if (points is not null)
        {
            ClearRelationshipSnapshot(points, scope);
            request.Storage.Store(request.Key, new AauStoredValue(points));
        }
    }

    private static void ClearRelationshipSnapshot(Dictionary<string, AauStoredValue> points, RelationshipSnapshotScope scope)
    {
        switch (scope)
        {
            case RelationshipSnapshotScope.BothDirections:
                points.Clear();

                break;
            case RelationshipSnapshotScope.Outgoing:
                foreach (string key in points.Keys.Where(static key => key.StartsWith(OutgoingSnapshotPrefix, StringComparison.Ordinal)).ToArray())
                    points.Remove(key);

                break;
            case RelationshipSnapshotScope.Target:
            case RelationshipSnapshotScope.OutgoingTarget:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scope));
        }
    }

    private void FlushOutgoingRelationshipSnapshot(string[] arguments)
    {
        if (SupplementalInteger(arguments, 1) is not int storageSeat || !_members.TryGetValue(storageSeat, out ModuleMember? storage) || SupplementalInteger(arguments, 2) is not int target || SnapshotTargetKey(target) is not { } key || storage.Storage.GetValueOrDefault(arguments[0]).Table is not { } previous || !previous.ContainsKey(OutgoingSnapshotPrefix + key))
            return;

        var points = new Dictionary<string, AauStoredValue>(previous, StringComparer.Ordinal)
        {
            [OutgoingSnapshotPrefix + key] = new AauRelationshipPoints().ToStoredValue()
        };

        storage.Store(arguments[0], new AauStoredValue(points));
    }

    private enum RelationshipSnapshotScope
    {
        Target,
        OutgoingTarget,
        Outgoing,
        BothDirections
    }

    private sealed record RelationshipSnapshotRequest(ModuleMember Storage, string Key, int Subject, int? Target);
    private sealed record RelationshipSnapshotPair(CampusDirectedPair Pair, string Key);
}