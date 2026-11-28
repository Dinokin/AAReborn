using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Modules;

internal sealed record AauRelationshipContext(int Target, int[] Points) : AauEventContext;
internal sealed partial class AauModuleSession
{
    private const int RelationshipCapacity = 900;
    private const int MaximumRelationshipDelta = RelationshipCapacity * 100;

    internal void RewriteRelationship(int owner, int target, Span<int> points, Func<int> draw)
    {
        if (!HasListeners(AauEventId.RelationshipChanging))
            return;

        var change = new AauRelationshipContext(target, points.ToArray());
        Dispatch(new(AauEventId.RelationshipChanging, owner, change, draw));
        change.Points.CopyTo(points);
    }

    private static void AddRelationshipOperations(Operations operations)
    {
        operations.Action(AauActionOpcode.AddCardLovePoints, static (invocation, operands) => AddSingleRelationshipAxis(invocation, operands, AauRelationshipAxis.Love));
        operations.Action(AauActionOpcode.AddCardLikePoints, static (invocation, operands) => AddSingleRelationshipAxis(invocation, operands, AauRelationshipAxis.Like));
        operations.Action(AauActionOpcode.AddCardDislikePoints, static (invocation, operands) => AddSingleRelationshipAxis(invocation, operands, AauRelationshipAxis.Dislike));
        operations.Action(AauActionOpcode.AddCardHatePoints, static (invocation, operands) => AddSingleRelationshipAxis(invocation, operands, AauRelationshipAxis.Hate));
        operations.Action(AauActionOpcode.AddCardPoints, AddRelationshipPoints);
        operations.Action(AauActionOpcode.SetCardPoints, ReplaceRelationshipPoints);
        operations.Action(AauActionOpcode.RelationshipPointChange, SetRelationshipDelta);
        operations.Action(AauActionOpcode.SetLover, SetLover);
        operations.Action(AauActionOpcode.ArrangeDate, ArrangeDate);
        operations.Action(AauActionOpcode.PromiseLewd, PromiseReward);
        operations.Expression(AauIntegerOpcode.GetCardLovePoints, static (invocation, operands) => ReadRelationshipPoints(invocation, operands, AauRelationshipAxis.Love));
        operations.Expression(AauIntegerOpcode.GetCardLikePoints, static (invocation, operands) => ReadRelationshipPoints(invocation, operands, AauRelationshipAxis.Like));
        operations.Expression(AauIntegerOpcode.GetCardDislikePoints, static (invocation, operands) => ReadRelationshipPoints(invocation, operands, AauRelationshipAxis.Dislike));
        operations.Expression(AauIntegerOpcode.GetCardHatePoints, static (invocation, operands) => ReadRelationshipPoints(invocation, operands, AauRelationshipAxis.Hate));
        operations.Expression(AauIntegerOpcode.GetLove, static (invocation, _) => ReadRelationshipDelta(invocation, AauRelationshipAxis.Love));
        operations.Expression(AauIntegerOpcode.GetLike, static (invocation, _) => ReadRelationshipDelta(invocation, AauRelationshipAxis.Like));
        operations.Expression(AauIntegerOpcode.GetDislike, static (invocation, _) => ReadRelationshipDelta(invocation, AauRelationshipAxis.Dislike));
        operations.Expression(AauIntegerOpcode.GetHate, static (invocation, _) => ReadRelationshipDelta(invocation, AauRelationshipAxis.Hate));
        operations.Expression(AauIntegerOpcode.RelationshipTowards, static (invocation, _) => new((invocation.Signal.Context as AauRelationshipContext)?.Target ?? NoSeat));
        operations.Expression(AauBooleanOpcode.IsLover, IsLover);
        operations.Expression(AauBooleanOpcode.GetHasLovers, HasLover);
        operations.Expression(AauBooleanOpcode.HasDateWith, HasDateWith);
        operations.Expression(AauBooleanOpcode.PromisedLewdRewardTo, HasPromisedReward);
    }

    private static AauValue ReadRelationshipPoints(Invocation invocation, AauValue[] operands, AauRelationshipAxis axis)
    {
        return new(invocation.Session._game.Social.ModuleRelationshipPoints(operands[0].Integer, operands[1].Integer, (int)axis));
    }

    private static AauValue ReadRelationshipDelta(Invocation invocation, AauRelationshipAxis axis)
    {
        return new(invocation.Signal.Context is AauRelationshipContext context ? context.Points[(int)axis] : 0);
    }

