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

    public static Assets Instance
    {
        get;
        private set;
    } = null!;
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
        global::System.Collections.Generic.Dictionary<string, global::Godot.Texture2D?> computedCache = _textures;
        string computedName = $"{pack}/{name}";

        return GetAsset(
            computedCache,
            computedName,
            installation =>
            {
                byte[]? computedBytes6 = installation.Read(pack, name);

                return DecodeTexture(computedBytes6, name);
            });
    }

    internal Texture2D? PersonalityBadge(int personality)
    {
        global::System.FormattableString computedFormattable = $"sp_09_03_{personality:D2}.tga";
        var name = FormattableString.Invariant(computedFormattable);

        global::System.Collections.Generic.Dictionary<string, global::Godot.Texture2D?> computedCache2 = _textures;
        string computedName2 = $"personality/{name}";

        return GetAsset(
            computedCache2,
            computedName2,
            installation =>
{
    byte[]? computedBytes7 = installation.Read(UiPack, name) ?? installation.ReadRegisteredMember("jg2p05_", name);

    return DecodeTexture(computedBytes7, name);
});
    }

    internal Texture2D? CreatorCardArt(string name)
    {
        global::System.Collections.Generic.Dictionary<string, global::Godot.Texture2D?> computedCache3 = _textures;
        string computedName3 = $"creator-card/{name}";

        return GetAsset(
            computedCache3,
            computedName3,
            installation =>
{
    byte[]? computedBytes8 = installation.Read("jg2e06_00_00", name) ??
installation.ReadRegisteredMember("jg2p05_", name);

    return DecodeTexture(computedBytes8, name);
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
        string computedPrefix = packPrefix;
        string computedMember = name;
        global::System.Collections.Generic.IEnumerable<string> computedPacks = _installation?.MemberPacks(packPrefix, name) ?? [];

        return TrackCreatorPacks(computedPrefix, computedMember, computedPacks);
    }

    internal byte[]? ReadClothingPattern(int slot, int pattern, bool skirt)
    {
        string computedPack = slot.ToString();
        string computedMember2 = $"{pattern}{(skirt ? 's' : 'u')}";
        var bytes = _installation?.ReadClothingPattern(slot, pattern, skirt);

        return TrackCreatorRead(
            "pattern",
            computedPack,
            computedMember2,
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
            string computedMessage = $"Could not list AA2 clothing patterns. {error.Message}";
            GD.PushWarning(computedMessage);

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
                global::Assets.Installation receiverInstallation3 = installation;
                byte[]? computedBytes9 = installation.Read(AudioPack, name, "!soundfx");

                return receiverInstallation3.Decode(computedBytes9, name);
            });
    }

    public AudioStream? Music(string name)
    {
        return GetAsset(
            _sounds,
            name,
            installation =>
            {
                var bytes = installation.Read(AudioPack, name, "!bgm");
                var music = installation.Decode(bytes, name);
                if (music is not null)
                {
                    return music;
                }

                string waveReadName = Path.ChangeExtension(name, ".wav");
                var waveBytes = installation.Read(AudioPack, waveReadName, "!bgm");
                string waveDecodeName = Path.ChangeExtension(name, ".wav");

                return installation.Decode(waveBytes, waveDecodeName);
            });
    }

    internal AudioStream? Karaoke(int personality)
    {
        if ((uint)personality >= GameSettings.Personalities.Length || _installation is not { } installation)
        {
            return null;
        }

        try
        {
            return installation.ReadKaraoke(GameSettings.Personalities[personality]);
        }
        catch (Exception error) when (IsAssetError(error))
        {
            string computedMessage2 = $"Could not load the karaoke song. {error.Message}";
            GD.PushWarning(computedMessage2);

            return null;
        }
    }

    public AudioStream? Voice(string id, string suffix)
    {
        var name = id + suffix + ".wav";

        return GetAsset(
            _sounds,
            name,
            installation =>
        {
            var packs = id switch
            {
                "a21" => (Audition: "01", Dialogue: "01"),
                "a22" or "s04" => (Audition: "02", Dialogue: "01"),
                "a23" or "s05" => (Audition: "03", Dialogue: "01"),
                _ => (Audition: "00", Dialogue: "00"),
            };
            string pack = suffix.Length == 0 ? "jg2e05_00_" : "jg2p05_" + id + "_";
            string preferred = suffix.Length == 0 ? packs.Audition : packs.Dialogue;
            global::Assets.Installation receiverInstallation = installation;
            string computedPack2 = pack + preferred;
            var data = receiverInstallation.Read(computedPack2, name);
            if (data is null && preferred != "00")
            {
                global::Assets.Installation receiverInstallation2 = installation;
                string computedPack3 = pack + "00";
                data = receiverInstallation2.Read(computedPack3, name);
            }

            return installation.Decode(data, name);
        });
    }

    internal AudioStream? VoiceMember(string id, int personality, string file)
    {
        string version = personality < GameSettings.BasePersonalityCount ? "00" : "01";
        string pack = $"jg2p05_{id}_{version}";
        string key = $"{pack}/{file}";

        return GetAsset(
            _sounds,
            key,
            installation =>
            {
                var bytes = installation.Read(pack, file);

                return installation.Decode(bytes, file);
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
            dataDirectory = "";
            error = $"Create {configPath} and set dataPath to the original AA2 data folder.";

            return false;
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
            byte[]? computedBytes = candidate.Read(UiPack, "sp_14_00_00.bmp");
            var background = DecodeTexture(computedBytes, "sp_14_00_00.bmp");
            global::Assets.Installation receiverCandidate = candidate;
            byte[]? computedBytes2 = candidate.Read(AudioPack, "dse_00_00.wav", "!soundfx");
            var cue = receiverCandidate.Decode(computedBytes2, "dse_00_00.wav");
            if (background is null || cue is null)
            {
                LastError = $"The configured AA2 data folder is missing the original title artwork or menu sounds.\n{dataDirectory}";

                return;
            }

            _installation = candidate;
            candidate = null;
            global::System.Collections.Generic.Dictionary<string, global::Godot.Texture2D?> receiverTextures = _textures;
            string computedKey = $"{UiPack}/{background.ResourceName}";
            receiverTextures.Add(computedKey, background);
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
            string computedMessage3 = $"Could not load AA2 asset {name}. {error.Message}";
            GD.PushWarning(computedMessage3);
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
            string computedMessage4 = $"Could not decode {name} ({error}).";
            throw new InvalidDataException(computedMessage4);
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

    private sealed class Installation : IDisposable
    {
        public string Root
        {
            get;
        }
        private readonly string _data;
        private readonly PpxAssetIndex _packed;
        private readonly PpAssetIndex _retail;

        public Installation(string root)
        {
            Root = root;
            _data = Path.Combine(root, "data");
            _packed = new PpxAssetIndex(root);
            _retail = new PpAssetIndex(root);
        }

        public byte[]? Read(string pack, string member, string? set = null)
        {
            if (!IsLeaf(pack) || !IsLeaf(member) || (set is not null && !IsLeaf(set)))
            {
                throw new ArgumentException("Invalid AA2 archive or member name.");
            }

            string computedPath = Path.Combine(
                _data,
                "override",
                pack,
                member);
            var bytes = ReadLoose(computedPath);
            if (bytes is null && set is not null)
            {
                string computedPath4 = Path.Combine(
                    _data,
                    "sets",
                    set,
                    pack,
                    member);
                bytes = ReadLoose(computedPath4);
            }

            if (bytes is not null)
            {
                return bytes;
            }

            string loosePath = Path.Combine(_data, pack, member);
            var loose = ReadLoose(loosePath);

            return loose ?? _packed.Read(pack, member) ?? _retail.Read(pack, member);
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

            return packedPacks
                .Concat(retailPacks)
                .Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private string ClothingPatternDirectory(int slot, bool skirt)
        {
            string computedPath1 = _data;
            global::System.FormattableString computedFormattable13 = $"{(skirt ? "skirt" : "sitagi")}{slot:D2}";
            string computedPath3 = FormattableString.Invariant(computedFormattable13);

            return Path.Combine(computedPath1, "texture", computedPath3);
        }

        private static string ClothingPatternPrefix(bool skirt)
        {
            return skirt ? "スカート_" : "下着_";
        }

        public byte[]? ReadClothingPattern(int slot, int pattern, bool skirt)
        {
            var directory = ClothingPatternDirectory(slot, skirt);
            global::System.FormattableString computedFormattable2 = $"{ClothingPatternPrefix(skirt)}{pattern:D3}.bmp";
            var name = FormattableString.Invariant(computedFormattable2);
            var path = Path.Combine(directory, name);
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
            var prefix = ClothingPatternPrefix(skirt);
            foreach (var path in Directory.EnumerateFiles(directory))
            {
                var stem = Path.GetFileNameWithoutExtension(path);
                if (Path.GetExtension(path).Equals(".bmp", StringComparison.OrdinalIgnoreCase) &&
                    stem.Length == prefix.Length + PatternIdDigits && stem.StartsWith(prefix, StringComparison.Ordinal))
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
                string computedMessage5 = $"Asset exceeds the supported size: {Path.GetFileName(path)}.";
                throw new InvalidDataException(computedMessage5);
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
            var directory = Path.Combine(_data, "sound", personality);
            if (!Directory.Exists(directory))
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

            byte[]? computedBytes3 = ReadLoose(song);
            string computedName4 = Path.GetFileName(song);

            return Decode(computedBytes3, computedName4);
        }

        public void Dispose()
        {
            _packed.Dispose();
        }
    }
}
