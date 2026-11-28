using System.Collections.ObjectModel;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Gameplay.Class;
using Actor = AAReborn.Gameplay.Class.Social.CampusSocialState.Actor;

namespace AAReborn.Gameplay.Modules;

internal sealed partial class AauModuleSession
{
    private static readonly EncounterCounterKind[] SnapshotCounterKinds =
    [
        EncounterCounterKind.PairEncounters,
        EncounterCounterKind.VaginalContacts,
        EncounterCounterKind.AnalContacts,
        EncounterCounterKind.ProtectionUses,
        EncounterCounterKind.CombinedClimaxes,
        EncounterCounterKind.SharedClimaxes,
        EncounterCounterKind.WeightedFinishes,
        EncounterCounterKind.InternalFinishes,
        EncounterCounterKind.AnalFinishes,
        EncounterCounterKind.OralFinishes,
        EncounterCounterKind.RiskyInternalFinishes,
        EncounterCounterKind.VaginalRefusals
    ];

    private sealed record EncounterSnapshotRequest(ModuleMember Storage, string Key, int SubjectSeat);
    private sealed record EncounterSnapshotTarget(Actor Actor, string Key);

    private static void AddEncounterSnapshotCalls(Operations operations)
    {
        operations.Procedures.Add("storeAllHStats", StoreEncounterSnapshot);
        operations.Procedures.Add("loadAllHStats", LoadEncounterSnapshot);
    }

    private EncounterSnapshotRequest? EncounterSnapshotArguments(string[] arguments)
    {
        if (SupplementalInteger(arguments, 1) is not int storageSeat || !_members.TryGetValue(storageSeat, out var storage))
            return null;

        int subjectSeat = SupplementalInteger(arguments, 2) ?? storageSeat;

        return (uint)subjectSeat < GameSession.SeatCount ? new(storage, arguments[0], subjectSeat) : null;
    }

    private IEnumerable<EncounterSnapshotTarget> EncounterSnapshotTargets(int subjectSeat)
    {
        for (int seat = 0; seat < GameSession.SeatCount; seat++)
            if (seat != subjectSeat && _game.Social.ActorAt(seat) is { } actor && SnapshotTargetKey(seat) is { } key)
                yield return new(actor, key);
    }

    private static void StoreEncounterSnapshot(Invocation invocation, string[] arguments)
    {
        var session = invocation.Session;
        if (session.EncounterSnapshotArguments(arguments) is not { } request)
            return;

        var snapshot = new Dictionary<string, AauStoredValue>(StringComparer.Ordinal);
        var subject = session._game.Social.ActorAt(request.SubjectSeat);
        foreach (var target in session.EncounterSnapshotTargets(request.SubjectSeat))
        {
            snapshot.Add(target.Key, subject is null ? default : new(table: new Dictionary<string, AauStoredValue>(StringComparer.Ordinal)
            {
                ["incoming"] = CaptureEncounterStats(target.Actor, subject.Seat),
                ["outgoing"] = CaptureEncounterStats(subject, target.Actor.Seat)
            }));
        }

        request.Storage.Store(request.Key, new(table: snapshot));
    }

    private static void LoadEncounterSnapshot(Invocation invocation, string[] arguments)
    {
        var session = invocation.Session;
        if (session.EncounterSnapshotArguments(arguments) is not { } request)
            return;

        var snapshot = request.Storage.Storage.GetValueOrDefault(request.Key);
        // DEVIATION: original logs an indexing error for consumed or mismatched snapshots; now returns at the same point. Reason: the managed callback has no Lua dispatcher.
        if (snapshot.Type != AauValueKind.Invalid || snapshot.List is not null || snapshot.Table is { Count: 0 })
            return;

        if (session._game.Social.ActorAt(request.SubjectSeat) is { } subject)
        {
            foreach (var target in session.EncounterSnapshotTargets(request.SubjectSeat))
            {
                AauStoredValue pair = default;
                // The original aborts on a missing roster key and leaves the snapshot available.
                if (snapshot.Table is { } pairs && (!pairs.TryGetValue(target.Key, out pair) || !IsEncounterPair(pair)))
                    return;

                RestoreEncounterStats(subject, target.Actor.Seat, pair.Field("outgoing"));
                RestoreEncounterStats(target.Actor, subject.Seat, pair.Field("incoming"));
            }
        }

        // The companion replaces a consumed snapshot with a table lacking both directions.
        request.Storage.Store(request.Key, new(table: ReadOnlyDictionary<string, AauStoredValue>.Empty));
    }

    private static bool IsEncounterPair(AauStoredValue pair)
    {
        return pair.Table is null ? pair.Type == AauValueKind.Invalid && pair.List is null :
            IsEncounterStats(pair.Field("incoming").List) && IsEncounterStats(pair.Field("outgoing").List);
    }

    private static bool IsEncounterStats(IReadOnlyList<AauStoredValue>? stats)
    {
        return stats is not null && stats.Count == SnapshotCounterKinds.Length + 1 && stats.All(static stat => stat.Type == AauValueKind.Integer);
    }

    private static AauStoredValue CaptureEncounterStats(Actor actor, int targetSeat)
    {
        var stats = new AauStoredValue[SnapshotCounterKinds.Length + 1];
        stats[0] = new AauValue(actor.CompatibilityWith(targetSeat));
        for (int index = 0; index < SnapshotCounterKinds.Length; index++)
            stats[index + 1] = new AauValue(actor.Status.EncounterCounter(SnapshotCounterKinds[index], targetSeat));

        return new(list: stats);
    }

    private static void RestoreEncounterStats(Actor actor, int targetSeat, AauStoredValue stored)
    {
        var stats = stored.List;
        for (int index = 0; index < SnapshotCounterKinds.Length; index++)
            actor.Status.SetEncounterCounter(SnapshotCounterKinds[index], stats?[index + 1].Integer ?? 0, targetSeat);

        actor.SetCompatibility(targetSeat, stats?[0].Integer ?? 0);
    }
}
