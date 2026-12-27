using AAReborn.AssetLoading;
using AAReborn.Gameplay.Campus;
using AAReborn.Settings;
using Godot;
using static AAReborn.Gameplay.Campus.OriginalCampusRooms;

namespace AAReborn.Rendering.Rooms;

internal sealed class CampusRoomArt
{
    private const int RecentRoomLimit = 16;

    private readonly Dictionary<string, Texture2D?> _backdropTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RoomArtKey> _recentRooms = new(RecentRoomLimit);
    private readonly HashSet<Texture2D> _retainedBackdrops = [];
    private readonly Dictionary<RoomArtKey, RoomArt> _roomArt = [];
    private bool _artChanged;

    internal CampusRoomState CampusRooms { get; } = new();
    private Dictionary<int, Room> Rooms => CampusRooms.Rooms;

    internal void Remember(RoomArtKey? presented, bool eveningChanged)
    {
        if (eveningChanged)
            _recentRooms.Clear();

        _artChanged = true;

        if (presented is not { } key)
            return;

        _recentRooms.Remove(key);

        if (_recentRooms.Count == RecentRoomLimit)
            _recentRooms.RemoveAt(0);

        _recentRooms.Add(key);
    }

    internal Func<PreparedRoomArt?>? PrepareRoomArt(int roomId, bool evening)
    {
        var key = new RoomArtKey(roomId, evening);

        if (_roomArt.ContainsKey(key) || !Rooms.TryGetValue(roomId, out Room? room))
            return null;

        Dictionary<string, RoomFrame?> cachedBackdrops = CachedBackdrops(room.Backdrops, evening);
        bool readNavigation = !CampusRooms.HasNavigation(roomId);

        var request = new RoomRead(room.Backdrops, room, readNavigation, GameSettings.Instance.HighPolyCampus);

        return () => PreparedRoomArt.Read(key, request, cachedBackdrops);
    }

    internal Task<PreparedRoomArt?>? PrepareEncounterBackdrop(int roomId, bool evening, CancellationToken cancellation)
    {
        Backdrop[] layers;

        try
        {
            layers = Rooms.TryGetValue(roomId, out Room? room) ? room.Backdrops : ReadPrivateBackdrops(roomId).ToArray();
        }
        catch (Exception error) when (IsRoomAssetError(error) || error is UnauthorizedAccessException)
        {
            return null;
        }

        Dictionary<string, RoomFrame?> cached = CachedBackdrops(layers, evening);

        foreach (Backdrop layer in layers)
        {
            if (evening && cached.GetValueOrDefault("U_" + layer.File) is not null)
                continue;

            if (!cached.ContainsKey(layer.File) || (evening && !cached.ContainsKey("U_" + layer.File)))
                return Assets.Instance.PrepareInBackground(ReadLayers, cancellation);
        }

        return null;

        PreparedRoomArt? ReadLayers(CancellationToken stop) => PreparedRoomArt.Read(new RoomArtKey(roomId, evening), new RoomRead(layers, null, false), cached, stop);
    }

    private Dictionary<string, RoomFrame?> CachedBackdrops(Backdrop[] layers, bool evening)
    {
        // A worker can outlive the live texture cache. Snapshot only the projection and availability.
        var cachedBackdrops = new Dictionary<string, RoomFrame?>(StringComparer.OrdinalIgnoreCase);

        foreach (Backdrop backdrop in layers)
        {
            CaptureBackdrop(backdrop.File);

            if (evening)
                CaptureBackdrop("U_" + backdrop.File);
        }

        return cachedBackdrops;

        void CaptureBackdrop(string file)
        {
            if (_backdropTextures.TryGetValue($"{Assets.RoomArtworkPack}/{file}", out Texture2D? texture))
                cachedBackdrops[file] = texture is null ? null : RoomFrame.FromTexture(texture);
        }
    }

    internal void CacheBackdropImages(PreparedRoomArt prepared)
    {
        foreach ((string file, Resource? resource) in prepared.Backdrops)
        {
            var textureKey = $"{Assets.RoomArtworkPack}/{file}";

            if (_backdropTextures.ContainsKey(textureKey))
                continue;

            if (resource is Texture2D texture)
            {
                _backdropTextures.Add(textureKey, texture);
                prepared.Backdrops.Remove(file);
            }
            else
            {
                _backdropTextures.Add(textureKey, resource is Image image ? Assets.CreateTexture(image, file) : null);
            }
        }
    }

