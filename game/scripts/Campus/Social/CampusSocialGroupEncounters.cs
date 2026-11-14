internal sealed partial class CampusSocialState
{
    private const int GroupPairResponseRows = 70;
    private const int GroupPairResponseColumns = 1;
    private const int GroupPairLoveRankMultiplier = 2;
    private const int GroupPairEveryoneMood = 6;
    private const int GroupPairFirstRefusalRow = 22;
    private const int GroupPairOtherRefusalRow = 66;
    private const int GroupPairRefusalLimit = 3;
    private const int GroupPairRepeatThreshold = 3;
    private const int GroupPairVirtueFirstRow = 47;
    private const int GroupPairMaximumVirtue = 4;
    private const int GroupPairLongestLoverDayThreshold = 5;
    private const int GroupPairGrievanceOpinion = 6;
    private const int GroupPairHistory66 = 66;
    private const int GroupPairKissHistoryType = 4;
    private const int GroupPairHistory5 = 5;
    private const int GroupPairHistory49 = 49;
    private const int GroupPairMaximumHistoryClass = 3;
    private const int GroupPairCrowdThreshold = 3;
    private const int GroupPairCyclePhase = 2;
    private const int GroupPairOrientationRow62First = 0;
    private const int GroupPairOrientationRow62Second = 4;
    private const int GroupPairOrientationRow65 = 1;
    private const int GroupPairOrientationRow66 = 3;
    private const int GroupPairCompatibilityRow55Minimum = 400;
    private const int GroupPairCompatibilityRow55Maximum = 699;
    private const int GroupPairCompatibilityRow56Minimum = 700;
    private const float GroupPairMinimumPositiveScore = .01f;
    private const float GroupPairMaximumUnitScore = 1;
    private float[][]? _pairResponses;
    private bool _loadedPairResponses;

    internal Func<int>? AmbienceCategorySource
    {
        get; set;
    }

    internal int ResponseAmbienceFactorRow()
    {
        const int neutralAmbience = 6;
        int category = AmbienceCategorySource?.Invoke() ?? neutralAmbience;

        return category switch
        {
            0 => 6,
            1 => 7,
            2 => 8,
            3 => 9,
            4 => 12,
            5 => 11,
            6 => 13,
            7 => 10,
            _ => throw new ArgumentOutOfRangeException(nameof(category)),
        };
    }

    internal CampusActionRecord GroupEncounterTargetHistory(int seat, int recipient)
    {
        var recent = _recent;
        var key = (seat, recipient, EncounterGroupAction117);

        return recent.GetValueOrDefault(key);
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
        var key = (initiator, recipient, encounterInvitationAction);
        _recent[key] = _recent.GetValueOrDefault(key).Add(acceptedResponse);
        _daily[key] = _daily.GetValueOrDefault(key).Add(acceptedResponse);
        global::CampusSocialState.Actor receiverSender = sender;
        int computedTarget = recipient;
        bool computedValue = sender.Status.EncounterAgreement(0, recipient) is not null || sender.Status.EncounterAgreement(1, recipient) is not null;
        receiverSender.SetOpinion(
            computedTarget,
            agreementOpinion,
            computedValue);
        global::CampusSocialState.Actor receiverReceiver = receiver;
        int computedTarget2 = initiator;
        bool computedValue2 = receiver.Status.EncounterAgreement(0, initiator) is not null || receiver.Status.EncounterAgreement(1, initiator) is not null;
        receiverReceiver.SetOpinion(
            computedTarget2,
            agreementOpinion,
            computedValue2);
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
        if (task.Action != EncounterGroupAction117 || _pairResponses is null)
        {
            return [];
        }

        // 5A11A0 tries both directions, then assigns each seat to at most one pair.
        var members = task.Participants.Prepend(task.Initiator)
            .Distinct()
            .Where(
                _actors.ContainsKey)
            .ToArray();
        Shuffle(
            members,
            draw);
        bool manualPlayer = !CampusSocialRules.AdditionalFlag("pc_auto_mode");
        var candidates = new List<GroupEncounterCandidate>();
        foreach (int first in members)
        {
            foreach (int second in members)
            {
                if (first == task.Initiator || first == second ||
                    !(manualPlayer && _actors[first].IsPlayer || planner.AllowsGroupEncounterTarget(
                        first,
                        second,
                        details,
                        this)))
                {
                    continue;
                }

                var relationships = _relationships;
                var outgoingKey = (first, second);
                if (!relationships.TryGetValue(outgoingKey, out var outgoing))
                {
                    continue;
                }

                relationships = _relationships;
                var incomingKey = (second, first);
                if (!relationships.TryGetValue(incomingKey, out var incoming))
                {
                    continue;
                }

                var initiator = _actors[first];
                var recipient = _actors[second];
                if (!AcceptPair(initiator, recipient, incoming) &&
                    (!manualPlayer || !recipient.IsPlayer))
                {
                    continue;
                }

                int rank = outgoing.Counts[1] + incoming.Counts[1] + GroupPairLoveRankMultiplier * (outgoing.Counts[0] + incoming.Counts[0]);
                bool lover = _actors[first].HasLover(second);
                var candidate = new GroupEncounterCandidate(
                    first,
                    second,
                    rank,
                    lover);
                candidates.Add(candidate);
            }
        }

        var pairs = new List<CampusEncounterRequest>();
        var assigned = new HashSet<int>();
        foreach (var ranking in candidates.GroupBy(
            pair => pair.Rank).OrderByDescending(
                group => group.Key))
        {
            var tied = ranking.ToArray();
            Shuffle(
                tied,
                draw);
            SortGroupEncounterTies(tied);
            foreach (var pair in tied)
            {
                if (assigned.Contains(pair.First) || assigned.Contains(pair.Second))
                {
                    continue;
                }

                assigned.Add(pair.First);
                assigned.Add(pair.Second);
                var request = new CampusEncounterRequest(
                    (int)CampusAction.InviteToEncounter,
                    pair.First,
                    pair.Second,
                    task.Room,
                    CampusEncounterRoute.Invitation,
                    GroupAction: EncounterGroupAction117);
                pairs.Add(request);
            }
        }

        return pairs;

        bool AcceptPair(Actor initiator, Actor recipient, CampusSocialRelation relation)
        {
            if (!recipient.HasOpinion(initiator.Seat))
            {
                return false;
            }

            global::CampusSocialState.Actor computedInitiator = initiator;
            global::CampusSocialState.Actor computedRecipient = recipient;
            global::CampusSocialRelation computedRelation = relation;
            int computedCycleDay = details.CycleDay;
            int computedRoom = task.Room;
            int computedRoomOccupants = roomOccupants;
            bool computedSeesEncounter = seesEncounter?.Invoke(recipient.Seat) == true;
            int score = GroupEncounterScore(
                computedInitiator,
                computedRecipient,
                computedRelation,
                computedCycleDay,
                computedRoom,
                computedRoomOccupants,
                computedSeesEncounter);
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
        int room,
        int roomOccupants,
        bool seesEncounter)
    {
        // 58E5A0 reads a separate response table after the initial group invitation.
        int seat = initiator.Seat;
        int love = relation.Levels[0], like = relation.Levels[1];
        int baseRow = love == 0 ? 0 : like == 0 ? 1 : love == 1 || like == 1 ? 2 :
            relation.Levels[2] != 2 ? 3 : relation.Levels[3] != 2 ? 4 : 5;
        int ambienceRow = ResponseAmbienceFactorRow();
        float score = (int)Factor(baseRow) * Factor(ambienceRow);
        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? GroupPairEveryoneMood : recipient.Mood.Mode;
        score *= Factor(GroupMoodRows[mood]);
        var recent = _recent;
        var historyKey = (seat, recipient.Seat, EncounterGroupAction117);
        var history = recent.GetValueOrDefault(historyKey);
        if (history.Refusals > 0)
        {
            int refusalCount = (int)Math.Min(GroupPairRefusalLimit, history.Refusals);
            int refusalRow = GroupPairFirstRefusalRow + refusalCount;
            score *= Factor(refusalRow);
        }

        bool row26Applies = history.Total >= GroupPairRepeatThreshold && initiator.IsPlayer && !CampusSocialRules.AdditionalFlag("pc_auto_mode");

        Apply(26, row26Applies);

        bool lover = recipient.HasLover(seat);
        int virtue = recipient.Virtue;
        bool row27Applies = recipient.Opinion(seat, GroupPairGrievanceOpinion);

        Apply(27, row27Applies);
        bool row28Applies = relation.Counts[0] == 0;

        Apply(28, row28Applies);
        bool row29Applies = love == 2;

        Apply(29, row29Applies);
        bool row30Applies = love != 0 && recipient.Status.Events(GroupPairHistory66).Any(
            entry => entry.Value > 0 && entry.Matches(seat, recipient.Seat));

        Apply(30, row30Applies);
        int coefficientRow = GroupPairVirtueFirstRow + virtue;
        bool coefficientApplies = virtue is >= 0 and <= 1;

        Apply(coefficientRow, coefficientApplies);
        bool row31Applies = virtue == 0 && relation.Dominates(3);

        Apply(31, row31Applies);
        bool row32Applies = virtue == 1 && (relation.Dominates(2) || relation.Dominates(3));

        Apply(32, row32Applies);
        if (virtue is >= 2 and <= GroupPairMaximumVirtue)
        {
            int days = virtue == GroupPairMaximumVirtue ? GroupPairLongestLoverDayThreshold : virtue - 1;
            int coefficientRow2 = GroupPairVirtueFirstRow + virtue;
            bool coefficientApplies2 = recipient.DaysLovers(seat) < days && recipient.Status.PairEncounterCount(seat) == 0;

            Apply(coefficientRow2, coefficientApplies2);
        }
        bool row33Applies = virtue == 2 && love == 2 && like == 2;

        Apply(33, row33Applies);
        bool row34Applies = virtue == 3 && love == 2;

        Apply(34, row34Applies);
        bool row35Applies = virtue == 3 && love != 0;

        Apply(35, row35Applies);
        bool row36Applies = virtue == 3 && (love != 0 || !lover);

        Apply(36, row36Applies);
        if (virtue == GroupPairMaximumVirtue)
        {
            bool highestLove = IsHighestLove(recipient.Seat, seat);
            bool row37Applies = love != 0;

            Apply(37, row37Applies);
            bool row39Applies = !recipient.Status.Events(GroupPairKissHistoryType).Any(
                entry =>
                {
                    var seats = entry.Seats;
                    byte value = (byte)seat;

                    return seats.Contains(value);
                });

            Apply(39, row39Applies);
            bool row38Applies = !highestLove;

            Apply(38, row38Applies);
            bool row40Applies = !highestLove;

            Apply(40, row40Applies);
            bool row40Applies2 = !lover;

            Apply(40, row40Applies2);
            bool row41Applies = !initiator.Status.Events(GroupPairHistory5).Any(
                entry =>
                {
                    var seats = entry.Seats;
                    byte value = (byte)recipient.Seat;

                    return seats.Contains(value);
                });

            Apply(41, row41Applies);
        }

        bool row42Applies = initiator.Status.Events(GroupPairHistory49).Any(
            entry => entry.Class < GroupPairMaximumHistoryClass && entry.Matches(-1, recipient.Seat));

        Apply(42, row42Applies);
        if (recipient.Status.EncounterAgreement(1, seat) is { } received)
        {
            int receivedRow = received == 0 ? 43 : 44;
            score *= Factor(receivedRow);
        }

        if (recipient.Status.EncounterAgreement(0, seat) is { } sent)
        {
            int sentRow = sent == 0 ? 45 : 46;
            score *= Factor(sentRow);
        }

        bool row52Applies = recipient.Seat == ClassSaves.TeacherSeat && virtue > 1;

        Apply(52, row52Applies);
        bool row53Applies = roomOccupants >= GroupPairCrowdThreshold && virtue > 2;

        Apply(53, row53Applies);
        bool row54Applies = virtue == GroupPairMaximumVirtue && room is (int)CampusRoom.MainGate or (int)CampusRoom.BackStreet or (int)CampusRoom.GymnasiumFront or (int)CampusRoom.CampusRoute or (int)CampusRoom.Rooftop or (int)CampusRoom.CafeteriaFront or (int)CampusRoom.Courtyard or (int)CampusRoom.ThirdFloorWalkway or (int)CampusRoom.Pool or (int)CampusRoom.AthleticField or (int)CampusRoom.BallSportsFacility or (int)CampusRoom.MartialArtsHallBack or (int)CampusRoom.MartialArtsHallFront or (int)CampusRoom.Station;

        Apply(54, row54Applies);
        int compatibility = recipient.CompatibilityWith(seat);
        bool row55Applies = compatibility is >= GroupPairCompatibilityRow55Minimum and <= GroupPairCompatibilityRow55Maximum;

        Apply(55, row55Applies);
        bool row56Applies = compatibility is >= GroupPairCompatibilityRow56Minimum and <= EncounterMaximumCompatibility;

        Apply(56, row56Applies);
        bool row57Applies = virtue > 2 && recipient.Gender != 0 && recipient.CycleRisk(cycleDay) == GroupPairCyclePhase;

        Apply(57, row57Applies);
        bool row58Applies = virtue > 2 && !lover && HasOtherLover(recipient.Seat, seat);

        Apply(58, row58Applies);
        bool row59Applies = virtue == GroupPairMaximumVirtue && !lover && (initiator.HasLover(recipient.Seat) || HasOtherLover(seat, recipient.Seat));

        Apply(59, row59Applies);
        bool row60Applies = recipient.HasTrait(25) && !lover;

        Apply(60, row60Applies);
        Apply(61, lover);
        bool sameGender = initiator.Gender == recipient.Gender;
        bool row62Applies = recipient.Orientation == GroupPairOrientationRow62First && sameGender || recipient.Orientation == GroupPairOrientationRow62Second && !sameGender;

        Apply(62, row62Applies);
        bool row63Applies = HasDailyAcceptedReceived(recipient.Seat, (int)CampusAction.Reprimand);

        Apply(63, row63Applies);
        Apply(64, seesEncounter);
        bool row65Applies = recipient.Orientation == GroupPairOrientationRow65 && sameGender;

        Apply(65, row65Applies);
        bool row66Applies = recipient.Orientation == GroupPairOrientationRow66 && !sameGender;

        Apply(66, row66Applies);
        if (recipient.HasTrait(12) && recipient.Status.Action(seat, (int)CampusAction.GoToClass, sent: false).Refusals is > 0 and var refusals)
        {
            int refusalCount = (int)Math.Min(GroupPairRefusalLimit, refusals);
            int refusalRow = GroupPairOtherRefusalRow + refusalCount;
            score *= Factor(refusalRow);
        }

        return score is >= GroupPairMinimumPositiveScore and <= GroupPairMaximumUnitScore ? 1 : (int)MathF.Round(score, MidpointRounding.AwayFromZero);

        float Factor(int row)
        {
            return _pairResponses![row][0];
        }

        void Apply(int row, bool enabled)
        {
            if (enabled)
            {
                score *= Factor(row);
            }
        }
    }
}
