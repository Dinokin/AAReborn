using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Archives;
using AAReborn.Formats.Original.Textures;
using AAReborn.Settings;
using AAReborn.Storage;
using AAReborn.Storage.Hardlinker;
using AAReborn.Storage.Installation;
using AAReborn.Storage.Settings;
using Godot;
using Environment = System.Environment;
using Timer = Godot.Timer;

namespace AAReborn.AssetLoading;

public partial class Assets : Node
{
    private const string UiPack = "jg2p06_00_00";
    private const string EditorPack = "jg2e06_00_00";
    private const string AudioPack = "jg2p07_00_00";
    private const int CacheCheckSeconds = 6;
    private const int MaximumLooseBytes = 128 * 1024 * 1024;
    private const int MaximumFaceNamesBytes = 1024 * 1024;
    private const int PatternIdDigits = 3;
    private const int MaximumPatternId = 999;

    private const int PngFirstChunk = 33;
    private const int PngFrameLength = 8;
    private const int PngChunkOverhead = 12;
    private const int ArtworkHeaderLength = PngFirstChunk + PngChunkOverhead + PngFrameLength;
    private static readonly IInstallationFiles DefaultFiles = new DesktopInstallationFiles("data");
    private static IInstallationFiles? _configuredFiles;
    private static volatile EngineLog? _activeLog;

    private static Assets _instance = null!;
    [ThreadStatic] private static Assets? _backgroundAssets;
    [ThreadStatic] private static RosterMember? _assetCharacter;
    private static string _installationConfigurationError = "";

    private static readonly Resource BackgroundFrames = GD.Load<Resource>("res://game/textures/backgrounds/frames.tres");
    internal static readonly StringName ArtworkFrame = new("aa_artwork_frame");
    internal static readonly StringName BundledBackground = new("aa_bundled_background");
    private readonly Lock _installationGate = new();
    private readonly List<Task> _retiringMounts = [];
    private readonly Dictionary<string, AudioStream?> _sounds = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, Texture2D?> _textures = new(StringComparer.OrdinalIgnoreCase);
    private GodotLog _godotLog = null!;
    private Installation? _installation;
    private MountRequest? _opening;
    private SavedSettings? _pendingSettings;
    private bool _suppressMissingAssetLog;

    public static Assets Instance
    {
        get => _backgroundAssets ?? _instance;
        private set => _instance = value;
    }

    internal static IInstallationFiles Files => Instance?._installation?.Files ?? _configuredFiles ?? DefaultFiles;
    internal static string DataDirectory => Files.DataDirectory;
    internal IInstallationFiles? OpenedFiles => _installation?.Files;
    internal static EngineLog? Log => _backgroundAssets?._installation?.Log ?? _activeLog;
    public string? InstallationPath => OpenedFiles?.Identity;

    internal OriginalPersonalityCatalog Personalities => _installation?.Personalities.Value ?? OriginalPersonalityCatalog.Empty;
    internal UiStrings Strings => _installation?.Appearance.Strings ?? UiStrings.Defaults;
    internal UiAppearance Appearance => _installation!.Appearance;
    internal SubtitleCatalog Subtitles => _installation?.Subtitles.Value ?? SubtitleCatalog.Empty;

    public string LastError { get; private set; } = "";
    internal Task<string?> MountTask { get; private set; } = Task.FromResult<string?>(null);

    internal event Action? Closing;
    internal event Action? Mounted;

    internal SavedSettings? TakeSettings()
    {
        SavedSettings? settings = _pendingSettings;
        _pendingSettings = null;

        return settings;
    }

    public override void _EnterTree()
    {
        Instance = this;
        EngineLog.Start();
        _godotLog = new GodotLog();
        OS.AddLogger(_godotLog);
    }

    internal static void ConfigureFiles(IInstallationFiles? files, string error)
    {
        _configuredFiles = files;
        _installationConfigurationError = error;
    }

    public override void _Ready()
    {
        LastError = _installationConfigurationError;

        if (_configuredFiles is { } files)
            _ = OpenAsync(files);
    }

    public override void _ExitTree()
    {
        MountRequest? cancelled = _opening;
        _opening = null;
        RetireMount(cancelled);
        Task.WhenAll(_retiringMounts).GetAwaiter().GetResult();
        _retiringMounts.Clear();
        StopBackgroundReads();
        Closing?.Invoke();
        ClassCacheGeneration++;
        CloseClassVoices();
        Task.WhenAll(_closingVoiceReaders).GetAwaiter().GetResult();
        _closingVoiceReaders.Clear();
        Installation? previous;

        lock (_installationGate)
        {
            previous = _installation;
            _installation = null;
        }

        previous?.Dispose();

        OS.RemoveLogger(_godotLog);
        _godotLog.Dispose();
        _activeLog = null;
        EngineLog.Stop();
        _configuredFiles = null;
        _textures.Clear();
        _sounds.Clear();
        _menuVoices.Clear();

        if (Instance == this)
            Instance = null!;
    }

    public Texture2D? Texture(string name) => Texture(UiPack, name, _textures);

