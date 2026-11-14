using System.Globalization;
using Godot;
using File = System.IO.File;
using Mutex = System.Threading.Mutex;

public partial class Assets : Node
{
    private const string UiPack = "jg2p06_00_00";
    private const string AudioPack = "jg2p07_00_00";
    private const int MaximumLooseBytes = 128 * 1024 * 1024;

    public static Assets Instance
    {
        get;
        private set;
    } = null!;
    internal static string DataDirectory
    {
        get
        {
            return Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!, "data");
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
        Open(Path.GetDirectoryName(OS.GetExecutablePath())!);
    }

    public override void _ExitTree()
    {
        _installation?.Dispose();
        _installation = null;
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
        return GetAsset(
            _textures,
            $"{pack}/{name}",
            installation => DecodeTexture(installation.Read(pack, name), name));
    }

    internal Texture2D? PersonalityBadge(int personality)
    {
        var name = FormattableString.Invariant($"sp_09_03_{personality:D2}.tga");

        return GetAsset(
            _textures,
            $"personality/{name}",
            installation =>
            DecodeTexture(installation.Read(UiPack, name) ?? installation.ReadRegisteredMember("jg2p05_", name), name));
    }

    internal Texture2D? CreatorCardArt(string name)
    {
        return GetAsset(
            _textures,
            $"creator-card/{name}",
            installation =>
            DecodeTexture(installation.Read("jg2e06_00_00", name) ??
                installation.ReadRegisteredMember("jg2p05_", name), name));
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
            return File.Exists(path) && new FileInfo(path).Length <= 1024 * 1024 ? File.ReadAllBytes(path) : null;
        }
        catch (Exception error) when (IsAssetError(error)) { return null; }
    }

    internal byte[]? ReadMember(string pack, string name)
    {
        return TrackCreatorRead(
            "member",
            pack,
            name,
            _installation?.Read(pack, name));
    }

    internal byte[]? ReadRegisteredMember(string packPrefix, string name)
    {
        return TrackCreatorRead(
            "registered",
            packPrefix,
            name,
            _installation?.ReadRegisteredMember(packPrefix, name));
    }

    internal IEnumerable<string> MemberPacks(string packPrefix, string name)
    {
        return TrackCreatorPacks(packPrefix, name, _installation?.MemberPacks(packPrefix, name) ?? []);
    }

    internal byte[]? ReadClothingPattern(int slot, int pattern, bool skirt)
    {
        return TrackCreatorRead(
            "pattern",
            slot.ToString(),
            $"{pattern}{(skirt ? 's' : 'u')}",
            _installation?.ReadClothingPattern(slot, pattern, skirt));
    }

    internal IReadOnlyList<int> ClothingPatternIds(int slot, bool skirt)
    {
        try
        {
            return _installation?.ClothingPatternIds(slot, skirt) ?? [];
        }
        catch (Exception error) when (IsAssetError(error))
        {
            GD.PushWarning($"Could not list AA2 clothing patterns. {error.Message}");

            return [];
        }
    }

    public AudioStream? Sound(string name)
    {
        return GetAsset(
            _sounds,
            name,
            installation => installation.Decode(installation.Read(AudioPack, name, "!soundfx"), name));
    }

    public AudioStream? Music(string name)
    {
        return GetAsset(
            _sounds,
            name,
            installation => installation.Decode(installation.Read(AudioPack, name, "!bgm"), name)
            ?? installation.Decode(installation.Read(AudioPack, Path.ChangeExtension(name, ".wav"), "!bgm"),
                Path.ChangeExtension(name, ".wav")));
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
            GD.PushWarning($"Could not load the karaoke song. {error.Message}");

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
            var data = installation.Read(pack + preferred, name);
            if (data is null && preferred != "00")
            {
                data = installation.Read(pack + "00", name);
            }

            return installation.Decode(data, name);
        });
    }

    private void Open(string root)
    {
        Installation? candidate = null;
        try
        {
            var data = Path.Combine(root, "data");
            if (!Directory.Exists(data) || !Directory.EnumerateFiles(data)
                    .Any(
                        file => Path.GetExtension(file).ToLowerInvariant() is ".pp" or ".ppx"))
            {
                LastError = $"Copy the original AA2 data folder beside the executable.\nExpected: {data}";

                return;
            }

            candidate = new Installation(root);
            var background = DecodeTexture(candidate.Read(UiPack, "sp_14_00_00.bmp"), "sp_14_00_00.bmp");
            var cue = candidate.Decode(candidate.Read(AudioPack, "dse_00_00.wav", "!soundfx"), "dse_00_00.wav");
            if (background is null || cue is null)
            {
                LastError = $"The AA2 data folder is missing the original title artwork or menu sounds.\n{data}";

                return;
            }

            _installation = candidate;
            candidate = null;
            _textures.Add($"{UiPack}/{background.ResourceName}", background);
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
            GD.PushWarning($"Could not load AA2 asset {name}. {error.Message}");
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
        var error = extension switch
        {
            ".bmp" => image.LoadBmpFromBuffer(bytes),
            ".tga" => image.LoadTgaFromBuffer(bytes),
            ".png" => image.LoadPngFromBuffer(bytes),
            _ => Error.FileUnrecognized,
        };
        if (error != Error.Ok)
        {
            throw new InvalidDataException($"Could not decode {name} ({error}).");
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

            var bytes = ReadLoose(Path.Combine(
                _data,
                "override",
                pack,
                member));
            if (bytes is null && set is not null)
            {
                bytes = ReadLoose(Path.Combine(
                    _data,
                    "sets",
                    set,
                    pack,
                    member));
            }

            return bytes ?? ReadLoose(Path.Combine(_data, pack, member))
                ?? _packed.Read(pack, member) ?? _retail.Read(pack, member);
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
            return _packed.FindPacks(packPrefix, name)
                .Concat(_retail.Packs(packPrefix))
                .Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private string ClothingPatternDirectory(int slot, bool skirt)
        {
            return Path.Combine(_data, "texture", FormattableString.Invariant($"{(skirt ? "skirt" : "sitagi")}{slot:D2}"));
        }

        private static string ClothingPatternPrefix(bool skirt)
        {
            return skirt ? "スカート_" : "下着_";
        }

        public byte[]? ReadClothingPattern(int slot, int pattern, bool skirt)
        {
            var directory = ClothingPatternDirectory(slot, skirt);
            var name = FormattableString.Invariant($"{ClothingPatternPrefix(skirt)}{pattern:D3}.bmp");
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
                    stem.Length == prefix.Length + 3 && stem.StartsWith(prefix, StringComparison.Ordinal) &&
                    int.TryParse(
                        stem.AsSpan(prefix.Length),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var id) &&
                    id is > 0 and <= 999)
                {
                    ids.Add(id);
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
                throw new InvalidDataException($"Asset exceeds the supported size: {Path.GetFileName(path)}.");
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

            return Decode(ReadLoose(song), Path.GetFileName(song));
        }

        public void Dispose()
        {
            _packed.Dispose();
        }
    }
}
