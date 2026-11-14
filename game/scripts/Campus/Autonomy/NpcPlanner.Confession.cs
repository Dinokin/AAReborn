internal sealed partial class NpcPlanner
{
    private void EmitConfessionActionFlags(
        SortedSet<int> flags,
        int column,
        int seat,
        int[] roster,
        CampusSocialState social)
    {
        // 57B1E0 adds these active predicates in the native confession column.
        Multiply(46, social.HasTrait(seat, 4));
        Multiply(
            164,
            roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 0 && !HasLover(other)));
        Multiply(197, social.HasHistoryEvent(
            seat,
            23,
            0,
            0));
        Multiply(
            204,
            roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 0));
        Multiply(
            205,
            roster.Any(
                other => social.RelationshipLevel(seat, other, 0) == 1));
        Multiply(222, !HasLover(seat) && roster.Count(HasLover) > 9);

        bool HasLover(int owner)
        {
            return roster.Any(
                other => social.HasLover(owner, other)) || social.HasLover(owner, seat);
        }

        void Multiply(int row, bool applies)
        {
            Flag(flags, row, applies);
        }
    }

    private void EmitConfessionRecipientFlags(
        SortedSet<int> flags,
        int column,
        int seat,
        NpcCandidate target,
        ClassData details,
        CampusSocialState social,
        int love,
        bool lover)
    {
        // 57E960 evaluates direction-specific target opinions and affinity ranks.
        int recipient = target.Seat;
        int virtue = social.Virtue(seat);
        bool sameGender = details.Roster[seat].Gender == details.Roster[recipient].Gender;
        int orientation = OrientationPair(seat, sameGender, social);
        var (highest, previous) = LoveRankMembership(
            details,
            social,
            seat,
            recipient);
        bool devoted = social.HasTrait(seat, 25);
        bool recipientHasOtherLover = social.HasOtherLover(recipient, seat);
        Multiply(29, orientation < 0);
        Multiply(34, orientation < 0 && OrientationPair(recipient, sameGender, social) < 0);
        Multiply(39, virtue == 0 && HasPrimaryAxis(
            social,
            seat,
            recipient,
            3));
        Multiply(40, virtue == 1 && (HasPrimaryAxis(
            social,
            seat,
            recipient,
            2) || HasPrimaryAxis(
                social,
                seat,
                recipient,
                3)));
        Multiply(41, virtue == 2 && love == 2);
        Multiply(42, virtue == 3 && love != 0);
        Multiply(44, virtue == 4 && (love != 0 || !highest));
        Multiply(92, social.HasTrait(seat, 26) && love < 2 && highest);
        Multiply(93, social.HasTrait(seat, 26) && love < 2 && previous);
        Multiply(216, love == 0 && highest);
        Multiply(286, devoted && !lover && social.HasOtherLover(seat, recipient));
        Multiply(287, devoted && (love == 2 || !highest));
        Multiply(288, virtue == 2 && love == 2);
        Multiply(289, virtue > 2 && love != 0);
        Multiply(290, virtue == 2 && recipientHasOtherLover);
        Multiply(291, virtue > 2 && recipientHasOtherLover);
        // Candidates with an active or pending encounter are reserved by the scheduler.
        Multiply(312, social.DailyConversation(seat, recipient, 41).Refusals != 0);
        for (int row = 313; row <= 315; row++)
        {
            Multiply(row, social.HasOpinionFlag(seat, recipient, 0x18 + row - 313));
        }

        Multiply(316, social.HasOpinionFlag(seat, recipient, 0x23));
        Multiply(319, orientation == 0);

        return;

        void Multiply(int row, bool applies)
        {
            Flag(flags, row, applies);
        }
    }

    private static (bool Highest, bool Previous) LoveRankMembership(
        ClassData details,
        CampusSocialState social,
        int seat,
        int recipient)
    {
        // The previous rank is the previous record high in seat order.
        int maximum = -1;
        int previous = -1;
        foreach (int other in details.Roster.Keys.Order())
        {
            if (other == seat)
            {
                continue;
            }

            int count = social.RelationshipCount(seat, other, 0);
            if (count <= maximum)
            {
                continue;
            }

            previous = maximum;
            maximum = count;
        }
        int recipientCount = social.RelationshipCount(seat, recipient, 0);

        return (recipientCount == maximum, recipientCount == previous);
    }
}