    private static int BoundedRelationshipDelta(int points)
    {
        // DEVIATION: original accepts any signed delta; now caps the delta. Reason: converting an untrusted total into shuffled tokens can otherwise exhaust memory.
        return Math.Clamp(points, -MaximumRelationshipDelta, MaximumRelationshipDelta);
    }

    private static void SetRelationshipDelta(Invocation invocation, AauValue[] operands)
    {
        if (invocation.Signal.Context is not AauRelationshipContext relationship)
            return;

        for (int index = 0; index < relationship.Points.Length; index++)
            relationship.Points[index] = BoundedRelationshipDelta(operands[index].Integer);
    }

    private static void AddSingleRelationshipAxis(Invocation invocation, AauValue[] operands, AauRelationshipAxis axis)
    {
        AddRelationshipAxis(invocation, new(operands[0].Integer, operands[1].Integer), axis, operands[2].Integer);
    }

    private static void AddRelationshipPoints(Invocation invocation, AauValue[] operands)
    {
        var axis = (AauRelationshipAxis)operands[2].Integer;
        if (Enum.IsDefined(axis))
            AddRelationshipAxis(invocation, new(operands[0].Integer, operands[1].Integer), axis, operands[3].Integer);
    }

    private static void AddRelationshipAxis(Invocation invocation, CampusDirectedPair pair, AauRelationshipAxis axis, int points)
    {
        Span<int> deltas = stackalloc int[4];
        deltas[(int)axis] = BoundedRelationshipDelta(points);
        invocation.Session._game.Social.ApplyModuleRelationship(pair, deltas, false, invocation.Draw);
    }

    private static void ReplaceRelationshipPoints(Invocation invocation, AauValue[] operands)
    {
        ReplaceRelationshipPoints(invocation, new(operands[0].Integer, operands[1].Integer), [operands[2].Float, operands[3].Float, operands[4].Float, operands[5].Float], operands[6].Float);
    }

    private static void ReplaceRelationshipPoints(Invocation invocation, CampusDirectedPair pair, ReadOnlySpan<float> weights, float spare)
    {
        float total = weights[0] + weights[1] + weights[2] + weights[3] + spare;
        float normalizer = total > 0 ? RelationshipCapacity / total : 0;
        Span<int> points = stackalloc int[4];
        for (int index = 0; index < points.Length; index++)
            points[index] = BoundedRelationshipDelta((int)(weights[index] * normalizer));

        invocation.Session._game.Social.ApplyModuleRelationship(pair, points, true, invocation.Draw);
    }

    private enum RelationshipSnapshotScope
    {
        Target,
        OutgoingTarget,
        Outgoing,
        BothDirections
    }

    // Bulk snapshots store the two directions separately from the older flat, single-target snapshots.
    private const string OutgoingSnapshotPrefix = "to:";
    private const string IncomingSnapshotPrefix = "from:";
    private sealed record RelationshipSnapshotRequest(ModuleMember Storage, string Key, int Subject, int? Target);
    private sealed record RelationshipSnapshotPair(CampusDirectedPair Pair, string Key);

    private static void AddRelationshipSnapshotCalls(Operations operations)
    {
        operations.Procedures.Add("storeRelationshipPoints", static (invocation, arguments) => StoreRelationshipSnapshot(invocation, arguments, RelationshipSnapshotScope.Target));
        operations.Procedures.Add("loadRelationshipPoints", static (invocation, arguments) => LoadRelationshipSnapshot(invocation, arguments, RelationshipSnapshotScope.Target));
        operations.Procedures.Add("storeOutgoingRelationshipPoints", static (invocation, arguments) => StoreRelationshipSnapshot(invocation, arguments, RelationshipSnapshotScope.Outgoing));
        operations.Procedures.Add("loadOutgoingRelationshipPoints", static (invocation, arguments) => LoadRelationshipSnapshot(invocation, arguments, RelationshipSnapshotScope.Outgoing));
        operations.Procedures.Add("loadOutgoingRelationshipPointsIndividual", static (invocation, arguments) => LoadRelationshipSnapshot(invocation, arguments, RelationshipSnapshotScope.OutgoingTarget));
        operations.Procedures.Add("flushOutgoingIndividualDump", FlushOutgoingRelationshipSnapshot);
        operations.Procedures.Add("storeAllRelationshipPoints", static (invocation, arguments) => StoreRelationshipSnapshot(invocation, arguments, RelationshipSnapshotScope.BothDirections));
        operations.Procedures.Add("loadAllRelationshipPoints", static (invocation, arguments) => LoadRelationshipSnapshot(invocation, arguments, RelationshipSnapshotScope.BothDirections));
    }

