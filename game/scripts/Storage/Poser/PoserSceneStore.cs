using AAReborn.AssetLoading;
using AAReborn.Formats.Reborn;
using AAReborn.Poser;
using AAReborn.Storage.Cards;
using System.Buffers;
using System.Text;

namespace AAReborn.Storage.Poser;

internal sealed record LoadedPoserScene(PoserScene Scene, DirectoryInfo? AssetDirectory = null);

internal static class PoserSceneStore
{
    internal const string Extension = ".aarposer";
    private const int EmbeddedScene = -1;
    private const int MaximumFiles = 1_000_000;
    private const int MaximumPathBytes = 4096;
    private const int CopyBufferSize = 81920;
    private static readonly UTF8Encoding Encoding = new(false, true);
    private static readonly string CacheRoot = Path.GetFullPath(Path.Combine(Godot.OS.GetCacheDir(), "AAReborn", "poser-scenes"));

    internal static void Save(string path, PoserScene scene)
    {
        string destination = ScenePath(path);
        string directory = Path.GetDirectoryName(destination)!;
        string temporary = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
                WritePackage(stream, scene);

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
        writer.Write(PoserSceneFormat.Signature);
        writer.Write(EmbeddedScene);
        long countOffset = stream.Position;
        writer.Write(0);
        var assets = new PoserSceneAssets(writer);
        var packed = assets.Pack(scene);
        if (assets.Paths.Count > MaximumFiles)
            throw new InvalidDataException("Too many embedded scene assets.");
        long metadataOffset = stream.Position;
        stream.Position = countOffset;
        writer.Write(assets.Paths.Count);
        stream.Position = metadataOffset;
        using var metadata = new MemoryStream();
        PoserSceneFormat.Write(metadata, packed, assets.Paths);
        metadata.WriteTo(stream);
        stream.Flush(true);
    }

    internal static LoadedPoserScene Load(string path)
    {
        string scene = ScenePath(path);
        using var stream = File.OpenRead(scene);
        return ReadPackage(stream, Path.GetDirectoryName(scene)!);
    }

    internal static LoadedPoserScene ReadPackage(Stream stream, string directory)
    {
        try
        {
            using var reader = new BinaryReader(stream, Encoding, true);
            Span<byte> signature = stackalloc byte[PoserSceneFormat.Signature.Length];
            stream.ReadExactly(signature);
            if (!signature.SequenceEqual(PoserSceneFormat.Signature))
                throw new InvalidDataException("Unrecognized Poser scene file.");
            if (reader.ReadInt32() == EmbeddedScene)
                return ReadEmbedded(reader);
            stream.Position = 0;
            return new(PoserSceneFormat.Read(stream, new(directory, Assets.DataDirectory)));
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

        var directory = count == 0 ? null : Directory.CreateDirectory(Path.Combine(CacheRoot, Guid.NewGuid().ToString("N")));
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var input = reader.BaseStream;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
        try
        {
            for (int index = 0; index < count; index++)
            {
                int nameBytes = reader.Read7BitEncodedInt();
                if (nameBytes is <= 0 or > MaximumPathBytes)
                    throw new InvalidDataException("Invalid embedded asset filename length.");
                input.ReadExactly(buffer, 0, nameBytes);
                string relative = Encoding.GetString(buffer, 0, nameBytes);
                ValidateEmbeddedPath(relative);
                long remaining = reader.ReadInt64();
                if (remaining < 0 || remaining > input.Length - input.Position || !paths.Add(relative))
                    throw new InvalidDataException($"Invalid embedded asset '{relative}'.");
                string file = Path.Combine(directory!.FullName, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                while (remaining > 0)
                {
                    int chunk = (int)Math.Min(remaining, buffer.Length);
                    input.ReadExactly(buffer, 0, chunk);
                    output.Write(buffer, 0, chunk);
                    remaining -= chunk;
                }
            }
            long length = input.Length - input.Position;
            if (length > PoserSceneFormat.MaximumSceneBytes)
                throw new InvalidDataException("Poser scene metadata is too large.");
            using var metadata = new MemoryStream(reader.ReadBytes((int)length), writable: false);
            return new(PoserSceneFormat.Read(metadata, new(directory?.FullName ?? CacheRoot, Assets.DataDirectory, paths)), directory);
        }
        catch
        {
            directory?.Delete(recursive: true);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    internal static void ValidateEmbeddedPath(string relative)
    {
        if (Encoding.GetByteCount(relative) > MaximumPathBytes || !relative.StartsWith("assets/", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid embedded asset path.");
        var parts = relative.Split('/');
        if (parts.Length < 3 || !int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _))
            throw new InvalidDataException("Invalid embedded asset directory.");

        foreach (var part in parts)
        {
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') || part.AsSpan().ContainsAny("<>:\"\\|?*") || part.Any(char.IsControl) || CreatorCardFile.IsReservedFolderName(part))
                throw new InvalidDataException($"Invalid embedded asset name '{part}'.");
        }
    }

    internal static void CheckEmbeddedSibling(string source, string relative)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!source.StartsWith(CacheRoot + Path.DirectorySeparatorChar, comparison))
            return;
        // The cache layout is <session>/assets/<group>. Each model can only resolve files in its own group.
        int end = CacheRoot.Length;
        for (int component = 0; component < 3; component++)
        {
            end = source.IndexOf(Path.DirectorySeparatorChar, end + 1);
            if (end < 0)
                throw new InvalidDataException("Invalid cached Poser asset.");
        }
        string resolved = Path.GetFullPath(relative, Path.GetDirectoryName(source)!);
        if (!resolved.AsSpan().StartsWith(source.AsSpan(0, end + 1), comparison))
            throw new InvalidDataException($"Scene dependency '{relative}' is outside the embedded model.");
    }

    private static string ScenePath(string path)
    {
        return path.StartsWith("user://", StringComparison.Ordinal) ? Godot.ProjectSettings.GlobalizePath(path) : Path.GetFullPath(path);
    }
}
