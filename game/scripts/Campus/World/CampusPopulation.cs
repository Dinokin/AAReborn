using Godot;

internal readonly record struct CampusActorLocation(int Room, Transform3D Pose);

public partial class CampusPopulation : Node3D
{
    // Public rooms from the Monday morning capture, with a classroom stop for the test.
    private static readonly int[] InitialPlacementRooms = [(int)CampusRoom.CampusRoute, (int)CampusRoom.BuildingEntrance, (int)CampusRoom.ClassroomFront, (int)CampusRoom.Classroom, (int)CampusRoom.CafeteriaFront, (int)CampusRoom.AthleticField];
    private const float Spacing = 32;

    private readonly Dictionary<int, CampusActorLocation> _locations = [];
    private readonly Dictionary<int, CampusAvatar?> _avatars = [];
    private readonly Dictionary<int, IReadOnlyList<Transform3D>> _anchors = [];
    private readonly Dictionary<int, (bool Walking, bool Running, int Action, int Partner, CampusGesture? Gesture, float Rate)> _motions = [];
    private ClassData _details = null!;
    private CampusRoomView _layout = null!;
    private int _visibleRoom = -1;
    private Node3D? _visibleActors;
    private int? _markedSeat;

    internal IEnumerable<int> Seats
    {
        get
        {
            return _locations.Keys;
        }
    }

    internal CampusSchoolDay SchoolDay
    {
        get;
        private set;
    } = null!;

    internal void RemoveClassmate(int actorSeat)
    {
        SchoolDay.Remove(actorSeat);
        _locations.Remove(actorSeat);
        _motions.Remove(actorSeat);
        if (_avatars.Remove(actorSeat, out var avatar))
        {
            avatar?.QueueFree();
        }

        if (_markedSeat == actorSeat)
        {
            _markedSeat = null;
        }
    }

    internal void Configure(
        ClassData details,
        CampusRoomView layout,
        int playerRoomId,
        Vector3 playerPosition)
    {
        _details = details;
        _layout = layout;
        SchoolDay = new CampusSchoolDay(details);
        foreach (int actorSeat in details.Roster.Keys)
        {
            global::CampusSchoolDay schoolDay = SchoolDay;
            int startingActorSeat = actorSeat;
            int startingRoomId = actorSeat == details.PlayerSeat ? playerRoomId : -1;
            schoolDay.InitializeActorState(startingActorSeat, 0, startingRoomId);
        }

        var initialPlacements = Classmates().Select(
            (classmateEntry, placementOrdinal) =>
            (classmateEntry.Key, classmateEntry.Key == ClassSaves.TeacherSeat ? (int)CampusRoom.StaffRoom : InitialPlacementRooms[placementOrdinal % InitialPlacementRooms.Length]));
        Place(initialPlacements, playerRoomId, playerPosition);
    }

    internal bool TryGetLocation(int actorSeat, out CampusActorLocation location)
    {
        return _locations.TryGetValue(actorSeat, out location);
    }

    internal int? PickVisibleClassmate(Vector3 origin, Vector3 direction, float nearest)
    {
        int? picked = null;
        foreach (var (seat, avatar) in _avatars)
        {
            if (avatar is null || avatar.GetParent() != _visibleActors || !avatar.IsVisibleInTree())
            {
                continue;
            }

            float distance = avatar.PickDistance(origin, direction);
            if (distance >= nearest)
            {
                continue;
            }

            nearest = distance;
            picked = seat;
        }

        return picked;
    }

    internal bool IsVisibleClassmate(int actorSeat)
    {
        var avatar = _avatars.GetValueOrDefault(actorSeat);

        return avatar is not null && avatar.GetParent() == _visibleActors && avatar.IsVisibleInTree();
    }

    internal void MarkClassmate(int? markedSeat, CampusRing ring = CampusRing.None)
    {
        if (_markedSeat is { } previousMarkedSeat && previousMarkedSeat != markedSeat)
        {
            _avatars.GetValueOrDefault(previousMarkedSeat)?.SetRing(CampusRing.None);
        }

        if (markedSeat is { } currentMarkedSeat)
        {
            _avatars.GetValueOrDefault(currentMarkedSeat)?.SetRing(ring);
        }

        _markedSeat = markedSeat;
    }

    internal void ApplyPeriod(CampusPeriod period, int playerRoomId, Vector3 playerPosition)
    {
        SetPeriod(period);
        var assignments = Classmates()
            .Select(
                classmateEntry => (Seat: classmateEntry.Key, Room: CampusSchedule.ActivityRoomId(period, _details, classmateEntry.Value)))
            .Where(
                scheduledPlacement => scheduledPlacement.Room.HasValue)
            .Select(
                scheduledPlacement => (scheduledPlacement.Seat, scheduledPlacement.Room!.Value))
            .ToArray();
        Place(assignments, playerRoomId, playerPosition);
    }

    internal void SetPeriod(CampusPeriod period)
    {
        SchoolDay.BeginPeriod(period);
        foreach (int actorSeat in _locations.Keys)
        {
            RefreshAppearance(actorSeat);
        }
    }

