using AAReborn.Gameplay.Campus;
using AAReborn.Settings;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal sealed record PlanningPreferences(bool AutoPlayer, int? PregnancyChance);

    private readonly PlanningPreferences? _planningPreferences;
    private HashSet<CampusSocialEvent>? _agedPlanningEvents;

    internal CampusSocialState CapturePlanningState(CampusSchoolDay? schoolDay)
    {
        return new CampusSocialState(this, schoolDay);
    }

    private CampusSocialState(CampusSocialState source, CampusSchoolDay? schoolDay)
    {
        _read = static (_, _) => throw new InvalidOperationException("NPC scoring requested an uncaptured resource.");
        _planningPreferences = new(GameSession.EffectiveAutoPlayer, ConfiguredPregnancyChance());
        _playerSeat = source._playerSeat;
        _clubs = [.. source._clubs];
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
            _actors.Add(seat, new Actor(actor, _planningPreferences));
        }

        _relationships.EnsureCapacity(source._relationships.Count);
        foreach (var (pair, relation) in source._relationships)
            _relationships.Add(pair, relation.CaptureForPlanning());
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

        internal Actor(Actor source, PlanningPreferences preferences)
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

            // The next module edit must acquire a new card before changing any bytes used by this worker.
            Card = source.Card;
            source._ownedCard = null;
            Mood = new CampusSocialMood(source.Mood);
            Status = source.Status.CaptureForPlanning();
            _sharesPlanningStatus = true;
            _lovers = new(source._lovers);
            _clearedContacts = [.. source._clearedContacts];

            // Loaded opinions are read-only. All gameplay and module edits go through EditOpinion.
            _opinions = source._opinions;
            foreach (var (seat, opinion) in source._changedOpinions)
                _changedOpinions.Add(seat, opinion.Copy());

            _ordinarySavedRelationshipSlots.EnsureCapacity(source._ordinarySavedRelationshipSlots.Count);
            foreach (var (seat, relation) in source._ordinarySavedRelationshipSlots)
                _ordinarySavedRelationshipSlots.Add(seat, relation.CaptureForPlanning());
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
}
