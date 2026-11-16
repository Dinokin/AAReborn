internal sealed partial class NpcPlanner
{
    private const int OrdinaryHistoryPopularityGap = 4;
    private const int OrdinaryHistoryHighPopularityTier = 4;
    private const int OrdinaryHistoryMiddleGrade = 4;
    private const int OrdinaryHistoryHighGrade = 7;
    private const int OrdinaryHistoryUpperClubMinimum = 5;
    private const int OrdinaryHistoryClubLimit = 8;
    private const int OrdinaryHistoryShortLoverDelay = 2;
    private const int OrdinaryHistoryLongLoverDelay = 5;
    private const int OrdinaryHistoryMediumCompatibility = 400;
    private const int OrdinaryHistoryHighCompatibility = 700;
    private const int OrdinaryHistoryAffectionCount = 4;
    private const int OrdinaryHistoryDayClass = 3;
    private const int OrdinaryHistoryAxisCount = 4;
    private const int OrdinaryHistoryStrongValueBoundary = 199;

    // Remaining directly represented history/reservation predicates in57E960.
    // These flags are independent of the selected05_03 coefficient column.
    private void EmitOrdinaryHistoryFlags(
        SortedSet<int> flags,
        int action,
        int seat,
        NpcCandidate target,
        int? listener,
        CampusPeriod period,
        ClassData details,
        CampusSocialState social)
    {
        int recipient = target.Seat;
        int love = social.RelationshipLevel(seat, recipient, 0);
        int like = social.RelationshipLevel(seat, recipient, 1);
        bool lover = social.HasLover(seat, recipient);
        var roster = details.Roster.Keys;
        var matrixSeats = Enumerable.Range(0, ClassSaves.SeatCount);
        var (highest, previous) = LoveRanks(
            seat,
            recipient,
            details,
            social);
        int tier = social.IntroductionPopularityTier(recipient);
        int highestTier = 0;
        int secondTier = 0;
        foreach (int other in roster.Order())
        {
            int current = social.IntroductionPopularityTier(other);
            if (highestTier < current)
            {
                highestTier = current;
            }

            if (secondTier < current && current < highestTier)
            {
                secondTier = current;
            }
        }
        bool row30Applies = social.HasDatePromise(seat, recipient);

        Multiply(30, row30Applies);
        bool row53Applies = !social.HasOrdinaryReservationTo(seat, recipient);

        Multiply(53, row53Applies);
        bool row55Applies = social.HasTrait(seat, 1) && HasPrimaryAxis(
            social,
            seat,
            recipient,
            1) &&
            roster.All(
                other => other == seat || social.RelationshipCount(seat, other, 1) <= social.RelationshipCount(seat, recipient, 1));

        Multiply(55, row55Applies);
        bool row56Applies = social.HasTrait(seat, 1) && like == 0 && social.RelationshipLevel(seat, recipient, 3) < 2;

        Multiply(56, row56Applies);
        bool row61Applies = social.HasTrait(seat, 5) && (HasPrimaryAxis(
            social,
            seat,
            recipient,
            0) || HasPrimaryAxis(
                social,
                seat,
                recipient,
                3)) &&
            (HasSecondaryAxis(
                social,
                recipient,
                seat,
                0) || HasSecondaryAxis(
                    social,
                    recipient,
                    seat,
                    3));

        Multiply(61, row61Applies);
        int computedSeat = seat;
        bool computedSameGender = details.Roster[seat].Gender == details.Roster[recipient].Gender;
        int orientation = OrientationPair(computedSeat, computedSameGender, social);
        bool row65Applies = social.HasTrait(seat, 7) && orientation < 1 && tier == highestTier;

        Multiply(65, row65Applies);
        bool row66Applies = social.HasTrait(seat, 7) && orientation >= 0 && (tier == highestTier || tier == secondTier);

        Multiply(66, row66Applies);
        bool row76Applies = social.HasTrait(seat, 16) && Mood(seat, social) == Mood(recipient, social);

        Multiply(76, row76Applies);
        bool row78Applies = social.HasTrait(seat, 18) && details.Roster[seat].Gender == 1 && details.Roster[recipient].Gender == 0;

        Multiply(78, row78Applies);
        bool row85Applies = social.HasTrait(seat, 22) && social.HasTrait(recipient, 22);

        Multiply(85, row85Applies);
        bool row88Applies = social.HasTrait(seat, 23) && !social.HasPeriodEventCompletion(recipient, 39);

        Multiply(88, row88Applies);
        bool row95Applies = new[]
            {
                30,
                25,
                23
            }.Any(
                type => social.History(seat, type).Any(
                    entry => entry.Value == 1 && OrdinaryHistoryIncludesSeat(entry, recipient)));

        Multiply(95, row95Applies);
        bool sameGender = details.Roster[seat].Gender == details.Roster[recipient].Gender;
        bool row96Applies = social.HasTrait(seat, 27) && sameGender && social.IntroductionPopularityTier(seat) < social.IntroductionPopularityTier(recipient);

        Multiply(96, row96Applies);
        bool row97Applies = social.HasTrait(seat, 27) && sameGender && social.Grade(seat, 0) < social.Grade(recipient, 0) && social.Grade(seat, 1) < social.Grade(recipient, 1);

        Multiply(97, row97Applies);
        bool row107Applies = social.HasTrait(seat, 30) && HasPrimaryAxis(
            social,
            seat,
            recipient,
            2);

        Multiply(107, row107Applies);
        bool row108Applies = social.HasTrait(seat, 28) && HasPrimaryAxis(
            social,
            recipient,
            seat,
            2);

        Multiply(108, row108Applies);
        bool row137Applies = social.IntroductionPopularityTier(seat) <= tier - OrdinaryHistoryPopularityGap;

        Multiply(137, row137Applies);
        bool row155Applies = social.History(seat, 62).Any(
            entry => entry.Value == 1 && entry.Seats.Length >= 3 && entry.Seats[1] == seat && Affinity(seat, entry.Seats[2], social) < 2);

        Multiply(155, row155Applies);
        bool row183Applies = social.HasHistoryEvent(
            seat,
            57,
            null,
            2,
            -1,
            recipient);

        Multiply(183, row183Applies);
        bool row181Applies = social.HasHistoryEvent(
            seat,
            57,
            null,
            2,
            recipient);

        Multiply(181, row181Applies);
        bool row182Applies = social.History(seat, 57).Any(
            entry => entry.Class == OrdinaryHistoryDayClass && entry.Value > 1 && entry.Matches(seat));

        Multiply(182, row182Applies);
        bool row186Applies = IsOwnChangingRoom(target.Room, details.Roster[recipient].Gender) || target.Room == CampusSchedule.ClubRoom(seat, details);

        Multiply(186, row186Applies);
        bool row184Applies = social.History(seat, 57).Any(
            entry => entry.Class == OrdinaryHistoryDayClass && entry.Value > 1 && entry.Matches(-1, seat));

        Multiply(184, row184Applies);
        bool row190Applies = social.History(seat, 33).Any(
            entry => entry.Class == OrdinaryHistoryDayClass && OrdinaryHistoryIncludesSeat(entry, recipient));

        Multiply(190, row190Applies);
        bool row194Applies = social.History(seat, 42).Any(
            entry => entry.Class == OrdinaryHistoryDayClass && OrdinaryHistoryIncludesSeat(entry, recipient));

        Multiply(194, row194Applies);
        foreach (var rule in new[]
        {
            (191, 40),
            (192, 39),
            (193, 41),
            (195, 43)
        })
        {
            int coefficientRow = rule.Item1;
            bool coefficientApplies = social.History(seat, rule.Item2).Any(
                entry => entry.Class == OrdinaryHistoryDayClass && OrdinaryHistoryIncludesSeat(entry, recipient));

            Multiply(coefficientRow, coefficientApplies);
        }

        bool row200Applies = social.DailyConversation(recipient, seat, (int)CampusAction.Insult).Acceptances != 0;

        Multiply(200, row200Applies);
        var actor = details.Roster[seat];
        var member = details.Roster[recipient];
        int category = (uint)actor.Club < details.Clubs.Count ? details.Clubs[actor.Club].Category : 0;
        int otherCategory = (uint)member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        if (actor.Club != member.Club)
        {
            bool row204Applies = category < OrdinaryHistoryUpperClubMinimum && social.Grade(recipient, 1) < OrdinaryHistoryMiddleGrade;

            Multiply(204, row204Applies);
            bool row205Applies = category is >= OrdinaryHistoryUpperClubMinimum and < OrdinaryHistoryClubLimit && social.Grade(recipient, 0) < OrdinaryHistoryMiddleGrade;

            Multiply(205, row205Applies);
            bool row206Applies = category < OrdinaryHistoryUpperClubMinimum && social.Grade(recipient, 1) is >= OrdinaryHistoryMiddleGrade and < OrdinaryHistoryHighGrade;

            Multiply(206, row206Applies);
            bool row207Applies = category is >= OrdinaryHistoryUpperClubMinimum and < OrdinaryHistoryClubLimit && social.Grade(recipient, 0) is >= OrdinaryHistoryMiddleGrade and < OrdinaryHistoryHighGrade;

            Multiply(207, row207Applies);
            bool row208Applies = category < OrdinaryHistoryUpperClubMinimum && social.Grade(recipient, 1) >= OrdinaryHistoryHighGrade;

            Multiply(208, row208Applies);
            bool row209Applies = category is >= OrdinaryHistoryUpperClubMinimum and < OrdinaryHistoryClubLimit && social.Grade(recipient, 0) >= OrdinaryHistoryHighGrade;

            Multiply(209, row209Applies);
            bool row210Applies = category == otherCategory;

            Multiply(210, row210Applies);
            bool row211Applies = category == 7 && category == otherCategory && roster.Count(
                other => details.Roster[other].Club == actor.Club) < roster.Count(
                    other => details.Roster[other].Club == member.Club);

            Multiply(211, row211Applies);
            bool row212Applies = roster.Count(
                other => details.Roster[other].Club == member.Club) == 1;

            Multiply(212, row212Applies);
        }
        bool row201Applies = social.History(seat, 30).Any(
            entry => entry.Value != 0 && (entry.Matches(recipient) || entry.Matches(-1, recipient)));

        Multiply(201, row201Applies);
        if (action is not ((int)CampusAction.AskToShow or (int)CampusAction.ForceEncounter))
        {
            bool row203Applies = social.History(seat, 66).Any(
                entry => entry.Value > 0 && entry.Matches(seat, recipient));

            Multiply(203, row203Applies);
        }

        bool row213Applies = !Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => (social.OrdinaryMatrixLevel(recipient, other, 0) < 2 || social.OrdinaryMatrixLevel(recipient, other, 1) < 2) &&
                (social.OrdinaryMatrixLevel(other, recipient, 0) < 2 || social.OrdinaryMatrixLevel(other, recipient, 1) < 2));

        Multiply(213, row213Applies);
        bool row214Applies = Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => (social.OrdinaryMatrixLevel(recipient, other, 2) == 0 || social.OrdinaryMatrixLevel(recipient, other, 3) == 0) &&
            (social.OrdinaryMatrixLevel(other, recipient, 2) == 0 || social.OrdinaryMatrixLevel(other, recipient, 3) == 0));

        Multiply(214, row214Applies);
        // 581DB5/581EFE load EAX15/2D immediately before the51C8C0 calls.
        bool row215Applies = social.HasHistorySeat(
            seat,
            21,
            int.MaxValue,
            recipient);

        Multiply(215, row215Applies);
        bool row216Applies = love == 0 && highest;

        Multiply(216, row216Applies);
        bool row217Applies = love == 0 && social.HasOtherDatePromise(recipient, seat);

        Multiply(217, row217Applies);
        foreach (var rule in new[]
        {
            (218, 12),
            (219, 9)
        })
        {
            int coefficientRow2 = rule.Item1;
            bool coefficientApplies2 = social.History(seat, rule.Item2).Any(
                entry => entry.Class < OrdinaryHistoryDayClass && entry.Seats.Length >= 2 &&
                (entry.Seats[0] == recipient && social.OrdinaryMatrixLevel(seat, entry.Seats[1], 0) == 0 || entry.Seats[1] == recipient && social.OrdinaryMatrixLevel(seat, entry.Seats[0], 0) == 0));

            Multiply(coefficientRow2, coefficientApplies2);
        }

        bool row220Applies = social.HasHistorySeat(
            seat,
            45,
            int.MaxValue,
            recipient);

        Multiply(220, row220Applies);
        var pairState = social.EncounterTargetState(seat, recipient);
        int virtue = social.Virtue(seat);
        bool row221Applies = virtue == 2 && pairState.DaysLovers == 0 && pairState.PairCount == 0;

        Multiply(221, row221Applies);
        bool row222Applies = virtue == 3 && pairState.DaysLovers < OrdinaryHistoryShortLoverDelay && pairState.PairCount == 0;

        Multiply(222, row222Applies);
        bool row223Applies = virtue == 4 && pairState.DaysLovers < OrdinaryHistoryLongLoverDelay && pairState.PairCount == 0;

        Multiply(223, row223Applies);
        bool row224Applies = pairState.Compatibility is >= OrdinaryHistoryMediumCompatibility and < OrdinaryHistoryHighCompatibility;

        Multiply(224, row224Applies);
        bool row225Applies = pairState.Compatibility >= OrdinaryHistoryHighCompatibility;

        Multiply(225, row225Applies);
        for (int kind = 0; kind < OrdinaryHistoryAffectionCount; kind++)
        {
            int coefficientRow3 = 226 + kind;
            int affectionAction = (int)CampusAction.Caress + kind;
            bool coefficientApplies3 = social.DailyConversation(recipient, seat, affectionAction).Acceptances != 0;

            Multiply(coefficientRow3, coefficientApplies3);
        }

        bool row232Applies = social.HasHistorySeat(
            seat,
            46,
            int.MaxValue,
            recipient);

        Multiply(232, row232Applies);
        bool row231Applies = social.DailyConversation(seat, recipient, (int)CampusAction.BreakUp).Refusals != 0 &&
            (HasPrimaryAxis(
                social,
                seat,
                recipient,
                2) || HasPrimaryAxis(
                    social,
                    seat,
                    recipient,
                    3));

        Multiply(231, row231Applies);
        // 582280 loads EDX1 before51CB10 and582292 copies its preserved DL.
        bool row236Applies = !social.HasHistorySeat(
            seat,
            69,
            1,
            recipient);

        Multiply(236, row236Applies);
        bool row234Applies = social.HasHistoryEvent(
            recipient,
            8,
            null,
            2,
            seat);

        Multiply(234, row234Applies);
        bool row235Applies = social.HasHistorySeat(
            recipient,
            7,
            2,
            seat);

        Multiply(235, row235Applies);
        bool row237Applies = matrixSeats.Any(
            other => other != seat && social.OrdinaryMatrixLevel(seat, other, 0) == 0 && social.HasHistoryEvent(
                recipient,
                73,
                null,
                2,
                -1,
                other));

        Multiply(237, row237Applies);
        bool row238Applies = !social.HasHistoryEvent(
            recipient,
            73,
            null,
            2,
            -1,
            recipient);

        Multiply(238, row238Applies);
        bool row239Applies = roster.Any(
            other => other != seat && social.RelationshipLevel(seat, other, 0) == 0 &&
            social.History(other, 20).Any(
                entry => !OrdinaryHistoryIncludesSeat(entry, seat) && !OrdinaryHistoryIncludesSeat(entry, recipient)));

        Multiply(239, row239Applies);
        bool row240Applies = !social.HasHistorySeat(
            recipient,
            20,
            int.MaxValue,
            seat);

        Multiply(240, row240Applies);
        bool row241Applies = matrixSeats.Any(
            other => other != seat && social.OrdinaryMatrixLevel(seat, other, 0) == 0 &&
            matrixSeats.Any(
                third => third != seat && third != recipient && Contact(other, third)));

        Multiply(241, row241Applies);
        bool row242Applies = !matrixSeats.Any(
            other => other != seat && Contact(recipient, other));

        Multiply(242, row242Applies);
        bool row243Applies = (love == 0 || like == 0) && !social.HasHistoryEvent(
            seat,
            66,
            null,
            1,
            recipient,
            seat);

        Multiply(243, row243Applies);
        bool row244Applies = social.RelationshipLevel(seat, recipient, 3) == 0 && social.History(seat, 66).Any(
            entry => entry.Value > 0 && entry.Matches(recipient, seat));

        Multiply(244, row244Applies);
        bool row245Applies = new[]
            {
                24,
                26
            }.Any(
                type => social.History(recipient, type).FirstOrDefault() is { } first && first.Class < 2 && !OrdinaryHistoryIncludesSeat(first, seat));

        Multiply(245, row245Applies);
        bool row246Applies = social.HasHistoryEvent(
            seat,
            67,
            null,
            1,
            recipient);

        Multiply(246, row246Applies);
        bool row247Applies = social.HasHistoryEvent(
            seat,
            68,
            null,
            1,
            recipient);

        Multiply(247, row247Applies);
        bool row248Applies = virtue >= 3 && !lover && (social.HasOtherLover(seat, recipient) || social.HasOtherLover(recipient, seat) || social.HasLover(recipient, seat));

        Multiply(248, row248Applies);
        bool row249Applies = lover && matrixSeats.Any(
            other => other != seat && Contact(recipient, other));

        Multiply(249, row249Applies);
        bool row250Applies = social.History(seat, 7).Any(
            entry => entry.Class < OrdinaryHistoryDayClass && entry.Seats.Length >= 2 &&
            (entry.Seats[1] == recipient && social.HasLover(seat, entry.Seats[0]) || entry.Seats[0] == recipient && social.HasLover(seat, entry.Seats[1])));

        Multiply(250, row250Applies);
        bool row233Applies2 = pairState.PairCount == 0 && love < 2 && highest &&
            social.DailyConversation(seat, recipient, 89).Total == 0 &&
            details.Roster.Keys.Any(
                other => social.DailyConversation(seat, other, 89).Total != 0);

        Multiply(233, row233Applies2);
        bool row251Applies = love == 0 && social.HasHistorySeat(
            recipient,
            53,
            2,
            seat);

        Multiply(251, row251Applies);
        bool row252Applies = love == 0 && social.HasHistorySeat(
            seat,
            53,
            2,
            recipient);

        Multiply(252, row252Applies);
        bool row253Applies = love == 0 && social.HasHistoryEvent(
            recipient,
            53,
            1,
            null,
            seat);

        Multiply(253, row253Applies);
        bool row254Applies = love == 0 && social.HasHistoryEvent(
            recipient,
            27,
            null,
            null,
            seat);

        Multiply(254, row254Applies);
        bool row255Applies2 = love == 0 && social.HasHistoryEvent(
            recipient,
            8,
            null,
            2,
            seat);

        Multiply(255, row255Applies2);
        bool row256Applies = love == 0 && social.HasHistoryEvent(
            seat,
            8,
            null,
            2,
            recipient);

        Multiply(256, row256Applies);
        bool row257Applies = love < 2 && social.Virtue(recipient) == 0 && matrixSeats.Count(
            other =>
            social.EncounterTargetState(recipient, other).ContactCount != 0) > 2;

        Multiply(257, row257Applies);
        bool row269Applies = social.HasHistorySeat(
            seat,
            48,
            1,
            recipient);

        Multiply(269, row269Applies);
        bool row258Applies = tier >= OrdinaryHistoryHighPopularityTier && tier == highestTier && !matrixSeats.Any(
            other => social.HasLover(recipient, other));

        Multiply(258, row258Applies);
        bool row259Applies = love != 0 && like != 0 && social.History(seat, 66).Any(
            entry => entry.Seats.Length >= 2 && entry.Seats[0] == recipient && entry.Seats[1] != seat &&
            (social.RelationshipLevel(seat, entry.Seats[1], 0) != 0 || social.RelationshipLevel(seat, entry.Seats[1], 1) != 0));

        Multiply(259, row259Applies);
        bool row260Applies = new[]
            {
                24,
                26
            }.Any(
                type => social.History(recipient, type).Any(
                    entry => entry.Class < OrdinaryHistoryDayClass && entry.Seats.Take(2).Any(
                        other =>
            other != seat && other != recipient && social.OrdinaryMatrixLevel(seat, other, 1) == 0)));

        Multiply(260, row260Applies);
        bool row262Applies = love > 1 && like == 0 && matrixSeats.Any(
            other => social.HasLover(seat, other) && Contact(recipient, other));

        Multiply(262, row262Applies);
        bool row263Applies = lover && matrixSeats.Any(
            other => other != seat && Contact(recipient, other) &&
            (social.OrdinaryMatrixLevel(seat, other, 0) > 1 || social.OrdinaryMatrixLevel(seat, other, 1) > 1));

        Multiply(263, row263Applies);
        bool row264Applies = lover && love == 0 && social.HasHistorySeat(
            recipient,
            7,
            2,
            seat);

        Multiply(264, row264Applies);
        bool row265Applies = (love > 1 || like > 1) && matrixSeats.Any(
            other => other != seat && Contact(recipient, other) && matrixSeats.Any(
                third => third != seat && third != recipient &&
            social.HasLover(other, third) && social.OrdinaryMatrixLevel(seat, third, 1) == 0));

        Multiply(265, row265Applies);
        bool row266Applies = new[]
            {
                23,
                25
            }.Any(
                type => social.HasHistoryEvent(
                    seat,
                    type,
                    0,
                    2,
                    recipient));

        Multiply(266, row266Applies);
        bool row267Applies = new[]
            {
                23,
                25
            }.Any(
                type => social.HasHistoryEvent(
                    seat,
                    type,
                    1,
                    2,
                    recipient));

        Multiply(267, row267Applies);
        bool row268Applies = social.History(seat, 47).Any(
            entry => entry.Class < OrdinaryHistoryDayClass && entry.Value > OrdinaryHistoryStrongValueBoundary && OrdinaryHistoryIncludesSeat(entry, recipient));

        Multiply(268, row268Applies);
        if (listener is { } topicRecipient)
        {
            bool row270Applies = social.DailyConversation(recipient, topicRecipient, (int)CampusAction.AskToBeLovers).Total != 0;

            Multiply(270, row270Applies);
            bool row271Applies = social.HasHistorySeat(
                recipient,
                20,
                int.MaxValue,
                topicRecipient);

            Multiply(271, row271Applies);
        }
        bool row273Applies = !(recipient == details.PlayerSeat && social.HasHistoryEvent(
            seat,
            72,
            null,
            2,
            seat,
            recipient));

        Multiply(273, row273Applies);
        bool row274Applies = recipient != details.PlayerSeat || Setting("pc_auto_mode");

        Multiply(274, row274Applies);
        bool row277Applies = details.Roster[seat].Gender != 1 || details.Roster[recipient].Gender != 0;

        Multiply(277, row277Applies);
        bool row278Applies = social.DailyConversation(recipient, seat, (int)CampusAction.EncourageFriendliness).Acceptances != 0;

        Multiply(278, row278Applies);
        if (action is not ((int)CampusAction.ForceEncounter or (int)CampusAction.Touch or (int)CampusAction.InviteToEncounter))
        {
            bool row279Applies = social.DailyConversation(recipient, seat, (int)CampusAction.Reprimand).Acceptances != 0;

            Multiply(279, row279Applies);
        }

        bool row280Applies = social.HasTrait(recipient, 33);

        Multiply(280, row280Applies);
        bool row281Applies = !social.HasTrait(recipient, 28) && recipient != details.PlayerSeat;

        Multiply(281, row281Applies);
        bool row282Applies = social.DailyConversation(seat, recipient, (int)CampusAction.AskToBeLovers).Total != 0;

        Multiply(282, row282Applies);
        bool row283Applies = seat != recipient && social.HasHistorySeat(
            seat,
            20,
            int.MaxValue,
            recipient);

        Multiply(283, row283Applies);
        var pair = social.EncounterTargetState(seat, recipient);
        bool row293Applies = lover && !DailyAccepted((int)CampusAction.Hug);

        Multiply(293, row293Applies);
        bool row294Applies = lover && !DailyAccepted((int)CampusAction.Kiss) && !DailyAccepted(70) && !new[]
            {
                84,
                85,
                86
            }.Any(
                id =>
            social.HasOrdinaryDailyAction(
                seat,
                recipient,
                id,
                true) || social.HasOrdinaryDailyAction(
                    recipient,
                    seat,
                    id,
                    true));

        Multiply(294, row294Applies);
        bool row295Applies = lover && !DailyAccepted((int)CampusAction.Touch);

        Multiply(295, row295Applies);
        bool row296Applies = lover && pair.ContactCount == 0;

        Multiply(296, row296Applies);
        bool row297Applies = !lover && pair.PairCount != 0 && pair.ContactCount == 0;

        Multiply(297, row297Applies);
        bool row298Applies = social.HasTrait(seat, 13) && !social.HasHistoryEvent(
            seat,
            47,
            null,
            1);

        Multiply(298, row298Applies);
        bool row303Applies = pair.PairCount == 0;

        Multiply(303, row303Applies);
        bool row305Applies = period == CampusPeriod.Evening && UniformReady(recipient, period, details);

        Multiply(305, row305Applies);
        bool row306Applies = otherCategory < OrdinaryHistoryUpperClubMinimum && schoolDay?.Outfit(recipient) == 3;

        Multiply(306, row306Applies);
        bool row308Applies = recipient == details.PlayerSeat && Contact(recipient, details.PlayerSeat);

        Multiply(308, row308Applies);
        bool row309Applies = !social.HasDatePromise(seat, recipient);

        Multiply(309, row309Applies);
        Multiply(338, social.Virtue(recipient) > 2);
        Multiply(346, social.HasTrait(seat, 13) && pairState.PairCount == 0);
        bool row325Applies = social.Virtue(seat) == 0 && !lover && pair.PairCount != 0;

        Multiply(325, row325Applies);
        bool row326Applies = social.Virtue(seat) == 1 && !lover && pair.PairCount != 0;

        Multiply(326, row326Applies);
        bool row327Applies = virtue == 0 && !lover && social.HasHistorySeat(
            seat,
            6,
            int.MaxValue,
            recipient);

        Multiply(327, row327Applies);
        bool row328Applies = virtue == 1 && !lover && social.HasHistorySeat(
            seat,
            6,
            int.MaxValue,
            recipient);

        Multiply(328, row328Applies);
        bool row335Applies = social.HasTrait(seat, 7) && Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => social.HasLover(recipient, other));

        Multiply(335, row335Applies);
        bool row336Applies = social.HasTrait(seat, 24) && !Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => social.HasLover(recipient, other));

        Multiply(336, row336Applies);
        bool row356Applies = roster.Any(
            other => other != recipient && social.HasLover(seat, other) && social.RelationshipLevel(other, recipient, 3) < 2);

        Multiply(356, row356Applies);

        bool Contact(int owner, int other)
        {
            return social.EncounterTargetState(owner, other).ContactCount != 0;
        }

        bool DailyAccepted(int id)
        {
            return social.DailyConversation(seat, recipient, id).Acceptances != 0 || social.DailyConversation(recipient, seat, id).Acceptances != 0;
        }

        void Multiply(int row, bool enabled)
        {
            Flag(flags, row, enabled);
        }
    }

    private static bool OrdinaryHistoryIncludesSeat(CampusSocialEvent entry, int seat)
    {
        var seats = entry.Seats;
        byte encodedSeat = (byte)seat;

        return seats.Contains(encodedSeat);
    }

    private static bool HasSecondaryAxis(
        CampusSocialState social,
        int owner,
        int other,
        int axis)
    {
        int[] counts = Enumerable.Range(0, OrdinaryHistoryAxisCount)
            .Select(
                index => social.RelationshipCount(owner, other, index))
            .ToArray();
        int maximum = counts.Max();
        int second = counts.Where(
            count => count < maximum)
            .DefaultIfEmpty()
            .Max();

        return maximum > 0 && second > 0 && counts[axis] == second;
    }
}
