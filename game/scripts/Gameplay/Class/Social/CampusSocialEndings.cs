using AAReborn.Gameplay.Campus;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int TeacherDismissalSkipThreshold = 3;

    internal bool TeacherAbsenceEnding(CampusPeriod period)
    {
        return _playerSeat == GameSession.TeacherSeat && LiveClassesSkipped(_playerSeat) >= TeacherDismissalSkipThreshold && CampusSchedule.IsFreeTime(period);
    }
}
