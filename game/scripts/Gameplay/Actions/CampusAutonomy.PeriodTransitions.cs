using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Campus;
using Godot;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int LunchWithdrawalChanceBoundary = 50;
    private const int LunchWithdrawalDrawRange = 100;
    private readonly HashSet<int> _lunchWithdrawn = [];
    private readonly Dictionary<int, Transform3D> _skipClassPoses = [];
    private CampusPeriod? _withdrawalPeriod;

    internal void PreserveSkipClassPose(int seat)
    {
        if (_world.Location(seat) is { } location)
            _skipClassPoses[seat] = location.Pose;
    }

    internal void InitializeLunchWithdrawal(CampusPeriod period)
    {
        if (_withdrawalPeriod == period)
            return;

        _withdrawalPeriod = period;

        if (CampusSchedule.IsFreeTime(period))
            _lunchWithdrawn.Clear();

        foreach (int seat in _class.Roster.Keys)
        {
            if (_world.Location(seat) is not { } location || location.Room is (int)CampusRoom.MaleHome or (int)CampusRoom.FemaleHome)
                continue;

            if (_skipClassPoses.Remove(seat, out Transform3D preserved))
            {
                Transform3D restored = location.Pose;
                restored.Origin = preserved.Origin;
                _world.Move(seat, location.Room, restored);

                continue;
            }

            if (period != CampusPeriod.Lunch || seat == _class.PlayerSeat || seat == GameSession.TeacherSeat || _social.Sociability(seat) != 0)
                continue;

            bool neutral = Enumerable.Range(0, GameSession.SeatCount).All(otherSeat => _social.OrdinaryMatrixLevel(seat, otherSeat, 0) == 2 && _social.OrdinaryMatrixLevel(seat, otherSeat, 1) == 2);

            if (!neutral || _draw() % LunchWithdrawalDrawRange > LunchWithdrawalChanceBoundary)
                continue;

            _lunchWithdrawn.Add(seat);

            if (_world.Routes.SeatPose(location.Room, seat) is { } deskPose)
                _world.Move(seat, location.Room, deskPose);

            _world.SetMotion(seat, new CampusActorMotion(false)
            {
                Gesture = CampusGesture.DeskSleep,
                Rate = 0,
                EyeExpression = CampusEyeExpression.Closed
            });
        }
    }

    internal bool IsLunchWithdrawn(int seat) => _lunchWithdrawn.Contains(seat);
}