using System.Globalization;
using Godot;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Archives;
using AAReborn.Formats.Original.Textures;
using AAReborn.Settings;
using AAReborn.Storage;
using AAReborn.Storage.Installation;
using AAReborn.Storage.Settings;

namespace AAReborn.AssetLoading;

public partial class Assets : Node
{
    private const string UiPack = "jg2p06_00_00";
    private const string AudioPack = "jg2p07_00_00";
    private const int MaximumLooseBytes = 128 * 1024 * 1024;
    private const int MaximumFaceNamesBytes = 1024 * 1024;
    private const int PatternIdDigits = 3;
    private const int MaximumPatternId = 999;
    private static readonly IInstallationFiles DefaultFiles = new DesktopInstallationFiles("data");
    private static IInstallationFiles? _configuredFiles;

    private static Assets _instance = null!;
    [ThreadStatic] private static Assets? _backgroundAssets;
    [ThreadStatic] private static RosterMember? _assetCharacter;

    public static Assets Instance
    {
        get => _backgroundAssets ?? _instance;
        private set => _instance = value;
    }

    internal static IInstallationFiles Files => Instance?._installation?.Files ?? _configuredFiles ?? DefaultFiles;
    internal static string DataDirectory => Files.DataDirectory;
    internal IInstallationFiles? OpenedFiles => _installation?.Files;
    internal EngineLog? Log => _installation?.Log;
    public string? InstallationPath => OpenedFiles?.Identity;

    internal OriginalPersonalityCatalog Personalities => _installation?.Personalities.Value ?? OriginalPersonalityCatalog.Empty;
    internal SubtitleCatalog Subtitles => _installation?.Subtitles.Value ?? SubtitleCatalog.Empty;

    public string LastError { get; private set; } = "";

    private readonly Dictionary<string, Texture2D?> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AudioStream?> _sounds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _installationGate = new();
    private Installation? _installation;
    private bool _suppressMissingAssetLog;
    private static string _installationConfigurationError = "";

    internal event Action? Closing;
    internal event Action<OriginalSettingsFormat>? Mounted;
    internal Task<string?> MountTask { get; private set; } = Task.FromResult<string?>(null);
    private sealed record PreparedMount(Installation Reader, byte[]? TitleArt, byte[]? MenuCue, OriginalSettingsFormat Settings);
    private sealed record MountRequest(CancellationTokenSource Stop, Task<PreparedMount> Preparation, AssetByteCache Cache);
    private MountRequest? _opening;
    private readonly List<Task> _retiringMounts = [];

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

    public override void _EnterTree()
    {
        Instance = this;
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
        var cancelled = _opening;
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

        _configuredFiles = null;
        _textures.Clear();
        _sounds.Clear();
        _menuVoices.Clear();
        if (Instance == this)
            Instance = null!;
    }

    public Texture2D? Texture(string name)
    {
        return Texture(UiPack, name, _textures);
    }

    internal Texture2D? Texture(string pack, string name)
    {
        return Texture(pack, name, _textures);
    }

    internal Texture2D? Texture(string pack, string name, Dictionary<string, Texture2D?> textureCache)
    {
        var textureCacheKey = $"{pack}/{name}";

        return GetAsset(textureCache, textureCacheKey, installation =>
        {
            var textureBytes = ReportIfMissing(installation.Read(pack, name), name, pack);

            return DecodeTexture(textureBytes, name);
        });
    }

    internal void SetAssetCacheSizeMiB(int sizeMiB)
    {
        _installation?.Cache.SetSizeMiB(sizeMiB);
    }

    internal static void ResetClassCaches(bool classActive)
    {
        if (Files is AndroidInstallationFiles android)
            android.ResetDirectoryCache(classActive);

        if (Instance is { } assets)
        {
            assets.ClassCacheGeneration++;
            assets.CloseClassVoices();
            assets._classVoices = classActive && assets._installation is { } installation ? new(installation) : null;
            assets._menuVoices.Clear();
        }
    }

    internal Texture2D? PersonalityBadge(int personality, PersonalityResourceKind kind = PersonalityResourceKind.RosterBadge)
    {
        return Personalities.Resolve(personality, kind) is { } resource ? Texture(resource.Pack, resource.Member) : null;
    }

