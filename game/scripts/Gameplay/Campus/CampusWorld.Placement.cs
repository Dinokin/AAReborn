using Godot;

namespace AAReborn.Gameplay.Campus;

internal readonly record struct CampusRoomPointReservation(int Room, string Anchor);

internal sealed partial class CampusWorld
{
    private const float Spacing = 32;
    private const int StackAnchorLimit = 256;

    internal CampusRoomAnchor? ReserveRoomPoint(int seat, int room, Func<int> draw)
    {
        // 558420 releases the previous point before 505F70 filters and shuffles the authored URO list.
        _roomPoints.Remove(seat);
        _occupiedRoomPoints.Clear();

        foreach (CampusRoomPointReservation reservation in _roomPoints.Values)
        {
            if (reservation.Room == room)
                _occupiedRoomPoints.Add(reservation.Anchor);
        }

        ReadOnlySpan<CampusRoomAnchor> anchors = routes.WanderAnchors(room);
        Span<int> candidates = anchors.Length <= StackAnchorLimit ? stackalloc int[anchors.Length] : new int[anchors.Length];
        var count = 0;

        for (var index = 0; index < anchors.Length; index++)
        {
            if (!_occupiedRoomPoints.Contains(anchors[index].Name))
                candidates[count++] = index;
        }

        if (count == 0)
            return null;

        CampusRoomAnchor point = anchors[candidates[CampusRandom.FirstShuffledIndex(count, draw)]];
        _roomPoints.Add(seat, new CampusRoomPointReservation(room, point.Name));

        return point;
    }

    private void ReservePlacementPoint(int seat, CampusActorLocation location)
    {
        // Sampled spawn poses project onto the floor without changing the authored point's X/Z.
        _roomPoints.Remove(seat);
        Vector3 position = location.Pose.Origin;

        foreach (CampusRoomAnchor anchor in routes.WanderAnchors(location.Room))
        {
            if (!Mathf.IsEqualApprox(anchor.Pose.Origin.X, position.X) || !Mathf.IsEqualApprox(anchor.Pose.Origin.Z, position.Z))
                continue;

            var reservation = new CampusRoomPointReservation(location.Room, anchor.Name);

            if (!_roomPoints.ContainsValue(reservation))
                _roomPoints.Add(seat, reservation);

            return;
        }
    }

    private void Place(IEnumerable<Placement> assignments, int playerRoomId, Vector3 playerPosition, Func<int>? draw = null)
    {
        Placement[] requestedPlacements = assignments.ToArray();
        var moving = requestedPlacements.Select(placement => placement.Seat).ToHashSet();
        var occupied = new Dictionary<int, List<Vector3>>();

        foreach ((int seat, CampusActorLocation location) in _locations)
        {
            if (!moving.Contains(seat))
                OccupiedPositions(location.Room).Add(location.Pose.Origin);
        }

        OccupiedPositions(playerRoomId).Add(playerPosition);

        foreach ((int seat, int requestedRoom) in requestedPlacements)
        {
            int placementRoomId = requestedRoom;
            IReadOnlyList<Transform3D> anchors = Anchors(placementRoomId);

            if (anchors.Count == 0)
            {
                if (_locations.ContainsKey(seat))
                    continue;

                placementRoomId = playerRoomId;
                anchors = Anchors(placementRoomId);

                if (anchors.Count == 0)
                    continue;
            }

            List<Vector3> used = OccupiedPositions(placementRoomId);
            Transform3D spawn = SelectSpawn(anchors, used, draw);
            used.Add(spawn.Origin);
            var location = new CampusActorLocation(placementRoomId, spawn);
            Enter(seat, location);
            ReservePlacementPoint(seat, location);
        }

        List<Vector3> OccupiedPositions(int room)
        {
            if (!occupied.TryGetValue(room, out List<Vector3>? positions))
            {
                positions = [];
                occupied.Add(room, positions);
            }

            return positions;
        }
    }

    private static Transform3D SelectSpawn(IReadOnlyList<Transform3D> anchors, List<Vector3> occupied, Func<int>? draw)
    {
        if (draw is not null)
        {
            // 505F70 removes occupied points and 5064E0 shuffles the remainder before choosing the first.
            // DEVIATION: original tracks authored point IDs; now compares walkable poses. Reason: the campus world stores positions and rooms.
            Span<int> candidates = anchors.Count <= StackAnchorLimit ? stackalloc int[anchors.Count] : new int[anchors.Count];
            var count = 0;

            for (var index = 0; index < anchors.Count; index++)
            {
                if (!occupied.Contains(anchors[index].Origin))
                    candidates[count++] = index;
            }

            if (count > 0)
                return anchors[candidates[CampusRandom.FirstShuffledIndex(count, draw)]];
        }

        Transform3D best = anchors[0];
        float bestSpace = -1;

        foreach (Transform3D anchor in anchors)
        {
            float space = float.PositiveInfinity;

            foreach (Vector3 point in occupied)
                space = Math.Min(space, point.DistanceSquaredTo(anchor.Origin));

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
        if (!_anchors.TryGetValue(roomId, out IReadOnlyList<Transform3D>? anchors))
        {
            anchors = spawnAnchors(roomId);
            _anchors.Add(roomId, anchors);
        }

        return anchors;
    }

    private sealed record Placement(int Seat, int Room);
}