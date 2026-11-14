using Godot;

public partial class CampusPopulation : Node3D
{
    // Public rooms from the Monday morning capture, with a classroom stop for the test.
    private static readonly int[] ArrivalRooms = [3, 8, 11, 19, 24, 29];
    private const int StaffRoom = 16;
    private const float Spacing = 32;

    private readonly Dictionary<int, (int Room, Transform3D Pose)> _locations = [];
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

    internal void RemoveClassmate(int seat)
    {
        SchoolDay.Remove(seat);
        _locations.Remove(seat);
        _motions.Remove(seat);
        if (_avatars.Remove(seat, out var avatar))
        {
            avatar?.QueueFree();
        }

        if (_markedSeat == seat)
        {
            _markedSeat = null;
        }
    }

    internal void Configure(
        ClassData details,
        CampusRoomView layout,
        int playerRoom,
        Vector3 playerPosition)
    {
        _details = details;
        _layout = layout;
        SchoolDay = new CampusSchoolDay(details);
        foreach (int seat in details.Roster.Keys)
        {
            SchoolDay.Start(seat, 0, seat == details.PlayerSeat ? playerRoom : -1);
        }

        var assignments = Classmates().Select(
            (entry, index) =>
            (entry.Key, entry.Key == ClassSaves.SeatCount - 1 ? StaffRoom : ArrivalRooms[index % ArrivalRooms.Length]));
        Place(assignments, playerRoom, playerPosition);
    }

    internal bool TryGetLocation(int seat, out (int Room, Transform3D Pose) location)
    {
        return _locations.TryGetValue(seat, out location);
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

    internal void MarkClassmate(int? seat, CampusRing ring = CampusRing.None)
    {
        if (_markedSeat is { } previous && previous != seat)
        {
            _avatars.GetValueOrDefault(previous)?.SetRing(CampusRing.None);
        }

        if (seat is { } current)
        {
            _avatars.GetValueOrDefault(current)?.SetRing(ring);
        }

        _markedSeat = seat;
    }

    internal void ApplyPeriod(CampusPeriod period, int playerRoom, Vector3 playerPosition)
    {
        SetPeriod(period);
        var assignments = Classmates()
            .Select(
                entry => (Seat: entry.Key, Room: CampusSchedule.ActivityRoom(period, _details, entry.Value)))
            .Where(
                entry => entry.Room.HasValue)
            .Select(
                entry => (entry.Seat, entry.Room!.Value))
            .ToArray();
        Place(assignments, playerRoom, playerPosition);
    }

    internal void SetPeriod(CampusPeriod period)
    {
        SchoolDay.BeginPeriod(period);
        foreach (int seat in _locations.Keys)
        {
            RefreshAppearance(seat);
        }
    }

    internal bool PrepareForPeriod(int seat, int room)
    {
        if (!SchoolDay.Prepare(seat, room))
        {
            return false;
        }

        RefreshAppearance(seat);

        return true;
    }

    private void RefreshAppearance(int seat)
    {
        if (_avatars.TryGetValue(seat, out var prior) && prior is null)
        {
            _avatars.Remove(seat);
        }

        if (_avatars.GetValueOrDefault(seat) is { } avatar &&
            avatar.GetMeta("outfit_index", 0).AsInt32() != SchoolDay.Outfit(seat))
        {
            avatar.QueueFree();
            _avatars.Remove(seat);
        }
        SyncAvatar(seat);
    }

    internal void ShowRoom(int room, Node3D actorRoot)
    {
        MarkClassmate(null);
        _visibleRoom = room;
        _visibleActors = actorRoot;
        foreach (var seat in _locations.Keys)
        {
            SyncAvatar(seat);
        }
    }

    internal void Move(int seat, int room, Transform3D pose)
    {
        var previous = _locations[seat];
        _locations[seat] = (room, pose);
        SchoolDay.EnterRoom(seat, room);
        if (room != previous.Room)
        {
            SyncAvatar(seat);
        }
        else if (room == _visibleRoom && _avatars.GetValueOrDefault(seat) is { } avatar)
        {
            avatar.Transform = pose;
        }
    }

    internal void SetMotion(
        int seat,
        bool walking,
        bool running = false,
        int action = -1,
        int partner = -1,
        CampusGesture? gesture = null,
        float animationRate = 1)
    {
        _motions[seat] = (walking, running, action, partner, gesture, animationRate);
        if (seat == _details.PlayerSeat && _autoPlayerAvatar is { } playerAvatar)
        {
            ApplyMotion(seat, playerAvatar);
        }

        if (_avatars.GetValueOrDefault(seat) is { } avatar)
        {
            ApplyMotion(seat, avatar);
        }
    }

    internal IReadOnlyList<Transform3D> WalkableAnchors(int room)
    {
        return Anchors(room);
    }

    internal double GestureDuration(int seat, CampusGesture gesture)
    {
        return (seat == _details.PlayerSeat ? _autoPlayerAvatar : _avatars.GetValueOrDefault(seat))?.GestureDuration(gesture) ?? 0;
    }

    private void SyncAvatar(int seat)
    {
        if (seat == _details.PlayerSeat)
        {
            return;
        }

        var location = _locations[seat];
        var actorRoot = _visibleActors;
        if (actorRoot is null || location.Room != _visibleRoom)
        {
            _avatars.GetValueOrDefault(seat)?.Hide();
            if (_avatars.GetValueOrDefault(seat) is { } hidden && hidden.GetParent() != this)
            {
                hidden.Reparent(this, keepGlobalTransform: false);
                hidden.ProcessMode = ProcessModeEnum.Disabled;
            }

            return;
        }
        if (!_avatars.TryGetValue(seat, out var avatar))
        {
            avatar = BuildAvatar(seat);
            _avatars.Add(seat, avatar);
        }
        if (avatar is null)
        {
            return;
        }

        avatar.Transform = location.Pose;
        avatar.SetRoomFootwear(location.Room);
        avatar.SetCarryingBag(SchoolDay.CarryingBag(seat));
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

        ApplyMotion(seat, avatar);
    }

    private void ApplyMotion(int seat, CampusAvatar avatar)
    {
        var motion = _motions.GetValueOrDefault(seat, (Walking: false, Running: false, Action: -1, Partner: -1,
            Gesture: (CampusGesture?)null, Rate: 1f));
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
            entry => entry.Key != _details.PlayerSeat).OrderBy(
                entry => entry.Key);
    }

