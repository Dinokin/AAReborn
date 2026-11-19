using System.Globalization;
using System.Text.Json;
using Godot;
using File = System.IO.File;
using Mutex = System.Threading.Mutex;

public partial class Assets : Node
{
    private const string ConfigFileName = "config.json";
    private const string UiPack = "jg2p06_00_00";
    private const string AudioPack = "jg2p07_00_00";
    private const int MaximumLooseBytes = 128 * 1024 * 1024;
    private const int MaximumFaceNamesBytes = 1024 * 1024;
    private const int PatternIdDigits = 3;
    private const int MaximumPatternId = 999;
    private static string? _dataDirectory;

    private static Assets _instance = null!;
    [ThreadStatic]
    private static Assets? _thumbnailAssets;

    public static Assets Instance
    {
        get => _thumbnailAssets ?? _instance;
        private set
        {
            _instance = value;
        }
    }
    internal static string DataDirectory
    {
        get
        {
            return _dataDirectory ?? "";
        }
    }

    public string? InstallationPath
    {
        get
        {
            return _installation?.Root;
        }
    }

    internal OriginalPersonalityCatalog Personalities
    {
        get
        {
            return _installation?.Personalities.Value ?? OriginalPersonalityCatalog.Empty;
        }
    }

    public string LastError
    {
        get;
        private set;
    } = "";

    private readonly Dictionary<string, Texture2D?> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AudioStream?> _sounds = new(StringComparer.OrdinalIgnoreCase);
    private Installation? _installation;
    private Mutex? _instanceLease;
    internal bool IsPrimaryInstance
    {
        get
        {
            return _instanceLease is not null;
        }
    }

    internal event Action? Closing;

    public override void _EnterTree()
    {
        Instance = this;
    }

    public override void _Ready()
    {
        var lease = new Mutex(false, "AAReborn.Game.5384f5c3", out bool firstInstance);
        if (!firstInstance)
        {
            lease.Dispose();
            GD.Print("AAReborn is already running.");
            GetTree().Quit();

            return;
        }

        _instanceLease = lease;
        string executablePath = OS.GetExecutablePath();
        string executableDirectory = Path.GetDirectoryName(executablePath)!;
        if (!TryGetDataDirectory(executableDirectory, out string dataDirectory, out string error))
        {
            LastError = error;

            return;
        }

        _dataDirectory = dataDirectory;
        Open(dataDirectory);
    }

    public override void _ExitTree()
    {
        Closing?.Invoke();
        _installation?.Dispose();
        _installation = null;
        _dataDirectory = null;
        _textures.Clear();
        _sounds.Clear();
        if (Instance == this)
        {
            Instance = null!;
        }

        _instanceLease?.Dispose();
        _instanceLease = null;
    }

    public Texture2D? Texture(string name)
    {
        return Texture(UiPack, name);
    }

    internal Texture2D? Texture(string pack, string name)
    {
        global::System.Collections.Generic.Dictionary<string, global::Godot.Texture2D?> textureCache = _textures;
        string textureCacheKey = $"{pack}/{name}";

        return GetAsset(
            textureCache,
            textureCacheKey,
            installation =>
            {
                byte[]? textureBytes = installation.Read(pack, name);

                return DecodeTexture(textureBytes, name);
            });
    }

    internal Texture2D? PersonalityBadge(int personality, PersonalityResourceKind kind = PersonalityResourceKind.RosterBadge)
    {
        return Personalities.Resolve(personality, kind) is { } resource ? Texture(resource.Pack, resource.Member) : null;
    }

    internal Texture2D? CreatorCardArt(string name)
    {
        global::System.Collections.Generic.Dictionary<string, global::Godot.Texture2D?> textureCache = _textures;
        string cardArtCacheKey = $"creator-card/{name}";

        return GetAsset(
            textureCache,
            cardArtCacheKey,
            installation =>
{
    byte[]? cardArtBytes = installation.Read("jg2e06_00_00", name) ??
installation.ReadRegisteredMember("jg2p05_", name);

    return DecodeTexture(cardArtBytes, name);
});
    }

