using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.AA2U;

namespace AAReborn.Characters.Appearance;

internal enum AauFileOverrideKind
{
    ArchiveReplacement = 0,
    TextureReplacement = 1,
    ObjectReplacement = 2,
    ArchiveRedirect = 3
}

internal sealed record AauFileOverride(
    AauFileOverrideKind Kind,
    string InputPath,
    string OutputPath);

internal sealed partial class CardModelOverrides
{
    internal const string HairHighlightDirectory = "override/hair_highlights";
    private readonly AauCardMetadata _metadata;
    private readonly HashSet<string> _assetReferences;
    private string? _editedHairHighlight;

    internal CardModelOverrides() : this(new())
    {
    }

    internal CardModelOverrides(AauCardMetadata metadata)
    {
        _metadata = metadata;
        _assetReferences = new(metadata.AssetReferences, StringComparer.OrdinalIgnoreCase);
        ApplySliderValues(metadata.SliderRecords);
    }

    public static CardModelOverrides? Read(byte[] card, int previewLength, bool loadAssets = true)
    {
        return AauCardMetadata.Read(card, previewLength, loadAssets) is { } metadata ? new(metadata) : null;
    }

    internal bool HasObjectOverrides => _metadata.Objects.Count > 0;

    internal AssetFile? FindFile(string archive, string member)
    {
        return ReadArchiveRule(archive, member, true) ?? ReadArchiveRule(archive, member, false);
    }

    public AssetFile? FindTexture(string name)
    {
        return FindNamedRule(_metadata.Textures, name);
    }

    internal AssetFile? FindObject(string name)
    {
        return FindNamedRule(_metadata.Objects, name);
    }

    internal XxFrame ApplyObjectOverrides(XxFrame frame)
    {
        if (FindObject(frame.Name) is { } replacement)
            return XxModel.DecodeReplacementFrame(replacement.Bytes, replacement.Name);

        for (int index = 0; index < frame.Children.Length; index++)
            frame.Children[index] = ApplyObjectOverrides(frame.Children[index]);

        return frame;
    }

    private AssetFile? FindNamedRule(IReadOnlyDictionary<string, List<string>> rules, string name)
    {
        if (rules.TryGetValue(name, out var targets))
        {
            foreach (string target in targets)
            {
                if (target.Length > 0 && ReadOverride(target) is { } bytes)
                    return new AssetFile(target, bytes);
            }
        }

        return null;
    }

    internal void ApplyHairHighlight(string? edit)
    {
        _editedHairHighlight = edit;
    }

    public AssetFile? FindHairHighlight()
    {
        string name = _editedHairHighlight ?? _metadata.HairHighlight;
        if (name.Length == 0)
            return null;

        byte[]? bytes = ReadLooseAsset($"{HairHighlightDirectory}/{name}");

        return bytes is null ? null : new AssetFile(name, bytes);
    }

    internal string EyeTextureName(ExternalTextureKind kind)
    {
        return _editedEyeTextures?.Texture(kind) ?? kind switch
        {
            ExternalTextureKind.LeftEye => _metadata.LeftEye,
            ExternalTextureKind.RightEye => _metadata.RightEye,
            ExternalTextureKind.Highlight => _metadata.EyeHighlight,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    internal AssetFile? FindEyeTexture(ExternalTextureKind kind)
    {
        string name = EyeTextureName(kind);
        if (name.Length == 0)
        {
            return null;
        }
        var edited = FindTexture(name);
        if (edited is not null)
        {
            return edited;
        }

        string folder = kind == ExternalTextureKind.Highlight ? "hilight" : "eye";
        string path = $"texture/{folder}/{name}";
        byte[]? bytes = ReadLooseAsset(path, optional: true) ?? CharacterExternalTextures.ReadPackedIris(path);
        if (bytes is null)
            Assets.Instance?.ReportMissingAsset(path);

        return bytes is null ? null : new AssetFile(name, bytes);
    }

    private byte[]? ReadOverride(string name, bool optional = false)
    {
        string path = $"override/{name}";

        return ReadLooseAsset(path, optional);
    }
}