    private RelationshipSnapshotRequest? RelationshipSnapshotArguments(string[] arguments, RelationshipSnapshotScope scope)
    {
        if (SupplementalInteger(arguments, 1) is not int storageSeat || !_members.TryGetValue(storageSeat, out var storage))
            return null;

        int? subject = SupplementalInteger(arguments, 2);
        int? target = SupplementalInteger(arguments, 3);
        if (scope is RelationshipSnapshotScope.Target or RelationshipSnapshotScope.OutgoingTarget)
        {
            if (!subject.HasValue || !target.HasValue || subject == target || SnapshotTargetKey(target.Value) is null)
                return null;
        }

        int owner = subject ?? storageSeat;

        return _game.Social.ActorAt(owner) is null ? null : new(storage, arguments[0], owner, target);
    }

    private string? SnapshotTargetKey(int seat)
    {
        return _game.ModuleMemberAt(seat) is { } card ? FormattableString.Invariant($"{seat} {card.Given} {card.Family}") : null;
    }

    private IEnumerable<RelationshipSnapshotPair> RelationshipSnapshotPairs(RelationshipSnapshotRequest request, RelationshipSnapshotScope scope)
    {
        if (scope is RelationshipSnapshotScope.Target or RelationshipSnapshotScope.OutgoingTarget)
        {
            int target = request.Target!.Value;
            string? key = SnapshotTargetKey(target);
            if (key is not null)
                yield return new(new(request.Subject, target), scope == RelationshipSnapshotScope.OutgoingTarget ? OutgoingSnapshotPrefix + key : key);
            yield break;
        }

        foreach (int target in _members.Keys.Order())
        {
            if (target == request.Subject || SnapshotTargetKey(target) is not { } key)
                continue;

            yield return new(new(request.Subject, target), OutgoingSnapshotPrefix + key);
            if (scope == RelationshipSnapshotScope.BothDirections)
                yield return new(new(target, request.Subject), IncomingSnapshotPrefix + key);
        }
    }

    private static void StoreRelationshipSnapshot(Invocation invocation, string[] arguments, RelationshipSnapshotScope scope)
    {
        var session = invocation.Session;
        if (session.RelationshipSnapshotArguments(arguments, scope) is not { } request)
            return;
        var stored = request.Storage.Storage.GetValueOrDefault(request.Key);
        if (stored.List is not null || stored.Type != AauValueKind.Invalid && (stored.Type != AauValueKind.Boolean || stored.Boolean))
            return;

        var points = stored.Table is { } previous ? new Dictionary<string, AauStoredValue>(previous, StringComparer.Ordinal) : new(StringComparer.Ordinal);

        ClearRelationshipSnapshot(points, scope);
        foreach (var entry in session.RelationshipSnapshotPairs(request, scope))
            points[entry.Key] = session.ReadDirectedRelationshipPoints(entry.Pair).ToStoredValue();

        request.Storage.Store(request.Key, new(table: points));
    }

    private AauRelationshipPoints ReadDirectedRelationshipPoints(CampusDirectedPair pair)
    {
        var social = _game.Social;

        return new(social.ModuleRelationshipPoints(pair.Owner, pair.Target, (int)AauRelationshipAxis.Love), social.ModuleRelationshipPoints(pair.Owner, pair.Target, (int)AauRelationshipAxis.Like),
            social.ModuleRelationshipPoints(pair.Owner, pair.Target, (int)AauRelationshipAxis.Dislike), social.ModuleRelationshipPoints(pair.Owner, pair.Target, (int)AauRelationshipAxis.Hate));
    }

