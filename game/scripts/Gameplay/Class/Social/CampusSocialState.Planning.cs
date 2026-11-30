using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Settings;

namespace AAReborn.Gameplay.Class.Social;

internal sealed record CampusPlanningSocialCheckpoint(ClassData Details, CampusSocialCheckpoint Social, CampusSchoolDayCheckpoint? SchoolDay, CampusSocialState.PlanningPreferences Preferences)
{
    internal required IReadOnlyDictionary<int, CampusAiActivity> Activities { get; init; }
    internal required IReadOnlyDictionary<int, CampusPlanningActorBaseline> ActorBaselines { get; init; }
    internal required CampusPlanningStatusLinks StatusLinks { get; init; }

    internal bool MatchesStatusLinks(int seat, ClassProgress liveProgress, CampusSocialCheckpoint liveSocial)
    {
        if (StatusLinks is { Events.Length: 0, Meetings.Length: 0 })
            return true;

        if (Details.ProgressForSeat(seat) is not { Memory: var frozenMemory } || !Social.Actors.TryGetValue(seat, out var frozenActor) ||
            !liveProgress.RosterSeats.TryGetValue(seat, out var identity) || !liveProgress.Members.TryGetValue(identity, out var liveMember) ||
            !liveSocial.Actors.TryGetValue(seat, out var liveActor))
            return false;

        foreach (var link in StatusLinks.Events)
        {
            if (!frozenMemory.History.TryGetValue(link.Kind, out var frozenEntries) || !liveMember.Memory.History.TryGetValue(link.Kind, out var liveEntries) ||
                (uint)link.FrozenIndex >= frozenEntries.Length || (uint)link.LiveIndex >= liveEntries.Length)
                return false;

            var frozen = frozenEntries[link.FrozenIndex];
            var live = liveEntries[link.LiveIndex];
            if (frozen.Payload != live.Payload || frozen.AgeClass != live.AgeClass || frozen.NativeKind != live.NativeKind || !frozen.Seats.AsSpan().SequenceEqual(live.Seats) ||
                HistoryRuntime(frozenActor, link.Kind, link.FrozenIndex) != HistoryRuntime(liveActor, link.Kind, link.LiveIndex))
                return false;
        }

        return CampusSocialStatus.MatchesPlanningMeetings(StatusLinks.Meetings, frozenMemory, liveMember.Memory);
    }

    private static int HistoryRuntime(CampusSocialActorCheckpoint actor, int kind, int index)
    {
        foreach (var history in actor.HistoryRuntime)
            if (history.Kind == kind && history.Index == index)
                return history.RuntimeValue;

        return 0;
    }
}

internal sealed record CampusPlanningActorBaseline(bool HasSavedSocialState, int[] ClearedContacts, int[] ChangedOpinions, IReadOnlyDictionary<int, RelationProgress> SavedRelationships)
{
    internal int[] LoadedOpinionSeats { get; init; } = [];
}
internal sealed record CampusPlanningStatusLinks(CampusPlanningHistoryLink[] Events, int[] Meetings);
internal readonly record struct CampusPlanningHistoryLink(int Kind, int FrozenIndex, int LiveIndex);

internal sealed partial class CampusSocialState
{
    internal sealed record PlanningPreferences(bool AutoPlayer, int? PregnancyChance);

    private readonly PlanningPreferences? _planningPreferences;
    private HashSet<CampusSocialEvent>? _agedPlanningEvents;

    internal CampusSocialState CapturePlanningState(CampusSchoolDay? schoolDay)
    {
        return new CampusSocialState(this, schoolDay);
    }