    internal byte[]? ReadFaceNames()
    {
        if (_installation is null)
        {
            return null;
        }

        string path = Path.Combine(_installation.Root, "data", "aaface-items.txt");
        try
        {
            return File.Exists(path) && new FileInfo(path).Length <= MaximumFaceNamesBytes ? File.ReadAllBytes(path) : null;
        }
        catch (Exception error) when (IsAssetError(error))
        {
            return null;
        }
    }

    internal byte[]? ReadMember(string pack, string name)
    {
        var bytes = _installation?.Read(pack, name);

        return TrackCreatorRead(
            "member",
            pack,
            name,
            bytes);
    }

    internal byte[]? ReadPersonalityResource(int personality, PersonalityResourceKind kind)
    {
        return Personalities.Resolve(personality, kind) is { } resource ? ReadMember(resource.Pack, resource.Member) : null;
    }

    internal byte[]? ReadRegisteredMember(string packPrefix, string name)
    {
        var bytes = _installation?.ReadRegisteredMember(packPrefix, name);

        return TrackCreatorRead(
            "registered",
            packPrefix,
            name,
            bytes);
    }

    internal IEnumerable<string> MemberPacks(string packPrefix, string name)
    {
        string archivePrefix = packPrefix;
        string memberName = name;
        global::System.Collections.Generic.IEnumerable<string> matchingPacks = _installation?.MemberPacks(packPrefix, name) ?? [];

        return TrackCreatorPacks(archivePrefix, memberName, matchingPacks);
    }

    internal byte[]? ReadClothingPattern(int slot, int pattern, bool skirt)
    {
        string patternStyleKey = slot.ToString();
        string patternDependencyName = $"{pattern}{(skirt ? 's' : 'u')}";
        var bytes = _installation?.ReadClothingPattern(slot, pattern, skirt);

        return TrackCreatorRead(
            "pattern",
            patternStyleKey,
            patternDependencyName,
            bytes);
    }

    internal IReadOnlyList<int> ClothingPatternIds(int slot, bool skirt)
    {
        try
        {
            return _installation?.ClothingPatternIds(slot, skirt) ?? [];
        }
        catch (Exception error) when (IsAssetError(error))
        {
            string patternListFailureMessage = $"Could not list AA2 clothing patterns. {error.Message}";
            GD.PushWarning(patternListFailureMessage);

            return [];
        }
    }

    public AudioStream? Sound(string name)
    {
        return GetAsset(
            _sounds,
            name,
            installation =>
            {
                global::Assets.Installation soundInstallation = installation;
                byte[]? soundBytes = installation.Read(AudioPack, name) ?? installation.ReadRegisteredMember("jg2p07_", name);

                return soundInstallation.Decode(soundBytes, name);
            });
    }

    public AudioStream? Music(string name)
    {
        bool custom = GameSettings.Instance?.GetValue("additional", "custom_bgm_enabled").AsBool() ?? false;
        string key = $"music/{custom}/{name}";

        return GetAsset(
            _sounds,
            key,
            installation =>
            {
                if (custom && installation.ReadCustomMusic(name) is { } replacement)
                {
                    return replacement;
                }

                var bytes = installation.Read(AudioPack, name);
                var music = installation.Decode(bytes, name);
                if (music is not null)
                {
                    return music;
                }

                string waveReadName = Path.ChangeExtension(name, ".wav");
                var waveBytes = installation.Read(AudioPack, waveReadName);
                string waveDecodeName = Path.ChangeExtension(name, ".wav");

                return installation.Decode(waveBytes, waveDecodeName);
            });
    }

    internal AudioStream? Karaoke(int personality)
    {
        if (_installation is not { } installation || Personalities.Find(personality) is not { } entry)
            return null;

        try
        {
            return installation.ReadKaraoke(entry.DisplayName);
        }
        catch (Exception error) when (IsAssetError(error))
        {
            string karaokeFailureMessage = $"Could not load the karaoke song. {error.Message}";
            GD.PushWarning(karaokeFailureMessage);

            return null;
        }
    }