    private static CacheProbe<T> Lookup<T>(Dictionary<string, T?> cache, string pack, string name) where T : Resource
    {
        const int stackLimit = 512;
        int length = pack.Length + name.Length + 1;
        Span<char> key = length <= stackLimit ? stackalloc char[length] : new char[length];
        pack.CopyTo(key);
        key[pack.Length] = '/';
        name.CopyTo(key[(pack.Length + 1)..]);
        bool found = cache.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(key, out T? asset);

        return new CacheProbe<T>(found, asset);
    }

    internal Texture2D? EditorBackdrop(string name)
    {
        CacheProbe<Texture2D> cached = Lookup(_textures, EditorPack, name);

        return cached.Found ? cached.Asset : LoadEditorBackdrop(name);
    }

    private Texture2D? LoadEditorBackdrop(string name)
    {
        return GetAsset(_textures, $"{EditorPack}/{name}", Load);

        Texture2D? Load(Installation installation)
        {
            string bedroom = name switch
            {
                "e_back_00.bmp" => "MP43_00.bmp",
                "e_back_01.bmp" => "MP44_00.bmp",
                _ => throw new ArgumentOutOfRangeException(nameof(name))
            };

            if (BuiltInBackground(name) is { } background)
                return background;

            if (installation.ReadOverride(EditorPack, name) is { } replacement)
                return DecodeTexture(replacement, name);

            using Image? image = DecodeTextureImage(installation.Read(OriginalCampusRooms.Artwork, bedroom), bedroom);

            if (image is null)
                return DecodeTexture(installation.ReadPackedMember(EditorPack, name), name);

            image.GenerateMipmaps();

            return CreateTexture(image, bedroom);
        }
    }

    internal Texture2D? MapOverride(string name)
    {
        CacheProbe<Texture2D> cached = Lookup(_textures, "map", name);

        return cached.Found ? cached.Asset : LoadMapOverride(name);
    }

    private Texture2D? LoadMapOverride(string name)
    {
        return GetAsset(_textures, $"map/{name}", Load);

        Texture2D? Load(Installation installation) => DecodeTexture(installation.ReadOverride(UiPack, name), name);
    }

    internal Texture2D? Texture(string pack, string name) => Texture(pack, name, _textures);

    internal Texture2D? Texture(string pack, string name, Dictionary<string, Texture2D?> textureCache)
    {
        CacheProbe<Texture2D> cached = Lookup(textureCache, pack, name);

        return cached.Found ? cached.Asset : LoadTexture(pack, name, textureCache);
    }

    private Texture2D? LoadTexture(string pack, string name, Dictionary<string, Texture2D?> textureCache)
    {
        return GetAsset(textureCache, $"{pack}/{name}", _ => ReadTexture(pack, name));
    }

    internal Texture2D? ReadTexture(string pack, string name)
    {
        bool artwork = pack == OriginalCampusRooms.Artwork;

        if (artwork && BuiltInBackground(name) is { } background)
            return background;

        return DecodeTexture(ReportIfMissing(_installation?.Read(pack, name, artwork), name, pack), name);
    }

    internal void ClearBackgroundTextures()
    {
        foreach (string key in _textures.Keys)
        {
            if (key.StartsWith(OriginalCampusRooms.Artwork + "/", StringComparison.OrdinalIgnoreCase) || key.StartsWith(EditorPack + "/", StringComparison.OrdinalIgnoreCase))
                _textures.Remove(key);
        }
    }

    internal static BackgroundAsset? FindBuiltInBackground(string name)
    {
        if (!GameSettings.Instance.UseBuiltInBackgrounds)
            return null;

        // Modded room tables can change the file format while keeping the same background ID.
        string id = Path.GetFileNameWithoutExtension(name);
        id = id.StartsWith("e_back_", StringComparison.OrdinalIgnoreCase) ? id.ToLowerInvariant() : id.ToUpperInvariant();
        var path = $"res://game/textures/backgrounds/{id}.png";

        return ResourceLoader.Exists(path) ? new BackgroundAsset(id, path) : null;
    }

    private static Texture2D? BuiltInBackground(string name)
    {
        if (FindBuiltInBackground(name) is not { } background)
            return null;

        // Room caches own and dispose their textures independently.
        CompressedTexture2D? texture = ResourceLoader.Load<CompressedTexture2D>(background.Path, cacheMode: ResourceLoader.CacheMode.Ignore);

        if (texture is null)
            return null;

        texture.ResourceName = background.Id;
        texture.SetMeta(BundledBackground, true);

        // GPU texture import discards the PNG aaRf camera rectangle.
        using var key = new StringName(background.Id);

        if (BackgroundFrames.HasMeta(key))
            texture.SetMeta(ArtworkFrame, BackgroundFrames.GetMeta(key));

        return texture;
    }

    internal void ConfigureAssetCache(bool automatic, int sizeMiB)
    {
        _installation?.Cache.Configure(automatic, sizeMiB);
    }

