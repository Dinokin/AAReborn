using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Campus;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private Func<int, bool> _waitForRoom = null!;

    private void WalkTo(int destination)
    {
        if (!CanNavigate || InDoorway)
            return;

        if (Travel.PlanRoute(_currentRoom, destination) is not { } route)
            return;

        _autonomy?.TakeManualPlayerControl();

        if (!QueueRoomRoute(route))
            return;

        if (_map.Visible)
        {
            _map.Close();
            PauseRoomActors(false);
            CueRequested?.Invoke(CampusCue.Confirm);
            RefreshHud();
        }

        _autonomy?.CheckFollowerDestination(destination);
    }

    private bool QueueRoomRoute(int destination) => Travel.PlanRoute(_currentRoom, destination) is { } path && QueueRoomRoute(path);

    private bool QueueRoomRoute(IReadOnlyList<int> path)
    {
        StopWalking();
        Travel.QueueRoute(path);

        return StartNextLeg();
    }

    private void StartPursuit(int seat)
    {
        CampusPursuitPlan plan = _simulation.PlanPursuit(seat);

        switch (plan.Status)
        {
            case CampusPursuitStatus.Unavailable:
            case CampusPursuitStatus.Unreachable:
                if (Travel.PursuitSeat == seat || Travel.QueuedPursuitSeat == seat)
                    StopWalking();

                if (plan.Status == CampusPursuitStatus.Unreachable)
                    ShowNotice("There is no walkable route to that classmate.");

                return;
            case CampusPursuitStatus.Withdrawn:
                StopWalking();
                SelectRoomClassmate(seat);
                UpdateClassmateRing();

                return;
            case CampusPursuitStatus.Ready:
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }

        if (plan.Route is null)
            StopWalking();
        else if (!QueueRoomRoute(plan.Route))
            return;

        Travel.BeginPursuit(seat);
        SelectRoomClassmate(seat);

        if (plan.Route is null)
            ApproachClassmate(plan.Target);
    }

    private void ShowTarget(int seat)
    {
        RosterMember member = _details.Roster[seat];
        var targetName = $"{member.Family} {member.Given}";
        _hud.SetTarget(targetName);
    }

    private void ApproachClassmate(Vector3 target)
    {
        switch (_simulation.ApproachClassmate(target))
        {
            case CampusApproach.Wait:
                _avatar?.SetRunning(false);

                return;
            case CampusApproach.Unreachable:
                StopWalking();
                ShowNotice("There is no walkable route to that classmate.");

                return;
            case CampusApproach.Arrived:
                FinishApproach(target);

                return;
            case CampusApproach.Walking:
                if (_simulation.GroupEncounterApproach is null && Travel.PursuitSeat is { } partner)
                    PrepareConversationPartner(partner);

                _avatar?.SetRunning(Travel.ManualMotion.Running);

                return;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    private void FinishApproach(Vector3 target)
    {
        if (Travel.ContinueApproach(PlayerPosition, target))
        {
            ApproachClassmate(target);

            return;
        }

        int? seat = _simulation.FinishApproach(target);
        _actor.Transform = _world.PlayerLocation.Pose;
        _avatar?.SetRunning(false);

        if (seat is { } partner && !CompletePlayerGroupEncounterApproach(partner))
            OpenConversation(partner, new ConversationPresentation(CampusContactKind.Greeting));
    }

    private void WalkToFloor(Vector2 position)
    {
        if (!ReadControlAvailability().CanUseRoomControls)
            return;

        IReadOnlyList<Vector3> points = _room.PathToFloor(PlayerPosition, position);

        if (points.Count == 0)
            return;

        _autonomy?.TakeManualPlayerControl();
        StopWalking();
        SetWaypoints(points);
    }

    private void WalkToStatue()
    {
        if (!ReadControlAvailability().CanUseRoomControls)
            return;

        WalkToHotspot(CampusRouteAction.Statue, _room.PathToStatue(PlayerPosition));
    }

    private void WalkToHotspot(CampusRouteAction arrival, CampusAnchorPath path)
    {
        if (path.Points.Count == 0)
            return;

        _autonomy?.TakeManualPlayerControl();
        StopWalking();
        _simulation.WalkToHotspot(arrival, path);
        _avatar?.SetRunning(Travel.ManualMotion.Running);
    }

    private bool StartNextLeg()
    {
        int destination = Travel.NextRoom ?? throw new InvalidOperationException("No remaining campus route.");
        CampusDoorPath path = _room.PathToDoor(PlayerPosition, destination);

        if (!Travel.SetDoor(path))
        {
            StopWalking();
            _autonomy?.CancelPlayerActivity();
            ShowNotice("There is no walkable route to that doorway.");

            return false;
        }

        if (_assetWorker is { Busy: false } worker)
            PrepareRoom(worker, DestinationArt(destination));

        SetWaypoints(path.Points);

        return true;
    }

    private void SetWaypoints(IReadOnlyList<Vector3> points)
    {
        Travel.QueueWaypoints(points);
        _avatar?.SetRunning(Travel.ManualMotion.Running);
    }

    private void StopWalking()
    {
        CancelConversationPartner();
        bool wasForced = ForcedTravel;
        FinishDismissal();
        _simulation.StopTravel();

        if (_population.AlternatePlayer is { Appearance.Clothing: not ClothingPreviewState.Dressed })
            _population.ParkPlayer(null);

        _hud.SetTarget("");
        _avatar?.SetRunning(false);

        if (wasForced)
            RefreshHud();
    }

    private bool WaitForRoom(int destination) => _assetWorker is { } worker && (PreparingDestination(worker, destination) || _population.WaitingForModels(destination));

    private void AdvanceManualTravel(double delta)
    {
        _avatar?.SetAnimationRate(Travel.ManualMotion.Rate);

        if (!Travel.Walking)
            return;

        CampusRouteResult result = _simulation.AdvanceTravel(delta, _player, _waitForRoom);
        _actor.Transform = _world.PlayerLocation.Pose;
        PresentRoute(result);

        if (result.CheckActivityArrival && result.Action != CampusRouteAction.Stop && Travel.CompleteActivityArrival(_currentRoom))
            RefreshHud();
    }

    private void PresentRoute(in CampusRouteResult result)
    {
        switch (result.Action)
        {
            case CampusRouteAction.Moving:
                return;
            case CampusRouteAction.Clothes:
                OpenClothesSelector(result.ArrivalYaw);

                return;
            case CampusRouteAction.ClubDesk:
                OpenClubPicker(result.ArrivalYaw);

                return;
            case CampusRouteAction.SpecialDoor:
                ArriveAtSpecialDoor();

                return;
            case CampusRouteAction.Station:
                CompleteStationDeparture(result.Departure!);

                return;
            case CampusRouteAction.Statue:
                _avatar?.SetRunning(false);
                StopNpcVoice();
                StatueRequested?.Invoke();

                return;
            case CampusRouteAction.Crossing:
                PresentCrossing(result.Crossing!.Value);

                return;
            case CampusRouteAction.Stop:
                StopWalking();

                return;
            case CampusRouteAction.Replan:
                StartPursuit(result.Seat);

                return;
            case CampusRouteAction.Approach:
                ApproachClassmate(result.Target);

                return;
            case CampusRouteAction.Contact:
                FinishApproach(result.Target);

                return;
            case CampusRouteAction.NextLeg:
                StartNextLeg();

                return;
            case CampusRouteAction.WalkInside:
                SetWaypoints(_room.PathIntoView(PlayerPosition));

                return;
            case CampusRouteAction.Idle:
                StopPlayerRunning();

                return;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    private void PresentCrossing(CampusRoomCrossing crossing)
    {
        if (!ShowRoom(crossing.Destination, crossing: crossing.ExitFrame))
        {
            StopWalking();
            _autonomy?.CancelPlayerActivity();
            ShowNotice("The original room artwork could not be loaded.");

            return;
        }

        ShowClassmates();

        if (crossing.WalkInside)
        {
            if (_autonomy?.PlanPlayerRoomWalk() is { Count: > 0 } roomWalk)
            {
                SetWaypoints(roomWalk);
            }
            else
            {
                Travel.CompleteActivityArrival(_currentRoom);
                StopPlayerRunning();
                RefreshHud();
            }

            return;
        }

        SetWaypoints(_room.ArrivalPath);

        if (Travel.Walking)
        {
            Travel.BeginArrival();

            return;
        }

        CampusRouteResult next = _simulation.ContinueRoute(true);
        PresentRoute(next);

        if (next.Action != CampusRouteAction.Stop && Travel.CompleteActivityArrival(_currentRoom))
            RefreshHud();
    }
}