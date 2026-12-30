using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Activities;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int GroupTraitMaximum = 4;
    private const int GroupRepeatedAttemptLimit = 3;
    private const int GroupResponseRows = 58;
    private const int GroupResponseColumns = 10;
    private const int GroupRelationshipRows = 32;
    private const int GroupRelationshipColumns = 4;
    private const int GroupEncounterResponseRows = 43;
    private const float GroupMinimumPositiveScore = 0.01f;

    private static readonly int[] GroupMoodRows =
    [
        14,
        15,
        16,
        18,
        17,
        19,
        20,
        21,
        22
    ];

    private readonly HashSet<(int Seat, int ActionId)> _groupCompletions = [];
    private readonly HashSet<(int Seat, int Event)> _periodEventCompletions = [];

    private float[][]? _groupEncounterResponses;
    private bool _groupEncounterResponsesLoaded;
    private int[][]? _groupRelationships;
    private float[][]? _groupResponses;
    private bool _groupTablesLoaded;

    internal bool HasGroupCompletion(int seat, int action)
    {
        (int seat, int action) completionKey = (seat, action);

        return _groupCompletions.Contains(completionKey);
    }

    internal bool HasPeriodEventCompletion(int seat, int eventType)
    {
        (int seat, int eventType) periodCompletionKey = (seat, eventType);

        return _periodEventCompletions.Contains(periodCompletionKey);
    }

    private void ClearGroupState()
    {
        _groupCompletions.Clear();
        _periodEventCompletions.Clear();
    }

    internal bool AcceptGroup(int action, int initiatorSeat, int participantSeat, CampusPeriod period, ClassData details, Func<int> draw, int recipientOutfit = 0, int initiatorDestination = -1)
    {
        (int participantSeat, int initiatorSeat) relationshipKey = (participantSeat, initiatorSeat);
        bool autoPlayer = GameSession.EffectiveAutoPlayer;

        if (!CampusGroupRules.Supports(action) || initiatorSeat == participantSeat || (participantSeat == _playerSeat && !autoPlayer) || !_actors.TryGetValue(initiatorSeat, out Actor? initiator) || !_actors.TryGetValue(participantSeat, out Actor? recipient) || !_relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relation) || !(action == (int)CampusAction.GroupEncounter ? LoadGroupEncounterResponses() : LoadGroupTables()))
            return false;

        (int initiatorSeat, int participantSeat, int action) invitationKey = (initiatorSeat, participantSeat, action);
        CampusActionRecord prior = _recent.GetValueOrDefault(invitationKey);
        int score = GroupResponseScore(action, period, details, initiator, recipient, relation, prior, recipientOutfit, autoPlayer, initiatorDestination);

        if (score != 0 && initiator.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
            score = ForcedPlayerResponseChance; // 587C00 calls 5889E0 for group responses too.

        int roll = draw() % ResponseLotterySize;
        int response = score >= GuaranteedResponseChance || (score > 0 && roll <= score) ? (int)CampusResponse.Accepted : (int)CampusResponse.Refused;
        AauNpcReplyContext? moduleReply = Modules is { WatchesNpcReply: true } modules ? modules.BeforeNpcReply(participantSeat, new AauNpcReplyContext(initiatorSeat, action, response, score), draw) : null;

        if (moduleReply is not null)
        {
            if (!ModuleReplyParticipantsCurrent(initiator, recipient))
                return false;

            response = moduleReply.Response;
            CompleteModuleNpcReply(participantSeat, moduleReply, draw);

            if (!ModuleReplyParticipantsCurrent(initiator, recipient))
                return false;
        }

        // 59FA70 records the recipient-side answer after 587C00 returns and keeps only an acceptance.
        recipient.Status.RecordAction(initiatorSeat, action, response, false);
        _recent[invitationKey] = prior.Add(response);

        return response == (int)CampusResponse.Accepted;
    }

    private int GroupResponseScore(int action, CampusPeriod period, ClassData details, Actor initiator, Actor recipient, CampusSocialRelation relation, CampusActionRecord prior, int recipientOutfit, bool autoPlayer, int initiatorDestination)
    {
        // 58D4D0 shares the first 27 response factors with the ordinary conversation families.
        int baseRow = relation.Levels[0] == 0 ? 0 : relation.Levels[1] == 0 ? 1 : relation.Levels[0] == 1 || relation.Levels[1] == 1 ? 2 : relation.Levels[2] != 2 ? 3 : relation.Levels[3] != 2 ? 4 : 5;
        int ambienceRow = ResponseAmbienceFactorRow();
        float common = (int)Factor(baseRow) * Factor(ambienceRow);
        int recipientMoodAxis = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : recipient.Mood.Mode;
        int moodRow = GroupMoodRows[recipientMoodAxis];
        common *= Factor(moodRow);

        if (prior.Refusals > 0)
        {
            int refusalRow = 22 + (int)Math.Min(GroupRepeatedAttemptLimit, prior.Refusals);
            common *= Factor(refusalRow);
        }

        bool outing = CampusGroupRules.IsOuting(action);

        if (prior.Total >= GroupRepeatedAttemptLimit && initiator.IsPlayer && !GameSession.EffectiveAutoPlayer)
            common *= Factor(26);

        if (action == (int)CampusAction.GroupEncounter)
        {
            float encounterScore = common;

            if (recipient.Opinion(initiator.Seat, 6))
                encounterScore *= Factor(27);

            // 58E430 uses the recipient's per-seat experience counters to choose its virtue row.
            bool experienced = Enumerable.Range(0, GameSession.SeatCount).Any(seat => recipient.Status.PairEncounterCount(seat) != 0);

            if ((uint)recipient.Virtue <= GroupTraitMaximum)
            {
                int virtueRow = (experienced ? 33 : 28) + recipient.Virtue;
                encounterScore *= Factor(virtueRow);
            }

            if ((uint)recipient.Sociability <= GroupTraitMaximum)
            {
                int sociabilityRow = 38 + recipient.Sociability;
                encounterScore *= Factor(sociabilityRow);
            }

            return RoundScore(encounterScore);
        }

        float score = common;

        if (recipient.Opinion(initiator.Seat, 6))
            score *= Factor(27);

        if ((uint)recipient.Sociability <= GroupTraitMaximum)
        {
            int sociabilityRow = 28 + recipient.Sociability;
            score *= Factor(sociabilityRow);
        }

        bool campusDay = IsCampusTime(details, period);

        if (campusDay)
        {
            score *= Factor(33);

            if (recipient.HasTrait(14))
                score *= Factor(34);

            if (recipient.HasTrait(21))
                score *= Factor(35);

            if (recipient.Seat == GameSession.TeacherSeat)
                score *= Factor(36);

            if (initiator.Seat == GameSession.TeacherSeat && (!outing || !initiator.IsPlayer || autoPlayer))
                score *= Factor(37);
        }

        bool sameClub = initiator.Club == recipient.Club;

        if (initiator.Seat == GameSession.TeacherSeat)
        {
            score *= Factor(38);

            if (sameClub)
                score *= Factor(39);
        }

        if (recipient.AbilityValues[0] < initiator.AbilityValues[0])
            score *= Factor(40);

        if (recipient.AbilityValues[1] < initiator.AbilityValues[1])
            score *= Factor(41);

        if (!sameClub)
            score *= Factor(43);
        else if (recipient.AbilityValues[2] < initiator.AbilityValues[2])
            score *= Factor(42);

        if (recipient.HasTrait(23))
            score *= Factor(44);
        else if (HasGroupCompletion(recipient.Seat, 56))
            score *= Factor(45);

        if (recipient.HasTrait(22))
            score *= Factor(46);

        if (HasGroupCompletion(recipient.Seat, 57))
            score *= Factor(47);

        bool restrictedRoom = CampusRoomRules.WrongGenderRoom(initiatorDestination, recipient.Gender);

        if (restrictedRoom)
        {
            score *= Factor(48);

            if ((uint)recipient.Virtue <= GroupTraitMaximum)
            {
                int virtueRow = 50 + recipient.Virtue;
                score *= Factor(virtueRow);
            }
        }

        if (recipientOutfit == 0)
            score *= Factor(49);
        else
            score *= Factor(55);

        if (period == CampusPeriod.BeforeClass)
            score *= Factor(56);

        if (campusDay && recipient.IsPlayer && autoPlayer)
            score *= Factor(57);

        return CampusAiMath.RoundWeight(score);

        float Factor(int responseRow) => action == (int)CampusAction.GroupEncounter ? _groupEncounterResponses![responseRow][0] : _groupResponses![responseRow][action - (int)CampusAction.GroupStudyTogether];

        static int RoundScore(float rawScore) => rawScore is >= GroupMinimumPositiveScore and <= 1 ? 1 : (int)MathF.Round(rawScore, MidpointRounding.AwayFromZero);
    }

    internal int? ApplyGroup(int action, int initiatorSeat, IReadOnlyList<int> participants, Func<int> draw, int? playerChoice = null, CampusPeriod? absencePeriod = null, bool contactsApplied = false)
    {
        if (action is not (>= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupGoToKaraoke) || !_actors.TryGetValue(initiatorSeat, out Actor? initiator) || GetRules() is not { } rules || !LoadGroupTables())
            return null;

        Actor[] attendees = GroupAttendees(initiatorSeat, participants);

        if (attendees.Length == 0)
            return null;

        // 5A94E0 and 5A95D0 commit the same ordered updates on arrival and timeout.
        if (!contactsApplied)
            ApplyGroupContacts(initiator, attendees, rules, draw);

        int activityMode = action <= (int)CampusAction.GroupDoClubActivity ? action - (int)CampusAction.GroupStudyTogether : GroupTrainingModeCount;

        return ApplyActivityOutcome(action, activityMode, initiator, attendees, draw, playerChoice, absencePeriod);
    }

    internal void BeginSocialGathering(CampusGroupTask group, Func<int> draw)
    {
        if (GetRules() is not { } rules || !LoadGroupTables() || !_actors.TryGetValue(group.Initiator, out Actor? initiator))
            return;

        if (group.ActionId == (int)CampusAction.GroupBefriend && group.SubjectSeat is { } subject && _actors.ContainsKey(subject))
        {
            if (group.PlayerResponded)
                return;

            // 5A4F80 records the introduction for each observer before the response finishes.
            if (group.Participants.Count == 0)
                rules.ApplySpecialMood(12, initiator, draw);

            if (initiator.IsPlayer)
                RecordFriendIntroduction(group, subject);
        }
        else if (group.ActionId == (int)CampusAction.GatherAround || (group.PlayerResponded && group.ActionId is >= (int)CampusAction.GroupStudyTogether and <= (int)CampusAction.GroupGoToKaraoke))
        {
            // 5A5440 calls 5A0BC0 and 5A0C10 before the accepted group moves.
            Actor[] attendees = GroupAttendees(group.Initiator, group.Participants);

            if (attendees.Length != 0)
                ApplyGroupContacts(initiator, attendees, rules, draw);
        }
    }

    internal void CompleteFriendIntroduction(CampusGroupTask group, Func<int> draw)
    {
        if (group.SubjectSeat is not { } subject || group.Participants.Count == 0 || !_actors.TryGetValue(group.Initiator, out Actor? initiator) || !_actors.TryGetValue(subject, out Actor? partner) || GetRules() is not { } rules || !LoadGroupTables())
            return;

        // 5A530E..5A537A keeps these changes directional and applies them in this order.
        rules.ApplySpecialMood(10, partner, draw);
        ApplyGroupRelationship(3, partner, initiator, rules, draw);
        rules.ApplySpecialMood(11, initiator, draw);

        foreach (int seat in group.Participants)
        {
            if (seat == initiator.Seat || seat == subject || !_actors.TryGetValue(seat, out Actor? observer))
                continue;

            ApplyGroupRelationship(5, initiator, observer, rules, draw);
            ApplyGroupRelationship(4, partner, observer, rules, draw);
        }

        // The non-chat variant 5A99C0 writes the same observer event after the effects.
        if (!initiator.IsPlayer && !group.PlayerResponded)
            RecordFriendIntroduction(group, subject);
    }

    internal void RecordIncomingFriendIntroduction(CampusGroupTask group)
    {
        if (group.ActionId == (int)CampusAction.GroupBefriend && group.SubjectSeat is { } subject)
            RecordFriendIntroduction(group, subject);
    }

    private Actor[] GroupAttendees(int initiator, IReadOnlyList<int> participants)
    {
        return participants.Where(seat => seat != initiator && _actors.ContainsKey(seat)).Distinct().Select(seat => _actors[seat]).ToArray();
    }

    private void RecordFriendIntroduction(CampusGroupTask group, int subject)
    {
        foreach (int seat in group.Participants)
        {
            if (seat != group.Initiator && seat != subject && _actors.TryGetValue(seat, out Actor? observer))
                observer.Status.RecordEvent(62, 1, group.Initiator, seat, subject);
        }
    }

    private void ApplyGroupRelationship(int relationshipRow, Actor owner, Actor other, CampusSocialRules rules, Func<int> draw)
    {
        const int introductionSubjectToInitiatorRow = 3;
        const int introductionSubjectToObserverRow = 4;
        const int unscaledGroupRelationshipRow = 6;
        int[] points = _groupRelationships![relationshipRow];

        if (points[0] + points[1] + points[2] + points[3] == 0)
            return;

        (int, int) relationshipKey = (owner.Seat, other.Seat);

        if (_relationships.TryGetValue(relationshipKey, out CampusSocialRelation? relation))
        {
            // 543880 bypasses 5465C0 for these table rows.
            bool backlog = relationshipRow is not (introductionSubjectToInitiatorRow or introductionSubjectToObserverRow or unscaledGroupRelationshipRow);
            rules.ApplyRelationshipValues(points, owner, other, relation, draw, backlog, requireTransformedSum: false);
        }
    }

    private void ApplyGroupContacts(Actor initiator, Actor[] attendees, CampusSocialRules rules, Func<int> draw)
    {
        foreach (Actor attendee in attendees)
            ApplyGroupRelationship(5, initiator, attendee, rules, draw);

        Actor[] contacts = attendees.Append(initiator).ToArray();

        foreach (Actor owner in contacts)
        {
            foreach (Actor other in contacts)
            {
                if (owner == other)
                    continue;

                owner.Status.RecordEvent(0, 1, other.Seat);
                owner.Status.RecordEvent(1, 1, other.Seat);
            }
        }

        foreach (Actor owner in contacts)
        {
            foreach (Actor other in contacts)
            {
                if (owner != other && owner.HasOpinion(other.Seat))
                    owner.RefreshContactHistory(other.Seat);
            }
        }
    }

    private bool LoadGroupTables()
    {
        if (!_groupTablesLoaded)
        {
            _groupTablesLoaded = true;
            _groupResponses = ReadActivityTable("jg2_01_00_11.lst", GroupResponseRows, GroupResponseColumns, true);
            _groupRelationships = ReadActivityTable("jg2_01_02_07.lst", GroupRelationshipRows, GroupRelationshipColumns)?.Select(relationshipRow => relationshipRow.Select(pointValue => (int)pointValue).ToArray()).ToArray();
        }

        return _groupResponses is not null && _groupRelationships is not null;
    }

    private bool LoadGroupEncounterResponses()
    {
        if (!_groupEncounterResponsesLoaded)
        {
            _groupEncounterResponsesLoaded = true;
            _groupEncounterResponses = ReadActivityTable("jg2_01_00_17.lst", GroupEncounterResponseRows, 1, true);
        }

        return _groupEncounterResponses is not null;
    }
}