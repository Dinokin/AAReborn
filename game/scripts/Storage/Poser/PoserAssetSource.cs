using System.Text.Json;
using AAReborn.AssetLoading;
using AAReborn.Poser;
using AAReborn.Storage.Installation;
using Godot;

namespace AAReborn.Storage.Poser;

internal sealed class PoserAssetSource : IDisposable
{
    private readonly bool _document;
    private readonly AndroidInstallationFiles? _installation;
    private string? _installationPath;
    private bool _resolved;
    private DirectoryInfo? _staging;

    internal PoserAssetSource(string source)
    {
        _document = PoserItem.IsDocumentSource(source);
        _installation = OperatingSystem.IsAndroid() ? Assets.Files as AndroidInstallationFiles : null;

        if (_document)
        {
            if (!OperatingSystem.IsAndroid())
                throw new IOException("Relink this Android document to a file on this device.");

            Reference = source;
            Name = AndroidPickedDocument.DisplayName(source);
        }
        else
        {
            if (_installation is not null && !Path.IsPathRooted(source))
                _installationPath = source;

            Reference = _installationPath ?? Path.GetFullPath(source);
            Name = Path.GetFileName(source);
        }
    }

    internal string Reference { get; }
    internal string Name { get; }
    internal bool Virtual => _document || _installationPath is not null;

    public void Dispose()
    {
        _staging?.Delete(true);
    }

    internal static bool IsFileError(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or JsonException;

    internal Stream OpenRead()
    {
        if (_document)
            return AndroidPickedDocument.OpenRead(Reference, Name);

        return _installationPath is null ? File.OpenRead(Reference) : _installation!.OpenRead(_installationPath);
    }

    internal byte[] Read()
    {
        if (_document)
            return AndroidPickedDocument.ReadAllBytes(Reference, Name);

        return _installationPath is null ? File.ReadAllBytes(Reference) : _installation!.ReadAllBytes(_installationPath);
    }

    internal bool HasSibling(string relative)
    {
        if (Virtual)
            return SiblingPath(relative) is { } path && _installation!.FileExists(path);

        PoserSceneStore.CheckEmbeddedSibling(Reference, relative);

        return File.Exists(Path.Combine(Path.GetDirectoryName(Reference)!, relative));
    }

    internal Stream OpenSibling(string relative)
    {
        if (Virtual)
            return _installation!.OpenRead(SiblingPath(relative) ?? throw new FileNotFoundException(relative));

        PoserSceneStore.CheckEmbeddedSibling(Reference, relative);

        return File.OpenRead(Path.Combine(Path.GetDirectoryName(Reference)!, relative));
    }

    internal string ResolveGlbDependency(string relative)
    {
        if (!Virtual)
        {
            PoserSceneStore.CheckEmbeddedSibling(Reference, relative);
            string dependency = Path.GetFullPath(relative, Path.GetDirectoryName(Reference)!);

            if (!File.Exists(dependency))
                throw new FileNotFoundException($"Missing GLB dependency '{relative}' in '{Reference}'.", dependency);

            return Reference;
        }

        if (SiblingPath(relative) is not { } path || !_installation!.FileExists(path))
            throw new FileNotFoundException($"Cannot access GLB dependency '{relative}' beside '{Name}'.", relative);

        _staging ??= Directory.CreateDirectory(Path.Combine(OS.GetCacheDir(), "AAReborn", "poser", Guid.NewGuid().ToString("N")));
        string local = Path.Combine(_staging.FullName, path);
        string origin = Path.Combine(_staging.FullName, _installationPath!);
        string originDirectory = Path.GetDirectoryName(origin)!;

        if (Path.GetFullPath(relative, originDirectory) != local)
            throw new InvalidDataException($"GLB dependency '{relative}' is outside the accessible directory.");

        if (!File.Exists(local))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(local)!);
            using FileStream input = _installation.OpenRead(path);
            using FileStream output = File.Create(local);
            input.CopyTo(output);
        }

        Directory.CreateDirectory(originDirectory);

        return origin;
    }

    private string? SiblingPath(string relative)
    {
        if (_document && !_resolved)
        {
            _resolved = true;
            _installationPath = _installation?.RelativeDocumentPath(Reference);
        }

        if (_installationPath is null || Path.IsPathRooted(relative))
            return null;

        string directory = Path.GetDirectoryName(_installationPath) ?? "";
        string path = Path.GetFullPath(relative, Path.Combine("/", directory));

        return Path.GetRelativePath("/", path);
    }

    internal static void RememberPick(string source)
    {
        if (PoserItem.IsDocumentSource(source))
            AndroidPickedDocument.PersistReadAccess(source);
    }
}