    internal bool PrepareForPeriod(int actorSeat, int roomId)
    {
        if (!SchoolDay.Prepare(actorSeat, roomId))
        {
            return false;
        }

        RefreshAppearance(actorSeat);

        return true;
    }

    internal void SetClothingState(int actorSeat, ClothingPreviewState clothing)
    {
        SchoolDay.SetClothingState(actorSeat, clothing);
        RefreshAppearance(actorSeat);
    }

    internal void RestoreRoomClothing(int actorSeat)
    {
        SchoolDay.RestoreRoomClothing(actorSeat);
        RefreshAppearance(actorSeat);
    }

    private void RefreshAppearance(int actorSeat)
    {
        if (_avatars.TryGetValue(actorSeat, out var prior) && prior is null)
        {
            _avatars.Remove(actorSeat);
        }

        if (_avatars.GetValueOrDefault(actorSeat) is { } avatar &&
            (avatar.GetMeta("outfit_index", 0).AsInt32() != SchoolDay.Outfit(actorSeat) ||
             avatar.GetMeta("clothing_state", (int)ClothingPreviewState.Dressed).AsInt32() != (int)SchoolDay.ClothingState(actorSeat)))
        {
            avatar.QueueFree();
            _avatars.Remove(actorSeat);
        }
        SyncAvatar(actorSeat);
    }

    internal void ShowRoom(int roomId, Node3D actorRoot)
    {
        MarkClassmate(null);
        _visibleRoom = roomId;
        _visibleActors = actorRoot;
        foreach (var seat in _locations.Keys)
        {
            RefreshAppearance(seat);
        }
    }

    internal void Move(int actorSeat, int roomId, Transform3D pose)
    {
        var previousLocation = _locations[actorSeat];
        _locations[actorSeat] = new(roomId, pose);
        SchoolDay.EnterRoom(actorSeat, roomId);
        if (roomId != previousLocation.Room)
        {
            RefreshAppearance(actorSeat);
        }
        else if (roomId == _visibleRoom && _avatars.GetValueOrDefault(actorSeat) is { } avatar)
        {
            avatar.Transform = pose;
        }
    }

    internal void SetMotion(
        int actorSeat,
        bool walking,
        bool running = false,
        int actionId = -1,
        int partner = -1,
        CampusGesture? gesture = null,
        float animationRate = 1)
    {
        _motions[actorSeat] = (walking, running, actionId, partner, gesture, animationRate);
        if (actorSeat == _details.PlayerSeat && _autoPlayerAvatar is { } playerAvatar)
        {
            ApplyMotion(actorSeat, playerAvatar);
        }

        if (_avatars.GetValueOrDefault(actorSeat) is { } avatar)
        {
            ApplyMotion(actorSeat, avatar);
        }
    }

    internal IReadOnlyList<Transform3D> WalkableAnchors(int roomId)
    {
        return Anchors(roomId);
    }

    internal double GestureDuration(int actorSeat, CampusGesture gesture)
    {
        return (actorSeat == _details.PlayerSeat ? _autoPlayerAvatar : _avatars.GetValueOrDefault(actorSeat))?.GestureDuration(gesture) ?? 0;
    }

    private void SyncAvatar(int actorSeat)
    {
        if (actorSeat == _details.PlayerSeat)
        {
            return;
        }

        var location = _locations[actorSeat];
        var actorRoot = _visibleActors;
        if (actorRoot is null || location.Room != _visibleRoom)
        {
            _avatars.GetValueOrDefault(actorSeat)?.Hide();
            if (_avatars.GetValueOrDefault(actorSeat) is { } hidden && hidden.GetParent() != this)
            {
                hidden.Reparent(this, keepGlobalTransform: false);
                hidden.ProcessMode = ProcessModeEnum.Disabled;
            }

            return;
        }
        if (!_avatars.TryGetValue(actorSeat, out var avatar))
        {
            avatar = BuildAvatar(actorSeat);
            _avatars.Add(actorSeat, avatar);
        }
        if (avatar is null)
        {
            return;
        }

        avatar.Transform = location.Pose;
        avatar.SetRoomFootwear(location.Room);
        global::CampusAvatar visibleAvatar = avatar;
        bool isCarryingBag = SchoolDay.CarryingBag(actorSeat);
        visibleAvatar.SetCarryingBag(isCarryingBag);
        avatar.ProcessMode = ProcessModeEnum.Inherit;
        avatar.Show();
        if (avatar.GetParent() is null)
        {
            actorRoot.AddChild(avatar);
        }
        else if (avatar.GetParent() != actorRoot)
        {
            avatar.Reparent(actorRoot, keepGlobalTransform: false);
        }

        ApplyMotion(actorSeat, avatar);
    }

