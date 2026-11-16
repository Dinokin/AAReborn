internal readonly record struct CampusLoveRanks(bool Highest, bool Previous);

internal sealed partial class NpcPlanner
{
    private void EmitConfessionActionFlags(
        SortedSet<int> flags,
        int column,
        int seat,
        int[] roster,
        CampusSocialState social)
    {
        const int confessionHistoryType = 23;
        const int loverCountThreshold = 9;
        // 57B1E0 adds these active predicates in the native confession column.
        bool row46Applies = social.HasTrait(seat, 4);

        Multiply(46, row46Applies);
        bool row164Applies = roster.Any(
            other => social.RelationshipLevel(seat, other, 0) == 0 && !HasLover(other));

        Multiply(164, row164Applies);
        bool row197Applies = social.HasHistoryEvent(
            seat,
            confessionHistoryType,
            0,
            0);

        Multiply(197, row197Applies);
        bool row204Applies = Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => social.OrdinaryMatrixLevel(seat, other, 0) == 0);

        Multiply(204, row204Applies);
        bool row205Applies = Enumerable.Range(0, ClassSaves.SeatCount).Any(
            other => social.OrdinaryMatrixLevel(seat, other, 0) == 1);

        Multiply(205, row205Applies);
        bool row222Applies = !HasLover(seat) && roster.Count(
            HasLover) > loverCountThreshold;

        Multiply(222, row222Applies);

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
        bool row29Applies = orientation < 0;

        Multiply(29, row29Applies);
        bool row34Applies = orientation < 0 && OrientationPair(recipient, sameGender, social) < 0;

        Multiply(34, row34Applies);
        bool row39Applies = virtue == 0 && HasPrimaryAxis(
            social,
            seat,
            recipient,
            3);

        Multiply(39, row39Applies);
        bool row40Applies = virtue == 1 && (HasPrimaryAxis(
            social,
            seat,
            recipient,
            2) || HasPrimaryAxis(
                social,
                seat,
                recipient,
                3));

        Multiply(40, row40Applies);
        bool row41Applies = virtue == 2 && love == 2;

        Multiply(41, row41Applies);
        bool row42Applies = virtue == 3 && love != 0;

        Multiply(42, row42Applies);
        bool row44Applies = virtue == 4 && (love != 0 || !highest);

        Multiply(44, row44Applies);
        bool row92Applies = social.HasTrait(seat, 26) && love < 2 && highest;

        Multiply(92, row92Applies);
        bool row93Applies = social.HasTrait(seat, 26) && love < 2 && previous;

        Multiply(93, row93Applies);
        bool row216Applies = love == 0 && highest;

        Multiply(216, row216Applies);
        bool row286Applies = devoted && !lover && social.HasOtherLover(seat, recipient);

        Multiply(286, row286Applies);
        bool row287Applies = devoted && (love == 2 || !highest);

        Multiply(287, row287Applies);
        bool row288Applies = virtue == 2 && love == 2;

        Multiply(288, row288Applies);
        bool row289Applies = virtue > 2 && love != 0;

        Multiply(289, row289Applies);
        bool row290Applies = virtue == 2 && recipientHasOtherLover;

        Multiply(290, row290Applies);
        bool row291Applies = virtue > 2 && recipientHasOtherLover;

        Multiply(291, row291Applies);
        // Candidates with an active or pending encounter are reserved by the scheduler.
        bool row312Applies = social.DailyConversation(seat, recipient, (int)CampusAction.Confess).Refusals != 0;

        Multiply(312, row312Applies);
        const int firstOpinionRow = 313;
        const int lastOpinionRow = 315;
        const int opinionOffset = 0x18;
        const int extendedOpinionOffset = 0x23;
        for (int row = firstOpinionRow; row <= lastOpinionRow; row++)
        {
            global::CampusSocialState receiverSocial = social;
            int computedOwnerSeat = seat;
            int computedOtherSeat = recipient;
            int computedNativeByteOffset = opinionOffset + row - firstOpinionRow;
            bool coefficientApplies = receiverSocial.HasOpinionFlag(computedOwnerSeat, computedOtherSeat, computedNativeByteOffset);

            Multiply(row, coefficientApplies);
        }

        bool row316Applies = social.HasOpinionFlag(seat, recipient, extendedOpinionOffset);

        Multiply(316, row316Applies);
        bool row319Applies = orientation == 0;

        Multiply(319, row319Applies);

        return;

        void Multiply(int row, bool applies)
        {
            Flag(flags, row, applies);
        }
    }

    private static CampusLoveRanks LoveRankMembership(
        ClassData details,
        CampusSocialState social,
        int seat,
        int recipient)
    {
        // The previous rank is the previous record high in seat order.
        int maximum = -1;
        int previous = -1;
        for (int other = 0; other < ClassSaves.SeatCount; other++)
        {
            if (other == seat)
            {
                continue;
            }

            int? savedCount = social.OrdinaryLoveCount(seat, other);
            if (other == seat || savedCount is not { } count || count <= maximum)
            {
                continue;
            }

            previous = maximum;
            maximum = count;
        }
        int recipientCount = social.RelationshipCount(seat, recipient, 0);

        bool computedHighest = recipientCount == maximum;
        bool computedPrevious = recipientCount == previous;

        return new(computedHighest, computedPrevious);
    }
}