    private void Place(IEnumerable<(int Seat, int Room)> assignments, int playerRoom, Vector3 playerPosition)
    {
        var next = assignments.ToArray();
        var moving = next.Select(
            entry => entry.Seat).ToHashSet();
        var occupied = _locations.Where(
            entry => !moving.Contains(entry.Key))
            .Select(
                entry => entry.Value)
            .Append((Room: playerRoom, Pose: new Transform3D(Basis.Identity, playerPosition)))
            .ToLookup(
                location => location.Room,
                location => location.Pose.Origin)
            .ToDictionary(
                group => group.Key,
                group => group.ToList());

        foreach (var (seat, requestedRoom) in next)
        {
            int room = requestedRoom;
            var anchors = Anchors(room);
            if (anchors.Count == 0)
            {
                if (_locations.ContainsKey(seat))
                {
                    continue;
                }

                room = playerRoom;
                anchors = Anchors(room);
                if (anchors.Count == 0)
                {
                    continue;
                }
            }
            if (!occupied.TryGetValue(room, out var used))
            {
                occupied.Add(room, used = []);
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
            _locations[seat] = (room, best);
            SchoolDay.EnterRoom(seat, room);
        }
    }

    private IReadOnlyList<Transform3D> Anchors(int room)
    {
        if (!_anchors.TryGetValue(room, out var anchors))
        {
            _anchors.Add(room, anchors = _layout.ClassmateSpawns(room));
        }

        return anchors;
    }

    private CampusAvatar? BuildAvatar(int seat)
    {
        try
        {
            var avatar = CampusAvatar.Build(_details.Roster[seat], controlled: false, outfitIndex: SchoolDay.Outfit(seat));
            avatar.SetMeta("outfit_index", SchoolDay.Outfit(seat));
            avatar.Name = $"Classmate{seat}";
            avatar.SetMeta("seat", seat);

            return avatar;
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidDataException or NotSupportedException)
        {
            GD.PushWarning($"Could not load the campus model for seat {seat + 1}. {error.Message}");

            return null;
        }
    }
}