    private void ApplyMotion(int actorSeat, CampusAvatar avatar)
    {
        var idleMotion = (Walking: false, Running: false, Action: (int)CampusAction.None, Partner: -1, Gesture: (CampusGesture?)null, Rate: 1f);
        var motion = _motions.GetValueOrDefault(actorSeat, idleMotion);
        avatar.SetAnimationRate(motion.Rate);
        if (motion.Walking && motion.Running)
        {
            avatar.SetRunning(true);
        }
        else
        {
            avatar.SetWalking(motion.Walking);
        }

        if (motion.Gesture is { } gesture)
        {
            avatar.PlayGesture(gesture);
        }
        else
        {
            avatar.ClearGesture();
        }

        avatar.SetMeta("activity", motion.Action);
        avatar.SetMeta("partner_seat", motion.Partner);
    }

    private IEnumerable<KeyValuePair<int, RosterMember>> Classmates()
    {
        return _details.Roster.Where(
            rosterEntry => rosterEntry.Key != _details.PlayerSeat).OrderBy(
                rosterEntry => rosterEntry.Key);
    }

    private void Place(IEnumerable<(int Seat, int Room)> assignments, int playerRoomId, Vector3 playerPosition)
    {
        var requestedPlacements = assignments.ToArray();
        var moving = requestedPlacements.Select(
            placement => placement.Seat).ToHashSet();
        var stationary = _locations.Where(
            locationEntry => !moving.Contains(locationEntry.Key))
            .Select(
                locationEntry => locationEntry.Value);
        var playerPose = new Transform3D(Basis.Identity, playerPosition);
        var playerLocation = new CampusActorLocation(playerRoomId, playerPose);
        var occupied = stationary.Append(playerLocation)
            .ToLookup(
                location => location.Room,
                location => location.Pose.Origin)
            .ToDictionary(
                group => group.Key,
                group => group.ToList());

        foreach (var (seat, requestedRoom) in requestedPlacements)
        {
            int placementRoomId = requestedRoom;
            var anchors = Anchors(placementRoomId);
            if (anchors.Count == 0)
            {
                if (_locations.ContainsKey(seat))
                {
                    continue;
                }

                placementRoomId = playerRoomId;
                anchors = Anchors(placementRoomId);
                if (anchors.Count == 0)
                {
                    continue;
                }
            }
            if (!occupied.TryGetValue(placementRoomId, out var used))
            {
                global::System.Collections.Generic.Dictionary<int, global::System.Collections.Generic.List<global::Godot.Vector3>> occupiedPositionsByRoom = occupied;
                int occupiedRoomId = placementRoomId;
                global::System.Collections.Generic.List<global::Godot.Vector3> occupiedPositions = used = [];
                occupiedPositionsByRoom.Add(occupiedRoomId, occupiedPositions);
            }

            // Prefer the visible, well-spaced anchors. In a crowded room use the farthest free point.
            var best = anchors[0];
            float bestSpace = -1;
            foreach (var anchor in anchors)
            {
                float space = used.Count == 0 ? float.PositiveInfinity : used.Min(
                    point => point.DistanceSquaredTo(anchor.Origin));
                if (space <= bestSpace)
                {
                    continue;
                }

                best = anchor;
                bestSpace = space;
                if (space >= Spacing * Spacing)
                {
                    break;
                }
            }
            used.Add(best.Origin);
            _locations[seat] = new(placementRoomId, best);
            SchoolDay.EnterRoom(seat, placementRoomId);
        }
    }

    private IReadOnlyList<Transform3D> Anchors(int roomId)
    {
        if (!_anchors.TryGetValue(roomId, out var anchors))
        {
            global::System.Collections.Generic.Dictionary<int, global::System.Collections.Generic.IReadOnlyList<global::Godot.Transform3D>> anchorsByRoom = _anchors;
            int anchorRoomId = roomId;
            global::System.Collections.Generic.IReadOnlyList<global::Godot.Transform3D> roomAnchors = anchors = _layout.ClassmateSpawns(roomId);
            anchorsByRoom.Add(anchorRoomId, roomAnchors);
        }

        return anchors;
    }

    private CampusAvatar? BuildAvatar(int actorSeat)
    {
        try
        {
            global::RosterMember rosterMember = _details.Roster[actorSeat];
            int outfitIndex = SchoolDay.Outfit(actorSeat);
            var clothing = SchoolDay.ClothingState(actorSeat);
            var avatar = CampusAvatar.Build(
                rosterMember,
                controlled: false,
                outfitIndex: outfitIndex,
                clothingState: clothing);
            global::CampusAvatar builtAvatar = avatar;
            global::Godot.StringName outfitMetadataKey = "outfit_index";
            global::Godot.Variant outfitMetadataValue = SchoolDay.Outfit(actorSeat);
            builtAvatar.SetMeta(outfitMetadataKey, outfitMetadataValue);
            avatar.Name = $"Classmate{actorSeat}";
            avatar.SetMeta("seat", actorSeat);

            return avatar;
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
        {
            string avatarLoadFailureMessage = $"Could not load the campus model for seat {actorSeat + 1}. {error.Message}";
            GD.PushWarning(avatarLoadFailureMessage);

            return null;
        }
    }
}
