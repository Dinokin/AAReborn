using System.Buffers;
using AAReborn.AssetLoading;
using AAReborn.Formats.Reborn;
using AAReborn.Poser;
using Godot;
using FileAccess = System.IO.FileAccess;

namespace AAReborn.Storage.Poser;

internal sealed record LoadedPoserScene(PoserScene Scene, ExtractedSceneAssets? Assets = null);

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
    private const int CopyBufferSize = 81920;
    private static readonly string CacheRoot = Path.GetFullPath(Path.Combine(OS.GetCacheDir(), "AAReborn", "poser-scenes"));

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
        using var writer = new BinaryWriter(stream, PoserSceneFormat.Encoding, true);
        long countOffset = PoserSceneFormat.WritePackageHeader(writer, scene.Preview);
        var assets = new PoserSceneAssets(writer);
        PoserScene packed = assets.Pack(scene);
        PoserSceneFormat.WritePackageMetadata(writer, countOffset, packed, assets.Paths);
        stream.Flush(true);
    }

    internal static LoadedPoserScene ReadStageBody(Stream stream)
    {
        try
        {
            using var reader = new BinaryReader(stream, PoserSceneFormat.Encoding, true);

            return ReadEmbedded(reader);
        }
        catch (Exception error) when (error is EndOfStreamException or FormatException or ArgumentException)
        {
            throw new InvalidDataException("The Poser scene contains incomplete or invalid data.", error);
        }
    }

    private static LoadedPoserScene ReadEmbedded(BinaryReader reader)
    {
        int count = PoserSceneFormat.ReadEmbeddedCount(reader);
        Stream input = reader.BaseStream;
        long fileLength = input.Length;
        var paths = new HashSet<string>(StringComparer.Ordinal);
        DirectoryInfo? directory = count == 0 ? null : Directory.CreateDirectory(Path.Combine(CacheRoot, Guid.NewGuid().ToString("N")));
        byte[] buffer = count == 0 ? [] : ArrayPool<byte>.Shared.Rent(CopyBufferSize);

        try
        {
            for (var index = 0; index < count; index++)
            {
                PoserSceneFormat.EmbeddedAssetHeader asset = PoserSceneFormat.ReadEmbeddedHeader(reader, fileLength, buffer, paths);
                long remaining = asset.Length;
                string file = Path.Combine(directory!.FullName, asset.Path);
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