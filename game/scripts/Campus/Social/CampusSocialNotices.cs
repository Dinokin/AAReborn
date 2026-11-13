internal sealed record CampusSpecialRemoval(int Seat, int Reason);

internal sealed partial class CampusSocialState
{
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
        int newcomerSeat = -1)
    {
        var selection = CampusScheduledMessages.SelectHomeroom(
            weekday,
            cycleDay,
            draw,
            PendingHomeroomNotices with
            {
                NewcomerSeat = newcomerSeat
            });
        PendingHomeroomNotices = selection.RemainingNotices with
        {
            NewcomerSeat = -1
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
        bool firstExempt = first.HasTrait(37) && !second.HasTrait(37);
        bool secondExempt = second.HasTrait(37) && !first.HasTrait(37);
        PendingHomeroomNotices = PendingHomeroomNotices with
        {
            InjurySeatA = secondExempt ? PendingHomeroomNotices.InjurySeatA : recipient,
            InjurySeatB = firstExempt ? PendingHomeroomNotices.InjurySeatB : initiator,
        };
        var removals = new List<CampusSpecialRemoval>();
        if (!firstExempt)
        {
            removals.Add(new(initiator, 1));
        }

        if (!secondExempt)
        {
            removals.Add(new(recipient, 0));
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
            !_actors.TryGetValue(initiator, out var actor) || !_actors.ContainsKey(recipient) || !actor.HasTrait(33))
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
        // 4E21B0 is shared by offscreen 43D7F0 and visible 43B7B0/415B50.
        // Player-teacher dismissal takes its own ending branch; its actor must
        // not be removed through the NPC roster path.
        if (action is not (66 or 67) || first == second || observer == first || observer == second ||
            first != 24 && second != 24 || _playerSeat == 24 ||
            CampusSocialRules.AdditionalFlag("pc_auto_mode") ||
            !_actors.TryGetValue(observer, out var witness) || witness.Virtue != 4 ||
            !_actors.ContainsKey(first) || !_actors.ContainsKey(second) ||
            !_actors.TryGetValue(24, out var teacher))
        {
            return null;
        }

        PendingHomeroomNotices = PendingHomeroomNotices with
        {
            DismissedTeacherPersonality = teacher.Card[RosterCard.PreviewLength(teacher.Card) + 0x41d],
            DismissedTeacherName = teacher.EncounterName,
        };

        return new(24, 2);
    }
}
