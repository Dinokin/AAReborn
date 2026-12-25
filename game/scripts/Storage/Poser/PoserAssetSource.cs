using System.Buffers;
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
            Name = DocumentName(source);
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
        if (!_document)
            return _installationPath is null ? File.OpenRead(Reference) : _installation!.OpenRead(_installationPath);

        using GodotObject resolver = ContentResolver();
        using GodotObject uri = ParseDocument(Reference);

        return AndroidDocuments.OpenRead(resolver, uri, Name);
    }

    internal byte[] Read()
    {
        if (_document)
        {
            using Stream input = OpenRead();

            if (input.CanSeek)
            {
                if (input.Length > Array.MaxLength)
                    throw new InvalidDataException($"'{Name}' is too large to read.");

                var bytes = new byte[(int)input.Length];
                input.ReadExactly(bytes);

                return bytes;
            }

            return ReadUnseekable(input);
        }

        return _installationPath is null ? File.ReadAllBytes(Reference) : _installation!.ReadAllBytes(_installationPath);
    }

    private static byte[] ReadUnseekable(Stream input)
    {
        const int blockSize = 64 * 1024;
        var blocks = new List<byte[]>();
        var length = 0;

        try
        {
            while (true)
            {
                byte[] block = ArrayPool<byte>.Shared.Rent(blockSize);
                blocks.Add(block);
                int read = input.ReadAtLeast(block.AsSpan(0, blockSize), blockSize, false);

                if (read > Array.MaxLength - length)
                    throw new InvalidDataException("The document is too large to read.");

                length += read;

                if (read < blockSize)
                    break;
            }

            byte[] result = GC.AllocateUninitializedArray<byte>(length);
            var offset = 0;

            foreach (byte[] block in blocks)
            {
                int count = Math.Min(length - offset, blockSize);
                block.AsSpan(0, count).CopyTo(result.AsSpan(offset));
                offset += count;
            }

            return result;
        }
        finally
        {
            foreach (byte[] block in blocks)
                ArrayPool<byte>.Shared.Return(block);
        }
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

    private static string DocumentName(string source)
    {
        using GodotObject resolver = ContentResolver();
        using GodotObject uri = ParseDocument(source);

        using GodotObject? cursor = resolver.Call("query", uri, new[]
        {
            "_display_name"
        }, "", Array.Empty<string>(), "").AsGodotObject();

        if (cursor is not null)
            try
            {
                if (cursor.Call("moveToFirst").AsBool() && cursor.Call("getString", 0).AsString() is { Length: > 0 } name)
                    return name;
            }
            finally
            {
                cursor.Call("close");
            }

        return Path.GetFileName(Uri.UnescapeDataString(source));
    }

    private static GodotObject ContentResolver()
    {
        using GodotObject activity = Engine.GetSingleton("AndroidRuntime").Call("getActivity").AsGodotObject();

        return activity.Call("getContentResolver").AsGodotObject();
    }

    private static GodotObject ParseDocument(string source)
    {
        using JavaClass uriClass = JavaClassWrapper.Wrap("android.net.Uri");

        return uriClass.Call("parse", source).AsGodotObject();
    }

    internal static void RememberPick(string source)
    {
        if (!PoserItem.IsDocumentSource(source))
            return;

        const int grantReadUriPermission = 1;
        using GodotObject resolver = ContentResolver();
        using GodotObject uri = ParseDocument(source);
        resolver.Call("takePersistableUriPermission", uri, grantReadUriPermission);
        using JavaObject? failure = JavaClassWrapper.GetException();

        if (failure is not null)
            throw new UnauthorizedAccessException("Android could not retain read access to this linked model.");
    }
}