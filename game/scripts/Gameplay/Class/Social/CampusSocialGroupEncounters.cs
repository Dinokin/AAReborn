using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int GroupPairResponseRows = 70;
    private const int GroupPairResponseColumns = 1;
    private const int GroupPairLoveRankMultiplier = 2;
    private const int GroupPairArousedMood = 6;
    private const int GroupPairFirstRefusalRow = 22;
    private const int GroupPairOtherRefusalRow = 66;
    private const int GroupPairRefusalLimit = 3;
    private const int GroupPairRepeatThreshold = 3;
    private const int GroupPairVirtueFirstRow = 47;
    private const int GroupPairMaximumVirtue = 4;
    private const int GroupPairLongestLoverDayThreshold = 5;
    private const int GroupPairGrievanceOpinion = 6;
    private const int GroupPairConflictResponseHistoryType = 66;
    private const int GroupPairKissHistoryType = 4;
    private const int GroupPairTouchHistoryType = 5;
    private const int GroupPairFirstContactRefusalHistoryType = 49;
    private const int GroupPairMaximumHistoryClass = 3;
    private const int GroupPairCrowdThreshold = 3;
    private const int GroupPairRequiredCycleRiskCode = 2;
    private const int GroupPairStraightOrientation = 0;
    private const int GroupPairGayOrientation = 4;
    private const int GroupPairLeansStraightOrientation = 1;
    private const int GroupPairLeansGayOrientation = 3;
    private const int GroupPairMiddleCompatibilityMinimum = 400;
    private const int GroupPairMiddleCompatibilityMaximum = 699;
    private const int GroupPairHighCompatibilityMinimum = 700;
    private const float GroupPairMinimumPositiveScore = .01f;
    private const float GroupPairMaximumUnitScore = 1;
    private float[][]? _pairResponses;
    private bool _loadedPairResponses;

    internal CampusMusicTiming? Ambience { get; private set; }

    internal void AttachAmbience(CampusMusicTiming ambience)
    {
        Ambience = ambience;
    }

    internal void DetachAmbience(CampusMusicTiming ambience)
    {
        if (ReferenceEquals(Ambience, ambience))
            Ambience = null;
    }

    internal int ResponseAmbienceFactorRow()
    {
        const int neutralAmbience = 6;
        int ambienceCategory = Ambience?.Category ?? neutralAmbience;

        return ambienceCategory switch
        {
            0 => 6,
            1 => 7,
            2 => 8,
            3 => 9,
            4 => 12,
            5 => 11,
            6 => 13,
            7 => 10,
            _ => throw new ArgumentOutOfRangeException(nameof(ambienceCategory)),
        };
    }

    internal CampusActionRecord GroupEncounterTargetHistory(int initiatorSeat, int recipient)
    {
        var recent = _recent;
        var groupEncounterHistoryKey = (initiatorSeat, recipient, GroupEncounterAction);

        return recent.GetValueOrDefault(groupEncounterHistoryKey);
    }

    internal void BeginNpcGroupEncounterEntry(CampusEncounterRequest request)
    {
        RecordPublicPairContact(request.InitiatorSeat, request.RecipientSeat);
    }

    internal void CompleteNpcGroupEncounterEntry(CampusEncounterRequest request)
    {
        const int acceptedResponse = (int)CampusResponse.Accepted;
        const int encounterInvitationAction = (int)CampusAction.InviteToEncounter;
        const int agreementOpinion = 0x3f;
        int initiator = request.InitiatorSeat;
        int recipient = request.RecipientSeat;
        var sender = _actors[initiator];
        var receiver = _actors[recipient];
        RecordPublicPairContact(initiator, recipient);
        sender.RefreshContactHistory(recipient);
        receiver.RefreshContactHistory(initiator);
        receiver.RefreshGrievance(initiator);
        sender.Status.RecordAction(
            recipient,
            encounterInvitationAction,
            acceptedResponse,
            sent: true);
        receiver.Status.RecordAction(
            initiator,
            encounterInvitationAction,
            acceptedResponse,
            sent: false);
        var invitationHistoryKey = (initiator, recipient, encounterInvitationAction);
        _recent[invitationHistoryKey] = _recent.GetValueOrDefault(invitationHistoryKey).Add(acceptedResponse);
        _daily[invitationHistoryKey] = _daily.GetValueOrDefault(invitationHistoryKey).Add(acceptedResponse);
        global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor initiatorActor = sender;
        int recipientSeat = recipient;
        bool initiatorHasAgreement = sender.Status.EncounterAgreement(0, recipient) is not null || sender.Status.EncounterAgreement(1, recipient) is not null;
        initiatorActor.SetOpinion(
            recipientSeat,
            agreementOpinion,
            initiatorHasAgreement);
        global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor recipientActor = receiver;
        int initiatorSeat = initiator;
        bool recipientHasAgreement = receiver.Status.EncounterAgreement(0, initiator) is not null || receiver.Status.EncounterAgreement(1, initiator) is not null;
        recipientActor.SetOpinion(
            initiatorSeat,
            agreementOpinion,
            recipientHasAgreement);
        RefreshEncounterOpinions(sender, receiver);
    }

    internal IReadOnlyList<CampusEncounterRequest> SelectGroupEncounterPairs(
        CampusGroupTask task,
        ClassData details,
        Func<int> draw,
        NpcPlanner planner,
        int roomOccupants,
        Func<int, bool>? seesEncounter = null)
    {
        if (!_loadedPairResponses)
        {
            _loadedPairResponses = true;
            _pairResponses = ReadActivityTable(
                "jg2_01_00_18.lst",
                GroupPairResponseRows,
                GroupPairResponseColumns,
                skipIndex: true);
        }
        if (task.ActionId != GroupEncounterAction || _pairResponses is null)
        {
            return [];
        }

        // 5A11A0 tries both directions, then assigns each seat to at most one pair.
        var members = task.Participants.Prepend(task.Initiator)
            .Distinct()
            .Where(
                _actors.ContainsKey)
            .ToArray();
        CampusRandom.Shuffle(
            members,
            draw);
        bool manualPlayer = !GameSession.EffectiveAutoPlayer;
        var candidates = new List<GroupEncounterCandidate>();
        foreach (int candidateInitiatorSeat in members)
        {
            foreach (int candidateRecipientSeat in members)
            {
                if (candidateInitiatorSeat == task.Initiator || candidateInitiatorSeat == candidateRecipientSeat ||
                    !(manualPlayer && _actors[candidateInitiatorSeat].IsPlayer || planner.AllowsGroupEncounterTarget(
                        candidateInitiatorSeat,
                        candidateRecipientSeat,
                        details,
                        this)))
                {
                    continue;
                }

                var relationships = _relationships;
                var outgoingKey = (candidateInitiatorSeat, candidateRecipientSeat);
                if (!relationships.TryGetValue(outgoingKey, out var outgoing))
                {
                    continue;
                }

                relationships = _relationships;
                var incomingKey = (candidateRecipientSeat, candidateInitiatorSeat);
                if (!relationships.TryGetValue(incomingKey, out var incoming))
                {
                    continue;
                }

                var initiator = _actors[candidateInitiatorSeat];
                var recipient = _actors[candidateRecipientSeat];
                if (!AcceptPair(initiator, recipient, incoming) &&
                    (!manualPlayer || !recipient.IsPlayer))
                {
                    continue;
                }

                int pairRelationshipWeight = outgoing.Counts[1] + incoming.Counts[1] + GroupPairLoveRankMultiplier * (outgoing.Counts[0] + incoming.Counts[0]);
                bool lover = _actors[candidateInitiatorSeat].HasLover(candidateRecipientSeat);
                var candidate = new GroupEncounterCandidate(
                    candidateInitiatorSeat,
                    candidateRecipientSeat,
                    pairRelationshipWeight,
                    lover);
                candidates.Add(candidate);
            }
        }

        var pairs = new List<CampusEncounterRequest>();
        var assigned = new HashSet<int>();
        foreach (var ranking in candidates.GroupBy(
            pair => pair.RelationshipWeight).OrderByDescending(
                group => group.Key))
        {
            var tied = ranking.ToArray();
            CampusRandom.Shuffle(
                tied,
                draw);
            SortGroupEncounterTies(tied);
            foreach (var pair in tied)
            {
                if (assigned.Contains(pair.InitiatorSeat) || assigned.Contains(pair.RecipientSeat))
                {
                    continue;
                }

                assigned.Add(pair.InitiatorSeat);
                assigned.Add(pair.RecipientSeat);
                var encounterRequest = new CampusEncounterRequest(
                    (int)CampusAction.InviteToEncounter,
                    pair.InitiatorSeat,
                    pair.RecipientSeat,
                    task.DestinationRoom,
                    CampusEncounterRoute.Invitation,
                    GroupActionId: GroupEncounterAction);
                pairs.Add(encounterRequest);
            }
        }

        return pairs;

        bool AcceptPair(Actor initiator, Actor recipient, CampusSocialRelation relation)
        {
            if (!recipient.HasOpinion(initiator.Seat))
            {
                return false;
            }

            global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor initiatorActor = initiator;
            global::AAReborn.Gameplay.Class.Social.CampusSocialState.Actor recipientActor = recipient;
            global::AAReborn.Gameplay.Class.Social.CampusSocialRelation recipientTowardInitiator = relation;
            int cycleDay = details.CycleDay;
            int destinationRoom = task.DestinationRoom;
            int roomOccupantCount = roomOccupants;
            bool recipientSeesEncounter = seesEncounter?.Invoke(recipient.Seat) == true;
            int score = GroupEncounterScore(
                initiatorActor,
                recipientActor,
                recipientTowardInitiator,
                cycleDay,
                destinationRoom,
                roomOccupantCount,
                recipientSeesEncounter);
            if (score != 0 && initiator.IsPlayer && CampusSocialRules.AdditionalFlag("always_accept_pc_action"))
            {
                score = ForcedPlayerResponseChance;
            }

            int roll = draw() % ResponseLotterySize;

            return score > 0 && score >= roll;
        }
    }

    private int GroupEncounterScore(
        Actor initiator,
        Actor recipient,
        CampusSocialRelation relation,
        int cycleDay,
        int destinationRoom,
        int roomOccupants,
        bool seesEncounter)
    {
        // 58E5A0 reads a separate response table after the initial group invitation.
        int initiatorSeat = initiator.Seat;
        int love = relation.Levels[0], like = relation.Levels[1];
        int baseRow = love == 0 ? 0 : like == 0 ? 1 : love == 1 || like == 1 ? 2 :
            relation.Levels[2] != 2 ? 3 : relation.Levels[3] != 2 ? 4 : 5;
        int ambienceRow = ResponseAmbienceFactorRow();
        float score = (int)ResponseFactor(baseRow) * ResponseFactor(ambienceRow);
        int recipientMood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? GroupPairArousedMood : recipient.Mood.Mode;
        score *= ResponseFactor(GroupMoodRows[recipientMood]);
        var recent = _recent;
        var historyKey = (initiatorSeat, recipient.Seat, GroupEncounterAction);
        var history = recent.GetValueOrDefault(historyKey);
        if (history.Refusals > 0)
        {
            int groupRefusalCount = (int)Math.Min(GroupPairRefusalLimit, history.Refusals);
            int refusalRow = GroupPairFirstRefusalRow + groupRefusalCount;
            score *= ResponseFactor(refusalRow);
        }

        bool repeatedManualPlayerAttempt = history.Total >= GroupPairRepeatThreshold && initiator.IsPlayer && !GameSession.EffectiveAutoPlayer;

        Apply(26, repeatedManualPlayerAttempt);

        bool lover = recipient.HasLover(initiatorSeat);
        int virtue = recipient.Virtue;
        bool recipientHasGrievance = recipient.Opinion(initiatorSeat, GroupPairGrievanceOpinion);

        Apply(27, recipientHasGrievance);
        bool recipientHasNoLoveTokens = relation.Counts[0] == 0;

        Apply(28, recipientHasNoLoveTokens);
        bool recipientIsLoveNeutral = love == 2;

        Apply(29, recipientIsLoveNeutral);
        bool acceptedConflictWithoutStrongLove = love != 0 && recipient.Status.Events(GroupPairConflictResponseHistoryType).Any(
            conflictResponseEvent => conflictResponseEvent.Payload > 0 && conflictResponseEvent.Matches(initiatorSeat, recipient.Seat));

        Apply(30, acceptedConflictWithoutStrongLove);
        int coefficientRow = GroupPairVirtueFirstRow + virtue;
        bool coefficientApplies = virtue is >= 0 and <= 1;

        Apply(coefficientRow, coefficientApplies);
        bool lowestVirtueWithDominantHate = virtue == 0 && relation.Dominates(3);

        Apply(31, lowestVirtueWithDominantHate);
        bool lowVirtueWithDominantDislikeOrHate = virtue == 1 && (relation.Dominates(2) || relation.Dominates(3));

        Apply(32, lowVirtueWithDominantDislikeOrHate);
        if (virtue is >= 2 and <= GroupPairMaximumVirtue)
        {
            int days = virtue == GroupPairMaximumVirtue ? GroupPairLongestLoverDayThreshold : virtue - 1;
            int virtueResponseRow = GroupPairVirtueFirstRow + virtue;
            bool shortLoverDurationWithoutPairEncounter = recipient.DaysLovers(initiatorSeat) < days && recipient.Status.PairEncounterCount(initiatorSeat) == 0;

            Apply(virtueResponseRow, shortLoverDurationWithoutPairEncounter);
        }
        bool normalVirtueWithNeutralLoveAndLike = virtue == 2 && love == 2 && like == 2;

        Apply(33, normalVirtueWithNeutralLoveAndLike);
        bool highVirtueWithNeutralLove = virtue == 3 && love == 2;

        Apply(34, highVirtueWithNeutralLove);
        bool highVirtueWithoutStrongLove = virtue == 3 && love != 0;

        Apply(35, highVirtueWithoutStrongLove);
        bool highVirtueWithoutStrongLoveOrLover = virtue == 3 && (love != 0 || !lover);

        Apply(36, highVirtueWithoutStrongLoveOrLover);
        if (virtue == GroupPairMaximumVirtue)
        {
            bool highestLove = IsHighestLove(recipient.Seat, initiatorSeat);
            bool highestVirtueWithoutStrongLove = love != 0;

            Apply(37, highestVirtueWithoutStrongLove);
            bool highestVirtueWithoutKissHistory = !recipient.Status.Events(GroupPairKissHistoryType).Any(
                kissEvent =>
                {
                    var seats = kissEvent.Seats;
                    byte initiatorSeatByte = (byte)initiatorSeat;

                    return seats.Contains(initiatorSeatByte);
                });

            Apply(39, highestVirtueWithoutKissHistory);
            bool highestVirtueWithoutHighestLove = !highestLove;

            Apply(38, highestVirtueWithoutHighestLove);
            Apply(40, highestVirtueWithoutHighestLove);
            bool highestVirtueWithoutFormalLover = !lover;

            Apply(40, highestVirtueWithoutFormalLover);
            bool highestVirtueWithoutInitiatorTouchHistory = !initiator.Status.Events(GroupPairTouchHistoryType).Any(
                touchEvent =>
                {
                    var seats = touchEvent.Seats;
                    byte recipientSeatByte = (byte)recipient.Seat;

                    return seats.Contains(recipientSeatByte);
                });

            Apply(41, highestVirtueWithoutInitiatorTouchHistory);
        }

        bool initiatorHasRecentFirstContactRefusalForRecipient = initiator.Status.Events(GroupPairFirstContactRefusalHistoryType).Any(
            firstContactRefusal => firstContactRefusal.Class < GroupPairMaximumHistoryClass && firstContactRefusal.Matches(-1, recipient.Seat));

        Apply(42, initiatorHasRecentFirstContactRefusalForRecipient);
        if (recipient.Status.EncounterAgreement(1, initiatorSeat) is { } outgoingAgreementEarnedFlag)
        {
            int outgoingAgreementRow = outgoingAgreementEarnedFlag == 0 ? 43 : 44;
            score *= ResponseFactor(outgoingAgreementRow);
        }

        if (recipient.Status.EncounterAgreement(0, initiatorSeat) is { } incomingAgreementEarnedFlag)
        {
            int incomingAgreementRow = incomingAgreementEarnedFlag == 0 ? 45 : 46;
            score *= ResponseFactor(incomingAgreementRow);
        }

        bool teacherWithVirtueAboveLow = recipient.Seat == GameSession.TeacherSeat && virtue > 1;

        Apply(52, teacherWithVirtueAboveLow);
        bool crowdedRoomWithVirtueAboveNormal = roomOccupants >= GroupPairCrowdThreshold && virtue > 2;

        Apply(53, crowdedRoomWithVirtueAboveNormal);
        bool highestVirtueInListedRooms = virtue == GroupPairMaximumVirtue && destinationRoom is (int)CampusRoom.MainGate or (int)CampusRoom.BackStreet or (int)CampusRoom.GymnasiumFront or (int)CampusRoom.CampusRoute or (int)CampusRoom.Rooftop or (int)CampusRoom.CafeteriaFront or (int)CampusRoom.Courtyard or (int)CampusRoom.ThirdFloorWalkway or (int)CampusRoom.Pool or (int)CampusRoom.AthleticField or (int)CampusRoom.BallSportsFacility or (int)CampusRoom.MartialArtsHallBack or (int)CampusRoom.MartialArtsHallFront or (int)CampusRoom.Station;

        Apply(54, highestVirtueInListedRooms);
        int compatibility = recipient.CompatibilityWith(initiatorSeat);
        bool middleCompatibility = compatibility is >= GroupPairMiddleCompatibilityMinimum and <= GroupPairMiddleCompatibilityMaximum;

        Apply(55, middleCompatibility);
        bool highCompatibility = compatibility is >= GroupPairHighCompatibilityMinimum and <= EncounterMaximumCompatibility;

        Apply(56, highCompatibility);
        bool highVirtueFemaleWithCycleRiskCodeTwo = virtue > 2 && recipient.Gender != 0 && recipient.CycleRisk(cycleDay) == GroupPairRequiredCycleRiskCode;

        Apply(57, highVirtueFemaleWithCycleRiskCodeTwo);
        bool highVirtueWithOtherLover = virtue > 2 && !lover && HasOtherLover(recipient.Seat, initiatorSeat);

        Apply(58, highVirtueWithOtherLover);
        bool highestVirtueWithUnreciprocatedOrOtherInitiatorLover = virtue == GroupPairMaximumVirtue && !lover && (initiator.HasLover(recipient.Seat) || HasOtherLover(initiatorSeat, recipient.Seat));

        Apply(59, highestVirtueWithUnreciprocatedOrOtherInitiatorLover);
        bool singlemindedWithoutFormalLover = recipient.HasTrait(25) && !lover;

        Apply(60, singlemindedWithoutFormalLover);
        Apply(61, lover);
        bool sameGender = initiator.Gender == recipient.Gender;
        bool orientationExcludesPairGender = recipient.Orientation == GroupPairStraightOrientation && sameGender || recipient.Orientation == GroupPairGayOrientation && !sameGender;

        Apply(62, orientationExcludesPairGender);
        bool recipientAcceptedReprimandToday = HasDailyReceived(recipient.Seat, (int)CampusAction.Reprimand, acceptedOnly: true);

        Apply(63, recipientAcceptedReprimandToday);
        Apply(64, seesEncounter);
        bool leansStraightWithSameGender = recipient.Orientation == GroupPairLeansStraightOrientation && sameGender;

        Apply(65, leansStraightWithSameGender);
        bool leansGayWithDifferentGender = recipient.Orientation == GroupPairLeansGayOrientation && !sameGender;

        Apply(66, leansGayWithDifferentGender);
        if (recipient.HasTrait(12) && recipient.Status.ActionHistory(initiatorSeat, (int)CampusAction.GoToClass, sent: false).Refusals is > 0 and var refusals)
        {
            int classRequestRefusalCount = (int)Math.Min(GroupPairRefusalLimit, refusals);
            int refusalRow = GroupPairOtherRefusalRow + classRequestRefusalCount;
            score *= ResponseFactor(refusalRow);
        }

        return score is >= GroupPairMinimumPositiveScore and <= GroupPairMaximumUnitScore ? 1 : (int)MathF.Round(score, MidpointRounding.AwayFromZero);

        float ResponseFactor(int responseRow)
        {
            return _pairResponses![responseRow][0];
        }

        void Apply(int responseRow, bool enabled)
        {
            if (enabled)
            {
                score *= ResponseFactor(responseRow);
            }
        }
    }
}
