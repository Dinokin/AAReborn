using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Events;

namespace AAReborn.Gameplay.Class.Social;

internal sealed record CampusSocialCheckpoint(IReadOnlyDictionary<int, CampusSocialActorCheckpoint> Actors, CampusActionProgressCheckpoint[] Recent, CampusActionProgressCheckpoint[] Daily)
{
    internal CampusCompletionCheckpoint[] GroupCompletions { get; init; } = [];
    internal CampusCompletionCheckpoint[] PeriodCompletions { get; init; } = [];
    internal CampusHomeroomNotices HomeroomNotices { get; init; } = new();
    internal int? HighestPopularityTier { get; init; }
    internal int[] MostPopularSeats { get; init; } = [];
    internal CampusChangedRelationship[] ChangedRelationships { get; init; } = [];

    internal bool MatchesHistory(ClassProgress progress)
    {
        foreach ((int seat, CampusSocialActorCheckpoint actor) in Actors)
        {
            if (actor.HistoryRuntime.Length == 0)
                continue;

            if (!progress.RosterSeats.TryGetValue(seat, out Guid identity) || !progress.Members.TryGetValue(identity, out MemberProgress? member))
                return false;

            foreach (CampusHistoryRuntimeCheckpoint history in actor.HistoryRuntime)
            {
                if (!member.Memory.History.TryGetValue(history.Kind, out HistoryProgress[]? entries) || (uint)history.Index >= entries.Length)
                    return false;
            }
        }

        return true;
    }
}

internal sealed record CampusSocialActorCheckpoint(int Stamina, CampusAiState? StatusOverride, byte InteractionLock, IdleGreetingPhase? RequestedIdlePose)
{
    internal CampusMoodSourceCheckpoint[] MoodSources { get; init; } = [];
    internal CampusHistoryRuntimeCheckpoint[] HistoryRuntime { get; init; } = [];
    internal CampusPlanningActorBaseline? Baseline { get; init; }
}

internal sealed record CampusActionProgressCheckpoint(int Initiator, int Recipient, int Action, CampusActionRecord Counts);
internal sealed record CampusCompletionCheckpoint(int Seat, int Action);
internal sealed record CampusMoodSourceCheckpoint(int Axis, int Seat);
internal readonly record struct CampusHistoryRuntimeCheckpoint(byte Kind, int Index, int RuntimeValue);
internal readonly record struct CampusChangedRelationship(int Owner, int Other);

internal sealed partial class CampusSocialState
{
    internal CampusSocialCheckpoint CaptureCheckpoint(bool includeBaselines = true, int planningSeat = -1, CampusSocialStatus? initialStatus = null)
    {
        var actors = new Dictionary<int, CampusSocialActorCheckpoint>(_actors.Count);

        foreach ((int seat, Actor actor) in _actors)
            actors.Add(seat, actor.CaptureCheckpoint(includeBaselines, seat == planningSeat ? initialStatus : null));

        var changedRelationships = new List<CampusChangedRelationship>();

        foreach (((int OwnerSeat, int OtherSeat) pair, CampusSocialRelation relationship) in _relationships)
        {
            if (relationship.Changed)
                changedRelationships.Add(new CampusChangedRelationship(pair.OwnerSeat, pair.OtherSeat));
        }

        return new CampusSocialCheckpoint(actors, CaptureActions(_recent), CaptureActions(_daily))
        {
            GroupCompletions = _groupCompletions.Select(completion => new CampusCompletionCheckpoint(completion.Seat, completion.ActionId)).ToArray(),
            PeriodCompletions = _periodEventCompletions.Select(completion => new CampusCompletionCheckpoint(completion.Seat, completion.Event)).ToArray(),
            HomeroomNotices = PendingHomeroomNotices,
            HighestPopularityTier = _highestPopularityTier == UnknownPopularityTier ? null : _highestPopularityTier,
            MostPopularSeats = _mostPopularSeats.ToArray(),
            ChangedRelationships = changedRelationships.ToArray()
        };
    }

    internal void RestoreCheckpoint(CampusSocialCheckpoint checkpoint)
    {
        if (!_actors.Keys.SequenceEqual(checkpoint.Actors.Keys))
        {
            var actors = new Dictionary<int, Actor>(_actors);
            _actors.Clear();

            foreach (int seat in checkpoint.Actors.Keys)
                _actors.Add(seat, actors[seat]);
        }

        foreach ((int seat, CampusSocialActorCheckpoint saved) in checkpoint.Actors)
        {
            if (_actors.TryGetValue(seat, out Actor? actor))
                actor.RestoreCheckpoint(saved);
        }

        foreach (Actor actor in _actors.Values)
            actor.InvalidateActivityOpinionTargets();

        InvalidateRelationships();
        _highestPopularityTier = checkpoint.HighestPopularityTier ?? UnknownPopularityTier;
        _mostPopularSeats.Clear();
        _mostPopularSeats.UnionWith(checkpoint.MostPopularSeats);
        var changedRelationships = checkpoint.ChangedRelationships.ToHashSet();

        foreach (((int OwnerSeat, int OtherSeat) pair, CampusSocialRelation relationship) in _relationships)
            relationship.RestoreChanged(changedRelationships.Contains(new CampusChangedRelationship(pair.OwnerSeat, pair.OtherSeat)));

        RestoreActions(_recent, checkpoint.Recent);
        RestoreActions(_daily, checkpoint.Daily);
        _groupCompletions.Clear();
        _groupCompletions.UnionWith(checkpoint.GroupCompletions.Select(completion => (completion.Seat, completion.Action)));
        _periodEventCompletions.Clear();
        _periodEventCompletions.UnionWith(checkpoint.PeriodCompletions.Select(completion => (completion.Seat, completion.Action)));
        PendingHomeroomNotices = checkpoint.HomeroomNotices;
    }