    internal Texture2D? CreatorCardArt(string name)
    {
        var cardArtCacheKey = $"creator-card/{name}";

        return GetAsset(_textures, cardArtCacheKey, installation =>
        {
            var cardArtBytes = installation.Read("jg2e06_00_00", name) ?? installation.ReadRegisteredMember("jg2p05_", name);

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

    internal byte[]? ReadMember(string pack, string name)
    {
        return ReadMember(pack, name, optional: false);
    }

    internal byte[]? ReadOptionalMember(string pack, string name)
    {
        return ReadMember(pack, name, optional: true);
    }

    internal byte[]? ReadMember(string pack, string name, bool optional)
    {
        var bytes = ReportIfMissing(_installation?.Read(pack, name), name, pack, optional);

        return TrackCreatorRead("member", pack, name, bytes);
    }

    internal byte[]? ReadPackedMember(string pack, string name)
    {
        var bytes = ReportIfMissing(_installation?.ReadPackedMember(pack, name), name, pack);

        return TrackCreatorRead("packedMember", pack, name, bytes);
    }

    internal IEnumerable<string> PackedMemberNames(string pack, bool exact = true)
    {
        return _installation?.PackedMemberNames(pack, exact) ?? [];
    }

    internal byte[]? ReadPersonalityResource(int personality, PersonalityResourceKind kind)
    {
        return Personalities.Resolve(personality, kind) is { } resource ? ReadMember(resource.Pack, resource.Member) : null;
    }

    internal byte[]? ReadRegisteredMember(string packPrefix, string name)
    {
        return ReadRegisteredMember(packPrefix, name, optional: false);
    }

    internal byte[]? ReadRegisteredMember(string packPrefix, string name, bool optional)
    {
        var bytes = ReportIfMissing(_installation?.ReadRegisteredMember(packPrefix, name), name, optional: optional);

        return TrackCreatorRead("registered", packPrefix, name, bytes);
    }

    internal IEnumerable<string> MemberPacks(string packPrefix, string name)
    {
        var matchingPacks = _installation?.MemberPacks(packPrefix, name) ?? [];

        return TrackCreatorPacks(packPrefix, name, matchingPacks);
    }

    internal IEnumerable<string> MemberNames(string packPrefix)
    {
        return _installation?.MemberNames(packPrefix) ?? [];
    }

    internal AssetFile? ReadClothingPattern(int slot, int pattern, bool skirt)
    {
        var file = _installation?.ReadClothingPattern(slot, pattern, skirt);
        _creatorCapture?.Record("pattern", slot.ToString(), $"{pattern}{(skirt ? 's' : 'u')}", file?.Bytes);
        if (file is null && !_suppressMissingAssetLog)
            ReportMissingAsset(string.Create(CultureInfo.InvariantCulture, $"texture/{ClothingPatternDirectoryName(slot, skirt)}/tx_{pattern:D3}.*"));

        return file;
    }

    private static string ClothingPatternDirectoryName(int slot, bool skirt)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{(skirt ? "skirt" : "sitagi")}{slot:D2}");
    }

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

        string path = folder is null ? name : $"{folder}/{name}";
        log.Write($"Asset not found: {path}", character);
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
            GD.PushWarning(patternListFailureMessage);

            return [];
        }
    }

    public AudioStream? Sound(string name)
    {
        return GetAsset(_sounds, name, installation =>
        {
            var soundBytes = installation.Read(AudioPack, name) ?? installation.ReadRegisteredMember("jg2p07_", name);

            return installation.Decode(ReportIfMissing(soundBytes, name), name);
        });
    }

