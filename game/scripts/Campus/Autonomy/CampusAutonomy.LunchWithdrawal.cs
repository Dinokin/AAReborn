using Godot;

internal sealed partial class CampusAutonomy
{
    private const int LunchWithdrawalChanceBoundary = 50;
    private const int LunchWithdrawalDrawRange = 100;
    private readonly HashSet<int> _lunchWithdrawn = [];
    private readonly Dictionary<int, Transform3D> _skipClassPoses = [];
    private CampusPeriod? _withdrawalPeriod;

    internal void PreserveSkipClassPose(int seat)
    {
        if (_actors.TryGetLocation(seat, out var location))
        {
            _skipClassPoses[seat] = location.Pose;
        }
    }

    internal void InitializeLunchWithdrawal(CampusPeriod period)
    {
        if (_withdrawalPeriod == period)
        {
            return;
        }

        _withdrawalPeriod = period;
        if (CampusSchedule.IsFreeTime(period))
        {
            _lunchWithdrawn.Clear();
        }

        foreach (int seat in _class.Roster.Keys)
        {
            if (!_actors.TryGetLocation(seat, out var location) || location.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)
            {
                continue;
            }

            if (_skipClassPoses.Remove(seat, out var preserved))
            {
                var restored = location.Pose;
                restored.Origin = preserved.Origin;
                _actors.Move(seat, location.Room, restored);
                continue;
            }

            if (period != CampusPeriod.Lunch || seat == _class.PlayerSeat || seat == ClassSaves.TeacherSeat || _social.Sociability(seat) != 0)
            {
                continue;
            }

            bool neutral = Enumerable.Range(0, ClassSaves.SeatCount).All(
                other => _social.OrdinaryMatrixLevel(seat, other, 0) == 2 && _social.OrdinaryMatrixLevel(seat, other, 1) == 2);
            if (!neutral || Draw() % LunchWithdrawalDrawRange > LunchWithdrawalChanceBoundary)
            {
                continue;
            }

            _lunchWithdrawn.Add(seat);
            _actors.SetMotion(seat, false, gesture: CampusGesture.LunchWithdrawal, animationRate: 0);
        }
    }
}
