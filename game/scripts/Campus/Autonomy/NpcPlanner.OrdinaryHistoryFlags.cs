internal sealed partial class NpcPlanner
{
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
        var (highest, previous) = LoveRanks(
            seat,
            recipient,
            details,
            social);
        int tier = social.IntroductionPopularityTier(recipient);
        int highestTier = 0, secondTier = 0;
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
        Multiply(30, social.HasDatePromise(seat, recipient));
        Multiply(53, !social.HasOrdinaryReservationTo(seat, recipient));
        Multiply(
            55,
            social.HasTrait(seat, 1) && HasPrimaryAxis(
                social,
                seat,
                recipient,
                1) &&
            roster.All(
                other => other == seat || social.RelationshipCount(seat, other, 1) <= social.RelationshipCount(seat, recipient, 1)));
        Multiply(56, social.HasTrait(seat, 1) && like == 0 && social.RelationshipLevel(seat, recipient, 3) < 2);
        Multiply(61, social.HasTrait(seat, 5) && (HasPrimaryAxis(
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
                    3)));
        int orientation = OrientationPair(seat, details.Roster[seat].Gender == details.Roster[recipient].Gender, social);
        Multiply(65, social.HasTrait(seat, 7) && orientation < 1 && tier == highestTier);
        Multiply(66, social.HasTrait(seat, 7) && orientation >= 0 && (tier == highestTier || tier == secondTier));
        Multiply(76, social.HasTrait(seat, 16) && Mood(seat, social) == Mood(recipient, social));
        Multiply(78, social.HasTrait(seat, 18) && details.Roster[seat].Gender == 1 && details.Roster[recipient].Gender == 0);
        Multiply(85, social.HasTrait(seat, 22) && social.HasTrait(recipient, 22));
        Multiply(88, social.HasTrait(seat, 23) && !social.HasPeriodEventCompletion(recipient, 39));
        Multiply(
            95,
            new[]
            {
                30,
                25,
                23
            }.Any(
                type => social.History(seat, type).Any(
                    entry => entry.Value == 1 && entry.Seats.Contains((byte)recipient))));
        bool sameGender = details.Roster[seat].Gender == details.Roster[recipient].Gender;
        Multiply(96, social.HasTrait(seat, 27) && sameGender && social.IntroductionPopularityTier(seat) < social.IntroductionPopularityTier(recipient));
        Multiply(97, social.HasTrait(seat, 27) && sameGender && social.Grade(seat, 0) < social.Grade(recipient, 0) && social.Grade(seat, 1) < social.Grade(recipient, 1));
        Multiply(107, social.HasTrait(seat, 30) && HasPrimaryAxis(
            social,
            seat,
            recipient,
            2));
        Multiply(108, social.HasTrait(seat, 28) && HasPrimaryAxis(
            social,
            recipient,
            seat,
            2));
        Multiply(137, social.IntroductionPopularityTier(seat) <= tier - 4);
        Multiply(
            155,
            social.History(seat, 62).Any(
                entry => entry.Value == 1 && entry.Seats.Length >= 3 && entry.Seats[1] == seat && Affinity(seat, entry.Seats[2], social) < 2));
        Multiply(183, social.HasHistoryEvent(
            seat,
            57,
            null,
            2,
            -1,
            recipient));
        Multiply(181, social.HasHistoryEvent(
            seat,
            57,
            null,
            2,
            recipient));
        Multiply(
            182,
            social.History(seat, 57).Any(
                entry => entry.Class == 3 && entry.Value > 1 && entry.Matches(seat)));
        Multiply(186, IsOwnChangingRoom(target.Room, details.Roster[recipient].Gender) || target.Room == CampusSchedule.ClubRoom(recipient, details));
        Multiply(
            184,
            social.History(seat, 57).Any(
                entry => entry.Class == 3 && entry.Value > 1 && entry.Matches(-1, seat)));
        Multiply(
            190,
            social.History(seat, 33).Any(
                entry => entry.Class == 3 && entry.Seats.Contains((byte)recipient)));
        Multiply(
            194,
            social.History(seat, 42).Any(
                entry => entry.Class == 3 && entry.Seats.Contains((byte)recipient)));
        foreach (var rule in new[]
        {
            (191, 40),
            (192, 39),
            (193, 41),
            (195, 43)
        })
        {
            Multiply(
                rule.Item1,
                social.History(seat, rule.Item2).Any(
                    entry => entry.Class == 3 && entry.Seats.Contains((byte)recipient)));
        }

        Multiply(200, social.DailyConversation(recipient, seat, 33).Acceptances != 0);
        var actor = details.Roster[seat];
        var member = details.Roster[recipient];
        int category = (uint)actor.Club < details.Clubs.Count ? details.Clubs[actor.Club].Category : 0;
        int otherCategory = (uint)member.Club < details.Clubs.Count ? details.Clubs[member.Club].Category : 0;
        if (actor.Club != member.Club)
        {
            Multiply(204, category < 5 && social.Grade(recipient, 1) < 4);
            Multiply(205, category is >= 5 and < 8 && social.Grade(recipient, 0) < 4);
            Multiply(206, category < 5 && social.Grade(recipient, 1) is >= 4 and < 7);
            Multiply(207, category is >= 5 and < 8 && social.Grade(recipient, 0) is >= 4 and < 7);
            Multiply(208, category < 5 && social.Grade(recipient, 1) >= 7);
            Multiply(209, category is >= 5 and < 8 && social.Grade(recipient, 0) >= 7);
            Multiply(210, category == otherCategory);
            Multiply(
                211,
                category == 7 && category == otherCategory && roster.Count(
                    other => details.Roster[other].Club == actor.Club) < roster.Count(
                        other => details.Roster[other].Club == member.Club));
            Multiply(
                212,
                roster.Count(
                    other => details.Roster[other].Club == member.Club) == 1);
        }
        Multiply(
            201,
            social.History(seat, 30).Any(
                entry => entry.Value != 0 && (entry.Matches(recipient) || entry.Matches(-1, recipient))));
        if (action is not (36 or 38))
        {
            Multiply(
                203,
                social.History(seat, 66).Any(
                    entry => entry.Value > 0 && entry.Matches(seat, recipient)));
        }

        Multiply(
            213,
            !roster.Any(
                other => Affinity(recipient, other, social) < 2 && Affinity(other, recipient, social) < 2));
        Multiply(
            214,
            roster.Any(
                other => (social.RelationshipLevel(recipient, other, 2) == 0 || social.RelationshipLevel(recipient, other, 3) == 0) &&
            (social.RelationshipLevel(other, recipient, 2) == 0 || social.RelationshipLevel(other, recipient, 3) == 0)));
        // 581DB5/581EFE load EAX15/2D immediately before the51C8C0 calls.
        Multiply(215, social.HasHistorySeat(
            seat,
            21,
            int.MaxValue,
            recipient));
        Multiply(216, love == 0 && highest);
        Multiply(217, love == 0 && social.HasOtherDatePromise(recipient, seat));
        foreach (var rule in new[]
        {
            (218, 12),
            (219, 9)
        })
        {
            Multiply(
                rule.Item1,
                social.History(seat, rule.Item2).Any(
                    entry => entry.Class < 3 && entry.Seats.Length >= 2 &&
                (entry.Seats[0] == recipient && social.RelationshipLevel(seat, entry.Seats[1], 0) == 0 || entry.Seats[1] == recipient && social.RelationshipLevel(seat, entry.Seats[0], 0) == 0)));
        }

        Multiply(220, social.HasHistorySeat(
            seat,
            45,
            int.MaxValue,
            recipient));
        var pairState = social.EncounterTargetState(seat, recipient);
        int virtue = social.Virtue(seat);
        Multiply(221, virtue == 2 && pairState.DaysLovers == 0 && pairState.PairCount == 0);
        Multiply(222, virtue == 3 && pairState.DaysLovers < 2 && pairState.PairCount == 0);
        Multiply(223, virtue == 4 && pairState.DaysLovers < 5 && pairState.PairCount == 0);
        Multiply(224, pairState.Compatibility is >= 400 and < 700);
        Multiply(225, pairState.Compatibility >= 700);
        for (int kind = 0; kind < 4; kind++)
        {
            Multiply(226 + kind, social.DailyConversation(recipient, seat, 44 + kind).Acceptances != 0);
        }

        Multiply(232, social.HasHistorySeat(
            seat,
            46,
            int.MaxValue,
            recipient));
        Multiply(231, social.DailyConversation(seat, recipient, 43).Refusals != 0 &&
            (HasPrimaryAxis(
                social,
                seat,
                recipient,
                2) || HasPrimaryAxis(
                    social,
                    seat,
                    recipient,
                    3)));
        // 582280 loads EDX1 before51CB10 and582292 copies its preserved DL.
        Multiply(236, !social.HasHistorySeat(
            seat,
            69,
            1,
            recipient));
        Multiply(234, social.HasHistoryEvent(
            recipient,
            8,
            null,
            2,
            seat));
        Multiply(235, social.HasHistorySeat(
            recipient,
            7,
            2,
            seat));
        Multiply(
            237,
            roster.Any(
                other => other != seat && social.RelationshipLevel(seat, other, 0) == 0 && social.HasHistoryEvent(
                    recipient,
                    73,
                    null,
                    2,
                    -1,
                    other)));
        Multiply(238, !social.HasHistoryEvent(
            recipient,
            73,
            null,
            2,
            -1,
            recipient));
        Multiply(
            239,
            roster.Any(
                other => other != seat && social.RelationshipLevel(seat, other, 0) == 0 &&
            social.History(other, 20).Any(
                entry => !entry.Seats.Contains((byte)seat) && !entry.Seats.Contains((byte)recipient))));
        Multiply(240, !social.HasHistorySeat(
            recipient,
            20,
            int.MaxValue,
            seat));
        Multiply(
            241,
            roster.Any(
                other => other != seat && social.RelationshipLevel(seat, other, 0) == 0 &&
            roster.Any(
                third => third != seat && third != recipient && Contact(other, third))));
        Multiply(
            242,
            !roster.Any(
                other => other != seat && Contact(recipient, other)));
        Multiply(243, (love == 0 || like == 0) && !social.HasHistoryEvent(
            seat,
            66,
            null,
            1,
            recipient,
            seat));
        Multiply(
            244,
            social.RelationshipLevel(seat, recipient, 3) == 0 && social.History(seat, 66).Any(
                entry => entry.Value > 0 && entry.Matches(recipient, seat)));
        Multiply(
            245,
            new[]
            {
                24,
                26
            }.Any(
                type => social.History(recipient, type).FirstOrDefault() is { } first && first.Class < 2 && !first.Seats.Contains((byte)seat)));
        Multiply(246, social.HasHistoryEvent(
            seat,
            67,
            null,
            1,
            recipient));
        Multiply(247, social.HasHistoryEvent(
            seat,
            68,
            null,
            1,
            recipient));
        Multiply(248, virtue >= 3 && !lover && (social.HasOtherLover(seat, recipient) || social.HasOtherLover(recipient, seat) || social.HasLover(recipient, seat)));
        Multiply(
            249,
            lover && roster.Any(
                other => other != seat && Contact(recipient, other)));
        Multiply(
            250,
            social.History(seat, 7).Any(
                entry => entry.Class < 3 && entry.Seats.Length >= 2 &&
            (entry.Seats[1] == recipient && social.HasLover(seat, entry.Seats[0]) || entry.Seats[0] == recipient && social.HasLover(seat, entry.Seats[1]))));
        Multiply(
            258,
            tier >= 4 && tier == highestTier && !roster.Any(
                other => social.HasLover(recipient, other)));
        Multiply(
            259,
            love != 0 && like != 0 && social.History(seat, 66).Any(
                entry => entry.Seats.Length >= 2 && entry.Seats[0] == recipient && entry.Seats[1] != seat &&
            (social.RelationshipLevel(seat, entry.Seats[1], 0) != 0 || social.RelationshipLevel(seat, entry.Seats[1], 1) != 0)));
        Multiply(
            260,
            new[]
            {
                24,
                26
            }.Any(
                type => social.History(recipient, type).Any(
                    entry => entry.Class < 3 && entry.Seats.Take(2).Any(
                        other =>
            other != seat && other != recipient && social.RelationshipLevel(seat, other, 1) == 0))));
        Multiply(
            262,
            love > 1 && like == 0 && roster.Any(
                other => social.HasLover(seat, other) && Contact(recipient, other)));
        Multiply(
            263,
            lover && roster.Any(
                other => other != seat && Contact(recipient, other) &&
            (social.RelationshipLevel(seat, other, 0) > 1 || social.RelationshipLevel(seat, other, 1) > 1)));
        Multiply(264, lover && love == 0 && social.HasHistorySeat(
            recipient,
            7,
            2,
            seat));
        Multiply(
            265,
            roster.Any(
                other => other != seat && Contact(recipient, other) && roster.Any(
                    third => third != seat && third != recipient &&
            social.HasLover(other, third) && social.RelationshipLevel(seat, third, 1) == 0)));
        Multiply(
            266,
            new[]
            {
                23,
                25
            }.Any(
                type => social.HasHistoryEvent(
                    seat,
                    type,
                    0,
                    2,
                    recipient)));
        Multiply(
            267,
            new[]
            {
                23,
                25
            }.Any(
                type => social.HasHistoryEvent(
                    seat,
                    type,
                    1,
                    2,
                    recipient)));
        Multiply(
            268,
            social.History(seat, 47).Any(
                entry => entry.Class < 3 && entry.Value > 199 && entry.Seats.Contains((byte)recipient)));
        if (listener is { } topicRecipient)
        {
            Multiply(270, social.DailyConversation(recipient, topicRecipient, 42).Total != 0);
            Multiply(271, social.HasHistorySeat(
                recipient,
                20,
                int.MaxValue,
                topicRecipient));
        }
        Multiply(273, recipient == details.PlayerSeat && social.HasHistoryEvent(
            seat,
            72,
            null,
            2,
            seat,
            recipient));
        Multiply(274, recipient != details.PlayerSeat || Setting("pc_auto_mode"));
        Multiply(277, details.Roster[seat].Gender != 1 || details.Roster[recipient].Gender != 0);
        Multiply(278, social.DailyConversation(recipient, seat, 8).Acceptances != 0);
        if (action is not (38 or 47 or 48))
        {
            Multiply(279, social.DailyConversation(recipient, seat, 9).Acceptances != 0);
        }

        Multiply(280, social.HasTrait(recipient, 33));
        Multiply(281, !social.HasTrait(recipient, 28) && recipient != details.PlayerSeat);
        Multiply(282, social.DailyConversation(seat, recipient, 42).Total != 0);
        Multiply(283, seat != recipient && social.HasHistorySeat(
            seat,
            20,
            int.MaxValue,
            recipient));
        var pair = social.EncounterTargetState(seat, recipient);
        Multiply(293, lover && !DailyAccepted(45));
        Multiply(
            294,
            lover && !DailyAccepted(46) && !DailyAccepted(70) && !new[]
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
                    true)));
        Multiply(295, lover && !DailyAccepted(47));
        Multiply(296, lover && pair.ContactCount == 0);
        Multiply(297, !lover && pair.PairCount != 0 && pair.ContactCount == 0);
        Multiply(298, social.HasTrait(seat, 13) && !social.HasHistoryEvent(
            seat,
            47,
            null,
            1));
        Multiply(303, pair.PairCount == 0);
        Multiply(305, period == CampusPeriod.Evening && UniformReady(recipient, period, details));
        Multiply(306, otherCategory < 5 && schoolDay?.Outfit(recipient) == 3);
        Multiply(308, recipient == details.PlayerSeat && Contact(recipient, details.PlayerSeat));
        Multiply(309, !social.HasDatePromise(seat, recipient));
        Multiply(325, social.Virtue(seat) == 0 && !lover && pair.PairCount != 0);
        Multiply(326, social.Virtue(seat) == 1 && !lover && pair.PairCount != 0);
        Multiply(327, virtue == 0 && !lover && social.HasHistorySeat(
            seat,
            6,
            int.MaxValue,
            recipient));
        Multiply(328, virtue == 1 && !lover && social.HasHistorySeat(
            seat,
            6,
            int.MaxValue,
            recipient));
        Multiply(
            335,
            social.HasTrait(seat, 7) && roster.Any(
                other => social.HasLover(seat, other)));
        Multiply(
            336,
            social.HasTrait(seat, 24) && !roster.Any(
                other => social.HasLover(seat, other)));
        Multiply(
            356,
            roster.Any(
                other => other != recipient && social.HasLover(seat, other) && social.RelationshipLevel(other, recipient, 3) < 2));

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

    private static bool HasSecondaryAxis(
        CampusSocialState social,
        int owner,
        int other,
        int axis)
    {
        int[] counts = Enumerable.Range(0, 4)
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
