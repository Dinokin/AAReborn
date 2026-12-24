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

        var image = new Image();

        if (image.Load(path) == Error.Ok && !image.IsEmpty())
            return image;

        image.Dispose();

        return null;
    }

    internal static void Write(string path, Image image)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";

        try
        {
            Error result = image.SavePng(temporary);

            if (result != Error.Ok)
                throw new IOException($"Unable to write thumbnail {path} ({result}).");

            lock (Publication)
            {
                File.Move(temporary, path, true);
            }
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}