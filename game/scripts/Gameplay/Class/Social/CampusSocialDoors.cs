using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Conversations;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int SpecialDoorEncounterAction = 102;
    private const int SpecialDoorTableRows = 76;
    private const int SpecialDoorRepeatedAttempts = 3;
    private const int SpecialDoorRelationshipRow = 131;
    private const int SpecialDoorMoodRow = 136;
    private const int SpecialDoorSaturdayCadence = 14;
    private bool _loadedSpecialDoorResponses;
    private float[]? _specialDoorResponses;

    internal CampusSocialOutcome? ResolveSpecialDoor(CampusConversationRequest request, CampusConversationContext context, Func<int> draw, Action<CampusSocialOutcome>? beforeNpcTally)
    {
        int initiator = request.InitiatorSeat;
        int follower = request.RecipientSeat;
        ClassData details = context.Class;
        CampusPeriod period = context.Period;
        (int follower, int initiator) incomingKey = (follower, initiator);
        (int initiator, int follower) outgoingKey = (initiator, follower);

        if (initiator == follower || !_actors.TryGetValue(initiator, out Actor? asker) || !_actors.TryGetValue(follower, out Actor? recipient) || !recipient.HasOpinion(initiator) || !_relationships.TryGetValue(incomingKey, out CampusSocialRelation? relation) || !_relationships.TryGetValue(outgoingKey, out CampusSocialRelation? towardRecipient) || GetRules() is not { } rules)
            return null;

        if (!_loadedSpecialDoorResponses)
        {
            _loadedSpecialDoorResponses = true;
            _specialDoorResponses = ReadActivityTable("jg2_01_00_10.lst", SpecialDoorTableRows, 1, true)?.Select(responseRow => responseRow[0]).ToArray();
        }

        if (_specialDoorResponses is null)
            return null;

        bool autoPlayer = GameSession.EffectiveAutoPlayer;

        if (beforeNpcTally is not null)
            RecordPublicPairContact(asker, recipient);

        CampusActionRecord prior = recipient.Status.ActionHistory(initiator, SpecialDoorEncounterAction, false);
        bool busyPeriod = details.Weekday != DayOfWeek.Sunday && period is CampusPeriod.BeforeClass or CampusPeriod.Lunch or CampusPeriod.BeforeClubs && !(details.Weekday == DayOfWeek.Saturday && details.CycleDay % SpecialDoorSaturdayCadence == 0 && period == CampusPeriod.BeforeClass);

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
            AcceptedConflictFromInitiator = recipient.Status.Events(66).Any(conflictResponseEvent => conflictResponseEvent.Payload > 0 && conflictResponseEvent.Matches(initiator, follower)),
            DominantDislike = relation.Dominates(2),
            DominantHate = relation.Dominates(3),
            Lover = recipient.HasLover(initiator),
            ExperiencedPair = recipient.Status.PairEncounterCount(initiator) != 0,
            DaysLovers = recipient.DaysLovers(initiator),
            //58CEE1 copies recipient16A24, including saved self/absent slots.
            HighestLove = IsHighestLove(follower, initiator),
            KissedInitiator = recipient.Status.Events(4).Any(kissEvent =>
            {
                var initiatorSeatByte = (byte)initiator;

                return kissEvent.Seats.Contains(initiatorSeatByte);
            }),
            InitiatorTouchedRecipient = asker.Status.Events(5).Any(touchEvent =>
            {
                var followerSeatByte = (byte)follower;

                return touchEvent.Seats.Contains(followerSeatByte);
            }),
            InitiatorHasRecentFirstContactRefusalForRecipient = asker.Status.Events(49).Any(firstContactRefusal => firstContactRefusal.Class < 3 && firstContactRefusal.Seats.Length >= 2 && firstContactRefusal.Seats[1] == follower),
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
            SameGender = asker.Gender == recipient.Gender
        };

        int score = CampusSpecialDoorRules.Score(_specialDoorResponses, responseState);

        if (score != 0 && asker.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
            score = ForcedPlayerResponseChance;

        CampusResponse response = CampusSpecialDoorRules.Accept(score, draw) ? CampusResponse.Accepted : CampusResponse.Refused;

        if (beforeNpcTally is not null && response == CampusResponse.Accepted && score < GuaranteedResponseChance && recipient.HasTrait(PardonTraitIndex) && rules.Ignores(SpecialDoorEncounterAction, draw()))
            response = CampusResponse.Pardon;

        AauNpcReplyContext? moduleReply = Modules is { WatchesNpcReply: true } modules ? modules.BeforeNpcReply(follower, new AauNpcReplyContext(initiator, SpecialDoorEncounterAction, (int)response, score), draw) : null;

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
            rules.ApplyRelationship(relationshipRow, 0, asker, recipient, towardRecipient, draw);
            rules.ApplyRelationship(relationshipRow, 4, recipient, asker, relation, draw);

            if (moodRow == RepeatedMoodRow)
                recipient.Status.RecordEvent(RepeatedRefusalHistoryType, 0, initiator);

            rules.ApplyMood(moodRow, 0, asker, draw, recipient);
            rules.ApplyMood(moodRow, 9, recipient, draw, asker);
        }

        if (moduleReply is not null)
        {
            CompleteModuleNpcReply(follower, moduleReply, draw);

            if (!ModuleReplyParticipantsCurrent(asker, recipient))
                return null;
        }

        // This decision does not consume the ordinary 38/48 pending requests.
        var outcome = new CampusSocialOutcome(SpecialDoorEncounterAction, initiator, follower, (int)response, score, relationshipRow);

        if (beforeNpcTally is not null)
        {
            beforeNpcTally(outcome);

            if (response == CampusResponse.Pardon)
                recipient.Status.RecordEvent(PardonHistoryType, 1, initiator);

            RecordPairAction(asker, recipient, SpecialDoorEncounterAction, (int)response);
            asker.RefreshContactHistory(follower);
            recipient.RefreshContactHistory(initiator);
            RefreshEncounterOpinions(asker, recipient);
        }

        return outcome;
    }
}