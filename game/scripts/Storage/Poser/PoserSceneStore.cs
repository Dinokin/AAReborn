using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Reborn;
using AAReborn.Poser;
using AAReborn.Storage.Installation;
using Godot;
using FileAccess = System.IO.FileAccess;

namespace AAReborn.Storage.Poser;

internal sealed record LoadedPoserScene(PoserScene Scene, ExtractedSceneAssets? Assets = null);

internal sealed class PoserSceneInput : IDisposable
{
    private readonly Stream _stream;

    internal PoserSceneInput(string path)
    {
        using var source = new PoserAssetSource(path.StartsWith("user://", StringComparison.Ordinal) ? ProjectSettings.GlobalizePath(path) : path);
        ImportedName = source.Virtual ? source.Name : null;
        _stream = source.Virtual ? AndroidPoserSceneFile.OpenRead(source) : source.OpenRead();

        try
        {
            bool embedded = !source.Name.EndsWith(".scene", StringComparison.OrdinalIgnoreCase);

            if (!embedded || !PoserSceneStore.ReadStageHeader(_stream))
                Assignment = AauPhotoPose.ReadScene(_stream, embedded);
        }
        catch
        {
            _stream.Dispose();

            throw;
        }
    }

    internal string? ImportedName { get; }
    internal AauPhotoPose.Source? Assignment { get; }

    public void Dispose()
    {
        _stream.Dispose();
    }

    internal string? SaveDestination(string path)
    {
        if (ImportedName is null || Assets.Files is not AndroidInstallationFiles android)
            return path;

        string? destination = PoserItem.IsDocumentSource(path) ? android.RelativeDocumentPath(path) : path;

        return destination?.EndsWith(PoserSceneStore.Extension, StringComparison.OrdinalIgnoreCase) == true ? destination : null;
    }

    internal LoadedPoserScene ReadStage() => PoserSceneStore.ReadStageBody(_stream);
}

internal sealed class ExtractedSceneAssets(DirectoryInfo directory) : IDisposable
{
    public void Dispose()
    {
        directory.Delete(true);
    }
}

internal static class PoserSceneStore
{
    internal const string Extension = ".png";
    private const int MaximumFiles = 1_000_000;
    private const int MaximumPathBytes = 4096;
    private const int CopyBufferSize = 81920;
    private static readonly UTF8Encoding Encoding = new(false, true);
    private static readonly string CacheRoot = Path.GetFullPath(Path.Combine(OS.GetCacheDir(), "AAReborn", "poser-scenes"));
    private static ReadOnlySpan<byte> PngHeader => [137, 80, 78, 71, 13, 10, 26, 10];
    private static ReadOnlySpan<byte> SceneTag => "AARSTAGE"u8;

