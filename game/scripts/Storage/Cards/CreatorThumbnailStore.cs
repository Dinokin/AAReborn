using System.Security.Cryptography;
using System.Text;
using AAReborn.AssetLoading;
using Godot;

namespace AAReborn.Storage.Cards;

internal sealed class CreatorThumbnailStore(string recipe)
{
    private static readonly Lock Publication = new();
    private readonly string _directory = Path.Combine(OS.GetCacheDir(), "AAReborn", "creator", recipe, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Assets.Files.Identity))));

    internal string FilePath(string key) => Path.Combine(_directory, key + ".png");

    internal static Image? Read(string path)
    {
        if (!File.Exists(path))
            return null;

        byte[] png;

        try
        {
            png = File.ReadAllBytes(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var image = new Image();

        if (image.LoadPngFromBuffer(png) == Error.Ok && !image.IsEmpty())
            return image;

        image.Dispose();

        return null;
    }

    internal static void Write(string path, Image image)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] png = image.SavePngToBuffer();

        lock (Publication)
        {
            WriteAtomic(path, png);
        }
    }

    private static void WriteAtomic(string path, byte[] fileBytes)
    {
        string temporary = path + ".tmp";

        try
        {
            File.WriteAllBytes(temporary, fileBytes);
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}