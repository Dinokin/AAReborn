using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.Campus;
using AAReborn.Settings;
using Godot;
using Godot.Collections;
using static AAReborn.Content.Original.OriginalCampusRooms;

namespace AAReborn.Rendering;

internal sealed class CampusRoomArt
{
    private const int RecentRoomLimit = 16;
    internal static readonly RoomFrame OriginalFrame = new(new Rect2(-RoomArtwork.Frame / 2, RoomArtwork.Frame), RoomArtwork.Frame.X);

    private readonly System.Collections.Generic.Dictionary<string, Texture2D?> _backdropTextures = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RoomArtKey> _recentRooms = new(RecentRoomLimit);
    private readonly HashSet<Texture2D> _retainedBackdrops = [];
    private readonly System.Collections.Generic.Dictionary<RoomArtKey, RoomArt> _roomArt = [];
    private bool _artChanged;

    internal OriginalCampusRooms CampusRooms { get; } = new();
    private System.Collections.Generic.Dictionary<int, Room> Rooms => CampusRooms.Rooms;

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

        System.Collections.Generic.Dictionary<string, RoomFrame?> cachedBackdrops = CachedBackdrops(room.Backdrops, evening);
        bool readNavigation = !CampusRooms.HasNavigation(roomId);

        var request = new RoomRead(room.Backdrops, room, readNavigation, GameSettings.Instance.HighPolyCampus);

        return () => ReadPreparedRoomArt(key, request, cachedBackdrops);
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

        System.Collections.Generic.Dictionary<string, RoomFrame?> cached = CachedBackdrops(layers, evening);

        foreach (Backdrop layer in layers)
        {
            if (evening && cached.GetValueOrDefault("U_" + layer.File) is not null)
                continue;

            if (!cached.ContainsKey(layer.File) || (evening && !cached.ContainsKey("U_" + layer.File)))
                return Assets.Instance.PrepareInBackground(ReadLayers, cancellation);
        }

        return null;

