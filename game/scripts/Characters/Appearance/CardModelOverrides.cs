using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Appearance;

internal enum AauFileOverrideKind
{
    ArchiveReplacement = 0,
    TextureReplacement = 1,
    ObjectReplacement = 2,
    ArchiveRedirect = 3
}

internal sealed record AauFileOverride(AauFileOverrideKind Kind, string InputPath, string OutputPath);

internal sealed partial class CardModelOverrides
{
    internal const string HairHighlightDirectory = "override/hair_highlights";
    private readonly HashSet<string> _assetReferences;
    private readonly AauCardMetadata _metadata;
    private readonly ILookup<string, AauCardMetadata.Redirect>? _redirectsByMember;
    private readonly ILookup<string, AauCardMetadata.Rule>? _rulesByMember;
    private string? _editedHairHighlight;

    internal CardModelOverrides() : this(new AauCardMetadata())
    {
    }

    internal CardModelOverrides(AauCardMetadata metadata)
    {
        _metadata = metadata;

        if (metadata.Redirects.Count > 0)
            _redirectsByMember = metadata.Redirects.ToLookup(static redirect => redirect.Member, StringComparer.Ordinal);

        if (metadata.Rules.Count > 0)
            _rulesByMember = metadata.Rules.ToLookup(static rule => rule.Member, StringComparer.Ordinal);

        _assetReferences = new HashSet<string>(metadata.AssetReferences, StringComparer.OrdinalIgnoreCase);
        ApplySliderValues(metadata.SliderRecords);
    }

    internal bool HasObjectOverrides => _metadata.Objects.Count > 0;

    public static CardModelOverrides? Read(byte[] card, int previewLength, bool loadAssets = true) => AauCardMetadata.Read(card, previewLength, loadAssets) is { } metadata ? new CardModelOverrides(metadata) : null;

    internal AssetFile? FindFile(string archive, string member) => ReadArchiveRule(archive, member, true) ?? ReadArchiveRule(archive, member, false);

    public AssetFile? FindTexture(string name) => FindNamedRule(_metadata.Textures, name);

    internal AssetFile? FindObject(string name) => FindNamedRule(_metadata.Objects, name);

    internal XxFrame ApplyObjectOverrides(XxFrame frame)
    {
        if (FindObject(frame.Name) is { } replacement)
            return XxModel.DecodeReplacementFrame(replacement.Bytes, replacement.Name);

        for (var index = 0; index < frame.Children.Length; index++)
            frame.Children[index] = ApplyObjectOverrides(frame.Children[index]);

        return frame;
    }

    private AssetFile? FindNamedRule(IReadOnlyDictionary<string, List<string>> rules, string name)
    {
        if (rules.TryGetValue(name, out List<string>? targets))
            foreach (string target in targets)
            {
                if (target.Length > 0 && ReadOverride(target) is { } bytes)
                    return new AssetFile(target, bytes);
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
        return _editedEyeTextures?.Texture(kind) ??
            kind switch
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
            return null;

        AssetFile? edited = FindTexture(name);

        if (edited is not null)
            return edited;

        string folder = kind == ExternalTextureKind.Highlight ? "hilight" : "eye";
        var path = $"texture/{folder}/{name}";
        byte[]? bytes = ReadLooseAsset(path, true) ?? CharacterExternalTextures.ReadPackedIris(path);

        if (bytes is null)
            Assets.Instance?.ReportMissingAsset(path);

        return bytes is null ? null : new AssetFile(name, bytes);
    }

    private byte[]? ReadOverride(string name, bool optional = false)
    {
        var path = $"override/{name}";

        return ReadLooseAsset(path, optional);
    }
}