using System.Collections.ObjectModel;
using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Class;
using Actor = AAReborn.Gameplay.Class.Social.CampusSocialState.Actor;
using ModuleMember = AAReborn.Gameplay.Modules.AauModuleSession.ModuleMember;

namespace AAReborn.Gameplay.Modules.Compatibility;

internal sealed partial class AauModuleCompatibility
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

    private EncounterSnapshotRequest? EncounterSnapshotArguments(string[] arguments)
    {
        if (SupplementalInteger(arguments, 1) is not int storageSeat || !_members.TryGetValue(storageSeat, out ModuleMember? storage))
            return null;

        int subjectSeat = SupplementalInteger(arguments, 2) ?? storageSeat;

        return (uint)subjectSeat < GameSession.SeatCount ? new EncounterSnapshotRequest(storage, arguments[0], subjectSeat) : null;
    }

    private IEnumerable<EncounterSnapshotTarget> EncounterSnapshotTargets(int subjectSeat)
    {
        for (var seat = 0; seat < GameSession.SeatCount; seat++)
        {
            if (seat != subjectSeat && _game.Social.ActorAt(seat) is { } actor && SnapshotTargetKey(seat) is { } key)
                yield return new EncounterSnapshotTarget(actor, key);
        }
    }

    private void StoreEncounterSnapshot(string[] arguments)
    {
        if (EncounterSnapshotArguments(arguments) is not { } request)
            return;

        var snapshot = new Dictionary<string, AauStoredValue>(StringComparer.Ordinal);
        Actor? subject = _game.Social.ActorAt(request.SubjectSeat);

        foreach (EncounterSnapshotTarget target in EncounterSnapshotTargets(request.SubjectSeat))
        {
            snapshot.Add(target.Key, subject is null
                ? default
                : new AauStoredValue(new Dictionary<string, AauStoredValue>(StringComparer.Ordinal)
                {
                    ["incoming"] = CaptureEncounterStats(target.Actor, subject.Seat),
                    ["outgoing"] = CaptureEncounterStats(subject, target.Actor.Seat)
                }));
        }

        request.Storage.Store(request.Key, new AauStoredValue(snapshot));
    }

    private void LoadEncounterSnapshot(string[] arguments)
    {
        if (EncounterSnapshotArguments(arguments) is not { } request)
            return;

        AauStoredValue snapshot = request.Storage.Storage.GetValueOrDefault(request.Key);

        // DEVIATION: original logs an indexing error for consumed or mismatched snapshots; now returns at the same point. Reason: the managed callback has no Lua dispatcher.
        if (snapshot.Type != AauValueKind.Invalid || snapshot.List is not null || snapshot.Table is { Count: 0 })
            return;

        if (_game.Social.ActorAt(request.SubjectSeat) is { } subject)
            foreach (EncounterSnapshotTarget target in EncounterSnapshotTargets(request.SubjectSeat))
            {
                IReadOnlyList<AauStoredValue>? outgoing = null;
                IReadOnlyList<AauStoredValue>? incoming = null;

                // The original aborts on a missing roster key and leaves the snapshot available.
                if (snapshot.Table is { } pairs)
                {
                    if (!pairs.TryGetValue(target.Key, out AauStoredValue pair))
                        return;

                    if (pair.Table is null)
                    {
                        if (pair.Type != AauValueKind.Invalid || pair.List is not null)
                            return;
                    }
                    else
                    {
                        incoming = pair.Field("incoming").List;
                        outgoing = pair.Field("outgoing").List;

                        if (!IsEncounterStats(incoming) || !IsEncounterStats(outgoing))
                            return;
                    }
                }

                RestoreEncounterStats(subject, target.Actor.Seat, outgoing);
                RestoreEncounterStats(target.Actor, subject.Seat, incoming);
            }

        // The companion replaces a consumed snapshot with a table lacking both directions.
        request.Storage.Store(request.Key, new AauStoredValue(ReadOnlyDictionary<string, AauStoredValue>.Empty));
    }

    private static bool IsEncounterStats(IReadOnlyList<AauStoredValue>? stats)
    {
        return stats is not null && stats.Count == SnapshotCounterKinds.Length + 1 && stats.All(static stat => stat.Type == AauValueKind.Integer);
    }

    private static AauStoredValue CaptureEncounterStats(Actor actor, int targetSeat)
    {
        var stats = new AauStoredValue[SnapshotCounterKinds.Length + 1];
        stats[0] = new AauValue(actor.CompatibilityWith(targetSeat));

        for (var index = 0; index < SnapshotCounterKinds.Length; index++)
            stats[index + 1] = new AauValue(actor.Status.EncounterCounter(SnapshotCounterKinds[index], targetSeat));

        return new AauStoredValue(stats);
    }

    private static void RestoreEncounterStats(Actor actor, int targetSeat, IReadOnlyList<AauStoredValue>? stats)
    {
        for (var index = 0; index < SnapshotCounterKinds.Length; index++)
            actor.Status.SetEncounterCounter(SnapshotCounterKinds[index], stats?[index + 1].Integer ?? 0, targetSeat);

        actor.SetCompatibility(targetSeat, stats?[0].Integer ?? 0);
    }

    private sealed record EncounterSnapshotRequest(ModuleMember Storage, string Key, int SubjectSeat);
    private sealed record EncounterSnapshotTarget(Actor Actor, string Key);
}