    private CampusSocialState(CampusSocialState source, CampusSchoolDay? schoolDay, PlanningPreferences? preferences = null, IReadOnlyDictionary<int, CampusPlanningActorBaseline>? baselines = null)
    {
        _read = static (_, _) => throw new InvalidOperationException("NPC scoring requested an uncaptured resource.");
        _planningPreferences = preferences ?? new(GameSession.EffectiveAutoPlayer, ConfiguredPregnancyChance());
        _playerSeat = source._playerSeat;
        _clubs = [.. source._clubs];
        _initialDay = source._initialDay;
        _newcomerSeats.AddRange(source._newcomerSeats);
        _daily = new(source._daily);
        _recent = new(source._recent);
        _groupCompletions = [.. source._groupCompletions];
        _periodEventCompletions = [.. source._periodEventCompletions];
        SchoolDay = schoolDay;

        var activities = new CampusAiActivity[ClassData.SeatCount];
        Array.Fill(activities, CampusAiActivity.Initial);
        AiActivitySource = seat => (uint)seat < activities.Length ? activities[seat] : CampusAiActivity.Initial;
        _actors.EnsureCapacity(source._actors.Count);
        foreach (var (seat, actor) in source._actors)
        {
            activities[seat] = source.AiActivity(seat);
            _actors.Add(seat, new Actor(actor, _planningPreferences, baselines?.GetValueOrDefault(seat)));
        }

        _relationships.EnsureCapacity(source._relationships.Count);
        foreach (var (pair, relation) in source._relationships)
            _relationships.Add(pair, relation.CaptureForPlanning());
    }

    internal CampusSocialStatus PlanningStatus(int seat)
    {
        return _actors[seat].Status;
    }

    internal CampusPlanningSocialCheckpoint CapturePlanning(ClassData details, int actorSeat, CampusSocialStatus initialStatus, CampusSocialState live)
    {
        var roster = new Dictionary<int, RosterMember>(_actors.Count);
        var activities = new Dictionary<int, CampusAiActivity>(_actors.Count);
        var baselines = new Dictionary<int, CampusPlanningActorBaseline>(_actors.Count);
        foreach (var (seat, member) in details.Roster)
        {
            var actor = _actors[seat];
            var saved = WithUpdatedCard(seat, member with { NativeCard = actor.Card, Personality = actor.Personality });
            roster.Add(seat, saved with { NativeCard = RosterCard.CompactPlanningCard(saved.NativeCard!, saved.Personality) });
            activities.Add(seat, AiActivity(seat));
            baselines.Add(seat, actor.CapturePlanningBaseline());
        }

        var progress = CaptureProgress(details);
        var actorId = details.Roster[actorSeat].CharacterId;
        progress.Members[actorId] = progress.Members[actorId] with { Memory = initialStatus.Snapshot() };
        var frozen = details with { Roster = roster, Progress = progress, NativeState = null };
        var checkpoint = CaptureCheckpoint(includeBaselines: false);
        var savedActors = new Dictionary<int, CampusSocialActorCheckpoint>(checkpoint.Actors);
        savedActors[actorSeat] = savedActors[actorSeat] with { HistoryRuntime = initialStatus.CaptureHistoryRuntime() };

        return new(frozen, checkpoint with { Actors = savedActors }, SchoolDay?.CaptureCheckpoint(), _planningPreferences!)
        {
            Activities = activities,
            ActorBaselines = baselines,
            StatusLinks = initialStatus.CapturePlanningLinks(live._actors.GetValueOrDefault(actorSeat)?.Status)
        };
    }

    internal static CampusSocialState RestorePlanning(CampusPlanningSocialCheckpoint checkpoint, int actorSeat, CampusSocialState? live)
    {
        var baseline = new CampusSocialState();
        baseline.Load(checkpoint.Details);
        baseline.RestoreCheckpoint(checkpoint.Social);
        baseline.AiActivitySource = seat => checkpoint.Activities.GetValueOrDefault(seat, CampusAiActivity.Initial);
        CampusSchoolDay? day = null;
        if (checkpoint.SchoolDay is { } school)
        {
            day = new(checkpoint.Details);
            day.RestoreCheckpoint(school);
        }

        var frozen = new CampusSocialState(baseline, day, checkpoint.Preferences, checkpoint.ActorBaselines);
        if (live is not null && live._actors.TryGetValue(actorSeat, out var actor) && actor.CharacterId == checkpoint.Details.Roster[actorSeat].CharacterId)
            frozen.PlanningStatus(actorSeat).RestorePlanningLinks(checkpoint.StatusLinks, actor.Status);

        return frozen;
    }

    internal void ApplyPlannedSelectionHistory(int actorSeat, CampusSocialState snapshot)
    {
        // A module or a new interaction may have replaced an event while the worker was scoring.
        if (snapshot._agedPlanningEvents is { Count: > 0 } aged && _actors.TryGetValue(actorSeat, out var actor))
            actor.Status.Age(1, eligible: aged);
    }