    internal void CachePreparedRoomArt(PreparedRoomArt? prepared)
    {
        if (prepared is null)
            return;

        using (prepared)
        {
            prepared.ApplyInitialTables(CampusRooms);
            RoomArtKey key = prepared.Key;

            if (_roomArt.ContainsKey(key))
                return;

            try
            {
                CacheBackdropImages(prepared);

                if (prepared.Navigation is { } navigation)
                    CampusRooms.InstallNavigation(key.RoomId, navigation);

                LoadRoomArt(key, Rooms[key.RoomId], prepared);
            }
            catch (Exception error) when (IsRoomAssetError(error))
            {
                // Entering the room reports an asset failure if it is still present.
            }
        }
    }

    internal void RetainRoomArt(List<RoomArtKey> rooms, bool windowChanged)
    {
        if (!_artChanged && !windowChanged)
            return;

        _artChanged = false;
        var removed = false;

        foreach ((RoomArtKey key, RoomArt art) in _roomArt)
        {
            if (rooms.Contains(key) || _recentRooms.Contains(key))
                continue;

            art.Geometry?.Free();
            _roomArt.Remove(key);
            removed = true;
        }

        if (!removed)
            return;

        // A room can share its base texture with another room or its evening variant.
        foreach (RoomArt art in _roomArt.Values)
        {
            foreach (LoadedBackdrop backdrop in art.Backdrops)
                _retainedBackdrops.Add(backdrop.Texture);
        }

        foreach ((string file, Texture2D? texture) in _backdropTextures)
        {
            if (texture is not null && _retainedBackdrops.Contains(texture))
                continue;

            _backdropTextures.Remove(file);
            texture?.Dispose();
        }

        _retainedBackdrops.Clear();
    }

    internal void ClearRoomArt()
    {
        foreach (RoomArt art in _roomArt.Values)
            art.Geometry?.Free();

        _roomArt.Clear();
        _recentRooms.Clear();

        foreach (Texture2D? texture in _backdropTextures.Values)
            texture?.Dispose();

        _backdropTextures.Clear();
    }

    internal RoomArt? LoadRoomArt(RoomArtKey key, Room room, PreparedRoomArt? prepared = null)
    {
        if (_roomArt.TryGetValue(key, out RoomArt? art))
            return art;

        var backdrops = new List<LoadedBackdrop>(room.Backdrops.Length);
        Texture2D? additive = null;
        RoomFrame frame = RoomFrame.Original;

        foreach (Backdrop backdrop in room.Backdrops)
        {
            if (LoadBackdrop(backdrop.File, key.Evening) is not { } texture)
            {
                if (backdrop.Mode == BackdropMode.Base)
                {
                    // DEVIATION: original AAReborn cached missing base art. Entry now retries reading it. Reason: a backdrop can become available later.
                    _backdropTextures.Remove($"{Assets.RoomArtworkPack}/{backdrop.File}");

                    if (key.Evening)
                        _backdropTextures.Remove($"{Assets.RoomArtworkPack}/U_{backdrop.File}");

                    return null;
                }

                continue;
            }

            backdrops.Add(new LoadedBackdrop(backdrop, texture));

            if (backdrop.Mode == BackdropMode.Base && backdrop.Bounds == new Rect2(Vector2.Zero, FrameSize))
                frame = RoomFrame.FromTexture(texture);
            else if (backdrop.Mode == BackdropMode.Additive && backdrop.Bounds == new Rect2(Vector2.Zero, FrameSize))
                additive = texture;
        }

        Node3D? geometry = null;

        if (prepared is not null)
        {
            if (prepared.Frame != frame || prepared.AdditiveMaterials is not null != additive is not null)
                return null;

            if (prepared.AdditiveMaterials is { } materials)
                foreach (ShaderMaterial material in materials)
                    material.SetShaderParameter("light_overlay", additive!);

            geometry = prepared.Geometry;
            prepared.Geometry = null;
        }
        else if (CampusRoomGeometry.ReadRoomModel(room, key.Evening) is { } modelBytes)
        {
            geometry = CampusRoomGeometry.BuildRoom(modelBytes, frame, additive);
        }

        art = new RoomArt(backdrops, geometry);
        _roomArt.Add(key, art);
        _artChanged = true;

        return art;
    }

    internal static bool IsRoomAssetError(Exception error) => error is IOException or ArgumentException or InvalidDataException or NotSupportedException;

    internal Texture2D? LoadBackdrop(string file, bool evening)
    {
        Assets assets = Assets.Instance;

        if (evening && assets.Texture(Assets.RoomArtworkPack, "U_" + file, _backdropTextures) is { } alternate)
            return alternate;

        return assets.Texture(Assets.RoomArtworkPack, file, _backdropTextures);
    }

    internal readonly record struct RoomArtKey(int RoomId, bool Evening);
    internal readonly record struct LoadedBackdrop(Backdrop Definition, Texture2D Texture);
    internal sealed record RoomArt(List<LoadedBackdrop> Backdrops, Node3D? Geometry);
}