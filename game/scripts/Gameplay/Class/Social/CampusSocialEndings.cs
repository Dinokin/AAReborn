internal sealed partial class CampusSocialState
{
    private const int TeacherDismissalSkipThreshold = 3;

    internal bool TeacherAbsenceEnding(CampusPeriod period)
    {
        return _playerSeat == GameSession.TeacherSeat && LiveClassesSkipped(_playerSeat) >= TeacherDismissalSkipThreshold && CampusSchedule.IsFreeTime(period);
    }
}
