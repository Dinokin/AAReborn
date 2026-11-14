internal sealed partial class CampusSocialState
{
    private const int SpecialDoorSavedAction = 102;
    private const int SpecialDoorTableRows = 76;
    private const int SpecialDoorRepeatedAttempts = 3;
    private const int SpecialDoorRelationshipRow = 131;
    private const int SpecialDoorMoodRow = 136;
    private const int SpecialDoorSaturdayCadence = 14;
    private float[]? _specialDoorResponses;
    private bool _loadedSpecialDoorResponses;

    internal CampusSocialOutcome? ResolveSpecialDoor(
        int initiator,
        int follower,
        ClassData details,
        CampusPeriod period,
        int room,
        int occupants,
        Func<int>? draw = null)
    {
        var incomingKey = (follower, initiator);
        var outgoingKey = (initiator, follower);
        if (initiator == follower || !_actors.TryGetValue(initiator, out var asker) ||
            !_actors.TryGetValue(follower, out var recipient) || !recipient.HasOpinion(initiator) ||
            !_relationships.TryGetValue(incomingKey, out var relation) ||
            !_relationships.TryGetValue(outgoingKey, out var towardRecipient) || GetRules() is not { } rules)
        {
            return null;
        }

        if (!_loadedSpecialDoorResponses)
        {
            _loadedSpecialDoorResponses = true;
            _specialDoorResponses = ReadActivityTable(
                "jg2_01_00_10.lst",
                SpecialDoorTableRows,
                1,
                skipIndex: true)?
                .Select(
                    row => row[0]).ToArray();
        }
        if (_specialDoorResponses is null)
        {
            return null;
        }

        bool autoPlayer = CampusSocialRules.AdditionalFlag("pc_auto_mode");
        var prior = recipient.Status.Action(initiator, SpecialDoorSavedAction, sent: false);
        bool busyPeriod = details.Weekday != DayOfWeek.Sunday &&
            period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs &&
            !(details.Weekday == DayOfWeek.Saturday && details.CycleDay % SpecialDoorSaturdayCadence == 0 && period == CampusPeriod.BeforeClass);
        var state = new CampusSpecialDoorRules.State
        {
            Love = relation.Levels[0],
            Like = relation.Levels[1],
            Desire = relation.Levels[2],
            Hate = relation.Levels[3],
            LoveCount = relation.Counts[0],
            Mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : recipient.Mood.Mode,
            Refusals = (int)Math.Min(int.MaxValue, prior.Refusals),
            Attempts = (int)Math.Min(int.MaxValue, prior.Total),
            ManualPlayer = asker.IsPlayer && !autoPlayer,
            Grievance = recipient.Opinion(initiator, 6),
            InitiatorSociability = asker.Sociability,
            Virtue = recipient.Virtue,
            WasForcedByInitiator = recipient.Events(66).Any(
                entry => entry.Value > 0 && entry.Matches(initiator, follower)),
            DominantDesire = relation.Dominates(2),
            DominantHate = relation.Dominates(3),
            Lover = recipient.HasLover(initiator),
            ExperiencedPair = recipient.Status.PairEncounterCount(initiator) != 0,
            DaysLovers = recipient.DaysLovers(initiator),
            //58CEE1 copies recipient16A24, including saved self/absent slots.
            HighestLove = IsHighestLove(follower, initiator),
            KissedInitiator = recipient.Events(4).Any(
                entry =>
                {
                    byte seat = (byte)initiator;

                    return entry.Seats.Contains(seat);
                }),
            InitiatorTouchedRecipient = asker.Events(5).Any(
                entry =>
                {
                    byte seat = (byte)follower;

                    return entry.Seats.Contains(seat);
                }),
            InitiatorHasRecentRejection = asker.Events(49).Any(
                entry => entry.Class < 3 && entry.Seats.Length >= 2 && entry.Seats[1] == follower),
            ReceivedAgreement = recipient.Status.EncounterAgreement(1, initiator),
            SentAgreement = recipient.Status.EncounterAgreement(0, initiator),
            RecipientTeacher = follower == ClassSaves.TeacherSeat,
            InitiatorTeacher = initiator == ClassSaves.TeacherSeat,
            InitiatorManualPlayer = asker.IsPlayer && !autoPlayer,
            Occupants = occupants,
            Room = room,
            Compatibility = recipient.CompatibilityWith(initiator),
            Fertile = recipient.Gender != 0 && recipient.CycleRisk(details.CycleDay) == 2,
            BusyPeriod = busyPeriod,
            Morning = period == CampusPeriod.BeforeClass,
            Serious = recipient.HasTrait(11),
            ScheduleTrait18 = recipient.HasTrait(18),
            RecipientHasOtherLover = HasOtherLover(follower, initiator),
            InitiatorHasOtherLover = HasOtherLover(initiator, follower),
            SingleMinded = recipient.HasTrait(25),
            Orientation = recipient.Orientation,
            SameGender = asker.Gender == recipient.Gender,
        };
        int score = CampusSpecialDoorRules.Score(_specialDoorResponses, state);
        if (score != 0 && asker.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
        {
            score = ForcedPlayerResponseChance;
        }

        draw ??= Draw;
        bool accepted = CampusSpecialDoorRules.Accept(
            score,
            draw);
        // 588A80 passes its response to both relationship/mood owners. The action102
        // cases in 543A10/53C7A0 select 131/136 on refusal and -1 on acceptance.
        // Their common earlier repeated-refusal gate still takes priority.
        int relationshipRow = accepted ? -1 : prior.Total >= SpecialDoorRepeatedAttempts ? RepeatedRelationshipRow : SpecialDoorRelationshipRow;
        int moodRow = accepted ? -1 : prior.Total >= SpecialDoorRepeatedAttempts ? RepeatedMoodRow : SpecialDoorMoodRow;
        if (relationshipRow >= 0)
        {
            rules.ApplyRelationship(
                relationshipRow,
                0,
                asker,
                recipient,
                towardRecipient,
                draw);
            rules.ApplyRelationship(
                relationshipRow,
                4,
                recipient,
                asker,
                relation,
                draw);
            rules.ApplyMood(
                moodRow,
                0,
                asker,
                draw,
                recipient);
            rules.ApplyMood(
                moodRow,
                9,
                recipient,
                draw,
                asker);
        }

        // This decision does not consume the ordinary 38/48 pending requests.
        int computedInitiatorSeat = initiator;
        int computedRecipientSeat = follower;
        int computedResponse = accepted ? (int)CampusResponse.Accepted : (int)CampusResponse.Refused;

        return new(
            SpecialDoorSavedAction,
            computedInitiatorSeat,
            computedRecipientSeat,
            computedResponse,
            score,
            relationshipRow);
    }
}
