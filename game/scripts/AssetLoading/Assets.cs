using System.Globalization;
using Godot;
using AAReborn.Audio;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Archives;
using AAReborn.Storage.Installation;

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

    public static Assets Instance
    {
        get => _backgroundAssets ?? _instance;
        private set => _instance = value;
    }

    internal static IInstallationFiles Files => Instance?._installation?.Files ?? _configuredFiles ?? DefaultFiles;
    internal static string DataDirectory => Files.DataDirectory;
    internal IInstallationFiles? OpenedFiles => _installation?.Files;
    public string? InstallationPath => OpenedFiles?.Identity;

    internal OriginalPersonalityCatalog Personalities => _installation?.Personalities.Value ?? OriginalPersonalityCatalog.Empty;
    internal SubtitleCatalog Subtitles => _installation?.Subtitles.Value ?? SubtitleCatalog.Empty;

    public string LastError { get; private set; } = "";

    private readonly Dictionary<string, Texture2D?> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AudioStream?> _sounds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _installationGate = new();
    private Installation? _installation;
    private static string _installationConfigurationError = "";

    internal event Action? Closing;

    public override void _EnterTree()
    {
        Instance = this;
    }

    internal static void ConfigureInstallation(string? directory, string error)
    {
        ConfigureFiles(directory is null ? null : new DesktopInstallationFiles(directory), error);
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
            Open(files);
    }

    public override void _ExitTree()
    {
        Closing?.Invoke();
        ClassCacheGeneration++;
        CloseClassVoices();
        Task.WhenAll(_closingVoiceReaders).GetAwaiter().GetResult();
        _closingVoiceReaders.Clear();
        lock (_installationGate)
        {
            _installation?.Dispose();
            _installation = null;
        }

        _configuredFiles = null;
        _textures.Clear();
        _sounds.Clear();
        _menuVoices.Clear();
        if (Instance == this)
            Instance = null!;
    }

    public Texture2D? Texture(string name)
    {
        return Texture(UiPack, name);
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
            var textureBytes = installation.Read(pack, name);

            return DecodeTexture(textureBytes, name);
        });
    }

    internal void ClearDecodedArchiveCache()
    {
        _installation?.ClearDecodedArchiveCache();
    }

    internal static void ResetClassCaches(bool classActive)
    {
        if (Files is AndroidInstallationFiles android)
            android.ResetDirectoryCache(classActive);

        if (Instance is { } assets)
        {
            assets.ClassCacheGeneration++;
            assets.CloseClassVoices();
            assets._installation?.ResetArchiveFiles(classActive);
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

            return DecodeTexture(cardArtBytes, name);
        });
    }

    internal byte[]? ReadFaceNames()
    {
        if (_installation is null)
            return null;

        var files = _installation.Files;
        var path = Path.Combine(files.DataDirectory, "aaface-items.txt");

        try
        {
            if (!files.FileExists(path))
                return null;

            using var stream = files.OpenRead(path);
            if (stream.Length > MaximumFaceNamesBytes)
                return null;

            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);

            return bytes;
        }
        catch (Exception error) when (IsAssetError(error))
        {
            return null;
        }
    }

    internal byte[]? ReadMember(string pack, string name)
    {
        var bytes = _installation?.Read(pack, name);

        return TrackCreatorRead("member", pack, name, bytes);
    }

    internal byte[]? ReadPersonalityResource(int personality, PersonalityResourceKind kind)
    {
        return Personalities.Resolve(personality, kind) is { } resource ? ReadMember(resource.Pack, resource.Member) : null;
    }

    internal byte[]? ReadRegisteredMember(string packPrefix, string name)
    {
        var bytes = _installation?.ReadRegisteredMember(packPrefix, name);

        return TrackCreatorRead("registered", packPrefix, name, bytes);
    }

    internal IEnumerable<string> MemberPacks(string packPrefix, string name)
    {
        var matchingPacks = _installation?.MemberPacks(packPrefix, name) ?? [];

        return TrackCreatorPacks(packPrefix, name, matchingPacks);
    }

    internal byte[]? ReadClothingPattern(int slot, int pattern, bool skirt)
    {
        var patternStyleKey = slot.ToString();
        var patternDependencyName = $"{pattern}{(skirt ? 's' : 'u')}";
        var bytes = _installation?.ReadClothingPattern(slot, pattern, skirt);

        return TrackCreatorRead("pattern", patternStyleKey, patternDependencyName, bytes);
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

            return installation.Decode(soundBytes, name);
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

            var waveReadName = Path.ChangeExtension(name, ".wav");
            var waveBytes = installation.Read(AudioPack, waveReadName);
            var waveDecodeName = Path.ChangeExtension(name, ".wav");

            return installation.Decode(waveBytes, waveDecodeName);
        });
    }

    internal AudioStream? LoadKaraokeTrack(int personality, Func<int, int> chooseTrackIndex)
    {
        if (_installation is not { } installation || Personalities.Find(personality) is not { } entry)
            return null;

        try
        {
            return installation.ReadKaraokeTrack(entry.DisplayName, chooseTrackIndex);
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
            return voices.LoadClip(_installation!, new(pack, member)).Stream;

        return GetAsset(_menuVoices, $"{pack}/{member}", Load);

        AudioStream? Load(Installation installation)
        {
            return installation.Decode(installation.ReadVoice(pack, member), member);
        }
    }

    internal void Open(IInstallationFiles files)
    {
        Installation? candidate = null;
        try
        {
            string dataDirectory = files.DataDirectory;
            if (!files.FilesIn(dataDirectory).Any(static file => Path.GetExtension(file).ToLowerInvariant() is ".pp" or ".ppx"))
            {
                LastError = $"The configured AA2 data folder is missing or contains no .pp/.ppx archives:\n{dataDirectory}";

                return;
            }

            candidate = new Installation(files);
            var titleBackgroundBytes = candidate.Read(UiPack, "sp_14_00_00.bmp");
            var background = DecodeTexture(titleBackgroundBytes, "sp_14_00_00.bmp");
            var candidateInstallation = candidate;
            var menuCueBytes = candidate.Read(AudioPack, "dse_00_00.wav");
            var cue = candidateInstallation.Decode(menuCueBytes, "dse_00_00.wav");
            if (background is null || cue is null)
            {
                LastError = $"The configured AA2 data folder is missing the original title artwork or menu sounds.\n{dataDirectory}";

                return;
            }

            if (files is AndroidInstallationFiles android)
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
                if (previous is not null)
                    ResetClassCaches(classActive: _classVoices is not null);
            }

            previous?.Dispose();
            var backgroundCacheKey = $"{UiPack}/{background.ResourceName}";
            _textures.Add(backgroundCacheKey, background);
            _sounds.Add(cue.ResourceName, cue);
            LastError = "";
        }
        catch (Exception error) when (IsAssetError(error))
        {
            LastError = error.Message;
        }
        finally
        {
            candidate?.Dispose();
        }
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
            var extension = Path.GetExtension(name).ToLowerInvariant();
            var error = extension switch
            {
                ".bmp" => image.LoadBmpFromBuffer(bytes),
                ".tga" => image.LoadTgaFromBuffer(bytes),
                ".png" => image.LoadPngFromBuffer(bytes),
                _ => Error.FileUnrecognized
            };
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
        private ArchiveFileCache? _archiveFiles;
        internal Lazy<OriginalPersonalityCatalog> Personalities { get; }
        internal Lazy<SubtitleCatalog> Subtitles { get; }

        public Installation(IInstallationFiles files) : this(files, new PpxAssetIndex(files))
        {
            _ownsArchiveFiles = true;
        }

        public Installation(Installation source) : this(source.Files, new PpxAssetIndex(source._packed))
        {
            _archiveFiles = Volatile.Read(ref source._archiveFiles);
        }

        private Installation(IInstallationFiles files, PpxAssetIndex packed)
        {
            Files = files;
            _packed = packed;
            _retail = new PpAssetIndex(files);
            Personalities = new Lazy<OriginalPersonalityCatalog>(() => new OriginalPersonalityCatalog(MemberPacks, Read));
            Subtitles = new Lazy<SubtitleCatalog>(() => SubtitleCatalog.Load(files));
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
                var path = $"{pack}/{member}";
                var resolved = ResolveLoosePath(directory, path);
                if (resolved is not null && ReadLoose(resolved) is { } shadowed)
                    return shadowed;
            }

            var handles = Volatile.Read(ref _archiveFiles);

            return _packed.Read(pack, member, handles) ?? _retail.Read(pack, member, handles);
        }

        private static bool IsLeaf(string name)
        {
            return name.Length > 0 && name is not ("." or "..") && name.IndexOfAny(['/', '\\', ':']) < 0;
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
            FormattableString patternDirectoryFormat = $"{(skirt ? "skirt" : "sitagi")}{slot:D2}";
            var patternDirectoryName = FormattableString.Invariant(patternDirectoryFormat);

            var relative = $"texture/{patternDirectoryName}";

            return ResolveLoosePath(DataPath, relative) ?? Path.Combine(DataPath, "texture", patternDirectoryName);
        }

        private static string ClothingPatternPrefix(bool skirt)
        {
            return skirt ? "スカート_" : "下着_";
        }

        public byte[]? ReadClothingPattern(int slot, int pattern, bool skirt)
        {
            var directory = ClothingPatternDirectory(slot, skirt);
            FormattableString pngPattern = $"tx_{pattern:D3}.png";
            var pngName = FormattableString.Invariant(pngPattern);
            var bitmapPrefix = ClothingPatternPrefix(skirt);
            FormattableString bitmapPattern = $"{bitmapPrefix}{pattern:D3}.bmp";
            var bitmapName = FormattableString.Invariant(bitmapPattern);
            string[] names = [pngName, bitmapName];
            foreach (var name in names)
            {
                var path = Path.Combine(directory, name);
                if (Files.FileExists(path))
                    return ReadLoose(path);

                if (!OperatingSystem.IsWindows() && Files.DirectoryExists(directory))
                {
                    var match = Files.FilesIn(directory).FirstOrDefault(file => Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (match is not null)
                        return ReadLoose(match);
                }
            }

            return null;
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
                var extension = Path.GetExtension(path).ToLowerInvariant();
                string prefix;
                switch (extension)
                {
                    case ".png":
                        prefix = "tx_";
                        break;
                    case ".bmp":
                        prefix = ClothingPatternPrefix(skirt);
                        break;
                    default:
                        continue;
                }

                if (stem.Length == prefix.Length + PatternIdDigits && stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var digits = stem.AsSpan(prefix.Length);
                    if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id is > 0 and <= MaximumPatternId)
                        ids.Add(id);
                }
            }

            return ids.ToArray();
        }

        private byte[]? ReadLoose(string path)
        {
            if (!Files.FileExists(path))
                return null;

            using var stream = Files.OpenRead(path);
            if (stream.Length > MaximumLooseBytes)
            {
                var oversizedAssetMessage = $"Asset exceeds the supported size: {Path.GetFileName(path)}.";
                throw new InvalidDataException(oversizedAssetMessage);
            }

            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);

            return bytes;
        }

        public AudioStream? Decode(byte[]? bytes, string name)
        {
            return bytes is null ? null : AudioDecoder.Decode(bytes, name);
        }

        public AudioStream? ReadKaraokeTrack(string personality, Func<int, int> chooseTrackIndex)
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

            var song = songs[chooseTrackIndex(songs.Length)];

            var songBytes = ReadLoose(song);
            var songFileName = Path.GetFileName(song);

            return Decode(songBytes, songFileName);
        }

        public void Dispose()
        {
            if (_ownsArchiveFiles)
                ResetArchiveFiles(classActive: false);

            _packed.Dispose();
        }

        public void ResetArchiveFiles(bool classActive)
        {
            Interlocked.Exchange(ref _archiveFiles, classActive ? new(Files) : null)?.Dispose();
        }

        public void ClearDecodedArchiveCache()
        {
            _packed.ClearDecodedCache();
        }
    }
}