    internal static void Save(string path, PoserScene scene)
    {
        string destination = ScenePath(path);
        string directory = Path.GetDirectoryName(destination)!;
        string temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        try
        {
            using (stream)
            {
                WritePackage(stream, scene);
            }

            File.Move(temporary, destination, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static void WritePackage(FileStream stream, PoserScene scene)
    {
        using var writer = new BinaryWriter(stream, Encoding, true);

        if (!scene.Preview.AsSpan().StartsWith(PngHeader))
            throw new InvalidDataException("The scene preview is missing.");

        writer.Write(scene.Preview);
        writer.Write(SceneTag);
        long countOffset = stream.Position;
        writer.Write(0);
        var assets = new PoserSceneAssets(writer);
        PoserScene packed = assets.Pack(scene);

        if (assets.Paths.Count > MaximumFiles)
            throw new InvalidDataException("Too many embedded scene assets.");

        long metadataOffset = stream.Position;
        stream.Position = countOffset;
        writer.Write(assets.Paths.Count);
        stream.Position = metadataOffset;
        PoserSceneFormat.Write(stream, packed, assets.Paths);
        stream.Flush(true);
    }

    internal static bool ReadStageHeader(Stream stream)
    {
        try
        {
            Span<byte> header = stackalloc byte[8];
            stream.ReadExactly(header);

            if (!header.SequenceEqual(PngHeader))
                throw new InvalidDataException("Choose a Poser scene PNG.");

            var first = true;
            long fileLength = stream.Length;

            while (true)
            {
                stream.ReadExactly(header);
                uint length = BinaryPrimitives.ReadUInt32BigEndian(header);

                if (length > fileLength - stream.Position - sizeof(uint) || (first && (length != 13 || !header[4..].SequenceEqual("IHDR"u8))))
                    throw new InvalidDataException("Invalid PNG preview.");

                first = false;
                stream.Seek((long)length + sizeof(uint), SeekOrigin.Current);

                if (length == 0 && header[4..].SequenceEqual("IEND"u8))
                    break;
            }

            if (fileLength - stream.Position < header.Length)
                throw new InvalidDataException("This image has no editable Poser scene.");

            stream.ReadExactly(header);

            if (header.SequenceEqual(SceneTag))
                return true;

            stream.Position -= header.Length;

            return false;
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("The stage preview is incomplete.", error);
        }
    }

    internal static LoadedPoserScene ReadStageBody(Stream stream)
    {
        try
        {
            using var reader = new BinaryReader(stream, Encoding, true);

            return ReadEmbedded(reader);
        }
        catch (Exception error) when (error is EndOfStreamException or FormatException or ArgumentException)
        {
            throw new InvalidDataException("The Poser scene contains incomplete or invalid data.", error);
        }
    }

    private static LoadedPoserScene ReadEmbedded(BinaryReader reader)
    {
        int count = reader.ReadInt32();

        if (count is < 0 or > MaximumFiles)
            throw new InvalidDataException("Invalid embedded file count.");

        Stream input = reader.BaseStream;
        long fileLength = input.Length;
        var paths = new HashSet<string>(StringComparer.Ordinal);
        DirectoryInfo? directory = count == 0 ? null : Directory.CreateDirectory(Path.Combine(CacheRoot, Guid.NewGuid().ToString("N")));
        byte[] buffer = count == 0 ? [] : ArrayPool<byte>.Shared.Rent(CopyBufferSize);

        try
        {
            for (var index = 0; index < count; index++)
            {
                int nameBytes = reader.Read7BitEncodedInt();

                if (nameBytes is <= 0 or > MaximumPathBytes)
                    throw new InvalidDataException("Invalid embedded asset filename length.");

                input.ReadExactly(buffer, 0, nameBytes);
                string relative = Encoding.GetString(buffer, 0, nameBytes);
                ValidateEmbeddedPath(relative);
                long remaining = reader.ReadInt64();

                if (remaining < 0 || remaining > fileLength - input.Position || !paths.Add(relative))
                    throw new InvalidDataException($"Invalid embedded asset '{relative}'.");

                string file = Path.Combine(directory!.FullName, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);

                while (remaining > 0)
                {
                    var chunk = (int)Math.Min(remaining, buffer.Length);
                    input.ReadExactly(buffer, 0, chunk);
                    output.Write(buffer, 0, chunk);
                    remaining -= chunk;
                }
            }

            return new LoadedPoserScene(PoserSceneFormat.Read(input, new PoserSceneFormat.Directories(directory?.FullName ?? CacheRoot, Assets.DataDirectory, paths)), directory is null ? null : new ExtractedSceneAssets(directory));
        }
        catch
        {
            directory?.Delete(true);

            throw;
        }
        finally
        {
            if (count != 0)
                ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    internal static void ValidateEmbeddedPath(string relative)
    {
        if (Encoding.GetByteCount(relative) > MaximumPathBytes || !relative.StartsWith("assets/", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid embedded asset path.");

        string[] parts = relative.Split('/');

        if (parts.Length < 3 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            throw new InvalidDataException("Invalid embedded asset directory.");

        foreach (string part in parts)
        {
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') || part.AsSpan().ContainsAny("<>:\"\\|?*") || part.Any(char.IsControl))
                throw new InvalidDataException($"Invalid embedded asset name '{part}'.");
        }
    }

    internal static void CheckEmbeddedSibling(string source, string relative)
    {
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        if (!source.StartsWith(CacheRoot + Path.DirectorySeparatorChar, comparison))
            return;

        // The cache layout is <session>/assets/<group>. Each model can only resolve files in its own group.
        int end = CacheRoot.Length;

        for (var component = 0; component < 3; component++)
        {
            end = source.IndexOf(Path.DirectorySeparatorChar, end + 1);

            if (end < 0)
                throw new InvalidDataException("Invalid cached Poser asset.");
        }

        string resolved = Path.GetFullPath(relative, Path.GetDirectoryName(source)!);

        if (!resolved.AsSpan().StartsWith(source.AsSpan(0, end + 1), comparison))
            throw new InvalidDataException($"Scene dependency '{relative}' is outside the embedded model.");
    }

    private static string ScenePath(string path) => path.StartsWith("user://", StringComparison.Ordinal) ? ProjectSettings.GlobalizePath(path) : Path.GetFullPath(path);
}