using System.Buffers;
using System.Text.Json;
using AAReborn.AssetLoading;
using AAReborn.Storage.Installation;
using Godot;
using FileAccess = Godot.FileAccess;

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
        _document = IsDocumentSource(source);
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

    internal static bool IsDocumentSource(string source) => source.StartsWith("content://", StringComparison.Ordinal);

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

    internal Error LoadImage(Image image)
    {
        if (!Virtual)
            return image.Load(Reference);

        string extension = Path.GetExtension(Name).ToLowerInvariant();

        if (extension == ".hdr")
            return LoadRadiance(image);

        byte[] bytes = Read();

        return extension switch
        {
            ".png" => image.LoadPngFromBuffer(bytes),
            ".jpg" or ".jpeg" => image.LoadJpgFromBuffer(bytes),
            ".webp" => image.LoadWebpFromBuffer(bytes),
            ".exr" => image.LoadExrFromBuffer(bytes),
            _ => Error.FileUnrecognized
        };
    }

    private Error LoadRadiance(Image image)
    {
        // Godot's Radiance decoder only accepts a file path.
        using var temporary = FileAccess.CreateTemp(FileAccess.ModeFlags.Write, "sky", "hdr");

        if (temporary is null)
            return FileAccess.GetOpenError();

        string path = temporary.GetPathAbsolute();
        temporary.Close();

        using Stream input = OpenRead();

        if (input.CanSeek && input.Length > Array.MaxLength)
            throw new InvalidDataException($"'{Name}' is too large to read.");

        const int blockSize = 64 * 1024;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(blockSize);

        try
        {
            using var output = new FileStream(path, FileMode.Truncate, System.IO.FileAccess.Write);
            int remaining = Array.MaxLength;
            int read;

            while ((read = input.Read(buffer)) != 0)
            {
                if (read > remaining)
                    throw new InvalidDataException($"'{Name}' is too large to read.");

                output.Write(buffer, 0, read);
                remaining -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return image.Load(path);
    }

    internal bool HasSibling(string relative)
    {
        if (Virtual)
            return SiblingPath(relative) is { } path && _installation!.FileExists(path);

        ExtractedSceneAssets.CheckEmbeddedSibling(Reference, relative);

        return File.Exists(Path.Combine(Path.GetDirectoryName(Reference)!, relative));
    }

    internal Stream OpenSibling(string relative)
    {
        if (Virtual)
            return _installation!.OpenRead(SiblingPath(relative) ?? throw new FileNotFoundException(relative));

        ExtractedSceneAssets.CheckEmbeddedSibling(Reference, relative);

        return File.OpenRead(Path.Combine(Path.GetDirectoryName(Reference)!, relative));
    }

    internal string ResolveGlbDependency(string relative)
    {
        if (!Virtual)
        {
            ExtractedSceneAssets.CheckEmbeddedSibling(Reference, relative);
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
        if (IsDocumentSource(source))
            AndroidPickedDocument.PersistReadAccess(source);
    }
}