        PreparedRoomArt? ReadLayers(CancellationToken stop) => ReadPreparedRoomArt(new RoomArtKey(roomId, evening), new RoomRead(layers, null, false), cached, stop);
    }

    private System.Collections.Generic.Dictionary<string, RoomFrame?> CachedBackdrops(Backdrop[] layers, bool evening)
    {
        // A worker can outlive the live texture cache. Snapshot only the projection and availability.
        var cachedBackdrops = new System.Collections.Generic.Dictionary<string, RoomFrame?>(StringComparer.OrdinalIgnoreCase);

        foreach (Backdrop backdrop in layers)
        {
            CaptureBackdrop(backdrop.File);

            if (evening)
                CaptureBackdrop("U_" + backdrop.File);
        }

        return cachedBackdrops;

        void CaptureBackdrop(string file)
        {
            if (_backdropTextures.TryGetValue($"{Artwork}/{file}", out Texture2D? texture))
                cachedBackdrops[file] = texture is null ? null : ArtworkFrame(texture);
        }
    }

    private static PreparedRoomArt? ReadPreparedRoomArt(RoomArtKey key, RoomRead request, System.Collections.Generic.Dictionary<string, RoomFrame?> cachedBackdrops, CancellationToken cancellation = default)
    {
        var prepared = new PreparedRoomArt(key);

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
                prepared.Navigation = request.Navigation ? ReadNavigation(room) : null;

                if (ReadRoomModel(room, key.Evening) is { } modelBytes)
                    prepared.Geometry = prepared.Frame.BuildGeometry(modelBytes, null, prepared.AdditiveMaterials, request.PrepareCollisions);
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
                    resource = Assets.Instance.ReadTexture(Artwork, file);
                }
                else
                {
                    // Encounter tasks have no render-thread pump at shutdown. Leave GPU resources to the room view.
                    if (Assets.FindBuiltInBackground(file) is not null)
                        return OriginalFrame;

                    resource = Assets.DecodeTextureImage(Assets.Instance.ReadSharedMember(Artwork, file), file);
                }

                prepared.Backdrops.Add(file, resource);
            }

            if (resource is null)
                return null;

            return resource is Texture2D texture ? ArtworkFrame(texture) : OriginalFrame;
        }
    }

    internal void CacheBackdropImages(PreparedRoomArt prepared)
    {
        foreach ((string file, Resource? resource) in prepared.Backdrops)
        {
            var textureKey = $"{Artwork}/{file}";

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
        RoomFrame frame = OriginalFrame;

        foreach (Backdrop backdrop in room.Backdrops)
        {
            if (LoadBackdrop(backdrop.File, key.Evening) is not { } texture)
            {
                if (backdrop.Mode == BackdropMode.Base)
                {
                    // DEVIATION: original AAReborn cached missing base art. Entry now retries reading it. Reason: a backdrop can become available later.
                    _backdropTextures.Remove($"{Artwork}/{backdrop.File}");

                    if (key.Evening)
                        _backdropTextures.Remove($"{Artwork}/U_{backdrop.File}");

                    return null;
                }

                continue;
            }

            backdrops.Add(new LoadedBackdrop(backdrop, texture));

            if (backdrop.Mode == BackdropMode.Base && backdrop.Bounds == new Rect2(Vector2.Zero, FrameSize))
                frame = ArtworkFrame(texture);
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
        else if (ReadRoomModel(room, key.Evening) is { } modelBytes)
        {
            geometry = frame.BuildGeometry(modelBytes, additive);
        }

        art = new RoomArt(backdrops, geometry);
        _roomArt.Add(key, art);
        _artChanged = true;

        return art;
    }

    private static byte[]? ReadRoomModel(Room room, bool evening)
    {
        if (room.Model.Length == 0)
            return null;

        Assets assets = Assets.Instance;

        if (evening && assets.ReadSharedMember(Artwork, "U_" + room.Model, true) is { } alternate)
            return alternate;

        return assets.ReadSharedMember(Artwork, room.Model);
    }

    internal static bool IsRoomAssetError(Exception error) => error is IOException or ArgumentException or InvalidDataException or NotSupportedException;

    internal Texture2D? LoadBackdrop(string file, bool evening)
    {
        Assets assets = Assets.Instance;

        if (evening && assets.Texture(Artwork, "U_" + file, _backdropTextures) is { } alternate)
            return alternate;

        return assets.Texture(Artwork, file, _backdropTextures);
    }

    internal static RoomFrame ArtworkFrame(Texture2D texture)
    {
        Vector2 pixels = texture.GetSize();
        Vector2 artwork = RoomArtwork.ArtworkSize(pixels);

        Vector2 scale = artwork / pixels;
        Rect2 overlay = texture.HasMeta(Assets.ArtworkFrame) ? ToCanvas(texture.GetMeta(Assets.ArtworkFrame).AsRect2()) : OriginalFrame.Source;
        Rect2 projection = texture.HasMeta(Assets.BundledBackground) ? BundledProjection(texture.ResourceName) : default;

        return projection == default ? new RoomFrame(overlay, artwork.X) : new RoomFrame(ToCanvas(projection), artwork.X, overlay);

        Rect2 ToCanvas(Rect2 bounds) => new(bounds.Position * scale - artwork / 2, bounds.Size * scale);
    }

    private static Rect2 BundledProjection(ReadOnlySpan<char> backgroundId)
    {
        if (backgroundId.StartsWith("U_"))
            backgroundId = backgroundId[2..];

        // Camera bounds in bundled pixels, weighted toward landmarks near walking anchors and shared across lighting variants.
        return backgroundId switch
        {
            "MP00_00" => new Rect2(320, -2.4f, 2421.4f, 1332.6f),
            "MP01_00" => new Rect2(354, 0, 2384, 1328),
            "MP02_00" => new Rect2(298.8f, -0.3f, 2403.7f, 1336.2f),
            "MP03_00" => new Rect2(383, 91, 2315, 1233),
            "MP04_00" => new Rect2(175.5f, 2.3f, 2433, 1348.2f),
            "MP05_00" => new Rect2(328.9f, -0.6f, 2338.4f, 1341.7f),
            "MP06_00" => new Rect2(335.9f, 0.7f, 2387.7f, 1343.8f),
            "MP08_00" => new Rect2(328.5f, -0.9f, 2442.1f, 1349),
            "MP09_00" => new Rect2(407, 80.6f, 2257.3f, 1255.1f),
            "MP10_00" => new Rect2(360.3f, 6.2f, 2447.1f, 1340.7f),
            "MP11_00" => new Rect2(363, -0.3f, 2401.7f, 1340.7f),
            "MP13_00" => new Rect2(266.1f, -5.9f, 2450, 1353.2f),
            "MP15_00" => new Rect2(292.9f, 7.9f, 2439.4f, 1339.8f),
            "MP16_00" => new Rect2(322.3f, 21.7f, 2382.2f, 1313),
            "MP21_00" => new Rect2(286, -6.4f, 2401.6f, 1345.8f),
            "MP23_00" => new Rect2(353.5f, 0.4f, 2362.9f, 1339.4f),
            "MP27_00" => new Rect2(286.9f, -1.6f, 2420.2f, 1348.8f),
            "MP28_00" => new Rect2(161.6f, 7, 2445.6f, 1346.5f),
            "MP30_00" => new Rect2(274.7f, -12.1f, 2346.5f, 1350.9f),
            "MP32_00" => new Rect2(290.7f, 13.2f, 2486, 1350.8f),
            "MP38_00" => new Rect2(372.9f, 0, 2355.8f, 1347.5f),
            "MP39_00" => new Rect2(383.4f, 13.7f, 2402.6f, 1334.6f),
            _ => default
        };
    }

    private readonly record struct RoomRead(Backdrop[] Layers, Room? Geometry, bool Navigation, bool PrepareCollisions = false);

    internal readonly record struct RoomFrame(Rect2 Source, float Width, Rect2? OverlaySource = null)
    {
        internal float ViewportWidthFactor => RoomArtwork.Frame.Aspect() / Source.Size.Aspect();

        // Cover the canvas on both axes without resizing the GPU target between rooms.
        internal Vector2 ProjectionScale
        {
            get
            {
                Vector2 scale = Source.Size / RoomArtwork.Frame;

                return scale / Mathf.Min(scale.X, scale.Y);
            }
        }

        internal Vector2I PhotoSize => new(Mathf.RoundToInt(Width), FrameSize.Y);

        internal Node3D BuildGeometry(byte[] modelBytes, Texture2D? additive, List<ShaderMaterial>? additiveMaterials = null, bool prepareCollisions = false)
        {
            using Dictionary? builtInTextures = CampusRoomGeometry.FindBuiltInTextures(modelBytes);
            XxModel model = Assets.Instance.ReadModel(modelBytes, skipTextures: builtInTextures is not null);

            return new CampusRoomGeometry(model, additive)
            {
                BuiltInTextures = builtInTextures,
                ArtworkFrame = Source,
                ArtworkWidth = Width,
                AdditiveMaterials = additiveMaterials,
                PrepareCollisions = prepareCollisions
            }.Build();
        }

        internal Rect2 Fit(Vector2 canvas)
        {
            RoomArtwork.ArtworkFit fit = RoomArtwork.FitRoom(canvas, Width);

            return new Rect2(Source.Position * fit.Zoom + fit.Offset, Source.Size * fit.Zoom);
        }
    }

    internal readonly record struct RoomArtKey(int RoomId, bool Evening);
    internal readonly record struct LoadedBackdrop(Backdrop Definition, Texture2D Texture);
    internal sealed record RoomArt(List<LoadedBackdrop> Backdrops, Node3D? Geometry);

    internal sealed class PreparedRoomArt(RoomArtKey key) : IDisposable
    {
        private System.Collections.Generic.Dictionary<int, CampusRoomNavigation>? _arrivalNavigation;
        private System.Collections.Generic.Dictionary<int, Room>? _roomDefinitions;
        internal RoomArtKey Key { get; } = key;
        internal System.Collections.Generic.Dictionary<string, Resource?> Backdrops { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal RoomFrame Frame { get; set; } = OriginalFrame;
        internal List<ShaderMaterial>? AdditiveMaterials { get; set; }
        internal Node3D? Geometry { get; set; }
        internal CampusRoomNavigation? Navigation { get; set; }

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
            System.Collections.Generic.Dictionary<int, Room> rooms = ReadRooms();

            if (!rooms.TryGetValue(roomId, out Room? room))
                return null;

            PreparedRoomArt? prepared = ReadPreparedRoomArt(new RoomArtKey(roomId, evening), new RoomRead(room.Backdrops, room, true, arrivalRooms is null), []);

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
                    if (ReadNavigation(arrivalRoom) is { } navigation)
                        prepared._arrivalNavigation.Add(arrivalRoomId, navigation);
                }
                catch (Exception error) when (IsRoomAssetError(error) || error is UnauthorizedAccessException)
                {
                    // A room still loads its navigation on demand if preparation fails.
                }
            }

            return prepared;
        }

        internal void ApplyInitialTables(OriginalCampusRooms rooms)
        {
            rooms.InstallInitial(_roomDefinitions, _arrivalNavigation);
        }
    }
}