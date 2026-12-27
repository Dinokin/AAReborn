using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Characters.Creator;
using Godot;

namespace AAReborn.Rendering.Creator.Thumbnails;

internal sealed class CreatorThumbnailCache
{
    internal const string Recipe = "neutral-catalog-v10";
    private const int MaximumMemoryEntries = 64;
    private readonly Dictionary<string, CacheEntry> _memory = [];
    private readonly LinkedList<string> _recent = [];

    private static string Hash(string identityText)
    {
        byte[] identityBytes = Encoding.UTF8.GetBytes(identityText);
        byte[] digest = SHA256.HashData(identityBytes);

        return Convert.ToHexString(digest);
    }

    internal static string Key(string catalogField, CreatorCatalog.Choice choice, int gender, int patternSlot)
    {
        catalogField = CreatorThumbnailRequest.ThumbnailField(catalogField);
        string identity = choice.FileName is null ? choice.Id.ToString(CultureInfo.InvariantCulture) : $"file/{choice.FileName}";

        if (choice.EmbeddedTexture is not null)
            identity += $"/embedded/{Assets.CharacterDependencies.Digest(choice.EmbeddedTexture.Bytes):X32}";

        if (choice.TanMasks is { } masks)
            foreach (CreatorCatalog.TanMask mask in masks)
                identity += mask.Embedded is null ? "/" + mask.Path : $"/{mask.Path}/embedded/{Assets.CharacterDependencies.Digest(mask.Embedded.Bytes):X32}";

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

    internal Texture2D? ReadMemory(string key)
    {
        if (!_memory.TryGetValue(key, out CacheEntry entry))
            return null;

        Touch(entry.Node);

        return entry.Texture;
    }

    internal void Remember(string key, Texture2D texture)
    {
        if (_memory.TryGetValue(key, out CacheEntry entry))
        {
            Touch(entry.Node);
            _memory[key] = new CacheEntry(texture, entry.Node);

            return;
        }

        _memory.Add(key, new CacheEntry(texture, _recent.AddLast(key)));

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

    private void Touch(LinkedListNode<string> node)
    {
        if (_recent.Last == node)
            return;

        _recent.Remove(node);
        _recent.AddLast(node);
    }

    private readonly record struct CacheEntry(Texture2D Texture, LinkedListNode<string> Node);
}