    internal bool PlannedMeetingIsCurrent(int actorSeat, int recipientSeat, CampusSocialState snapshot)
    {
        return _actors[actorSeat].Status.HasSameOutgoingMeeting(recipientSeat, snapshot._actors[actorSeat].Status);
    }

    private static int? ConfiguredPregnancyChance()
    {
        return CampusSocialRules.AdditionalFlag("pregnancy_chance_enabled") ? GameSettings.Instance!.GetValue("additional", "pregnancy_chance").AsInt32() : null;
    }

    internal sealed partial class Actor
    {
        private readonly PlanningPreferences? _planningPreferences;
        private bool _sharesPlanningStatus;

        internal Actor(Actor source, PlanningPreferences preferences, CampusPlanningActorBaseline? baseline)
        {
            _planningPreferences = preferences;
            Seat = source.Seat;
            CharacterId = source.CharacterId;
            Gender = source.Gender;
            Personality = source.Personality;
            Club = source.Club;
            IsPlayer = source.IsPlayer;
            EncounterName = source.EncounterName;
            Sociability = source.Sociability;
            Virtue = source.Virtue;
            Orientation = source.Orientation;
            Grades = [.. source.Grades];
            AbilityValues = [.. source.AbilityValues];
            _abilityTiers = [.. source._abilityTiers];
            _traits = [.. source._traits];
            _encounterCompatibility = new(source._encounterCompatibility);
            _encounterExperience = source._encounterExperience;
            Trained = source.Trained;
            CardChanged = source.CardChanged;

            // The next module edit must acquire a new card before changing any bytes used by this worker.
            Card = source.Card;
            source._ownedCard = null;
            Mood = new CampusSocialMood(source.Mood);
            Status = source.Status.CaptureForPlanning();
            _sharesPlanningStatus = true;
            _lovers = new(source._lovers);
            _clearedContacts = baseline is null ? [.. source._clearedContacts] : [.. baseline.ClearedContacts];

            // Loaded opinions are read-only. All gameplay and module edits go through EditOpinion.
            _opinions = source._opinions;
            foreach (var (seat, opinion) in source._changedOpinions)
                _changedOpinions.Add(seat, opinion.Copy());

            if (baseline is null)
            {
                _ordinarySavedRelationshipSlots.EnsureCapacity(source._ordinarySavedRelationshipSlots.Count);
                foreach (var (seat, relation) in source._ordinarySavedRelationshipSlots)
                    _ordinarySavedRelationshipSlots.Add(seat, relation.CaptureForPlanning());
            }
            else
            {
                _opinions = baseline.HasSavedSocialState ? [] : null;
                if (_opinions is not null)
                    foreach (int seat in baseline.LoadedOpinionSeats)
                        if (source._opinions!.TryGetValue(seat, out var opinion))
                            _opinions.Add(seat, opinion);

                foreach (int seat in baseline.ChangedOpinions)
                    if (source.OpinionEntry(seat) is { } opinion)
                        _changedOpinions[seat] = opinion.Copy();

                _ordinarySavedRelationshipSlots.EnsureCapacity(baseline.SavedRelationships.Count);
                foreach (var (seat, relation) in baseline.SavedRelationships)
                    _ordinarySavedRelationshipSlots.Add(seat, new CampusSocialRelation(relation));
            }
        }

        internal CampusPlanningActorBaseline CapturePlanningBaseline()
        {
            var relationships = new Dictionary<int, RelationProgress>(_ordinarySavedRelationshipSlots.Count);
            foreach (var (seat, relationship) in _ordinarySavedRelationshipSlots)
                relationships.Add(seat, relationship.Snapshot());

            return new(HasSavedSocialState, _clearedContacts.ToArray(), _changedOpinions.Keys.ToArray(), relationships)
            {
                LoadedOpinionSeats = _opinions?.Keys.ToArray() ?? []
            };
        }

        internal void AgeSelectionHistory(HashSet<CampusSocialEvent>? aged)
        {
            if (_sharesPlanningStatus)
            {
                Status = Status.CopyForPlanning();
                _sharesPlanningStatus = false;
            }

            Status.Age(1, aged: aged);
        }
    }
}

internal sealed partial class CampusSocialStatus
{
    private CampusSocialStatus? _planningCopy;

    internal CampusSocialStatus CaptureForPlanning()
    {
        return _planningCopy ??= CopyForPlanning();
    }

