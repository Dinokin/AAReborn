namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int DailyConversationHistory = 1;
    private const int DailyMissedDateHistory = 22;
    private const int DailyNeglectRelationshipRow = 6;
    private const int DailyMissedDateRelationshipRow = 31;
    private const int NeglectedLoverMoodRow = 16;
    private readonly List<int> _newcomerSeats = [];

    internal bool InitialDay { get; private set; } = true;

    internal IReadOnlyList<int> NewcomerSeats => _newcomerSeats;

    private void LoadDayState(ClassData? classData)
    {
        InitialDay = classData?.Progress?.InitialDay ?? true;
        _newcomerSeats.Clear();

        if (classData?.Progress is { } saved)
            _newcomerSeats.AddRange(saved.NewcomerSeats);
    }

    internal void AdvanceDay(DayOfWeek weekday = DayOfWeek.Sunday, Func<int>? draw = null)
    {
        draw ??= CampusRandom.Draw;
        BeginPeriod();
        _daily.Clear();

        foreach (Actor actor in _actors.Values)
        {
            ApplyDayEffects(actor, weekday, draw);

            if (weekday == DayOfWeek.Monday)
            {
                bool exempt = actor.HasTrait(PregnancyAsexualTrait);
                actor.Status.AdvancePregnancy(exempt, draw);
            }

            actor.Status.Age(DayHistoryClass);
            ClearPeriodMoodSourcesForDay(actor);
            actor.AdvanceLoverDays();
            actor.GustOccurred = false;
        }

        InitialDay = false;
    }

    private void ApplyDayEffects(Actor owner, DayOfWeek weekday, Func<int> draw)
    {
        if (GetRules() is not { } rules)
            return;

        LoadGroupTables();

        for (var seat = 0; seat < GameSession.SeatCount; seat++)
        {
            if (seat == owner.Seat)
                continue;

            if (!_actors.TryGetValue(seat, out Actor? other))
            {
                owner.AgeRomanticConcern(seat);

                continue;
            }

            bool spoke = owner.Status.Events(DailyConversationHistory).Any(entry => entry.Seats.Contains((byte)seat));

            if (!spoke && owner.HasLover(seat))
                ApplyPeriodSpecialMood(owner, other, NeglectedLoverMoodRow, draw);

            if (_groupRelationships is null)
            {
                owner.AgeRomanticConcern(seat);

                continue;
            }

            if (!spoke && !InitialDay && !_newcomerSeats.Contains(owner.Seat) && !_newcomerSeats.Contains(seat))
                ApplyGroupRelationship(DailyNeglectRelationshipRow, owner, other, rules, draw);

            // 519D30's ordinary tuple starts with owner; imported tuples retain their saved order.
            bool missedDate = weekday == DayOfWeek.Tuesday && owner.Status.Events(DailyMissedDateHistory).Any(entry => entry.Payload == 0 && entry.Seats.Length != 0 && entry.Seats[0] == seat);

            if (missedDate)
                ApplyGroupRelationship(DailyMissedDateRelationshipRow, owner, other, rules, draw);

            owner.AgeRomanticConcern(seat);
        }
    }

    internal int SelectNewcomer(Func<int> draw)
    {
        if (_newcomerSeats.Count == 0)
            return NoticeNoSeat;

        CampusRandom.Shuffle(_newcomerSeats, draw);

        return _newcomerSeats[0];
    }

    internal void CompleteScheduledPresentation()
    {
        _newcomerSeats.Clear();
    }
}