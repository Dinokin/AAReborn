using AAReborn.AssetLoading;
using AAReborn.Gameplay.Campus;
using AAReborn.Settings;
using Godot;
using static AAReborn.Gameplay.Campus.OriginalCampusRooms;

namespace AAReborn.Rendering.Rooms;

internal sealed class CampusRoomArt
{
    private readonly Dictionary<string, Texture2D?> _backdropTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Texture2D> _retainedBackdrops = [];
    private readonly Dictionary<RoomArtKey, RoomArt> _roomArt = [];
    private bool _artChanged;

    internal CampusRoomState CampusRooms { get; } = new();
    private Dictionary<int, Room> Rooms => CampusRooms.Rooms;

    internal Func<PreparedRoomArt?>? PrepareRoomArt(int roomId, bool evening)
    {
        var key = new RoomArtKey(roomId, evening);

        if (_roomArt.ContainsKey(key) || !Rooms.TryGetValue(roomId, out Room? room))
            return null;

        BackdropSnapshot cached = CachedBackdrops(room.Backdrops, evening);
        bool readNavigation = !CampusRooms.HasNavigation(roomId);

        var request = new RoomRead(room.Backdrops, room, readNavigation, GameSettings.Instance.HighPolyCampus);

        return () => PreparedRoomArt.Read(key, request, cached.Frames);
    }

    internal Task<PreparedRoomArt?>? PrepareEncounterBackdrop(int roomId, bool evening, CancellationToken cancellation)
    {
        var key = new RoomArtKey(roomId, evening);

        if (_roomArt.ContainsKey(key))
            return null;

        Backdrop[] layers;

        try
        {
            layers = Rooms.TryGetValue(roomId, out Room? room) ? room.Backdrops : ReadPrivateBackdrops(roomId).ToArray();
        }
        catch (Exception error) when (IsRoomAssetError(error) || error is UnauthorizedAccessException)
        {
            return null;
        }

        BackdropSnapshot cached = CachedBackdrops(layers, evening);

        return cached.NeedsRead ? Assets.Instance.PrepareInBackground(ReadLayers, cancellation) : null;

        PreparedRoomArt? ReadLayers(CancellationToken stop) => PreparedRoomArt.Read(key, new RoomRead(layers, null, false), cached.Frames, stop);
    }

    private BackdropSnapshot CachedBackdrops(Backdrop[] layers, bool evening)
    {
        // A worker can outlive the live texture cache. Snapshot only the projection and availability.
        var cachedBackdrops = new Dictionary<string, RoomFrame?>(StringComparer.OrdinalIgnoreCase);
        var needsRead = false;

        foreach (Backdrop backdrop in layers)
        {
            if (!evening || !CaptureBackdrop("U_" + backdrop.File))
                CaptureBackdrop(backdrop.File);
        }

        return new BackdropSnapshot(cachedBackdrops, needsRead);

        bool CaptureBackdrop(string file)
        {
            if (!_backdropTextures.TryGetValue($"{Assets.RoomArtworkPack}/{file}", out Texture2D? texture))
            {
                needsRead = true;

                return false;
            }

            cachedBackdrops[file] = texture is null ? null : RoomFrame.FromTexture(texture);

            return texture is not null;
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
            if (rooms.Contains(key))
                continue;

            art.Release();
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
            art.Release();

        _roomArt.Clear();

        foreach (Texture2D? texture in _backdropTextures.Values)
            texture?.Dispose();

        _backdropTextures.Clear();
    }

    internal List<LoadedBackdrop> LoadPrivateBackdrops(RoomArtKey key, Backdrop[]? prepared = null)
    {
        if (_roomArt.TryGetValue(key, out RoomArt? art))
            return art.Backdrops;

        var backdrops = new List<LoadedBackdrop>(prepared?.Length ?? 1);

        foreach (Backdrop backdrop in prepared ?? ReadPrivateBackdrops(key.RoomId))
        {
            if (LoadBackdrop(backdrop.File, key.Evening) is { } texture)
                backdrops.Add(new LoadedBackdrop(backdrop, texture));
        }

        if (backdrops.Count != 0)
        {
            _roomArt.Add(key, new RoomArt(backdrops, null));
            _artChanged = true;
        }

        return backdrops;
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

        art = new RoomArt(backdrops, geometry)
        {
            Frame = frame
        };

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

    private readonly record struct BackdropSnapshot(Dictionary<string, RoomFrame?> Frames, bool NeedsRead);

    internal readonly record struct RoomArtKey(int RoomId, bool Evening);
    internal readonly record struct LoadedBackdrop(Backdrop Definition, Texture2D Texture);

    internal sealed record RoomArt(List<LoadedBackdrop> Backdrops, Node3D? Geometry)
    {
        internal RoomFrame Frame { get; init; } = RoomFrame.Original;
        internal SubViewport? Background { get; set; }
        internal int BackgroundViews { get; set; }
        internal Action? ResizeBackground { get; set; }

        internal void Release()
        {
            Geometry?.Free();

            // Switching artwork packs can invalidate the cache while an encounter still displays this texture.
            if (BackgroundViews == 0)
                Background?.QueueFree();

            Background = null;
        }
    }
}