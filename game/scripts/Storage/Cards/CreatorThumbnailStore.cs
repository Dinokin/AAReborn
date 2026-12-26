using System.Security.Cryptography;
using System.Text;
using AAReborn.AssetLoading;
using Godot;

namespace AAReborn.Storage.Cards;

internal sealed class CreatorThumbnailStore(string recipe)
{
    private readonly string _directory = Path.Combine(DiskCache.ThumbnailDirectory, recipe, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Assets.Files.Identity))));

    internal string FilePath(string key) => Path.Combine(_directory, key + ".png");

    internal static Image? Read(string path)
    {
        if (!File.Exists(path))
            return null;

        var image = new Image();

        if (image.Load(path) == Error.Ok && !image.IsEmpty())
        {
            DiskCache.Touch(path);

            return image;
        }

        image.Dispose();

        return null;
    }

    internal void Write(string path, Image image, int generation)
    {
        Directory.CreateDirectory(_directory);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        var published = false;

        try
        {
            Error result = image.SavePng(temporary);

            if (result != Error.Ok)
                throw new IOException($"Unable to write thumbnail {path} ({result}).");

            published = DiskCache.Publish(temporary, path, generation);
        }
        finally
        {
            if (!published)
                File.Delete(temporary);
        }
    }
}