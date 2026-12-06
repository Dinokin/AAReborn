using System.Text;
using System.Text.Json;
using Godot;
using AAReborn.AssetLoading;

namespace AAReborn.Storage.Cards;

internal sealed record CreatorThumbnailFile<T>(byte[] Png, T Manifest);

internal sealed class CreatorThumbnailStore(string recipe)
{
    private static readonly Lock Publication = new();

    internal static CreatorThumbnailFile<T>? Read<T>(string path) where T : class
    {
        try
        {
            string imagePath = path + ".png";
            string manifestPath = path + ".json";
            if (!File.Exists(imagePath) || !File.Exists(manifestPath))
                return null;

            lock (Publication)
            {
                var manifest = JsonSerializer.Deserialize<T>(File.ReadAllBytes(manifestPath));
                if (manifest is null)
                    return null;

                return new(File.ReadAllBytes(imagePath), manifest);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    internal static void Write(string path, Image image, object manifest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] png = image.SavePngToBuffer();
        byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(manifest);
        lock (Publication)
        {
            string manifestPath = path + ".json";
            File.Delete(manifestPath);
            WriteAtomic(path + ".png", png);
            WriteAtomic(manifestPath, metadata);
        }
    }

    internal string FilePath(string key)
    {
        return Path.Combine(CacheDirectory(), key);
    }

    internal string CacheDirectory()
    {
        string installationPath = Assets.Files.Identity;
        string installationHash = CreatorAssetDependency.Hash(Encoding.UTF8.GetBytes(installationPath));

        return Path.Combine(OS.GetCacheDir(), "AAReborn", "creator", recipe, installationHash);
    }

    private static void WriteAtomic(string path, byte[] fileBytes)
    {
        string temporary = path + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, fileBytes);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
