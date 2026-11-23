using AAReborn.Gameplay.Events;

namespace AAReborn.Gameplay.Class.Social;

internal sealed record CampusPlayerAttackParticipants(SelectedPlayerIdentity Survivor, Guid InjuredCharacterId);

internal sealed record CampusSpecialRemoval(int Seat, int Reason)
{
    internal CampusSpecialAttackRequest? Attack
    {
        get;
        init;
    }
    internal CampusPlayerAttackParticipants? PlayerAttack
    {
        get;
        init;
    }
}

internal sealed partial class CampusSocialState
{
    private enum NoticeRemovalReason
    {
        Recipient = 0,
        Initiator = 1,
        TeacherDismissal = 2
    }

    private const int NoticeNoSeat = -1;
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

    internal CampusSpecialRemoval? CompleteTeacherDismissal(
        int action,
        int observer,
        int firstParticipantSeat,
        int secondParticipantSeat)
    {
        const int removedTeacherReason = (int)NoticeRemovalReason.TeacherDismissal;
        if (_playerSeat == GameSession.TeacherSeat || !IsEncounterTeacherDismissal(
            action,
            observer,
            firstParticipantSeat,
            secondParticipantSeat))
        {
            return null;
        }

        var teacher = _actors[GameSession.TeacherSeat];
        PendingHomeroomNotices = PendingHomeroomNotices with
        {
            DismissedTeacherPersonality = teacher.Personality,
            DismissedTeacherName = teacher.EncounterName,
        };

        return new(GameSession.TeacherSeat, removedTeacherReason);
    }

    internal bool IsEncounterTeacherDismissal(
        int action,
        int observer,
        int firstParticipantSeat,
        int secondParticipantSeat)
    {
        const int strictWitnessVirtue = 4;

        return action is 66 or 67 && firstParticipantSeat != secondParticipantSeat && observer != firstParticipantSeat && observer != secondParticipantSeat &&
            (firstParticipantSeat == GameSession.TeacherSeat || secondParticipantSeat == GameSession.TeacherSeat) &&
            !GameSession.EffectiveAutoPlayer &&
            _actors.TryGetValue(observer, out var witness) && witness.Virtue == strictWitnessVirtue &&
            _actors.ContainsKey(firstParticipantSeat) && _actors.ContainsKey(secondParticipantSeat);
    }
}