    public AudioStream? Music(string name, bool custom)
    {
        var key = $"music/{custom}/{name}";

        return GetAsset(_sounds, key, installation =>
        {
            if (custom && installation.ReadCustomMusic(name) is { } replacement)
                return replacement;

            var bytes = installation.Read(AudioPack, name);
            var music = installation.Decode(bytes, name);
            if (music is not null)
                return music;

            var waveName = Path.ChangeExtension(name, ".wav");
            var waveBytes = installation.Read(AudioPack, waveName);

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
            GD.PushWarning(karaokeFailureMessage);

            return null;
        }
    }

    internal AudioStream? VoicePreview(int personality)
    {
        return Personalities.Resolve(personality, PersonalityResourceKind.Audition) is { } preview ? VoiceAsset(preview.Pack, preview.Member) : null;
    }

    internal AudioStream? VoiceAsset(string pack, string member)
    {
        if (_classVoices is { } voices)
            return voices.LoadClip(_installation!, new(pack, member), reportMissingTo: this).Stream;

        return GetAsset(_menuVoices, $"{pack}/{member}", Load);

        AudioStream? Load(Installation installation)
        {
            return installation.Decode(ReportIfMissing(installation.ReadVoice(pack, member), member, pack), member);
        }
    }

    internal Task<string?> OpenAsync(IInstallationFiles files)
    {
        var previous = _opening;
        previous?.Cache.Close();
        var stop = new CancellationTokenSource();
        var cache = new AssetByteCache();
        bool firstMount = _installation is null;
        var request = new MountRequest(stop, Task.Run(() => PrepareMount(files, cache, firstMount, stop.Token), stop.Token), cache);
        _opening = request;
        MountTask = PublishMount(request);
        // A cancelled waiter can resume immediately and must see the replacement task.
        RetireMount(previous);

        return MountTask;
    }

    private static PreparedMount PrepareMount(IInstallationFiles files, AssetByteCache cache, bool firstMount, CancellationToken cancellation)
    {
        var settings = SettingsFile.Read(files);
        // A replacement starts caching only after the previous installation releases its budget.
        if (firstMount)
            cache.SetSizeMiB(GameSettings.AssetCacheSizeMiB(settings.AssetCacheSize));
        var reader = new Installation(files, cache, cancellation);
        try
        {
            cancellation.ThrowIfCancellationRequested();
            var art = reader.Read(UiPack, "sp_14_00_00.bmp");
            var cue = reader.Read(AudioPack, "dse_00_00.wav");
            if (art is not null && cue is not null)
                _ = reader.Personalities.Value;

            return new(reader, art, cue, settings);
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
            var prepared = await request.Preparation.ConfigureAwait(false);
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
        OriginalSettingsFormat settings;
        Texture2D? background = null;
        AudioStream? cue = null;
        try
        {
            var prepared = await request.Preparation.WaitAsync(request.Stop.Token);
            if (_opening != request)
                return superseded;

            candidate = prepared.Reader;
            settings = prepared.Settings;
            background = DecodeTexture(prepared.TitleArt, "sp_14_00_00.bmp");
            cue = candidate.Decode(prepared.MenuCue, "dse_00_00.wav");
            if (background is null || cue is null)
                throw new InvalidDataException($"The configured AA2 data folder is missing the original title artwork or menu sounds.\n{candidate.Files.DataDirectory}");

            if (candidate.Files is AndroidInstallationFiles android)
                android.CompleteMount();

            var previous = _installation;
            if (previous is not null)
            {
                Closing?.Invoke();
                if (previous.Files is AndroidInstallationFiles previousFolder)
                    previousFolder.ResetDirectoryCache(classActive: false);

                _textures.Clear();
                _sounds.Clear();
            }

            lock (_installationGate)
            {
                _installation = candidate;
                candidate = null;
            }
            if (previous is not null)
            {
                ResetClassCaches(classActive: _classVoices is not null);
                previous.Dispose();
                SetAssetCacheSizeMiB(GameSettings.AssetCacheSizeMiB(settings.AssetCacheSize));
            }
            _textures.Add($"{UiPack}/{background.ResourceName}", background);
            _sounds.Add(cue.ResourceName, cue);
            background = null;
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
            background?.Dispose();
            cue?.Dispose();
        }

        Mounted?.Invoke(settings);

        return null;
    }

    private Installation CopyInstallation()
    {
        lock (_installationGate)
        {
            if (_installation is null)
                throw new IOException("The AA2 installation is closed.");

            return new(_installation);
        }
    }

    private T? GetAsset<T>(Dictionary<string, T?> cache, string name, Func<Installation, T?> load) where T : Resource
    {
        if (_installation is null)
            return null;

        if (cache.TryGetValue(name, out var asset))
            return asset;

        try
        {
            asset = load(_installation);
        }
        catch (Exception error) when (IsAssetError(error))
        {
            var assetLoadFailureMessage = $"Could not load AA2 asset {name}. {error.Message}";
            GD.PushWarning(assetLoadFailureMessage);
        }

        cache[name] = asset;

        return asset;
    }

    private static bool IsAssetError(Exception error)
    {
        return error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;
    }

    private static Texture2D? DecodeTexture(byte[]? bytes, string name)
    {
        using var image = DecodeTextureImage(bytes, name);
        if (image is null)
            return null;

        var texture = ImageTexture.CreateFromImage(image);
        texture.ResourceName = name;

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
            var error = extension == ".bmp" ? image.LoadBmpFromBuffer(bytes) : CharacterTextureFormat.Load(image, extension, bytes, normalizeDds: true);
            if (error != Error.Ok)
                throw new InvalidDataException($"Could not decode {name} ({error}).");

            // The original UI BMPs are opaque, including files with an unused fourth byte.
            if (extension == ".bmp")
                image.Convert(Image.Format.Rgb8);
            else
                image.FixAlphaEdges();

            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    private sealed partial class Installation : IDisposable
    {
        internal IInstallationFiles Files { get; }
        private string DataPath => Files.DataDirectory;
        private readonly PpxAssetIndex _packed;
        private readonly PpAssetIndex _retail;
        private readonly bool _ownsArchiveFiles;
        private readonly ArchiveFileCache _archiveFiles;
        internal AssetByteCache Cache { get; }
        internal EngineLog Log { get; }
        internal Lazy<OriginalPersonalityCatalog> Personalities { get; }
        internal Lazy<SubtitleCatalog> Subtitles { get; }

        public Installation(IInstallationFiles files, AssetByteCache cache, CancellationToken cancellation) : this(files, cache, null, cancellation)
        {
        }

        public Installation(Installation source) : this(source.Files, source.Cache, source, default)
        {
        }

        private Installation(IInstallationFiles files, AssetByteCache cache, Installation? source, CancellationToken cancellation)
        {
            Files = files;
            Cache = cache;
            Log = source?.Log ?? new(files);
            if (source is null)
            {
                _ownsArchiveFiles = true;
                _archiveFiles = new(files);
                try
                {
                    _archiveFiles.StartWarming(cancellation);
                    _packed = new(_archiveFiles, Cache, cancellation);
                    _retail = new(_archiveFiles, Cache);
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
            Subtitles = source?.Subtitles ?? new Lazy<SubtitleCatalog>(() => SubtitleCatalog.Load(files, ReadSubtitleFile));
        }

        private byte[]? ReadSubtitleFile(string path)
        {
            return ReadLoose(path, Array.MaxLength);
        }

        public byte[]? Read(string pack, string member)
        {
            if (!IsLeaf(pack) || !IsLeaf(member))
                throw new ArgumentException("Invalid AA2 archive or member name.");

            var unpackedPath = $"{pack}/{member}";
            var bytes = ReadDataFile(unpackedPath);
            if (bytes is not null)
                return bytes;

            foreach (var directory in EnabledSets())
            {
                var resolved = ResolveLoosePath(directory, unpackedPath);
                if (resolved is not null && ReadLoose(resolved) is { } shadowed)
                    return shadowed;
            }

            return ReadPackedMember(pack, member);
        }

        public byte[]? ReadPackedMember(string pack, string member)
        {
            return _packed.Read(pack, member) ?? _retail.Read(pack, member);
        }

        private static bool IsLeaf(string name)
        {
            return name.Length > 0 && name is not ("." or "..") && name.AsSpan().IndexOfAny('/', '\\', ':') < 0;
        }

        public byte[]? ReadRegisteredMember(string packPrefix, string name)
        {
            foreach (var pack in MemberPacks(packPrefix, name))
                if (Read(pack, name) is { } bytes)
                    return bytes;

            return null;
        }

        public IEnumerable<string> MemberPacks(string packPrefix, string name)
        {
            var packedPacks = _packed.FindPacks(packPrefix, name);
            var retailPacks = _retail.Packs(packPrefix);

            return LooseMemberPacks(packPrefix, name).Concat(packedPacks).Concat(retailPacks).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private string ClothingPatternDirectory(int slot, bool skirt)
        {
            var patternDirectoryName = ClothingPatternDirectoryName(slot, skirt);
            var relative = $"texture/{patternDirectoryName}";

            return ResolveLoosePath(DataPath, relative) ?? Path.Combine(DataPath, "texture", patternDirectoryName);
        }

        private static string ClothingPatternPrefix(bool skirt)
        {
            return skirt ? "スカート_" : "下着_";
        }

        public AssetFile? ReadClothingPattern(int slot, int pattern, bool skirt)
        {
            string directory = ClothingPatternDirectory(slot, skirt);
            string digits = pattern.ToString("D3", CultureInfo.InvariantCulture);
            string modStem = "tx_" + digits;
            string nativeStem = ClothingPatternPrefix(skirt) + digits;
            string png = Path.Combine(directory, modStem + ".png");
            if (ReadLoose(png) is { } pngBytes)
                return new(png, pngBytes);

            string bitmap = Path.Combine(directory, nativeStem + ".bmp");
            if (OperatingSystem.IsWindows() && ReadLoose(bitmap) is { } bitmapBytes)
                return new(bitmap, bitmapBytes);
            if (!Files.DirectoryExists(directory))
                return null;

            const int legacyPngPriority = -2;
            const int legacyBitmapPriority = -1;
            string? selected = null;
            int bestPriority = int.MaxValue;
            foreach (string path in Files.FilesIn(directory))
            {
                var stem = Path.GetFileNameWithoutExtension(path.AsSpan());
                bool mod = stem.Equals(modStem, StringComparison.OrdinalIgnoreCase);
                if (!mod && !stem.Equals(nativeStem, StringComparison.OrdinalIgnoreCase))
                    continue;

                var extension = Path.GetExtension(path.AsSpan());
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

            return selected is not null && ReadLoose(selected) is { } bytes ? new(selected, bytes) : null;
        }

        public IReadOnlyList<int> ClothingPatternIds(int slot, bool skirt)
        {
            var directory = ClothingPatternDirectory(slot, skirt);
            if (!Files.DirectoryExists(directory))
                return [];

            var ids = new SortedSet<int>();
            foreach (var path in Files.FilesIn(directory))
            {
                var stem = Path.GetFileNameWithoutExtension(path);
                if (!CharacterTextureFormat.IsSupported(path))
                    continue;

                string prefix = stem.StartsWith("tx_", StringComparison.OrdinalIgnoreCase) ? "tx_" : ClothingPatternPrefix(skirt);

                if (stem.Length == prefix.Length + PatternIdDigits && stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var digits = stem.AsSpan(prefix.Length);
                    if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id is > 0 and <= MaximumPatternId)
                        ids.Add(id);
                }
            }

            return ids.ToArray();
        }

        internal byte[]? ReadLoose(string path, int maximumBytes = MaximumLooseBytes)
        {
            if (!Files.FileExists(path))
                return null;

            using var stream = Files.OpenRead(path);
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

            return Cache.Read(key, (int)length, ReadBytes, modified.Ticks);

            byte[] ReadBytes()
            {
                var bytes = new byte[(int)length];
                stream.ReadExactly(bytes);

                return bytes;
            }
        }

        public AudioStream? Decode(byte[]? bytes, string name)
        {
            return bytes is null ? null : AudioDecoder.Decode(bytes, name);
        }

        public AudioStream? ReadKaraokeTrack(string personality)
        {
            // 5A01E0 checks WAV and Ogg files in the singer's original sound folder.
            var relative = $"sound/{personality}";
            var directory = ResolveLoosePath(DataPath, relative);
            if (directory is null || !Files.DirectoryExists(directory))
                return null;

            var songs = Files.FilesIn(directory)
                .Where(static path => Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".ogg", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (songs.Length == 0)
                return null;

            var song = songs[Random.Shared.Next(songs.Length)];

            var songBytes = ReadLoose(song);
            var songFileName = Path.GetFileName(song);

            return Decode(songBytes, songFileName);
        }

        public void Dispose()
        {
            if (_ownsArchiveFiles)
            {
                Cache.Close();
                _archiveFiles.StopWarming();
            }

            _archiveFiles.Dispose();
        }
    }
}