    private static void LoadRelationshipSnapshot(Invocation invocation, string[] arguments, RelationshipSnapshotScope scope)
    {
        var session = invocation.Session;
        if (session.RelationshipSnapshotArguments(arguments, scope) is not { } request)
            return;
        var stored = request.Storage.Storage.GetValueOrDefault(request.Key);
        if (stored.Type != AauValueKind.Invalid || stored.List is not null)
            return;
        if (stored.Table is { Count: > 0 } table && !table.Values.Any(static entry => AauRelationshipPoints.FromStoredValue(entry).HasValue))
            return;

        var points = stored.Table is { } previous ? new Dictionary<string, AauStoredValue>(previous, StringComparer.Ordinal) : null;

        foreach (var entry in session.RelationshipSnapshotPairs(request, scope))
        {
            AauRelationshipPoints saved = default;
            if (points is not null)
            {
                if (!points.TryGetValue(entry.Key, out var snapshot) || AauRelationshipPoints.FromStoredValue(snapshot) is not { } original)
                    continue;

                saved = original;
                points[entry.Key] = new AauRelationshipPoints().ToStoredValue();
            }

            float spare = Math.Max(0, RelationshipCapacity - (float)saved.Love - saved.Like - saved.Dislike - saved.Hate);
            ReplaceRelationshipPoints(invocation, entry.Pair, [saved.Love, saved.Like, saved.Dislike, saved.Hate], spare);
        }

        if (points is not null)
        {
            ClearRelationshipSnapshot(points, scope);
            request.Storage.Store(request.Key, new(table: points));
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

    private static void FlushOutgoingRelationshipSnapshot(Invocation invocation, string[] arguments)
    {
        var session = invocation.Session;
        if (SupplementalInteger(arguments, 1) is not int storageSeat || !session._members.TryGetValue(storageSeat, out var storage) ||
            SupplementalInteger(arguments, 2) is not int target || session.SnapshotTargetKey(target) is not { } key ||
            storage.Storage.GetValueOrDefault(arguments[0]).Table is not { } previous || !previous.ContainsKey(OutgoingSnapshotPrefix + key))
            return;

        var points = new Dictionary<string, AauStoredValue>(previous, StringComparer.Ordinal) { [OutgoingSnapshotPrefix + key] = new AauRelationshipPoints().ToStoredValue() };
        storage.Store(arguments[0], new(table: points));
    }

    private static void SetLover(Invocation invocation, AauValue[] operands)
    {
        var social = invocation.Session._game.Social;
        if (social.ActorAt(operands[0].Integer) is { } owner && social.ActorAt(operands[1].Integer) is { } partner)
            owner.SetModuleLoverFlag(partner.Seat, operands[2].Boolean);
    }

    private static AauValue IsLover(Invocation invocation, AauValue[] operands)
    {
        var social = invocation.Session._game.Social;
        int target = operands[1].Integer;
        return new(social.ActorAt(target) is not null && social.HasLover(operands[0].Integer, target));
    }

    private static AauValue HasLover(Invocation invocation, AauValue[] operands)
    {
        var social = invocation.Session._game.Social;
        var owner = social.ActorAt(operands[0].Integer);
        if (owner is null)
            return new(false);

        foreach (int seat in invocation.Session._members.Keys)
            if (owner.HasLover(seat))
                return new(true);

        return new(false);
    }

    private static void ArrangeDate(Invocation invocation, AauValue[] operands)
    {
        var social = invocation.Session._game.Social;
        if (social.ActorAt(operands[0].Integer) is { } asker && social.ActorAt(operands[1].Integer) is { } responder && asker != responder)
            CampusSocialState.RecordDate(asker, responder);
    }

    private static AauValue HasDateWith(Invocation invocation, AauValue[] operands)
    {
        var social = invocation.Session._game.Social;
        var first = social.ActorAt(operands[0].Integer);
        var second = social.ActorAt(operands[1].Integer);

        return new(first is not null && second is not null && first != second && first.Status.DatePartners.Contains(second.Seat));
    }

    private static void PromiseReward(Invocation invocation, AauValue[] operands)
    {
        var game = invocation.Session._game;
        if (game.Social.ActorAt(operands[0].Integer) is not { } promisor ||
            game.Social.ActorAt(operands[1].Integer) is not { } receiver || promisor == receiver)
            return;

        var period = (CampusPeriod)game.ModuleCurrentPeriod;
        promisor.Status.RecordEncounterAgreement(receiver.Seat, true, game.ModuleCycleDay, period);
        receiver.Status.RecordEncounterAgreement(promisor.Seat, false, game.ModuleCycleDay, period);
    }

    private static AauValue HasPromisedReward(Invocation invocation, AauValue[] operands)
    {
        var social = invocation.Session._game.Social;
        var first = social.ActorAt(operands[0].Integer);
        var second = social.ActorAt(operands[1].Integer);

        return new(first is not null && second is not null && first != second && first.Status.HasUnprocessedOutgoingEncounterAgreement(second.Seat));
    }

    private enum AauRelationshipAxis
    {
        Love = 0,
        Like = 1,
        Dislike = 2,
        Hate = 3
    }
}