    internal CampusSocialStatus CopyForPlanning()
    {
        var copy = new CampusSocialStatus(null);
        copy._outgoingDates.AddRange(_outgoingDates);
        copy._incomingDates.AddRange(_incomingDates);
        _activityWords.CopyTo(copy._activityWords, 0);
        _fixedCounters.CopyTo(copy._fixedCounters, 0);
        _encounterPartners.CopyTo(copy._encounterPartners, 0);
        foreach (var (key, count) in _encounterCounters)
            copy._encounterCounters.Add(key, count);

        // History records are replaced when changed. Keep their identity for the main-thread age update.
        foreach (var (kind, events) in _events)
            copy._events.Add(kind, [.. events]);

        for (int direction = 0; direction < _actions.Length; direction++)
        {
            copy._agreements[direction].AddRange(_agreements[direction]);
            foreach (var counterpart in _actions[direction])
                copy._actions[direction].Add(counterpart with { Actions = [.. counterpart.Actions] });
        }

        for (int vector = 0; vector < _roomRequests.Length; vector++)
            copy._roomRequests[vector].AddRange(_roomRequests[vector]);

        return copy;
    }

    internal CampusPlanningStatusLinks CapturePlanningLinks(CampusSocialStatus? live)
    {
        if (live is null)
            return new([], []);

        List<CampusPlanningHistoryLink> events = [];
        foreach (var (kind, entries) in _events)
        {
            if (!live._events.TryGetValue(kind, out var current))
                continue;

            for (int frozenIndex = 0; frozenIndex < entries.Count; frozenIndex++)
            {
                var entry = entries[frozenIndex];
                int liveIndex = current.FindIndex(IsSameEvent);
                if (liveIndex >= 0)
                    events.Add(new(kind, frozenIndex, liveIndex));

                bool IsSameEvent(CampusSocialEvent candidate)
                {
                    return ReferenceEquals(candidate, entry);
                }
            }
        }

        List<int> meetings = [];
        for (int seat = 0; seat < ClassData.SeatCount; seat++)
            if (FindActiveOutgoingMeeting(seat) >= 0 && live.HasSameOutgoingMeeting(seat, this))
                meetings.Add(seat);

        return new(events.ToArray(), meetings.ToArray());
    }

    internal void RestorePlanningLinks(CampusPlanningStatusLinks links, CampusSocialStatus live)
    {
        // The original planner only ages or normalizes entries that still share their live identity.
        foreach (var link in links.Events)
        {
            if (!_events.TryGetValue(link.Kind, out var frozen) || !live._events.TryGetValue(link.Kind, out var current) ||
                (uint)link.FrozenIndex >= frozen.Count || (uint)link.LiveIndex >= current.Count)
                throw new InvalidDataException("Invalid pending NPC history reference.");

            var entry = frozen[link.FrozenIndex];
            var liveEntry = current[link.LiveIndex];
            if (entry.Payload != liveEntry.Payload || entry.Class != liveEntry.Class || entry.RuntimeValue != liveEntry.RuntimeValue || !entry.Seats.SequenceEqual(liveEntry.Seats))
                throw new InvalidDataException("A pending NPC history reference changed during load.");

            frozen[link.FrozenIndex] = liveEntry;
        }

        int vector = (int)RoomRequestVector.ActiveSent;
        foreach (int seat in links.Meetings)
        {
            int frozen = FindActiveOutgoingMeeting(seat);
            int current = live.FindActiveOutgoingMeeting(seat);
            if (frozen < 0 || current < 0 || _roomRequests[vector][frozen] != live._roomRequests[vector][current])
                throw new InvalidDataException("Invalid pending NPC meeting reference.");

            _roomRequests[vector][frozen] = live._roomRequests[vector][current];
        }
    }

    internal static bool MatchesPlanningMeetings(int[] seats, MemoryProgress frozen, MemoryProgress live)
    {
        foreach (int seat in seats)
            if (ActiveMeeting(frozen, seat) is not { } request || request != ActiveMeeting(live, seat))
                return false;

        return true;

        static RoomRequestProgress? ActiveMeeting(MemoryProgress memory, int seat)
        {
            foreach (var request in memory.RoomRequests[(int)RoomRequestVector.ActiveSent])
                if (request.CounterpartSeat == seat && request.FulfillmentState == 0)
                    return request;

            return null;
        }
    }
}
