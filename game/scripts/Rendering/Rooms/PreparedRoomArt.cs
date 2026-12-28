using AAReborn.AssetLoading;
using AAReborn.Gameplay.Campus;
using Godot;
using static AAReborn.Gameplay.Campus.OriginalCampusRooms;
using static AAReborn.Rendering.Rooms.CampusRoomArt;

namespace AAReborn.Rendering.Rooms;

internal readonly record struct RoomRead(Backdrop[] Layers, Room? Geometry, bool Navigation, bool PrepareCollisions = false);

internal sealed class PreparedRoomArt(RoomArtKey key, Backdrop[] layers) : IDisposable
{
    private Dictionary<int, CampusRoomNavigation>? _arrivalNavigation;
    private Dictionary<int, Room>? _roomDefinitions;
    internal RoomArtKey Key { get; } = key;
    internal Backdrop[] Layers { get; } = layers;
    internal Dictionary<string, Resource?> Backdrops { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal RoomFrame Frame { get; private set; } = RoomFrame.Original;
    internal List<ShaderMaterial>? AdditiveMaterials { get; private set; }
    internal Node3D? Geometry { get; set; }
    internal CampusRoomNavigation? Navigation { get; private set; }

    public void Dispose()
    {
        Geometry?.Free();
        Geometry = null;

        foreach (Resource? resource in Backdrops.Values)
            resource?.Dispose();

        Backdrops.Clear();
    }

    internal static PreparedRoomArt? ReadInitial(int roomId, bool evening, IEnumerable<int>? arrivalRooms)
    {
        Dictionary<int, Room> rooms = ReadRooms();

        if (!rooms.TryGetValue(roomId, out Room? room))
            return null;

        PreparedRoomArt? prepared = Read(new RoomArtKey(roomId, evening), new RoomRead(room.Backdrops, room, true, arrivalRooms is null), []);

        if (prepared is null)
            return null;

        prepared._roomDefinitions = rooms;
        prepared._arrivalNavigation = [];

        // Door selection needs the reciprocal anchor before the next room's artwork is requested.
        foreach (int arrivalRoomId in arrivalRooms ?? rooms.Keys)
        {
            if (arrivalRoomId == roomId || !rooms.TryGetValue(arrivalRoomId, out Room? arrivalRoom))
                continue;

            try
            {
                if (OriginalCampusNavigation.Read(arrivalRoom) is { } navigation)
                    prepared._arrivalNavigation.Add(arrivalRoomId, navigation);
            }
            catch (Exception error) when (IsRoomAssetError(error) || error is UnauthorizedAccessException)
            {
                // A room still loads its navigation on demand if preparation fails.
            }
        }

        return prepared;
    }

    internal void ApplyInitialTables(CampusRoomState rooms)
    {
        rooms.InstallInitial(_roomDefinitions, _arrivalNavigation);
    }

    internal static PreparedRoomArt? Read(RoomArtKey key, RoomRead request, Dictionary<string, RoomFrame?> cachedBackdrops, CancellationToken cancellation = default)
    {
        var prepared = new PreparedRoomArt(key, request.Layers);

        try
        {
            foreach (Backdrop backdrop in request.Layers)
            {
                cancellation.ThrowIfCancellationRequested();
                RoomFrame? projection = key.Evening ? ReadBackdrop("U_" + backdrop.File) : null;
                projection ??= ReadBackdrop(backdrop.File);

                if (projection is null)
                {
                    if (backdrop.Mode == BackdropMode.Base)
                        return prepared;

                    continue;
                }

                if (request.Geometry is null || backdrop.Bounds != new Rect2(Vector2.Zero, FrameSize))
                    continue;

                if (backdrop.Mode == BackdropMode.Base)
                    prepared.Frame = projection.Value;
                else if (backdrop.Mode == BackdropMode.Additive)
                    prepared.AdditiveMaterials ??= [];
            }

            if (request.Geometry is { } room)
            {
                prepared.Navigation = request.Navigation ? OriginalCampusNavigation.Read(room) : null;

                if (CampusRoomGeometry.ReadRoomModel(room, key.Evening) is { } modelBytes)
                    prepared.Geometry = CampusRoomGeometry.BuildRoom(modelBytes, prepared.Frame, null, new RoomGeometryPreparation(prepared.AdditiveMaterials, request.PrepareCollisions));
            }

            return prepared;
        }
        catch (Exception error) when (IsRoomAssetError(error) || error is UnauthorizedAccessException)
        {
            // A direct room load still handles failed assets and reports their errors.
            prepared.Dispose();

            return null;
        }
        catch
        {
            prepared.Dispose();

            throw;
        }

        RoomFrame? ReadBackdrop(string file)
        {
            if (cachedBackdrops.TryGetValue(file, out RoomFrame? cached))
                return cached;

            if (!prepared.Backdrops.TryGetValue(file, out Resource? resource))
            {
                if (request.Geometry is not null)
                {
                    resource = Assets.Instance.ReadTexture(Assets.RoomArtworkPack, file);
                }
                else
                {
                    // Encounter tasks have no render-thread pump at shutdown. Leave GPU resources to the room view.
                    if (Assets.FindBuiltInBackground(file) is not null)
                        return RoomFrame.Original;

                    resource = Assets.DecodeTextureImage(Assets.Instance.ReadSharedMember(Assets.RoomArtworkPack, file), file);
                }

                prepared.Backdrops.Add(file, resource);
            }

            if (resource is null)
                return null;

            return resource is Texture2D texture ? RoomFrame.FromTexture(texture) : RoomFrame.Original;
        }
    }
}