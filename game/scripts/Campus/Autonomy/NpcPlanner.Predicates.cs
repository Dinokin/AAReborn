internal sealed partial class NpcPlanner
{
    private float GroupWeight(int group, int seat, int room, SchoolPeriod period, int mood, int sociability, ClassData details,
        NpcCandidate[] targets, CampusSocialState social)
    {
        // 57AF40 emits the shared sociability, mood, virtue, and trait flags in consecutive rows.
        int virtue = Math.Clamp(social.Virtue(seat), 0, 4);
        float weight = Factor(_groupFactors, 0, group) * Factor(_groupFactors, 1 + sociability, group) *
            Factor(_groupFactors, 6 + mood, group) * Factor(_groupFactors, 15 + virtue, group);
        for (int trait = 0; trait < 39; trait++)
            if (social.HasTrait(seat, trait))
                weight *= Factor(_groupFactors, 21 + trait, group);
        var related = group is 1 or 2 or 3 or 12 ? details.Roster.Keys : targets.Select(target => target.Seat);
        if (related.Any(other => social.HasLover(seat, other)))
            weight *= Factor(_groupFactors, 62, group);
        if (related.Any(other => social.RelationshipLevel(seat, other, 0) == 0))
            weight *= Factor(_groupFactors, 63, group);
        if (related.Any(other => social.RelationshipLevel(seat, other, 0) == 1))
            weight *= Factor(_groupFactors, 64, group);
        if (related.Any(other => social.RelationshipLevel(seat, other, 3) != 2))
            weight *= Factor(_groupFactors, 65, group);
        if (group is 1 or 2 or 3 or 12)
            weight = Apply(weight, _groupFactors, 60, group, social.HasNpcRoomReservation(seat, room));
        if (group == 1 && room == 39 && details.Weekday == DayOfWeek.Sunday &&
            period is >= SchoolPeriod.BeforeClass and <= SchoolPeriod.BeforeClubs &&
            related.Any(other => social.HasDatePromise(seat, other)))
            weight *= Factor(_groupFactors, 61, group);
        if (group is 2 or 3 or 12)
            weight = Apply(weight, _groupFactors, 70, group, social.HasDailyAcceptedReceived(seat, 9));
        if (seat == 24)
            weight *= Factor(_groupFactors, 71, group);
        return weight;
    }

    private float ActionWeight(int action, int seat, int room, SchoolPeriod period, int mood, ClassData details, NpcCandidate[] targets,
        IReadOnlyList<NpcCandidate> subjects, CampusSocialState social)
    {
        int column = _columns[action].Action;
        float weight = Factor(_actionFactors, 0, column);
        if (action == 61)
            return IntroductionActionWeight(weight, column, seat, room, subjects, social);
        // 05_02 column 31 has a zero multiplier outside period 8.
        if (action == 31 && period != SchoolPeriod.Evening)
            return 0;
        if (action == 4 && !targets.Any(target => social.HasApologyCause(seat, target.Seat)))
            return 0;
        var member = details.Roster[seat];
        var roster = details.Roster.Keys.Where(other => other != seat).ToArray();
        bool groupAction = CampusGroupRules.Supports(action);
        bool ready = UniformReady(seat, period, details);
        bool visited = HasVisitedClassroom(seat, room);
        bool ate = social.HasGroupCompletion(seat, 56);
        bool rested = social.HasGroupCompletion(seat, 57);
        weight = Apply(weight, _actionFactors, 5, column, period != SchoolPeriod.BeforeClass);
        weight = Apply(weight, _actionFactors, 6, column, groupAction && targets.Count(target => target.Room == room) < 3);
        weight = Apply(weight, _actionFactors, 8, column, seat == 24);
        weight = Apply(weight, _actionFactors, 9, column, roster.All(other => details.Roster[other].Club != member.Club));
        weight = Apply(weight, _actionFactors, 10, column, period != SchoolPeriod.Lunch);
        weight = Apply(weight, _actionFactors, 11, column, period != SchoolPeriod.BeforeClubs);
        weight = Apply(weight, _actionFactors, 13, column, !ready);
        weight = Apply(weight, _actionFactors, 19, column, details.Weekday == DayOfWeek.Sunday);
        weight = Apply(weight, _actionFactors, 47, column, social.HasTrait(seat, 5));
        weight = Apply(weight, _actionFactors, 49, column, social.HasTrait(seat, 7));
        weight = Apply(weight, _actionFactors, 50, column, social.HasTrait(seat, 8));
        weight = Apply(weight, _actionFactors, 51, column, social.HasTrait(seat, 9));
        weight = Apply(weight, _actionFactors, 52, column, social.HasTrait(seat, 10));
        weight = Apply(weight, _actionFactors, 54, column, social.HasTrait(seat, 12));
        weight = Apply(weight, _actionFactors, 55, column, social.HasTrait(seat, 13));
        weight = Apply(weight, _actionFactors, 57, column, social.HasTrait(seat, 14));
        weight = Apply(weight, _actionFactors, 58, column, social.HasTrait(seat, 15));
        weight = Apply(weight, _actionFactors, 62, column, social.HasTrait(seat, 19));
        weight = Apply(weight, _actionFactors, 63, column, social.HasTrait(seat, 20));
        weight = Apply(weight, _actionFactors, 65, column, social.HasTrait(seat, 21));
        weight = Apply(weight, _actionFactors, 66, column, social.HasTrait(seat, 22));
        weight = Apply(weight, _actionFactors, 67, column, social.HasTrait(seat, 23));
        weight = Apply(weight, _actionFactors, 68, column, !social.HasTrait(seat, 23) && ate);
        weight = Apply(weight, _actionFactors, 69, column, !social.HasTrait(seat, 23) && rested);
        weight = Apply(weight, _actionFactors, 71, column, social.HasTrait(seat, 24));
        weight = Apply(weight, _actionFactors, 76, column, social.HasTrait(seat, 27) && roster.Any(other =>
            social.Grade(other, 0) > social.Grade(seat, 0) && social.Grade(other, 1) > social.Grade(seat, 1)));
        if (action == 13 && social.HasTrait(seat, 28))
        {
            var loves = roster.Where(other => social.RelationshipLevel(seat, other, 0) == 0).ToArray();
            var hates = roster.Where(other => social.RelationshipLevel(seat, other, 3) < 2).ToArray();
            weight = Apply(weight, _actionFactors, 78, column, loves.Length > 0);
            weight = Apply(weight, _actionFactors, 79, column, loves.Any(other => roster.Any(third =>
                third != other && social.RelationshipLevel(other, third, 0) < 2)));
            weight = Apply(weight, _actionFactors, 80, column, loves.Any(other => roster.Any(third =>
                third != other && social.RelationshipLevel(third, other, 0) < 2)));
            weight = Apply(weight, _actionFactors, 81, column, hates.Length > 0);
            weight = Apply(weight, _actionFactors, 82, column, hates.Any(other => roster.Any(third =>
                third != other && social.RelationshipLevel(other, third, 0) == 0)));
        }
        weight = Apply(weight, _actionFactors, 83, column, social.HasTrait(seat, 29));
        weight = Apply(weight, _actionFactors, 88, column, social.HasTrait(seat, 32));
        if (action is 0 or 1)
        {
            int favoredMood = action == 0 ? 4 : 3;
            int firstRow = action == 0 ? 97 : 99;
            weight = Apply(weight, _actionFactors, firstRow, column,
                targets.Any(target => Mood(target.Seat, social) == favoredMood && Affinity(seat, target.Seat, social) == 0));
            weight = Apply(weight, _actionFactors, firstRow + 1, column,
                targets.Any(target => Mood(target.Seat, social) == favoredMood && Affinity(seat, target.Seat, social) < 2));
        }
        if (action is >= 5 and <= 7)
        {
            int grade = social.Grade(seat, action - 5);
            weight = Apply(weight, _actionFactors, 106 + (action - 5) * 2, column, grade >= 6);
            weight = Apply(weight, _actionFactors, 107 + (action - 5) * 2, column, grade < 3);
        }
        weight = Apply(weight, _actionFactors, 112, column, social.HasHistoryEvent(seat, 13, null, 2));
        weight = Apply(weight, _actionFactors, 113, column, social.HasHistoryEvent(seat, 15, null, 2));
        weight = Apply(weight, _actionFactors, 114, column, social.HasHistoryEvent(seat, 16, null, 2));
        weight = Apply(weight, _actionFactors, 115, column, social.HasHistoryEvent(seat, 10, null, 2) ||
            social.HasHistoryEvent(seat, 9, null, 2) || social.HasHistoryEvent(seat, 11, null, 2));
        weight = Apply(weight, _actionFactors, 116, column, social.HasHistoryEvent(seat, 7, null, 2));
        weight = Apply(weight, _actionFactors, 118, column, social.HasHistoryEvent(seat, 59, 1, null, -1, seat));
        weight = Apply(weight, _actionFactors, 119, column, social.HasHistoryEvent(seat, 59, 1, null, seat));
        weight = Apply(weight, _actionFactors, 120, column, social.HasHistoryEvent(seat, 60, 1, null, -1, seat));
        weight = Apply(weight, _actionFactors, 121, column, social.HasHistoryEvent(seat, 60, 1, null, seat));
        weight = Apply(weight, _actionFactors, 122, column, social.HasHistoryEvent(seat, 62, 1, null, -1, seat));
        weight = Apply(weight, _actionFactors, 123, column, social.HasHistoryEvent(seat, 61, 1, null, seat));
        weight = Apply(weight, _actionFactors, 124, column, social.HasHistoryEvent(seat, 63, 1, null, -1, seat));
        weight = Apply(weight, _actionFactors, 125, column, social.HasHistoryEvent(seat, 63, 1, null, seat));
        int week = Math.Max(details.CycleDay - 1, 0) / 7;
        if (week is 1 or 3 or 5)
            weight *= Factor(_actionFactors, 126 + (week - 1) / 2, column);
        int encouragement = action switch { >= 20 and <= 22 => action - 20, >= 53 and <= 55 => action - 53, _ => -1 };
        if (encouragement >= 0)
            weight = Apply(weight, _actionFactors, 135 + encouragement, column,
                social.HasDailyReceived(seat, 5 + encouragement, acceptedOnly: true));
        // Campus avatars currently display the ordinary uniform record, which is native outfit mode 0.
        weight *= Factor(_actionFactors, 138, column);
        weight = Apply(weight, _actionFactors, 143, column, period == SchoolPeriod.Evening &&
            social.History(seat, 33).Any(entry => entry.Class == 3));
        weight = Apply(weight, _actionFactors, 144, column, details.Weekday != DayOfWeek.Sunday &&
            period == SchoolPeriod.BeforeClass && social.HasHistoryEvent(seat, 32, null, 2));
        weight = Apply(weight, _actionFactors, 145, column, details.Weekday != DayOfWeek.Sunday &&
            period == SchoolPeriod.BeforeClass && social.History(seat, 33).Any(entry => entry.Class == 3));
        weight = Apply(weight, _actionFactors, 150, column, social.Virtue(seat) == 0);
        weight = Apply(weight, _actionFactors, 151, column, social.Virtue(seat) == 1);
        weight = Apply(weight, _actionFactors, 157, column, action == 13 && social.History(seat, 30).Any(entry =>
            entry.Value == 1 && entry.Seats.Length > 0 && (social.RelationshipLevel(seat, entry.Seats[0], 0) == 2 ||
                social.RelationshipLevel(seat, entry.Seats[0], 1) == 2)));
        int? clubRoom = SchoolSchedule.ActivityRoom(SchoolPeriod.ClubActivity, details, member);
        weight = Apply(weight, _actionFactors, 172, column, room == 4 + member.Gender || room == clubRoom);
        weight = Apply(weight, _actionFactors, 190, column, social.HasHistoryEvent(seat, 7, null, 1));
        weight = Apply(weight, _actionFactors, 193, column, social.HasHistoryEvent(seat, 56, null, 1));
        weight = Apply(weight, _actionFactors, 206, column,
            roster.Any(other => social.RelationshipLevel(seat, other, 3) < 2));
        weight = Apply(weight, _actionFactors, 207, column,
            roster.All(other => Affinity(seat, other, social) >= 2));
        weight = Apply(weight, _actionFactors, 234, column, period == SchoolPeriod.BeforeClass && visited);
        weight = Apply(weight, _actionFactors, 242, column, period == SchoolPeriod.BeforeClass && ready && !visited);
        weight = Apply(weight, _actionFactors, 243, column, period == SchoolPeriod.Lunch && !ready && !ate && room == 19);
        weight = Apply(weight, _actionFactors, 244, column, period == SchoolPeriod.BeforeClubs && ready && !rested);
        weight = Apply(weight, _actionFactors, 245, column, period == SchoolPeriod.BeforeClubs && !ready && !rested);
        weight = Apply(weight, _actionFactors, 247, column, period == SchoolPeriod.BeforeClubs && !ready && room is 28 or 29 or 32);
        weight = Apply(weight, _actionFactors, 248, column, period == SchoolPeriod.Evening && !ready && room == clubRoom &&
            (uint)member.Club < details.Clubs.Count && details.Clubs[member.Club].Category < 5);
        if (action == 23)
        {
            weight = Apply(weight, _actionFactors, 129, column, social.HasHistoryEvent(seat, 57, null, 2, -1, seat));
            weight = Apply(weight, _actionFactors, 131, column, IsOwnChangingRoom(room, member.Gender));
        }
        if (action == 31)
        {
            weight *= Factor(_actionFactors, 21, column);
            weight = Apply(weight, _actionFactors, 134, column, roster.Any(other =>
                social.StoredConversation(seat, other, 31, sent: true).Acceptances > 0 ||
                social.StoredConversation(seat, other, 32, sent: false).Acceptances > 0));
            int virtue = social.Virtue(seat);
            if (virtue is >= 2 and <= 4)
                weight *= Factor(_actionFactors, 150 + virtue, column);
            bool lovesAnyone = roster.Any(other => social.RelationshipLevel(seat, other, 0) == 0);
            weight = Apply(weight, _actionFactors, 204, column, lovesAnyone);
            weight = Apply(weight, _actionFactors, 205, column, roster.Any(other => social.RelationshipLevel(seat, other, 0) == 1));
            weight = Apply(weight, _actionFactors, 237, column, social.HasTrait(seat, 5) && !lovesAnyone);
            weight = Apply(weight, _actionFactors, 246, column, ready);
        }
        if (action == 41)
            weight = ConfessionActionWeight(weight, column, seat, roster, social);
        if (CampusSocialState.IsEncounterConversation(action))
            weight = EncounterActionWeight(weight, column, action, seat, room, mood, details, subjects, social);
        if (action is 81 or 82)
            weight = SpecialAttackActionWeight(weight, column, period, seat, social);
        return Apply(weight, _actionFactors, 256, column, mood == 4);
    }

    private float RecipientWeight(int action, int column, int seat, NpcCandidate target, int? recipientOfTopic,
        SchoolPeriod period, int mood, ClassData details, CampusSocialState social)
    {
        int recipient = target.Seat;
        var actor = details.Roster[seat];
        var member = details.Roster[recipient];
        if (action == 4 && !social.HasApologyCause(seat, recipient))
            return 0;
        int love = social.RelationshipLevel(seat, recipient, 0);
        int like = social.RelationshipLevel(seat, recipient, 1);
        int dislike = social.RelationshipLevel(seat, recipient, 2);
        int hate = social.RelationshipLevel(seat, recipient, 3);
        int recipientMood = Mood(recipient, social);
        int basis = love == 0 ? 2 : like == 0 ? 3 : love == 1 ? 4 : like == 1 ? 5 : hate < 2 ? 6 : dislike <= 1 ? 7 : 8;
        float weight = Factor(_targetFactors, 0, column) * Factor(_targetFactors, basis, column);
        if (action is 81 or 82)
            weight = SpecialAttackRecipientWeight(weight, column, recipient, social);
        if (action == 61)
            return IntroductionTargetWeight(weight, column, seat, target, recipientOfTopic, details, social, love, like, dislike, hate);
        weight = Apply(weight, _targetFactors, 13, column, social.HasOpinionFlag(seat, recipient, 6));
        for (int row = 15; row <= 18; row++)
            weight = Apply(weight, _targetFactors, row, column, social.HasOpinionFlag(seat, recipient, 0x3a + row - 15));
        weight = Apply(weight, _targetFactors, 19, column, love != 0 && social.History(seat, 66)
            .Any(entry => entry.Value > 0 && entry.Matches(recipient, seat, -1)));
        weight = Apply(weight, _targetFactors, 20, column, social.HasHistoryEvent(seat, 65, 1, 2, -1, seat, recipient));
        weight = Apply(weight, _targetFactors, 21, column, recipientMood != 4);
        weight = Apply(weight, _targetFactors, 22, column, recipientMood != 3);
        weight = Apply(weight, _targetFactors, 23, column, actor.Club != member.Club);
        weight = Apply(weight, _targetFactors, 25, column, target.Room == 19);
        weight = Apply(weight, _targetFactors, 26, column, social.HasHistorySeat(seat, 37, 2, recipient));
        weight = Apply(weight, _targetFactors, 27, column, social.HasHistorySeat(seat, 38, 2, recipient));
        weight = Apply(weight, _targetFactors, 31, column, social.HasHistorySeat(seat, 20, 2, recipient));
        bool lover = social.HasLover(seat, recipient);
        weight *= Factor(_targetFactors, lover ? 32 : 33, column);
        weight = Apply(weight, _targetFactors, 51, column, social.History(seat, 71)
            .Any(entry => entry.Class < 2 && entry.Value > 3 && entry.Matches(recipient, -1, -1)));
        if (weight <= 0)
            return 0;

        var others = details.Roster.Keys.Where(other => other != seat && other != recipient);
        weight = Apply(weight, _targetFactors, 54, column,
            social.HasTrait(seat, 0) && social.HasHistoryEvent(seat, 70, null, 2, recipient));
        weight = Apply(weight, _targetFactors, 57 + member.Gender, column,
            social.HasTrait(seat, 2 + member.Gender) && love != 0 && like != 0);
        weight = Apply(weight, _targetFactors, 59, column,
            social.HasTrait(seat, 4) && social.RelationshipLevel(recipient, seat, 0) < 2);
        weight = Apply(weight, _targetFactors, 60, column, social.HasTrait(seat, 4) &&
            social.RelationshipLevel(recipient, seat, 0) == 0 && others.Any(other => social.HasLover(recipient, other)));
        weight = Apply(weight, _targetFactors, 67, column,
            social.HasTrait(seat, 8) && like == 0 && social.RelationshipLevel(recipient, seat, 1) == 0);
        weight = Apply(weight, _targetFactors, 68, column,
            social.HasTrait(seat, 8) && love == 0 && social.RelationshipLevel(recipient, seat, 0) == 0);
        weight = Apply(weight, _targetFactors, 69, column, social.HasTrait(seat, 9) && mood == 0);
        weight = Apply(weight, _targetFactors, 70, column, social.HasTrait(seat, 10) && social.Sociability(recipient) > 2);
        weight = Apply(weight, _targetFactors, 71, column, social.HasTrait(seat, 11) && others.Any(other =>
            social.RelationshipLevel(seat, other, 0) == 0 && social.RelationshipLevel(other, recipient, 0) < 2));
        weight = Apply(weight, _targetFactors, 72, column,
            social.HasTrait(seat, 26) && Affinity(recipient, seat, social) > 1);
        weight = Apply(weight, _targetFactors, 73, column, social.HasTrait(seat, 13) && recipientMood == 6 &&
            OrientationPair(seat, actor.Gender == member.Gender, social) >= 0);
        weight = Apply(weight, _targetFactors, 74, column, social.HasTrait(seat, 14) && !social.History(recipient, 45).Any());
        weight = Apply(weight, _targetFactors, 75, column, social.HasTrait(seat, 15) && recipientMood is 7 or 8);
        weight = Apply(weight, _targetFactors, 77, column, social.HasTrait(seat, 11) && others.Any(other =>
            social.RelationshipLevel(seat, other, 1) < 2 && social.RelationshipLevel(other, recipient, 1) < 2));
        weight = Apply(weight, _targetFactors, 79, column, social.HasTrait(seat, 19));
        if (social.HasTrait(seat, 20))
        {
            weight = Apply(weight, _targetFactors, 81, column, others.Any(other =>
                social.RelationshipLevel(seat, other, 1) < 2 && social.RelationshipLevel(recipient, other, 1) > 1));
            weight = Apply(weight, _targetFactors, 82, column, others.Any(other =>
                social.RelationshipLevel(seat, other, 1) < 2 && social.RelationshipLevel(other, recipient, 0) == 0));
        }
        weight = Apply(weight, _targetFactors, 83, column, Enumerable.Range(5, 5).Any(id => social.HasDailyReceived(recipient, id)));
        weight = Apply(weight, _targetFactors, 84, column, social.HasTrait(seat, 21) && others.Any(other =>
            social.RelationshipLevel(recipient, other, 3) < 2 && social.RelationshipLevel(other, recipient, 3) < 2));
        weight = Apply(weight, _targetFactors, 86, column, social.HasTrait(seat, 23) &&
            period == SchoolPeriod.Lunch && !social.HasGroupCompletion(recipient, 56));
        weight = Apply(weight, _targetFactors, 87, column, social.HasTrait(seat, 23) &&
            !social.HasGroupCompletion(recipient, 57));
        weight = Apply(weight, _targetFactors, 89, column,
            social.HasTrait(seat, 24) && !details.Roster.Keys.Any(other => social.HasLover(recipient, other)));
        weight = Apply(weight, _targetFactors, 90, column,
            social.HasTrait(seat, 24) && love < 2 && social.HasOtherLover(recipient, seat));
        weight = Apply(weight, _targetFactors, 91, column, social.HasTrait(seat, 25) && lover);
        if (action is >= 10 and <= 14 && social.HasTrait(seat, 28))
        {
            weight = Apply(weight, _targetFactors, 98, column, social.HasTrait(recipient, 31));
            weight = Apply(weight, _targetFactors, 99, column, love == 0);
            weight = Apply(weight, _targetFactors, 100, column, love == 0 && others.Any(other =>
                social.RelationshipLevel(other, recipient, 0) < 2));
            weight = Apply(weight, _targetFactors, 101, column, love == 0 && others.Any(other =>
                social.RelationshipLevel(recipient, other, 0) == 0));
            weight = Apply(weight, _targetFactors, 102, column, hate < 2);
            weight = Apply(weight, _targetFactors, 103, column, hate < 2 && others.Any(other =>
                social.RelationshipLevel(other, recipient, 0) == 0));
            if (weight > 0 && Factor(_targetFactors, 104, column) != 1 && actor.Gender == 1 && member.Gender == 1 &&
                OrientationPair(seat, true, social) >= 0)
            {
                int partnerCount = StrongLoveCount(recipient);
                weight = Apply(weight, _targetFactors, 104, column,
                    details.Roster.Keys.All(other => StrongLoveCount(other) <= partnerCount));
            }
        }
        weight = Apply(weight, _targetFactors, 105, column, social.HasTrait(seat, 29) &&
            social.Grade(seat, 0) < social.Grade(recipient, 0) && social.Grade(seat, 1) < social.Grade(recipient, 1));
        weight = Apply(weight, _targetFactors, 106, column, social.HasTrait(seat, 28) && actor.Club == member.Club &&
            social.Grade(seat, 2) < social.Grade(recipient, 2));
        weight = Apply(weight, _targetFactors, 109, column, social.HasTrait(seat, 31) && social.HasTrait(recipient, 28));
        weight = Apply(weight, _targetFactors, 115, column, social.HasTrait(recipient, 38));
        int playerSeat = details.PlayerSeat;
        if (Factor(_targetFactors, 116, column) != 1 && actor.Gender == 0 &&
            details.Roster.TryGetValue(playerSeat, out var player) && player.Gender == 0 &&
            OrientationPair(seat, actor.Gender == member.Gender, social) >= 0 &&
            (social.HasTrait(seat, 4) || social.HasTrait(seat, 27) || social.HasTrait(seat, 28)))
        {
            var mostNoted = social.History(playerSeat, 1).Where(entry => entry.Value > 2 && entry.Seats.Length > 0)
                .MaxBy(entry => entry.Value);
            weight = Apply(weight, _targetFactors, 116, column, mostNoted?.Seats[0] == recipient);
        }
        weight = Apply(weight, _targetFactors, 121, column, action == 9 && seat == 24 &&
            Enumerable.Range(0, ClassSaves.SeatCount).Any(other => other != seat && social.HasStatusSeatFlag(recipient, other)));
        weight = Apply(weight, _targetFactors, 122, column, action == 8 && seat == 24 &&
            (social.HasDailyAcceptedSent(recipient, 34) || social.HasDailyAcceptedReceived(recipient, 34)));
        weight = Apply(weight, _targetFactors, 124, column, actor.Club == member.Club);
        bool needsAdvice = social.HasHistoryEvent(recipient, 30, null, 2) ||
            social.HasHistoryEvent(recipient, 23, null, 2) || social.HasHistoryEvent(recipient, 25, null, 2);
        weight = Apply(weight, _targetFactors, 148, column,
            details.Roster.Keys.Any(other => social.RelationshipLevel(recipient, other, 3) < 2));
        weight = Apply(weight, _targetFactors, 149, column, !needsAdvice);
        weight = Apply(weight, _targetFactors, 150, column,
            !Enumerable.Range(0, ClassSaves.SeatCount).Any(other => social.HasStatusSeatFlag(recipient, other)) &&
            !Enumerable.Range(45, 3).Any(id => social.HasDailyAcceptedSent(recipient, id)));
        weight = Apply(weight, _targetFactors, 151, column, needsAdvice);
        weight = Apply(weight, _targetFactors, 152, column, needsAdvice);
        weight = Apply(weight, _targetFactors, 159, column, social.HasHistoryEvent(seat, 62, null, null, -1, seat, recipient));
        if (action is >= 5 and <= 7)
        {
            int gradeKind = action - 5;
            bool lower = social.Grade(recipient, gradeKind) < social.Grade(seat, gradeKind);
            weight = Apply(weight, _targetFactors, 117 + gradeKind, column, lower && seat == 24);
            weight = Apply(weight, _targetFactors, 143 + gradeKind * 2, column, lower);
        }
        if (action is >= 20 and <= 22)
        {
            int kind = action - 20;
            weight = Apply(weight, _targetFactors, 172 + kind, column, social.HasDailyReceived(seat, 5 + kind, recipient));
            weight = Apply(weight, _targetFactors, 175 + kind, column, HistoryClassThree(34 + kind));
            weight = Apply(weight, _targetFactors, 178 + kind, column,
                social.Grade(seat, kind) <= social.Grade(recipient, kind));
        }
        weight = Apply(weight, _targetFactors, 185, column, actor.Club == member.Club);
        if (action is >= 24 and <= 26)
            weight = Apply(weight, _targetFactors, 187 + action - 24, column, HistoryClassThree(action == 24 ? 32 : action + 12));
        weight *= Factor(_targetFactors, 196, column);
        weight = Apply(weight, _targetFactors, 199, column, social.HasHistorySeat(seat, 18, 2, recipient));
        weight = Apply(weight, _targetFactors, 261, column, social.HasHistoryEvent(seat, 23, -1, 2, -1, recipient) ||
            social.HasHistoryEvent(seat, 25, -1, 2, -1, recipient));
        if (recipientOfTopic is { } listener)
        {
            weight = Apply(weight, _targetFactors, 272, column, social.HasStatusSeatFlag(recipient, listener));
            weight = Apply(weight, _targetFactors, 275, column, social.HasLover(recipient, listener));
            weight = Apply(weight, _targetFactors, 276, column, Affinity(recipient, listener, social) < 2);
        }
        weight = Apply(weight, _targetFactors, 284, column, seat != recipient && social.HasStatusSeatFlag(seat, recipient));
        weight = Apply(weight, _targetFactors, 285, column, recipient == 24);
        if (action == 23)
            weight = MassageRecipientWeight(weight, column, seat, target, details, social, love);
        if (action == 31)
            weight = HomeStudyRecipientWeight(weight, column, seat, target, details, social, love, lover);
        if (action == 41)
            weight = ConfessionRecipientWeight(weight, column, seat, target, details, social, love, lover);
        bool encounter = CampusSocialState.IsEncounterConversation(action);
        if (encounter)
            weight = EncounterRecipientWeight(weight, column, action, seat, target, details, social, love, lover);
        int refusals = social.RecentRefusals(seat, recipient, action);
        int attemptWeightCount = encounter || action == 41 ? social.RecentAttempts(seat, recipient, action) :
            social.RecentAcceptances(seat, recipient, action);
        weight = Apply(weight, _targetFactors, 292, column, refusals > 0);
        weight = Apply(weight, _targetFactors, 300, column, social.HasTrait(seat, 5) &&
            social.RelationshipCount(seat, recipient, 0) < social.RelationshipCount(seat, recipient, 3));
        weight = Apply(weight, _targetFactors, 304, column, period == SchoolPeriod.BeforeClass &&
            UniformReady(recipient, period, details) && !HasVisitedClassroom(recipient, target.Room));
        weight = Apply(weight, _targetFactors, 307, column, social.History(seat, 71).Any(entry =>
            entry.Class < 2 && entry.Value > 2 && entry.Matches(recipient, -1, -1)) ||
            social.History(seat, 25).Concat(social.History(seat, 23)).Count(entry =>
                entry.Class < 2 && entry.Value == -1 && entry.Matches(recipient, -1, -1)) > 2);
        weight = Apply(weight, _targetFactors, 311, column, target.Room == 17);
        weight = Apply(weight, _targetFactors, 337, column, social.Virtue(recipient) < 2);
        weight = Apply(weight, _targetFactors, 339, column, actor.Gender != member.Gender && social.HasTrait(recipient, 4));
        weight = Apply(weight, _targetFactors, 340, column, social.HasTrait(recipient, 13));
        weight = Apply(weight, _targetFactors, 341, column,
            social.HasTrait(recipient, 14) || social.HasTrait(recipient, 29) || social.HasTrait(recipient, 21));
        weight = Apply(weight, _targetFactors, 342, column, social.HasTrait(recipient, 23));
        weight = Apply(weight, _targetFactors, 345, column,
            details.Roster.Keys.Any(other => social.HasOpinionFlag(other, recipient, 0x3e)));
        weight = Apply(weight, _targetFactors, 349, column, social.HasHistorySeat(seat, 80, 1, recipient));
        weight = Apply(weight, _targetFactors, 350, column, social.HasHistorySeat(recipient, 69, 1, seat));
        weight = Apply(weight, _targetFactors, 351, column, refusals >= 2);
        weight = Apply(weight, _targetFactors, 352, column, actor.Gender == member.Gender && social.HasTrait(recipient, 6));
        weight = Apply(weight, _targetFactors, 353, column, attemptWeightCount > 0);
        return Apply(weight, _targetFactors, 354, column, attemptWeightCount >= 2);

        bool HistoryClassThree(int type) => social.History(seat, type)
            .Any(entry => entry.Class == 3 && entry.Seats.Contains((byte)recipient));

        int StrongLoveCount(int owner) => details.Roster.Keys.Count(other => other != owner &&
            social.RelationshipLevel(owner, other, 0) == 0);
    }

    private float MassageRecipientWeight(float weight, int column, int seat, NpcCandidate target, ClassData details,
        CampusSocialState social, int love)
    {
        // 57E960 biases the selection toward recent massage partners and people in their activity room.
        int recipient = target.Seat;
        if (social.HasTrait(seat, 26) && love < 2)
        {
            var (highest, previous) = LoveRanks(seat, recipient, details, social);
            weight = Apply(weight, _targetFactors, 92, column, highest);
            weight = Apply(weight, _targetFactors, 93, column, previous);
        }
        weight = Apply(weight, _targetFactors, 181, column, social.HasHistoryEvent(seat, 57, null, 2, recipient));
        weight = Apply(weight, _targetFactors, 182, column, social.History(seat, 57).Any(entry =>
            entry.Class == 3 && entry.Value > 1 && entry.Matches(seat)));
        weight = Apply(weight, _targetFactors, 186, column, IsOwnChangingRoom(target.Room, details.Roster[recipient].Gender) ||
            target.Room == SchoolSchedule.ClubRoom(recipient, details));
        return Apply(weight, _targetFactors, 218, column, social.History(seat, 12).Any(entry =>
            entry.Class < 3 && entry.Seats.Length >= 2 &&
            (entry.Seats[0] == recipient && social.RelationshipLevel(seat, entry.Seats[1], 0) == 0 ||
             entry.Seats[1] == recipient && social.RelationshipLevel(seat, entry.Seats[0], 0) == 0)));
    }

    private static bool IsOwnChangingRoom(int room, int gender) => room == 4 + gender || room == 6 + gender;

    private static (bool Highest, bool Previous) LoveRanks(int seat, int recipient, ClassData details, CampusSocialState social)
    {
        int maximum = -1;
        int previous = -1;
        foreach (int other in details.Roster.Keys.Where(other => other != seat).Order())
        {
            int count = social.RelationshipCount(seat, other, 0);
            if (count <= maximum)
                continue;
            previous = maximum;
            maximum = count;
        }
        int current = social.RelationshipCount(seat, recipient, 0);
        return (current == maximum, current == previous);
    }

    private float HomeStudyRecipientWeight(float weight, int column, int seat, NpcCandidate target, ClassData details,
        CampusSocialState social, int love, bool lover)
    {
        int recipient = target.Seat;
        bool sameGender = details.Roster[seat].Gender == details.Roster[recipient].Gender;
        int orientation = OrientationPair(seat, sameGender, social);
        int virtue = social.Virtue(seat);
        bool singleMinded = social.HasTrait(seat, 25);
        var history = social.HomeStudyTargetState(seat, recipient);
        var others = details.Roster.Keys.Where(other => other != seat).Order().ToArray();
        var (highestLove, previousLove) = LoveRanks(seat, recipient, details, social);
        bool negativeDominates = false;
        if (virtue <= 1)
        {
            int[] counts = Enumerable.Range(0, 4).Select(axis => social.RelationshipCount(seat, recipient, axis)).ToArray();
            int maximum = counts.Max();
            negativeDominates = counts.Any(count => count > 0 && count < maximum) &&
                (counts[3] == maximum || virtue == 1 && counts[2] == maximum);
        }

        // These 57E960 predicates all set zero-weight gates in the shipped column for action 31.
        if (orientation < 0 || history.HasAgreement || social.HasHistorySeat(seat, 49, 2, recipient))
            return 0;
        if (negativeDominates || virtue == 2 && love > 1 || virtue == 3 && love != 0 ||
            virtue == 4 && (!lover || love != 0 || !highestLove))
            return 0;
        bool rivalLover = social.HasOtherLover(recipient, seat);
        if (singleMinded && (!lover && others.Any(other => social.HasLover(seat, other)) || love >= 2 || !highestLove) ||
            virtue > 2 && rivalLover || social.HasTrait(seat, 5) && love != 0)
            return 0;

        if (social.HasTrait(seat, 26) && love < 2)
        {
            weight = Apply(weight, _targetFactors, 92, column, highestLove);
            weight = Apply(weight, _targetFactors, 93, column, previousLove);
        }
        weight = Apply(weight, _targetFactors, 194, column, social.History(seat, 42).Any(entry =>
            entry.Class == 3 && entry.Seats.Contains((byte)recipient)));
        if (virtue is >= 2 and <= 4 && history.DaysLovers < (virtue == 4 ? 5 : virtue - 1) && history.PairCount == 0)
            weight *= Factor(_targetFactors, 219 + virtue, column);
        weight = Apply(weight, _targetFactors, 224, column, history.Compatibility is >= 400 and < 700);
        weight = Apply(weight, _targetFactors, 225, column, history.Compatibility >= 700);
        weight = Apply(weight, _targetFactors, 290, column, virtue == 2 && rivalLover);
        weight = Apply(weight, _targetFactors, 312, column, social.StoredConversation(seat, recipient, 31, sent: true).Refusals > 0);
        return Apply(weight, _targetFactors, 319, column, orientation == 0);
    }

    // 55E4C0 and 4EC590 mark the teacher, Sunday, and actors already wearing the period's expected outfit ready.
    // The campus renderer equips wardrobe record 0. Periods 4 and 6 expect the activity outfits instead.
    private static bool UniformReady(int seat, SchoolPeriod period, ClassData details) =>
        seat == 24 || details.Weekday == DayOfWeek.Sunday || period == SchoolPeriod.Evening ||
        period == SchoolPeriod.BeforeClass && (details.Weekday != DayOfWeek.Saturday || details.CycleDay != 42);
}
