using Godot;

internal readonly record struct CampusActorLocation(int Room, Transform3D Pose);

internal readonly record struct CampusActorMotion(bool Walking, bool Running)
{
    internal int Action { get; init; } = (int)CampusAction.None;
    internal int Partner { get; init; } = -1;
    internal CampusGesture? Gesture
    {
        get; init;
    }
    internal float Rate { get; init; } = 1f;
}

internal sealed class CampusWorld(ClassData details, Func<int, IReadOnlyList<Transform3D>> spawnAnchors)
{
    private const float Spacing = 32;
    private readonly Dictionary<int, CampusActorLocation> _locations = [];
    private readonly Dictionary<int, IReadOnlyList<Transform3D>> _anchors = [];
    private readonly Dictionary<int, CampusActorMotion> _motions = [];

    internal IReadOnlyDictionary<int, CampusActorLocation> Locations => _locations;
    internal CampusSchoolDay SchoolDay { get; } = new(details);

    internal void Enter(int seat, CampusActorLocation location)
    {
        _locations[seat] = location;
        SchoolDay.EnterRoom(seat, location.Room);
    }

    internal void PlaceTemporarily(int seat, CampusActorLocation location)
    {
        _locations[seat] = location;
    }

    internal void PlaceAtHome(int seat, CampusActorLocation location)
    {
        _locations[seat] = location;
        SchoolDay.PlaceAtHome(seat, location.Room);
    }

    internal void TryAdd(int seat, CampusActorLocation location)
    {
        _locations.TryAdd(seat, location);
    }

    internal bool Remove(int seat)
    {
        bool removed = _locations.Remove(seat);
        _motions.Remove(seat);

        return removed;
    }

    internal void SetMotion(int seat, CampusActorMotion motion)
    {
        _motions[seat] = motion;
    }

    internal CampusActorMotion Motion(int seat)
    {
        return _motions.GetValueOrDefault(seat, new(false, false));
    }

    internal void Place(IEnumerable<(int Seat, int Room)> assignments, int playerRoomId, Vector3 playerPosition, Func<int>? draw = null)
    {
        foreach (var placement in FindPlacements(assignments, playerRoomId, playerPosition, draw))
            Enter(placement.Seat, placement.Location);
    }

    internal void Stage(IEnumerable<(int Seat, int Room)> assignments, int playerRoomId, Vector3 playerPosition)
    {
        foreach (var placement in FindPlacements(assignments, playerRoomId, playerPosition, null))
        {
            _locations[placement.Seat] = placement.Location;
            SchoolDay.UpdateRoom(placement.Seat, placement.Location.Room);
        }
    }

    private sealed record Placement(int Seat, CampusActorLocation Location);

    private IEnumerable<Placement> FindPlacements(IEnumerable<(int Seat, int Room)> assignments, int playerRoomId, Vector3 playerPosition, Func<int>? draw)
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
                used = [];
                occupied.Add(placementRoomId, used);
            }

            var spawn = SelectSpawn(anchors, used, draw);
            used.Add(spawn.Origin);
            yield return new(seat, new(placementRoomId, spawn));
        }
    }

    private static Transform3D SelectSpawn(IReadOnlyList<Transform3D> anchors, List<Vector3> occupied, Func<int>? draw)
    {
        if (draw is not null)
        {
            // 505F70 removes occupied points and 5064E0 shuffles the remainder before choosing the first.
            // DEVIATION: original tracks authored point IDs; now compares walkable poses. Reason: the campus world stores positions and rooms.
            var candidates = anchors.Where(anchor => !occupied.Contains(anchor.Origin)).ToArray();
            CampusSocialState.Shuffle(candidates, draw);
            if (candidates.Length > 0)
                return candidates[0];
        }

        var best = anchors[0];
        float bestSpace = -1;
        foreach (var anchor in anchors)
        {
            float space = occupied.Count == 0 ? float.PositiveInfinity : occupied.Min(point => point.DistanceSquaredTo(anchor.Origin));
            if (space <= bestSpace)
                continue;

            best = anchor;
            bestSpace = space;
            if (space >= Spacing * Spacing)
                break;
        }

        return best;
    }

    internal IReadOnlyList<Transform3D> Anchors(int roomId)
    {
        if (!_anchors.TryGetValue(roomId, out var anchors))
        {
            anchors = spawnAnchors(roomId);
            _anchors.Add(roomId, anchors);
        }

        return anchors;
    }
}
