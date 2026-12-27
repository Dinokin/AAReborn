using System.Collections.Concurrent;
using AAReborn.AssetLoading.Cache;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Archives;
using AAReborn.Settings;
using AAReborn.Storage.Installation;
using AAReborn.Storage.Logging;
using AAReborn.Storage.Settings;
using AAReborn.Ui;
using Godot;

namespace AAReborn.AssetLoading;

public partial class Assets : Node
{
    private static readonly IInstallationFiles DefaultFiles = new DesktopInstallationFiles("data");
    private static IInstallationFiles? _configuredFiles;
    private static volatile EngineLog? _activeLog;

    private static Assets _instance = null!;
    private static string _installationConfigurationError = "";

    private readonly Lock _installationGate = new();
    private readonly List<Task> _retiringMounts = [];
    private GodotLog _godotLog = null!;
    private Installation? _installation;
    private MountRequest? _opening;
    private SavedSettings? _pendingSettings;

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
    internal int ClassCacheGeneration { get; private set; }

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
            GameSettings.ConfigureAssetCache(source.Cache, settings);

        var reader = new Installation(source, new UiAppearance(source.Files, settings.Ui), null, cancellation);

        try
        {
            cancellation.ThrowIfCancellationRequested();
            byte[]? art = reader.Read(UiTexturePack, "sp_02_01_00.tga");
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
            cue = DecodeAudio(prepared.MenuCue, "dse_00_00.wav");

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
                GameSettings.ConfigureAssetCache(_installation.Cache, settings);
            }
            else
            {
                ScheduleCacheChecks();
            }

            _textures.Add($"{UiTexturePack}/{confirmation.ResourceName}", confirmation);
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

    private readonly record struct InstallationSource(IInstallationFiles Files, EngineLog Log, AssetByteCache Cache);

    private sealed record PreparedMount(Installation Reader, byte[]? ConfirmationArt, byte[]? MenuCue, SavedSettings Settings);
    private sealed record MountRequest(CancellationTokenSource Stop, Task<PreparedMount> Preparation, AssetByteCache Cache);

    private sealed partial class Installation : IDisposable
    {
        private readonly ArchiveFileCache _archiveFiles;
        private readonly bool _ownsArchiveFiles;
        private readonly PpxAssetIndex _packed;
        private readonly PpAssetIndex _retail;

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

        private byte[]? ReadSubtitleFile(string path) => ReadLoose(path, Array.MaxLength);
    }
}