internal sealed class CampusRoomRoutes(Func<int, string?> routeTable, Func<int, IReadOnlyList<int>> exits, Func<string, string[][]> readRows)
{
    private readonly Dictionary<int, Dictionary<int, int[]>> _routes = [];
    private Dictionary<int, int>? _dismissalRooms;

    internal int DismissalRoom(int roomId)
    {
        // 4EAD00 builds the room-indexed GetOut vector used by 5A85D0.
        if (_dismissalRooms is null)
        {
            _dismissalRooms = [];
            foreach (var row in readRows("MP_tousou.lst"))
            {
                if (row.Length >= 2 && CampusRoomId.TryRead(row[0], out int sourceRoomId) && CampusRoomId.TryRead(row[1], out int destination))
                {
                    _dismissalRooms[sourceRoomId] = destination;
                }
            }
        }

        return _dismissalRooms.GetValueOrDefault(roomId, -1);
    }

    internal IReadOnlyList<int> GetRoute(int origin, int destination)
    {
        if (routeTable(origin) is not { } file || routeTable(destination) is null)
        {
            return [];
        }

        if (origin == destination)
        {
            return [origin];
        }

        if (!_routes.TryGetValue(origin, out var routes))
        {
            routes = ReadRoutes(origin, file);
            _routes.Add(origin, routes);
        }

        return routes.TryGetValue(destination, out var path) ? path : [];
    }

    private Dictionary<int, int[]> ReadRoutes(int origin, string file)
    {
        var routes = new Dictionary<int, int[]>();
        foreach (var row in readRows(file))
        {
            if (!CampusRoomId.TryRead(row[0], out int destination))
            {
                continue;
            }

            var steps = row.Skip(1)
                .Where(
                    step => step.Length > 0)
                .ToArray();
            var path = new int[steps.Length];
            if (path.Length < 2)
            {
                continue;
            }

            bool valid = true;
            for (int stepIndex = 0; stepIndex < steps.Length; stepIndex++)
            {
                if (CampusRoomId.TryRead(steps[stepIndex], out path[stepIndex]) && routeTable(path[stepIndex]) is not null)
                {
                    if (stepIndex == 0)
                        continue;

                    int previousRoom = path[stepIndex - 1];
                    if (exits(previousRoom).Contains(path[stepIndex]))
                        continue;
                }

                valid = false;
                break;
            }
            if (valid && path[0] == origin && path[^1] == destination)
            {
                routes.TryAdd(destination, path);
            }
        }

        return routes;
    }
}
