using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int SpecialDoorEncounterAction = 102;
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
        int currentRoom,
        int occupants,
        Func<int>? draw = null)
    {
        var request = new CampusConversationRequest(CampusAction.SpecialDoorEncounter, initiator, follower, null);
        var context = new CampusConversationContext(details, period, currentRoom, occupants);

        return ResolveSpecialDoor(request, context, draw ?? CampusRandom.Draw, beforeNpcTally: null);
    }

    internal CampusSocialOutcome? ResolveSpecialDoor(
        CampusConversationRequest request,
        CampusConversationContext context,
        Func<int> draw,
        Action<CampusSocialOutcome>? beforeNpcTally)
    {
        int initiator = request.InitiatorSeat;
        int follower = request.RecipientSeat;
        var details = context.Class;
        var period = context.Period;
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
                    responseRow => responseRow[0]).ToArray();
        }
        if (_specialDoorResponses is null)
        {
            return null;
        }

        bool autoPlayer = GameSession.EffectiveAutoPlayer;
        if (beforeNpcTally is not null)
            RecordPublicPairContact(asker, recipient);

        var prior = recipient.Status.ActionHistory(initiator, SpecialDoorEncounterAction, sent: false);
        bool busyPeriod = details.Weekday != DayOfWeek.Sunday &&
            period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs &&
            !(details.Weekday == DayOfWeek.Saturday && details.CycleDay % SpecialDoorSaturdayCadence == 0 && period == CampusPeriod.BeforeClass);
        var responseState = new CampusSpecialDoorRules.DoorResponseContext
        {
            Love = relation.Levels[0],
            Like = relation.Levels[1],
            DislikeLevel = relation.Levels[2],
            Hate = relation.Levels[3],
            LoveCount = relation.Counts[0],
            AmbienceCategory = Ambience?.Category ?? CampusSpecialDoorRules.DefaultAmbienceCategory,
            RecipientMoodAxis = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : recipient.Mood.Mode,
            Refusals = (int)Math.Min(int.MaxValue, prior.Refusals),
            Attempts = (int)Math.Min(int.MaxValue, prior.Total),
            ManualPlayer = asker.IsPlayer && !autoPlayer,
            Grievance = recipient.Opinion(initiator, 6),
            InitiatorSociability = asker.Sociability,
            Virtue = recipient.Virtue,
            AcceptedConflictFromInitiator = recipient.Events(66).Any(
                conflictResponseEvent => conflictResponseEvent.Payload > 0 && conflictResponseEvent.Matches(initiator, follower)),
            DominantDislike = relation.Dominates(2),
            DominantHate = relation.Dominates(3),
            Lover = recipient.HasLover(initiator),
            ExperiencedPair = recipient.Status.PairEncounterCount(initiator) != 0,
            DaysLovers = recipient.DaysLovers(initiator),
            //58CEE1 copies recipient16A24, including saved self/absent slots.
            HighestLove = IsHighestLove(follower, initiator),
            KissedInitiator = recipient.Events(4).Any(
                kissEvent =>
                {
                    byte initiatorSeatByte = (byte)initiator;

                    return kissEvent.Seats.Contains(initiatorSeatByte);
                }),
            InitiatorTouchedRecipient = asker.Events(5).Any(
                touchEvent =>
                {
                    byte followerSeatByte = (byte)follower;

                    return touchEvent.Seats.Contains(followerSeatByte);
                }),
            InitiatorHasRecentFirstContactRefusalForRecipient = asker.Events(49).Any(
                firstContactRefusal => firstContactRefusal.Class < 3 && firstContactRefusal.Seats.Length >= 2 && firstContactRefusal.Seats[1] == follower),
            OutgoingAgreementEarnedFlag = recipient.Status.EncounterAgreement(1, initiator),
            IncomingAgreementEarnedFlag = recipient.Status.EncounterAgreement(0, initiator),
            RecipientTeacher = follower == GameSession.TeacherSeat,
            InitiatorTeacher = initiator == GameSession.TeacherSeat,
            InitiatorManualPlayer = asker.IsPlayer && !autoPlayer,
            Occupants = context.Occupants,
            CurrentRoomId = context.Room,
            Compatibility = recipient.CompatibilityWith(initiator),
            FemaleWithCycleRiskCodeTwo = recipient.Gender != 0 && recipient.CycleRisk(details.CycleDay) == 2,
            BusyPeriod = busyPeriod,
            Morning = period == CampusPeriod.BeforeClass,
            RecipientJealousTrait = recipient.HasTrait(11),
            RecipientViolentTrait = recipient.HasTrait(18),
            RecipientHasOtherLover = HasOtherLover(follower, initiator),
            InitiatorHasOtherLover = HasOtherLover(initiator, follower),
            SingleMinded = recipient.HasTrait(25),
            Orientation = recipient.Orientation,
            SameGender = asker.Gender == recipient.Gender,
        };
        int score = CampusSpecialDoorRules.Score(_specialDoorResponses, responseState);
        if (score != 0 && asker.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
        {
            score = ForcedPlayerResponseChance;
        }

        var response = CampusSpecialDoorRules.Accept(score, draw) ? CampusResponse.Accepted : CampusResponse.Refused;
        if (beforeNpcTally is not null && response == CampusResponse.Accepted && score < GuaranteedResponseChance &&
            recipient.HasTrait(PardonTraitIndex) && rules.Ignores(SpecialDoorEncounterAction, draw()))
            response = CampusResponse.Pardon;

        var moduleReply = Modules is { WatchesNpcReply: true } modules
            ? modules.BeforeNpcReply(follower, new(initiator, SpecialDoorEncounterAction, (int)response, score), draw)
            : null;
        if (moduleReply is not null)
        {
            if (!ModuleReplyParticipantsCurrent(asker, recipient))
                return null;

            response = (CampusResponse)moduleReply.Response;
            score = moduleReply.Chance;
        }

        // 588A80 passes its response to both relationship/mood owners. The action102
        // cases in 543A10/53C7A0 select 131/136 on refusal and -1 on acceptance.
        // Their common earlier repeated-refusal gate still takes priority.
        bool repeatedRefusal = prior.Total >= SpecialDoorRepeatedAttempts;
        int relationshipRow = response switch
        {
            CampusResponse.Pardon => PardonRelationshipRow,
            CampusResponse.Refused when repeatedRefusal => RepeatedRelationshipRow,
            CampusResponse.Refused => SpecialDoorRelationshipRow,
            _ => -1
        };
        int moodRow = response switch
        {
            CampusResponse.Pardon => PardonMoodRow,
            CampusResponse.Refused when repeatedRefusal => RepeatedMoodRow,
            CampusResponse.Refused => SpecialDoorMoodRow,
            _ => -1
        };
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
            if (moodRow == RepeatedMoodRow)
                recipient.Status.RecordEvent(RepeatedRefusalHistoryType, 0, initiator);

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

        if (moduleReply is not null)
        {
            CompleteModuleNpcReply(follower, moduleReply, draw);
            if (!ModuleReplyParticipantsCurrent(asker, recipient))
                return null;
        }

        // This decision does not consume the ordinary 38/48 pending requests.
        var outcome = new CampusSocialOutcome(
            SpecialDoorEncounterAction,
            initiator,
            follower,
            (int)response,
            score,
            relationshipRow);
        if (beforeNpcTally is not null)
        {
            beforeNpcTally(outcome);
            if (response == CampusResponse.Pardon)
                recipient.Status.RecordEvent(PardonHistoryType, 1, initiator);

            asker.Status.RecordAction(follower, SpecialDoorEncounterAction, (int)response, sent: true);
            recipient.Status.RecordAction(initiator, SpecialDoorEncounterAction, (int)response, sent: false);
            var attempt = (initiator, follower, SpecialDoorEncounterAction);
            _recent[attempt] = _recent.GetValueOrDefault(attempt).Add((int)response);
            _daily[attempt] = _daily.GetValueOrDefault(attempt).Add((int)response);
            asker.RefreshContactHistory(follower);
            recipient.RefreshContactHistory(initiator);
            RefreshEncounterOpinions(asker, recipient);
        }

        return outcome;
    }
}
