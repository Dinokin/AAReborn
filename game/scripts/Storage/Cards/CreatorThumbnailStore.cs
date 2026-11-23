using System.Text;
using System.Text.Json;
using Godot;
using AAReborn.AssetLoading;

namespace AAReborn.Storage.Cards;

internal sealed record CreatorThumbnailFile(byte[] Png, CreatorAssetDependency[] Dependencies);

internal sealed class CreatorThumbnailStore(string recipe)
{
    internal CreatorThumbnailFile? Read(string key, Func<CreatorAssetDependency[], bool> validate)
    {
        try
        {
            string path = Path.Combine(CacheDirectory(), key);
            string imagePath = path + ".png";
            string manifestPath = path + ".json";
            if (!File.Exists(imagePath) || !File.Exists(manifestPath))
                return null;

            var dependencies = JsonSerializer.Deserialize<CreatorAssetDependency[]>(File.ReadAllText(manifestPath));
            if (dependencies is null || !validate(dependencies))
                return null;

            return new(File.ReadAllBytes(imagePath), dependencies);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    internal void Write(string key, Func<byte[]> encodePng, CreatorAssetDependency[] dependencies)
    {
        string directory = CacheDirectory();
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, key);
        string manifestPath = path + ".json";
        // Publish the manifest last, so interrupted writes cannot bless an outdated image.
        File.Delete(manifestPath);
        WriteAtomic(path + ".png", encodePng());
        WriteAtomic(manifestPath, JsonSerializer.SerializeToUtf8Bytes(dependencies));
    }

    private string CacheDirectory()
    {
        string installationPath = Assets.Instance.InstallationPath ?? Assets.DataDirectory;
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