    internal AudioStream? VoicePreview(int personality)
    {
        return Personalities.Resolve(personality, PersonalityResourceKind.Audition) is { } preview
            ? VoiceAsset(preview.Pack, preview.Member)
            : null;
    }

    internal AudioStream? VoiceMember(int personality, string file, string? archivedVoiceCode = null)
    {
        string? voiceCode = string.IsNullOrEmpty(archivedVoiceCode) ? Personalities.Find(personality)?.VoiceCode : archivedVoiceCode;
        if (voiceCode is null || Path.GetExtension(file).ToLowerInvariant() is not (".wav" or ".ogg"))
            return null;

        return VoiceAsset(VoicePack(personality, voiceCode), file);
    }

    internal AudioStream? VoiceLine(int personality, string suffix)
    {
        return Personalities.Find(personality) is { } entry
            ? VoiceAsset(VoicePack(personality, entry.VoiceCode), entry.VoiceCode + suffix + ".wav")
            : null;
    }

    private static string VoicePack(int personality, string voiceCode)
    {
        string version = personality < OriginalPersonalityCatalog.BasePersonalityCount ? "00" : "01";

        return $"jg2p05_{voiceCode}_{version}";
    }

    private AudioStream? VoiceAsset(string pack, string member)
    {
        return GetAsset(
            _sounds,
            $"{pack}/{member}",
            installation =>
            {
                byte[]? bytes = installation.Read(pack, member);
                if (bytes is null && member.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                    bytes = installation.Read(pack, Path.ChangeExtension(member, ".ogg"));

                return installation.Decode(bytes, member);
            });
    }

    private static bool TryGetDataDirectory(string executableDirectory, out string dataDirectory, out string error)
    {
        string configPath = Path.Combine(executableDirectory, ConfigFileName);
        try
        {
            using var config = JsonDocument.Parse(File.ReadAllText(configPath));
            if (config.RootElement.ValueKind != JsonValueKind.Object ||
                !config.RootElement.TryGetProperty("dataPath", out var pathElement) ||
                pathElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(pathElement.GetString()))
            {
                dataDirectory = "";
                error = $"Set the path to the original AA2 data folder in {ConfigFileName}. Expected a JSON property named dataPath.";

                return false;
            }

            dataDirectory = Path.GetFullPath(pathElement.GetString()!, executableDirectory);
            error = "";

            return true;
        }
        catch (FileNotFoundException)
        {
            dataDirectory = Path.Combine(executableDirectory, "data");
            if (!Directory.Exists(dataDirectory))
            {
                error = $"Neither {ConfigFileName} nor the AA2 data folder was found beside the executable.\nPlace the original game's data folder at {dataDirectory}, or create {configPath} with a dataPath string pointing to it.";

                return false;
            }

            error = "";

            return true;
        }
        catch (JsonException)
        {
            dataDirectory = "";
            error = $"Could not read {configPath}. Make sure it contains valid JSON with a dataPath string.";

            return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            dataDirectory = "";
            error = $"Could not read the AA2 data folder path from {configPath}: {exception.Message}";

            return false;
        }
    }

    private void Open(string dataDirectory)
    {
        Installation? candidate = null;
        try
        {
            if (!Directory.Exists(dataDirectory) || !Directory.EnumerateFiles(dataDirectory)
                    .Any(
                        file => Path.GetExtension(file).ToLowerInvariant() is ".pp" or ".ppx"))
            {
                LastError = $"The configured AA2 data folder is missing or contains no .pp/.ppx archives:\n{dataDirectory}";

                return;
            }

            string root = Directory.GetParent(dataDirectory)?.FullName ?? dataDirectory;
            candidate = new Installation(root);
            byte[]? titleBackgroundBytes = candidate.Read(UiPack, "sp_14_00_00.bmp");
            var background = DecodeTexture(titleBackgroundBytes, "sp_14_00_00.bmp");
            global::Assets.Installation candidateInstallation = candidate;
            byte[]? menuCueBytes = candidate.Read(AudioPack, "dse_00_00.wav");
            var cue = candidateInstallation.Decode(menuCueBytes, "dse_00_00.wav");
            if (background is null || cue is null)
            {
                LastError = $"The configured AA2 data folder is missing the original title artwork or menu sounds.\n{dataDirectory}";

                return;
            }

            _installation = candidate;
            candidate = null;
            global::System.Collections.Generic.Dictionary<string, global::Godot.Texture2D?> textureCache = _textures;
            string backgroundCacheKey = $"{UiPack}/{background.ResourceName}";
            textureCache.Add(backgroundCacheKey, background);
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

    private T? GetAsset<T>(Dictionary<string, T?> cache, string name, Func<Installation, T?> load)
        where T : Resource
    {
        if (_installation is null)
        {
            return null;
        }

        if (cache.TryGetValue(name, out var asset))
        {
            return asset;
        }

        try
        {
            asset = load(_installation);
        }
        catch (Exception error) when (IsAssetError(error))
        {
            string assetLoadFailureMessage = $"Could not load AA2 asset {name}. {error.Message}";
            GD.PushWarning(assetLoadFailureMessage);
        }
        cache[name] = asset;

        return asset;
    }

    private static bool IsAssetError(Exception error)
    {
        return error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException
            or NotSupportedException;
    }

    private static Texture2D? DecodeTexture(byte[]? bytes, string name)
    {
        if (bytes is null)
        {
            return null;
        }

        using var image = new Image();
        var extension = Path.GetExtension(name).ToLowerInvariant();
        Error error;
        switch (extension)
        {
            case ".bmp":
                error = image.LoadBmpFromBuffer(bytes);
                break;
            case ".tga":
                error = image.LoadTgaFromBuffer(bytes);
                break;
            case ".png":
                error = image.LoadPngFromBuffer(bytes);
                break;
            default:
                error = Error.FileUnrecognized;
                break;
        }
        if (error != Error.Ok)
        {
            string textureDecodeFailureMessage = $"Could not decode {name} ({error}).";
            throw new InvalidDataException(textureDecodeFailureMessage);
        }
        // The original UI BMPs are opaque, including files with an unused fourth byte.
        if (extension == ".bmp")
        {
            image.Convert(Image.Format.Rgb8);
        }
        else
        {
            image.FixAlphaEdges();
        }

        var texture = ImageTexture.CreateFromImage(image);
        texture.ResourceName = name;

        return texture;
    }

    private sealed partial class Installation : IDisposable
    {
        public string Root
        {
            get;
        }
        private readonly string _dataDirectory;
        private readonly PpxAssetIndex _packed;
        private readonly PpAssetIndex _retail;
        internal Lazy<OriginalPersonalityCatalog> Personalities
        {
            get;
        }

        public Installation(string root)
        {
            Root = root;
            _dataDirectory = Path.Combine(root, "data");
            _packed = new PpxAssetIndex(root);
            _retail = new PpAssetIndex(root);
            Personalities = new(() => new OriginalPersonalityCatalog(MemberPacks, Read));
        }

        public byte[]? Read(string pack, string member)
        {
            if (!IsLeaf(pack) || !IsLeaf(member))
            {
                throw new ArgumentException("Invalid AA2 archive or member name.");
            }

            string unpackedPath = $"{pack}/{member}";
            var bytes = ReadDataFile(unpackedPath);
            if (bytes is not null)
            {
                return bytes;
            }

            foreach (string directory in EnabledSets())
            {
                string path = $"{pack}/{member}";
                string? resolved = ResolveLoosePath(directory, path);
                if (resolved is not null && ReadLoose(resolved) is { } shadowed)
                {
                    return shadowed;
                }
            }

            return _packed.Read(pack, member) ?? _retail.Read(pack, member);
        }

        private static bool IsLeaf(string name)
        {
            return name.Length > 0 && name is not ("." or "..") && name.IndexOfAny(['/', '\\', ':']) < 0;
        }

        public byte[]? ReadRegisteredMember(string packPrefix, string name)
        {
            foreach (string pack in MemberPacks(packPrefix, name))
            {
                if (Read(pack, name) is { } bytes)
                {
                    return bytes;
                }
            }

            return null;
        }

        public IEnumerable<string> MemberPacks(string packPrefix, string name)
        {
            var packedPacks = _packed.FindPacks(packPrefix, name);
            var retailPacks = _retail.Packs(packPrefix);

            return LooseMemberPacks(packPrefix, name)
                .Concat(packedPacks)
                .Concat(retailPacks)
                .Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private string ClothingPatternDirectory(int slot, bool skirt)
        {
            string dataDirectory = _dataDirectory;
            global::System.FormattableString patternDirectoryFormat = $"{(skirt ? "skirt" : "sitagi")}{slot:D2}";
            string patternDirectoryName = FormattableString.Invariant(patternDirectoryFormat);

            string relative = $"texture/{patternDirectoryName}";

            return ResolveLoosePath(dataDirectory, relative) ?? Path.Combine(dataDirectory, "texture", patternDirectoryName);
        }

        private static string ClothingPatternPrefix(bool skirt)
        {
            return skirt ? "スカート_" : "下着_";
        }

        public byte[]? ReadClothingPattern(int slot, int pattern, bool skirt)
        {
            var directory = ClothingPatternDirectory(slot, skirt);
            FormattableString pngPattern = $"tx_{pattern:D3}.png";
            string pngName = FormattableString.Invariant(pngPattern);
            string bitmapPrefix = ClothingPatternPrefix(skirt);
            FormattableString bitmapPattern = $"{bitmapPrefix}{pattern:D3}.bmp";
            string bitmapName = FormattableString.Invariant(bitmapPattern);
            string[] names = [pngName, bitmapName];
            foreach (string name in names)
            {
                string path = Path.Combine(directory, name);
                if (File.Exists(path))
                {
                    return ReadLoose(path);
                }

                if (!OperatingSystem.IsWindows() && Directory.Exists(directory))
                {
                    var match = Directory.EnumerateFiles(directory).FirstOrDefault(
                        file => Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (match is not null)
                    {
                        return ReadLoose(match);
                    }
                }
            }

            return null;
        }

        public IReadOnlyList<int> ClothingPatternIds(int slot, bool skirt)
        {
            var directory = ClothingPatternDirectory(slot, skirt);
            if (!Directory.Exists(directory))
            {
                return [];
            }

            var ids = new SortedSet<int>();
            foreach (var path in Directory.EnumerateFiles(directory))
            {
                var stem = Path.GetFileNameWithoutExtension(path);
                string extension = Path.GetExtension(path).ToLowerInvariant();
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
                    if (int.TryParse(
                        digits,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var id) &&
                    id is > 0 and <= MaximumPatternId)
                    {
                        ids.Add(id);
                    }
                }
            }

            return ids.ToArray();
        }

        private static byte[]? ReadLoose(string path)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var stream = File.OpenRead(path);
            if (stream.Length > MaximumLooseBytes)
            {
                string oversizedAssetMessage = $"Asset exceeds the supported size: {Path.GetFileName(path)}.";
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

        public AudioStream? ReadKaraoke(string personality)
        {
            // 5A01E0 checks WAV and Ogg files in the singer's original sound folder.
            string relative = $"sound/{personality}";
            var directory = ResolveLoosePath(_dataDirectory, relative);
            if (directory is null || !Directory.Exists(directory))
            {
                return null;
            }

            var songs = Directory.EnumerateFiles(directory)
                .Where(
                    path => Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetExtension(path).Equals(".ogg", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (songs.Length == 0)
            {
                return null;
            }

            string song = songs[Random.Shared.Next(songs.Length)];

            byte[]? songBytes = ReadLoose(song);
            string songFileName = Path.GetFileName(song);

            return Decode(songBytes, songFileName);
        }

        public void Dispose()
        {
            _packed.Dispose();
        }
    }
}
