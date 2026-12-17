using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Storage.Cards;
using Godot;

namespace AAReborn.Characters.Creator.Rendering;

internal sealed record CreatorThumbnailImage(Image Image, CreatorAssetDependency[] Dependencies);

// A stable neutral recipe plus checksums of the actual effective assets used by its renderer.
internal sealed class CreatorThumbnailCache
{
    private const string Recipe = "neutral-catalog-v10";
    private const int MaximumMemoryEntries = 64;
    private readonly Dictionary<string, (Texture2D Texture, CreatorAssetDependency[] Dependencies)> _memory = [];
    private readonly LinkedList<string> _recent = [];
    private readonly CreatorThumbnailStore _storage = new(Recipe);

    private static string Hash(string identityText)
    {
        byte[] identityBytes = Encoding.UTF8.GetBytes(identityText);
        byte[] digest = SHA256.HashData(identityBytes);

        return Convert.ToHexString(digest);
    }

    internal static string Key(string catalogField, CreatorCatalog.Choice choice, int gender, int patternSlot)
    {
        catalogField = CreatorCatalog.ThumbnailField(catalogField);
        string identity = choice.FileName is null ? choice.Id.ToString(CultureInfo.InvariantCulture) : $"file/{choice.FileName}";

        if (choice.EmbeddedTexture is { } embedded)
            identity += $"/{CreatorAssetDependency.Hash(embedded.Bytes)}";

        if (choice.TanMasks is { } masks)
            foreach (CreatorCatalog.TanMask mask in masks)
                identity += mask.Embedded is null ? "/" + mask.Path : "/" + mask.Path + "/" + CreatorAssetDependency.Hash(mask.Embedded.Bytes);

        string variant = catalogField switch
        {
            "hair0" or "hair1" or "hair2" or "hair3" => "/hair-closeup-v1",
            "outfit" => "/visibility-materials-v3",
            "nippleType" or "nippleColor" or "pubicShape" or "mosaic" => "/packed-swatch-v1",
            "tanType" => "/mask-swatch-v2",
            "skirtPattern" or "underwearPattern" => $"/slot/{patternSlot}/swatch-v1",
            "irisShape" or "eyebrow" or "eyelid" or "upperLash" or "lowerLash" when choice.FaceSlot != 0 => $"/face/{choice.FaceSlot}",
            "eyeTexture" when choice.FileName is not null => "/external-v2",
            _ => ""
        };

        string recipeIdentity = $"{Recipe}/{catalogField}/{identity}/{gender}" + variant;

        if (catalogField is "face" or "irisShape" or "eyeTexture" or "eyeHighlight" or "eyebrow" or "glasses" or "eyelid" or "upperLash" or "lowerLash" or "lipColor")
            recipeIdentity += "/closeup-v1";

        return Hash(recipeIdentity);
    }

    internal CreatorThumbnailImage? ReadImage(string key, Dictionary<(string Kind, string Pack, string Member), string> validated)
    {
        try
        {
            if (CreatorThumbnailStore.Read<CreatorAssetDependency[]>(_storage.FilePath(key)) is not { } file || !DependenciesMatch(file.Manifest))
                return null;

            // RenderSize is logical pixels; FitWindow scales captures with the window.
            // A valid preview from another resolution is reusable, including 240px at 1080p.
            var image = new Image();

            if (image.LoadPngFromBuffer(file.Png) != Error.Ok || image.IsEmpty() || image.GetWidth() != image.GetHeight())
            {
                image.Dispose();

                return null;
            }

            return new CreatorThumbnailImage(image, file.Manifest);
        }
        catch (ArgumentException)
        {
            return null;
        }

        bool DependenciesMatch(CreatorAssetDependency[] dependencies)
        {
            if (dependencies.Length == 0)
                return false;

            foreach (CreatorAssetDependency dependency in dependencies)
            {
                (string Kind, string Pack, string Member) query = (dependency.Kind, dependency.Pack, dependency.Member);

                if (!validated.TryGetValue(query, out string? checksum))
                {
                    checksum = CreatorAssetDependency.Hash(Assets.Instance.ReadCreatorDependency(dependency));
                    validated[query] = checksum;
                }

                if (checksum != dependency.Checksum)
                    return false;
            }

            return true;
        }
    }

    internal Texture2D? ReadMemory(string key, Dictionary<(string Kind, string Pack, string Member), string> validated)
    {
        if (!_memory.TryGetValue(key, out (Texture2D Texture, CreatorAssetDependency[] Dependencies) cachedTexture))
            return null;

        foreach (CreatorAssetDependency dependency in cachedTexture.Dependencies)
        {
            (string Kind, string Pack, string Member) query = (dependency.Kind, dependency.Pack, dependency.Member);

            if (!validated.TryGetValue(query, out string? checksum) || checksum != dependency.Checksum)
                return null;
        }

        Touch(key);

        return cachedTexture.Texture;
    }

    internal string FilePath(string key) => _storage.FilePath(key);

    internal void Remember(string key, Texture2D texture, CreatorAssetDependency[] dependencies)
    {
        Touch(key);
        _memory[key] = (texture, dependencies);

        while (_recent.Count > MaximumMemoryEntries)
        {
            string oldestKey = _recent.First!.Value;
            _memory.Remove(oldestKey);
            _recent.RemoveFirst();
        }
    }

    internal void ClearMemory()
    {
        _memory.Clear();
        _recent.Clear();
    }

    private void Touch(string key)
    {
        _recent.Remove(key);
        _recent.AddLast(key);
    }
}