    private static CampusActionProgressCheckpoint[] CaptureActions(Dictionary<(int Initiator, int Recipient, int Action), CampusActionRecord> counts)
    {
        return counts.Select(pair => new CampusActionProgressCheckpoint(pair.Key.Initiator, pair.Key.Recipient, pair.Key.Action, pair.Value)).ToArray();
    }

    private static void RestoreActions(Dictionary<(int Initiator, int Recipient, int Action), CampusActionRecord> counts, CampusActionProgressCheckpoint[] saved)
    {
        counts.Clear();

        foreach (CampusActionProgressCheckpoint action in saved)
            counts[(action.Initiator, action.Recipient, action.Action)] = action.Counts;
    }

    internal sealed partial class Actor
    {
        internal CampusSocialActorCheckpoint CaptureCheckpoint(bool includeBaseline, CampusSocialStatus? initialStatus)
        {
            return new CampusSocialActorCheckpoint(Stamina, NpcStatusOverride, NpcInteractionLock, RequestedIdlePose)
            {
                MoodSources = _moodSources.Select(source => new CampusMoodSourceCheckpoint(source.MoodAxis, source.SourceSeat)).ToArray(),
                HistoryRuntime = (initialStatus ?? Status).CaptureHistoryRuntime(),
                Baseline = includeBaseline ? CapturePlanningBaseline() : null
            };
        }

        internal void RestoreCheckpoint(CampusSocialActorCheckpoint checkpoint)
        {
            Stamina = checkpoint.Stamina;
            NpcStatusOverride = checkpoint.StatusOverride;
            NpcInteractionLock = checkpoint.InteractionLock;
            RequestedIdlePose = checkpoint.RequestedIdlePose;
            _moodSources.Clear();
            _moodSources.UnionWith(checkpoint.MoodSources.Select(source => (source.Axis, source.Seat)));
            Status.RestoreHistoryRuntime(checkpoint.HistoryRuntime);

            if (checkpoint.Baseline is { } baseline)
                RestoreOpinionBaseline(baseline);
        }

        private void RestoreOpinionBaseline(CampusPlanningActorBaseline baseline)
        {
            var changedOpinions = new Dictionary<int, OpinionProgress>(baseline.ChangedOpinions.Length);

            foreach (int seat in baseline.ChangedOpinions)
                changedOpinions.TryAdd(seat, OpinionEntry(seat) ?? OpinionProgress.Initial());

            Dictionary<int, OpinionProgress>? savedOpinions = null;

            if (baseline.HasSavedSocialState)
            {
                savedOpinions = new Dictionary<int, OpinionProgress>(baseline.LoadedOpinionSeats.Length);

                foreach (int seat in baseline.LoadedOpinionSeats)
                    savedOpinions.TryAdd(seat, _opinions?.GetValueOrDefault(seat) ?? OpinionProgress.Initial());
            }

            _opinions = savedOpinions;
            _changedOpinions.Clear();

            foreach ((int seat, OpinionProgress opinion) in changedOpinions)
                _changedOpinions.Add(seat, opinion);

            _clearedContacts.Clear();
            _clearedContacts.UnionWith(baseline.ClearedContacts);
            _ordinarySavedRelationshipSlots.Clear();

            foreach ((int seat, RelationProgress relationship) in baseline.SavedRelationships)
                _ordinarySavedRelationshipSlots.Add(seat, new CampusSocialRelation(relationship));
        }
    }
}

internal sealed partial class CampusSocialStatus
{
    internal CampusHistoryRuntimeCheckpoint[] CaptureHistoryRuntime()
    {
        List<CampusHistoryRuntimeCheckpoint> runtime = [];

        foreach ((int kind, List<CampusSocialEvent> entries) in _events)
        {
            for (var index = 0; index < entries.Count; index++)
            {
                int runtimeValue = entries[index].RuntimeValue;

                if (runtimeValue != 0)
                    runtime.Add(new CampusHistoryRuntimeCheckpoint((byte)kind, index, runtimeValue));
            }
        }

        return runtime.ToArray();
    }

    internal void RestoreHistoryRuntime(CampusHistoryRuntimeCheckpoint[] checkpoint)
    {
        foreach (CampusHistoryRuntimeCheckpoint history in checkpoint)
        {
            if (!_events.TryGetValue(history.Kind, out List<CampusSocialEvent>? entries) || (uint)history.Index >= entries.Count)
                throw new InvalidDataException("A campus history value references a missing event.");

            entries[history.Index] = entries[history.Index] with
            {
                RuntimeValue = history.RuntimeValue
            };
        }

        _planningCopy = null;
    }
}