    private void ScheduleCacheChecks()
    {
        var timer = new Timer
        {
            WaitTime = CacheCheckSeconds,
            IgnoreTimeScale = true,
            ProcessMode = ProcessModeEnum.Always,
            Autostart = true
        };

        timer.Timeout += () => _installation?.CheckCache(false);
        AddChild(timer);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationOsMemoryWarning)
            _installation?.CheckCache(true);
    }

    internal void ReloadHardlinker()
    {
        if (_installation is null)
            return;

        if (_installation.Files is AndroidInstallationFiles android)
            android.ResetDirectoryCache(false);

        _installation.ResetPatternPaths();
    }

    internal static void ResetClassCaches(bool classActive)
    {
        if (Files is AndroidInstallationFiles android)
            android.ResetDirectoryCache(classActive);

        if (Instance is { } assets)
        {
            assets.ClassCacheGeneration++;
            assets.CloseClassVoices();
            assets._classVoices = classActive && assets._installation is { } installation ? new ClassVoices(installation) : null;
            assets._menuVoices.Clear();
        }
    }

    internal Texture2D? PersonalityBadge(int personality, PersonalityResourceKind kind = PersonalityResourceKind.RosterBadge) => Personalities.Resolve(personality, kind) is { } resource ? Texture(resource.Pack, resource.Member) : null;

    internal Texture2D? CreatorCardArt(string name)
    {
        CacheProbe<Texture2D> cached = Lookup(_textures, "creator-card", name);

        return cached.Found ? cached.Asset : LoadCardArt(name);
    }

    private Texture2D? LoadCardArt(string name)
    {
        var cardArtCacheKey = $"creator-card/{name}";

        return GetAsset(_textures, cardArtCacheKey, installation =>
        {
            byte[]? cardArtBytes = installation.Read("jg2e06_00_00", name) ?? installation.ReadRegisteredMember("jg2p05_", name);

            return DecodeTexture(ReportIfMissing(cardArtBytes, name), name);
        });
    }

    internal byte[]? ReadFaceNames()
    {
        if (_installation is null)
            return null;

        try
        {
            return _installation.ReadLoose(Path.Combine(_installation.Files.DataDirectory, "aaface-items.txt"), MaximumFaceNamesBytes);
        }
        catch (Exception error) when (IsAssetError(error))
        {
            return null;
        }
    }

    internal byte[]? ReadMember(string pack, string name) => ReadMember(pack, name, false);

    internal byte[]? ReadSharedFile(string path, int maximumBytes) => _installation?.ReadLoose(path, maximumBytes, true);

    internal byte[]? ReadSharedMember(string pack, string name, bool optional = false) => ReportIfMissing(_installation?.Read(pack, name, true), name, pack, optional);

    internal byte[]? ReadOptionalMember(string pack, string name) => ReadMember(pack, name, true);

    internal byte[]? ReadMember(string pack, string name, bool optional) => ReportIfMissing(_installation?.Read(pack, name), name, pack, optional);

    internal byte[]? ReadPackedMember(string pack, string name) => ReportIfMissing(_installation?.ReadPackedMember(pack, name), name, pack);

    internal IEnumerable<string> PackedMemberNames(string pack, bool exact = true) => _installation?.PackedMemberNames(pack, exact) ?? [];

    internal byte[]? ReadPersonalityResource(int personality, PersonalityResourceKind kind) => Personalities.Resolve(personality, kind) is { } resource ? ReadSharedMember(resource.Pack, resource.Member) : null;

    internal byte[]? ReadRegisteredMember(string packPrefix, string name) => ReadRegisteredMember(packPrefix, name, false);

    internal byte[]? ReadRegisteredMember(string packPrefix, string name, bool optional) => ReportIfMissing(_installation?.ReadRegisteredMember(packPrefix, name), name, optional: optional);

    internal byte[]? ReadSharedRegisteredMember(string packPrefix, string name, bool optional = false) => ReportIfMissing(_installation?.ReadRegisteredMember(packPrefix, name, true), name, optional: optional);

    internal IEnumerable<string> MemberPacks(string packPrefix, string name) => _installation?.MemberPacks(packPrefix, name) ?? [];

    internal IEnumerable<string> MemberNames(string packPrefix) => _installation?.MemberNames(packPrefix) ?? [];

    internal AssetFile? ReadClothingPattern(int slot, int pattern, bool skirt)
    {
        AssetFile? file = _installation?.ReadClothingPattern(slot, pattern, skirt);
        Recording?.RecordPattern(slot, pattern, skirt, file);

        if (file is null && !_suppressMissingAssetLog)
            ReportMissingAsset(string.Create(CultureInfo.InvariantCulture, $"texture/{ClothingPatternDirectoryName(slot, skirt)}/tx_{pattern:D3}.*"));

        return file;
    }

    private static string ClothingPatternDirectoryName(int slot, bool skirt) => string.Create(CultureInfo.InvariantCulture, $"{(skirt ? "skirt" : "sitagi")}{slot:D2}");

    private byte[]? ReportIfMissing(byte[]? bytes, string name, string? folder = null, bool optional = false)
    {
        if (bytes is null && !optional)
            ReportMissingAsset(name, folder);

        return bytes;
    }

    internal void ReportMissingAsset(string name, string? folder = null)
    {
        if (_suppressMissingAssetLog || Log is not { } log)
            return;

        string? character = null;

        if (_assetCharacter is { } member)
        {
            character = $"{member.Family} {member.Given}".Trim();

            if (character.Length == 0)
                character = member.CardFilename;
        }

        log.Write(folder is null ? $"Asset not found: {name}" : $"Asset not found: {folder}/{name}", character);
    }

    internal IReadOnlyList<int> ClothingPatternIds(int slot, bool skirt)
    {
        try
        {
            return _installation?.ClothingPatternIds(slot, skirt) ?? [];
        }
        catch (Exception error) when (IsAssetError(error))
        {
            var patternListFailureMessage = $"Could not list AA2 clothing patterns. {error.Message}";
            Log?.Warn(patternListFailureMessage);

            return [];
        }
    }

    public AudioStream? Sound(string name) => _sounds.TryGetValue(name, out AudioStream? cached) ? cached : LoadSound(name);

    private AudioStream? LoadSound(string name)
    {
        return GetAsset(_sounds, name, installation =>
        {
            byte[]? soundBytes = installation.Read(AudioPack, name) ?? installation.ReadRegisteredMember("jg2p07_", name);

            return installation.Decode(ReportIfMissing(soundBytes, name), name);
        });
    }

    public AudioStream? Music(string name, bool custom)
    {
        CacheProbe<AudioStream> cached = Lookup(_sounds, custom ? "music/True" : "music/False", name);

        return cached.Found ? cached.Asset : LoadMusic(name, custom);
    }

    private AudioStream? LoadMusic(string name, bool custom)
    {
        var key = $"music/{custom}/{name}";

        return GetAsset(_sounds, key, installation =>
        {
            if (custom && installation.ReadCustomMusic(name) is { } replacement)
                return replacement;

            byte[]? bytes = installation.Read(AudioPack, name);
            AudioStream? music = installation.Decode(bytes, name);

            if (music is not null)
                return music;

            string waveName = Path.ChangeExtension(name, ".wav");
            byte[]? waveBytes = installation.Read(AudioPack, waveName);

            if (bytes is null && waveBytes is null)
                ReportMissingAsset(name, AudioPack);

            return installation.Decode(waveBytes, waveName);
        });
    }

    internal AudioStream? LoadKaraokeTrack(int personality)
    {
        if (_installation is not { } installation || Personalities.Find(personality) is not { } entry)
            return null;

        try
        {
            return installation.ReadKaraokeTrack(entry.DisplayName);
        }
        catch (Exception error) when (IsAssetError(error))
        {
            var karaokeFailureMessage = $"Could not load the karaoke song. {error.Message}";
            Log?.Warn(karaokeFailureMessage);

            return null;
        }
    }

    internal AudioStream? VoicePreview(int personality) => Personalities.Resolve(personality, PersonalityResourceKind.Audition) is { } preview ? VoiceAsset(preview.Pack, preview.Member) : null;

    internal AudioStream? VoiceAsset(string pack, string member)
    {
        if (_classVoices is { } voices)
            return voices.LoadClip(_installation!, new PersonalityResource(pack, member), this).Stream;

        CacheProbe<AudioStream> cached = Lookup(_menuVoices, pack, member);

        return cached.Found ? cached.Asset : LoadMenuVoice(pack, member);
    }

    private AudioStream? LoadMenuVoice(string pack, string member)
    {
        return GetAsset(_menuVoices, $"{pack}/{member}", Load);

        AudioStream? Load(Installation installation) => installation.Decode(ReportIfMissing(installation.ReadVoice(pack, member), member, pack), member);
    }

    internal Task<string?> OpenAsync(IInstallationFiles files)
    {
        MountRequest? previous = _opening;
        previous?.Cache.Close();
        var stop = new CancellationTokenSource();
        var cache = new AssetByteCache();
        bool firstMount = _installation is null;
        var source = new InstallationSource(files, new EngineLog(files), cache);

        if (firstMount)
        {
            if (_activeLog is not null)
                EngineLog.RequestClose();

            _activeLog = source.Log;
        }

        var request = new MountRequest(stop, Task.Run(() => PrepareMount(source, firstMount, stop.Token), stop.Token), cache);
        _opening = request;
        MountTask = PublishMount(request);
        // A cancelled waiter can resume immediately and must see the replacement task.
        RetireMount(previous);

        return MountTask;
    }

    private static PreparedMount PrepareMount(InstallationSource source, bool firstMount, CancellationToken cancellation)
    {
        SavedSettings settings = SettingsFile.Read(source.Files, source.Log);

        // A replacement starts caching only after the previous installation releases its budget.
        if (firstMount)
            source.Cache.Configure(settings.AutomaticAssetCache, GameSettings.AssetCacheSizeMiB(settings.AssetCacheSize));

        var reader = new Installation(source, new UiAppearance(source.Files, settings.Ui), null, cancellation);

        try
        {
            cancellation.ThrowIfCancellationRequested();
            byte[]? art = reader.Read(UiPack, "sp_02_01_00.tga");
            byte[]? cue = reader.Read(AudioPack, "dse_00_00.wav");

            if (art is not null && cue is not null)
                _ = reader.Personalities.Value;

            return new PreparedMount(reader, art, cue, settings);
        }
        catch
        {
            reader.Dispose();

            throw;
        }
    }

    private void RetireMount(MountRequest? request)
    {
        if (request is null)
            return;

        request.Stop.Cancel();
        _retiringMounts.RemoveAll(static task => task.IsCompletedSuccessfully);
        _retiringMounts.Add(ReleasePreparedMount(request));
    }

    private static async Task ReleasePreparedMount(MountRequest request)
    {
        try
        {
            // Exit can wait for this worker without pumping the Godot synchronization context.
            PreparedMount prepared = await request.Preparation.ConfigureAwait(false);
            prepared.Reader.Dispose();
        }
        catch (Exception error) when (error is OperationCanceledException || IsAssetError(error))
        {
            // A failed preparation already released its archive handles.
        }
        finally
        {
            request.Stop.Dispose();
        }
    }

    private async Task<string?> PublishMount(MountRequest request)
    {
        const string superseded = "The installation selection changed.";
        Installation? candidate = null;
        SavedSettings settings;
        Texture2D? confirmation = null;
        AudioStream? cue = null;

        try
        {
            PreparedMount prepared = await request.Preparation.WaitAsync(request.Stop.Token);

            if (_opening != request)
                return superseded;

            candidate = prepared.Reader;
            settings = prepared.Settings;
            confirmation = DecodeTexture(prepared.ConfirmationArt, "sp_02_01_00.tga");
            cue = candidate.Decode(prepared.MenuCue, "dse_00_00.wav");

            if (confirmation is null || cue is null)
                throw new InvalidDataException($"The configured AA2 data folder is missing the original confirmation artwork or menu sounds.\n{candidate.Files.DataDirectory}");

            if (candidate.Files is AndroidInstallationFiles android)
                android.CompleteMount();

            Installation? previous = _installation;

            if (previous is not null)
            {
                Closing?.Invoke();
                EngineLog.RequestClose();

                if (previous.Files is AndroidInstallationFiles previousFolder)
                    previousFolder.ResetDirectoryCache(false);

                _textures.Clear();
                _sounds.Clear();
            }

            lock (_installationGate)
            {
                _installation = candidate;
                _activeLog = candidate.Log;
                candidate = null;
            }

            if (previous is not null)
            {
                ResetClassCaches(_classVoices is not null);
                previous.Dispose();
                _installation.Cache.Configure(settings.AutomaticAssetCache, GameSettings.AssetCacheSizeMiB(settings.AssetCacheSize));
            }
            else
            {
                ScheduleCacheChecks();
            }

            _textures.Add($"{UiPack}/{confirmation.ResourceName}", confirmation);
            _sounds.Add(cue.ResourceName, cue);
            confirmation = null;
            cue = null;
            LastError = "";
        }
        catch (Exception error) when (error is OperationCanceledException || IsAssetError(error))
        {
            if (_opening != request)
                return superseded;

            LastError = error.Message;

            return LastError;
        }
        finally
        {
            if (_opening == request)
            {
                _opening = null;
                request.Stop.Dispose();
            }

            candidate?.Dispose();
            confirmation?.Dispose();
            cue?.Dispose();
        }

        _pendingSettings = settings;
        Mounted?.Invoke();

        return null;
    }

    private Installation CopyInstallation()
    {
        lock (_installationGate)
        {
            if (_installation is null)
                throw new IOException("The AA2 installation is closed.");

            return new Installation(_installation);
        }
    }

    private T? GetAsset<T>(Dictionary<string, T?> cache, string name, Func<Installation, T?> load) where T : Resource
    {
        if (_installation is null)
            return null;

        T? asset = null;

        try
        {
            asset = load(_installation);
        }
        catch (Exception error) when (IsAssetError(error))
        {
            var assetLoadFailureMessage = $"Could not load AA2 asset {name}. {error.Message}";
            Log?.Warn(assetLoadFailureMessage);
        }

        cache[name] = asset;

        return asset;
    }

    private static bool IsAssetError(Exception error) => error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;

    private static Texture2D? DecodeTexture(byte[]? bytes, string name)
    {
        using Image? image = DecodeTextureImage(bytes, name);

        return image is null ? null : CreateTexture(image, name);
    }

    internal static ImageTexture CreateTexture(Image image, string name)
    {
        var texture = ImageTexture.CreateFromImage(image);
        texture.ResourceName = name;

        if (image.HasMeta(ArtworkFrame))
            texture.SetMeta(ArtworkFrame, image.GetMeta(ArtworkFrame));

        return texture;
    }

    internal static Image? DecodeTextureImage(byte[]? bytes, string name)
    {
        if (bytes is null)
            return null;

        var image = new Image();

        try
        {
            string extension = CharacterTextureFormat.Extension(name, bytes);
            Error error = extension == ".bmp" ? image.LoadBmpFromBuffer(bytes) : CharacterTextureFormat.Load(image, extension, bytes, true);

            if (error != Error.Ok)
                throw new InvalidDataException($"Could not decode {name} ({error}).");

            // The original UI BMPs are opaque, including files with an unused fourth byte.
            if (extension == ".bmp")
                image.Convert(Image.Format.Rgb8);
            else
                image.FixAlphaEdges();

            if (extension == ".png")
                ReadArtworkFrame(bytes, image);

            return image;
        }
        catch
        {
            image.Dispose();

            throw;
        }
    }

    private static void ReadArtworkFrame(ReadOnlySpan<byte> png, Image image)
    {
        // Wide packs can store the original camera rectangle in pixels directly after PNG's IHDR.
        if (png.Length < ArtworkHeaderLength || BinaryPrimitives.ReadUInt32BigEndian(png[PngFirstChunk..]) != PngFrameLength || !png[(PngFirstChunk + 4)..].StartsWith("aaRf"u8))
            return;

        ReadOnlySpan<byte> bounds = png.Slice(PngFirstChunk + 8, PngFrameLength);
        Rect2 frame = new(BinaryPrimitives.ReadInt16BigEndian(bounds), BinaryPrimitives.ReadInt16BigEndian(bounds[2..]), BinaryPrimitives.ReadInt16BigEndian(bounds[4..]), BinaryPrimitives.ReadInt16BigEndian(bounds[6..]));
        Vector2 size = image.GetSize();

        if (frame.HasArea() && frame.Size.X <= size.X * 2 && frame.Size.Y <= size.Y * 2 && new Rect2(Vector2.Zero, size).HasPoint(frame.GetCenter()))
            image.SetMeta(ArtworkFrame, frame);
    }

    internal readonly record struct BackgroundAsset(string Id, string Path);

    private readonly record struct CacheProbe<T>(bool Found, T? Asset) where T : Resource;

    private readonly record struct InstallationSource(IInstallationFiles Files, EngineLog Log, AssetByteCache Cache);

    private sealed record PreparedMount(Installation Reader, byte[]? ConfirmationArt, byte[]? MenuCue, SavedSettings Settings);
    private sealed record MountRequest(CancellationTokenSource Stop, Task<PreparedMount> Preparation, AssetByteCache Cache);

    internal readonly struct CharacterAssetContext : IDisposable
    {
        private readonly RosterMember? _previous;

        internal CharacterAssetContext(RosterMember member)
        {
            _previous = _assetCharacter;
            _assetCharacter = member;
        }

        public void Dispose()
        {
            _assetCharacter = _previous;
        }
    }

    private sealed partial class Installation : IDisposable
    {
        private readonly ArchiveFileCache _archiveFiles;
        private readonly string _backgroundDirectory;
        private readonly bool _ownsArchiveFiles;
        private readonly PpxAssetIndex _packed;
        private readonly PpAssetIndex _retail;
        private Lazy<Dictionary<string, string>?> _patternPaths;

        public Installation(Installation source) : this(source.Origin, source.Appearance, source, default)
        {
        }

        public Installation(InstallationSource origin, UiAppearance appearance, Installation? source, CancellationToken cancellation)
        {
            Origin = origin;
            _backgroundDirectory = Path.Combine(Files.GetRebornDirectory(), "Backgrounds");
            Revisions = source?.Revisions ?? new ConcurrentDictionary<CharacterDependencies.Source, Lazy<UInt128>>();
            _patternPaths = source?._patternPaths ?? new Lazy<Dictionary<string, string>?>(LoadPatternPaths);
            Appearance = appearance;

            if (source is null)
            {
                _ownsArchiveFiles = true;
                _archiveFiles = new ArchiveFileCache(Files);

                try
                {
                    _archiveFiles.StartWarming(cancellation);
                    _packed = new PpxAssetIndex(_archiveFiles, Cache, cancellation);
                    _retail = new PpAssetIndex(_archiveFiles, Cache);
                }
                catch
                {
                    _archiveFiles.StopWarming();
                    _archiveFiles.Dispose();

                    throw;
                }
            }
            else
            {
                // DEVIATION: Reborn gave each worker a private PPX cache; now workers share the mounted asset cache. Reason: one RAM budget covers all readers.
                _archiveFiles = source._archiveFiles;
                _packed = source._packed;
                _retail = source._retail;
                _archiveFiles.Retain();
            }

            Personalities = source?.Personalities ?? new Lazy<OriginalPersonalityCatalog>(() => new OriginalPersonalityCatalog(MemberPacks, Read));
            Subtitles = source?.Subtitles ?? new Lazy<SubtitleCatalog>(() => SubtitleCatalog.Load(Files, ReadSubtitleFile));
        }

        private InstallationSource Origin { get; }
        internal IInstallationFiles Files => Origin.Files;
        private string DataPath => Files.DataDirectory;
        internal AssetByteCache Cache => Origin.Cache;
        internal EngineLog Log => Origin.Log;
        internal Lazy<OriginalPersonalityCatalog> Personalities { get; }
        internal UiAppearance Appearance { get; }
        internal Lazy<SubtitleCatalog> Subtitles { get; }

        public void Dispose()
        {
            if (_ownsArchiveFiles)
            {
                Cache.Close();
                _archiveFiles.StopWarming();
            }

            _archiveFiles.Dispose();
        }

        internal void ResetPatternPaths()
        {
            _patternPaths = new Lazy<Dictionary<string, string>?>(LoadPatternPaths);

            foreach (KeyValuePair<CharacterDependencies.Source, Lazy<UInt128>> revision in Revisions)
            {
                if (revision.Key.Kind is CharacterDependencies.Kind.Skirt or CharacterDependencies.Kind.Underwear)
                    Revisions.TryRemove(revision);
            }
        }

        private Dictionary<string, string>? LoadPatternPaths()
        {
            try
            {
                return TextureDirectory(HardlinkerMap.TextureFolder) is null ? null : HardlinkerMap.Load(Files);
            }
            catch (Exception error) when (IsAssetError(error))
            {
                return null;
            }
        }

        internal void CheckCache(bool memoryWarning)
        {
            if (Cache.Automatic)
            {
                int budget = memoryWarning ? 0 : AssetCacheMemory.BudgetMiB();
                Cache.UpdateBudget(budget, Environment.TickCount64);
                memoryWarning = budget == 0;
            }

            _packed.TrimScratch(memoryWarning);
        }

        private byte[]? ReadSubtitleFile(string path) => ReadLoose(path, Array.MaxLength);

        private byte[]? ReadLooseMember(string pack, string member, bool shareBytes = false)
        {
            if (!IsLeaf(pack) || !IsLeaf(member))
                throw new ArgumentException("Invalid AA2 archive or member name.");

            if (InvalidLooseName(pack) || InvalidLooseName(member))
                return null;

            ReadOnlySpan<string> parts = [pack, member];
            string? path = ResolveLoosePath(DataPath, parts);

            if (path is not null && ReadLoose(path, shareBytes: shareBytes) is { } unpacked)
                return unpacked;

            foreach (string directory in EnabledSets())
            {
                string? resolved = ResolveLoosePath(directory, parts);

                if (resolved is not null && ReadLoose(resolved, shareBytes: shareBytes) is { } shadowed)
                    return shadowed;
            }

            return null;
        }

        internal byte[]? ReadOverride(string pack, string member) => ReadLooseMember(pack, member) ?? (_packed.HasBackgroundOverride(pack, member) ? _packed.Read(pack, member).Bytes : null);

        public byte[]? Read(string pack, string member) => Read(pack, member, false);

        private byte[]? ReadLooseOrBackground(string pack, string member, bool shareBytes)
        {
            if (ReadLooseMember(pack, member, shareBytes) is { } loose)
                return loose;

            if (pack == OriginalCampusRooms.Artwork && !_packed.HasBackgroundOverride(pack, member))
            {
                string? path = ResolveLoosePath(_backgroundDirectory, Path.ChangeExtension(member, ".png"));

                if (path is not null && ReadLoose(path, shareBytes: shareBytes) is { } background)
                    return background;
            }

            return null;
        }

        internal byte[]? Read(string pack, string member, bool shareBytes)
        {
            if (ReadLooseOrBackground(pack, member, shareBytes) is { } loose)
            {
                Recording?.RecordMember(pack, member, loose, null);

                return loose;
            }

            PpxAssetIndex.MemberRead packed = _packed.Read(pack, member, shareBytes);
            byte[]? bytes = packed.Bytes ?? _retail.Read(pack, member, shareBytes);
            Recording?.RecordMember(pack, member, bytes, packed.Bytes is null ? null : packed.Md5);

            return bytes;
        }

        public byte[]? ReadPackedMember(string pack, string member) => _packed.Read(pack, member).Bytes ?? _retail.Read(pack, member);

        private static bool IsLeaf(string name) => name.Length > 0 && name is not ("." or "..") && name.AsSpan().IndexOfAny('/', '\\', ':') < 0;

        public byte[]? ReadRegisteredMember(string packPrefix, string name, bool shareBytes = false)
        {
            foreach (string pack in MemberPacks(packPrefix, name))
            {
                if (Read(pack, name, shareBytes) is { } bytes)
                    return bytes;
            }

            return null;
        }

        public IEnumerable<string> MemberPacks(string packPrefix, string name)
        {
            IEnumerable<string> packedPacks = _packed.FindPacks(packPrefix, name);
            IEnumerable<string> retailPacks = _retail.Packs(packPrefix);

            IEnumerable<string> packs = LooseMemberPacks(packPrefix, name).Concat(packedPacks).Concat(retailPacks).Distinct(StringComparer.OrdinalIgnoreCase);

            return Recording?.RecordPacks(packPrefix, name, packs) ?? packs;
        }

        private string? TextureDirectory(string name)
        {
            string? directory = OperatingSystem.IsWindows() ? Path.Combine(DataPath, "texture", name) : ResolveLoosePath(DataPath, ["texture", name]);

            return directory is not null && Files.DirectoryExists(directory) ? directory : null;
        }

        private string? ClothingPatternDirectory(int slot, bool skirt)
        {
            string patternDirectoryName = ClothingPatternDirectoryName(slot, skirt);

            if (TextureDirectory(patternDirectoryName) is { } original)
                return original;

            if (_patternPaths.Value is not { } paths || !paths.TryGetValue(patternDirectoryName, out string? mapped))
                return null;

            return OperatingSystem.IsWindows() ? Path.Combine(DataPath, "texture", HardlinkerMap.TextureFolder, mapped) : ResolveLoosePath(DataPath, ["texture", HardlinkerMap.TextureFolder, mapped]);
        }

        private static string ClothingPatternPrefix(bool skirt) => skirt ? "スカート_" : "下着_";

        public AssetFile? ReadClothingPattern(int slot, int pattern, bool skirt, bool shareBytes = false)
        {
            if (ClothingPatternDirectory(slot, skirt) is not { } directory)
                return null;

            var digits = pattern.ToString("D3", CultureInfo.InvariantCulture);
            string modStem = "tx_" + digits;
            string nativeStem = ClothingPatternPrefix(skirt) + digits;
            string png = Path.Combine(directory, modStem + ".png");

            if (ReadLoose(png, shareBytes: shareBytes) is { } pngBytes)
                return new AssetFile(png, pngBytes);

            string bitmap = Path.Combine(directory, nativeStem + ".bmp");

            if (OperatingSystem.IsWindows() && ReadLoose(bitmap, shareBytes: shareBytes) is { } bitmapBytes)
                return new AssetFile(bitmap, bitmapBytes);

            if (!Files.DirectoryExists(directory))
                return null;

            const int legacyPngPriority = -2;
            const int legacyBitmapPriority = -1;
            string? selected = null;
            int bestPriority = int.MaxValue;

            foreach (string path in Files.FilesIn(directory))
            {
                ReadOnlySpan<char> stem = Path.GetFileNameWithoutExtension(path.AsSpan());
                bool mod = stem.Equals(modStem, StringComparison.OrdinalIgnoreCase);

                if (!mod && !stem.Equals(nativeStem, StringComparison.OrdinalIgnoreCase))
                    continue;

                ReadOnlySpan<char> extension = Path.GetExtension(path.AsSpan());
                int priority = CharacterTextureFormat.ExtensionPriority(extension);

                if (priority == CharacterTextureFormat.Extensions.Length)
                    continue;

                if (mod && extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
                    priority = legacyPngPriority;
                else if (!mod && extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase))
                    priority = legacyBitmapPriority;
                else if (!mod)
                    priority += CharacterTextureFormat.Extensions.Length;

                if (priority < bestPriority)
                {
                    selected = path;
                    bestPriority = priority;
                }
            }

            return selected is not null && ReadLoose(selected, shareBytes: shareBytes) is { } bytes ? new AssetFile(selected, bytes) : null;
        }

        public IReadOnlyList<int> ClothingPatternIds(int slot, bool skirt)
        {
            if (ClothingPatternDirectory(slot, skirt) is not { } directory)
                return [];

            Span<bool> present = stackalloc bool[MaximumPatternId + 1];
            present.Clear();
            var count = 0;
            string nativePrefix = ClothingPatternPrefix(skirt);
            IReadOnlyList<InstallationEntry> entries = Files.List(directory);

            for (var index = 0; index < entries.Count; index++)
            {
                InstallationEntry entry = entries[index];

                if (entry.IsDirectory || !CharacterTextureFormat.IsSupported(entry.Path))
                    continue;

                ReadOnlySpan<char> stem = Path.GetFileNameWithoutExtension(entry.Path.AsSpan());

                if (stem.Length <= PatternIdDigits)
                    continue;

                ReadOnlySpan<char> prefix = stem[..^PatternIdDigits];

                if (!prefix.Equals("tx_", StringComparison.OrdinalIgnoreCase) && !prefix.Equals(nativePrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!int.TryParse(stem[^PatternIdDigits..], NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id is <= 0 or > MaximumPatternId || present[id])
                    continue;

                present[id] = true;
                count++;
            }

            if (count == 0)
                return [];

            var ids = new int[count];
            var start = 1;

            for (var index = 0; index < count; index++)
            {
                int id = start + present[start..].IndexOf(true);
                ids[index] = id;
                start = id + 1;
            }

            return ids;
        }

        internal byte[]? ReadLoose(string path, int maximumBytes = MaximumLooseBytes, bool shareBytes = false)
        {
            using FileStream? stream = Files is AndroidInstallationFiles android ? android.OpenLoose(path) : Files.FileExists(path) ? Files.OpenRead(path) : null;

            if (stream is null)
                return null;

            long length = stream.Length;

            if (length > maximumBytes)
            {
                var oversizedAssetMessage = $"Asset exceeds the supported size: {Path.GetFileName(path)}.";

                throw new InvalidDataException(oversizedAssetMessage);
            }

            DateTime modified;

            try
            {
                modified = File.GetLastWriteTimeUtc(stream.SafeFileHandle);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return ReadBytes();
            }

            if (modified <= DateTime.UnixEpoch)
                return ReadBytes();

            // Android document listings can keep an old timestamp. Use the opened file for revision checks.
            var key = new AssetByteCache.Key(AssetByteCache.Source.LooseFile, OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path);

            return shareBytes ? Cache.ReadShared(key, (int)length, ReadBytes, modified.Ticks) : Cache.Read(key, (int)length, ReadBytes, modified.Ticks);

            byte[] ReadBytes()
            {
                byte[] bytes = GC.AllocateUninitializedArray<byte>((int)length);
                stream.ReadExactly(bytes);

                return bytes;
            }
        }

        public AudioStream? Decode(byte[]? bytes, string name) => bytes is null ? null : AudioDecoder.Decode(bytes, name);

        public AudioStream? ReadKaraokeTrack(string personality)
        {
            // 5A01E0 checks WAV and Ogg files in the singer's original sound folder.
            var relative = $"sound/{personality}";
            string? directory = ResolveLoosePath(DataPath, relative);

            if (directory is null || !Files.DirectoryExists(directory))
                return null;

            string[] songs = Files.FilesIn(directory).Where(static path => Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".ogg", StringComparison.OrdinalIgnoreCase)).ToArray();

            if (songs.Length == 0)
                return null;

            string song = songs[Random.Shared.Next(songs.Length)];

            byte[]? songBytes = ReadLoose(song);
            string songFileName = Path.GetFileName(song);

            return Decode(songBytes, songFileName);
        }
    }
}