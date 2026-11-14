internal sealed record CampusSpecialRemoval(int Seat, int Reason);

internal sealed partial class CampusSocialState
{
    private enum NoticeRemovalReason
    {
        Recipient = 0,
        Initiator = 1,
        TeacherDismissal = 2
    }

    private const int NoticeNoSeat = -1;
    private const int SpecialAttackExemptionTrait = 37;
    private const int SpecialAttackPlanningTrait = 33;
    // World+290/+294/+298 are runtime flags. 4F4400/4F44E0 serialize the
    // removed-member map and free seats, but never these pending notices.
    internal CampusHomeroomNotices PendingHomeroomNotices
    {
        get;
        private set;
    } = new();

    private void ClearSpecialNotices()
    {
        PendingHomeroomNotices = new();
    }

    internal CampusHomeroomSelection SelectHomeroomAnnouncement(
        DayOfWeek weekday,
        int cycleDay,
        Func<int> draw,
        int newcomerSeat = NoticeNoSeat)
    {
        var notices = PendingHomeroomNotices with
        {
            NewcomerSeat = newcomerSeat
        };
        var selection = CampusScheduledMessages.SelectHomeroom(
            weekday,
            cycleDay,
            draw,
            notices);
        PendingHomeroomNotices = selection.RemainingNotices with
        {
            NewcomerSeat = NoticeNoSeat
        };

        return selection;
    }

    internal CampusSpecialRemoval[] CompleteSpecialAttack(int action, int initiator, int recipient)
    {
        if (action is not (81 or 82) || initiator == recipient ||
            !_actors.TryGetValue(initiator, out var first) || !_actors.TryGetValue(recipient, out var second))
        {
            return [];
        }

        // 43D650 checks literal runtime card+6F0 (trait37), not fighting stats.
        // When the bytes match the original removes both, even when both are set.
        bool firstExempt = first.HasTrait(SpecialAttackExemptionTrait) && !second.HasTrait(SpecialAttackExemptionTrait);
        bool secondExempt = second.HasTrait(SpecialAttackExemptionTrait) && !first.HasTrait(SpecialAttackExemptionTrait);
        PendingHomeroomNotices = PendingHomeroomNotices with
        {
            InjurySeatA = secondExempt ? PendingHomeroomNotices.InjurySeatA : recipient,
            InjurySeatB = firstExempt ? PendingHomeroomNotices.InjurySeatB : initiator,
        };
        var removals = new List<CampusSpecialRemoval>();
        if (!firstExempt)
        {
            var removal = new CampusSpecialRemoval(initiator, (int)NoticeRemovalReason.Initiator);
            removals.Add(removal);
        }

        if (!secondExempt)
        {
            var removal = new CampusSpecialRemoval(recipient, (int)NoticeRemovalReason.Recipient);
            removals.Add(removal);
        }

        return removals.ToArray();
    }

    internal bool CanPlanSpecialAttack(
        int action,
        int initiator,
        int recipient,
        DayOfWeek weekday,
        CampusPeriod period)
    {
        // Verified zero gates in 57B1E0 rows1..4/91/203/257 and
        // 57E960 rows9/11/348. Only saved native intentions are consumed;
        // producing those intentions and player ending scenes remain separate.
        if (action is not (81 or 82) || initiator == recipient ||
            initiator == _playerSeat || recipient == _playerSeat ||
            period == CampusPeriod.BeforeClass || weekday is DayOfWeek.Friday or DayOfWeek.Saturday ||
            CampusSocialRules.AdditionalFlag("disable_violence") ||
            !_actors.TryGetValue(initiator, out var actor) || !_actors.ContainsKey(recipient) || !actor.HasTrait(SpecialAttackPlanningTrait))
        {
            return false;
        }

        if (action == 81)
        {
            return actor.Opinion(recipient, 4);
        }

        return !actor.Opinion(recipient, 4) && _actors.Keys.Any(
            other => actor.Opinion(other, 5)) &&
            actor.Events(19).Any(
                entry => entry.Matches(initiator)) &&
            actor.Events(19).Any(
                entry => entry.Matches(-1, recipient));
    }

    internal CampusSpecialRemoval? CompleteTeacherDismissal(
        int action,
        int observer,
        int first,
        int second)
    {
        const int removedTeacherReason = (int)NoticeRemovalReason.TeacherDismissal;
        const int personalityOffset = 0x41d;
        if (_playerSeat == ClassSaves.TeacherSeat || !IsEncounterTeacherDismissal(
            action,
            observer,
            first,
            second))
        {
            return null;
        }

        var teacher = _actors[ClassSaves.TeacherSeat];
        int personalityIndex = RosterCard.PreviewLength(teacher.Card) + personalityOffset;
        PendingHomeroomNotices = PendingHomeroomNotices with
        {
            DismissedTeacherPersonality = teacher.Card[personalityIndex],
            DismissedTeacherName = teacher.EncounterName,
        };

        return new(ClassSaves.TeacherSeat, removedTeacherReason);
    }

    internal bool IsEncounterTeacherDismissal(
        int action,
        int observer,
        int first,
        int second)
    {
        const int strictWitnessVirtue = 4;

        return action is 66 or 67 && first != second && observer != first && observer != second &&
            (first == ClassSaves.TeacherSeat || second == ClassSaves.TeacherSeat) &&
            !CampusSocialRules.AdditionalFlag("pc_auto_mode") &&
            _actors.TryGetValue(observer, out var witness) && witness.Virtue == strictWitnessVirtue &&
            _actors.ContainsKey(first) && _actors.ContainsKey(second);
    }
}
