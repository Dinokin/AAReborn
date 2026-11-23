using System.Buffers.Binary;
using System.Text;
using Godot;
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
    string Style,
    AauFileOverrideKind Kind,
    string InputPath,
    string OutputPath,
    int StyleIndex = 0);

internal sealed partial class CardModelOverrides
{
    private readonly AauCardMetadata _metadata;
    private readonly HashSet<string> _assetReferences;

    internal CardModelOverrides() : this(new())
    {
    }

    private CardModelOverrides(AauCardMetadata metadata)
    {
        _metadata = metadata;
        _assetReferences = new(metadata.AssetReferences, StringComparer.OrdinalIgnoreCase);
        ApplySliderValues(metadata.SliderRecords);
    }

    public static CardModelOverrides? Read(byte[] card, int previewLength)
    {
        return ReadStyle(card, previewLength, 0);
    }

    internal static CardModelOverrides? ReadStyle(byte[] card, int previewLength, int styleIndex, bool loadAssets = true)
    {
        return AauCardMetadata.ReadStyle(card, previewLength, styleIndex, loadAssets) is { } metadata ? new(metadata) : null;
    }

    internal IReadOnlyList<AauStyle> Styles => _metadata.Styles;

    internal IReadOnlyList<AauFileOverride> ImportedFileOverrides => _metadata.ImportedFileOverrides;

    internal bool HasObjectOverrides => _metadata.Objects.Count > 0;

    internal AssetFile? FindFile(string archive, string member)
    {
        return ReadEditedOverride(archive, member) ?? ReadArchiveRule(archive, member, true) ?? ReadArchiveRule(archive, member, false);
    }

    public AssetFile? FindTexture(string name)
    {
        return ReadEditedOverride(null, name) ?? FindNamedRule(_metadata.Textures, name);
    }

    internal AssetFile? FindObject(string name)
    {
        return FindNamedRule(_metadata.Objects, name);
    }

    internal XxFrame ApplyObjectOverrides(XxFrame frame)
    {
        if (FindObject(frame.Name) is { } replacement)
            return XxModel.DecodeReplacementFrame(replacement.Bytes, replacement.Name);

        if (frame.Children.Length == 0)
            return frame;

        return frame with { Children = Array.ConvertAll(frame.Children, ApplyObjectOverrides) };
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

    public AssetFile? FindHairHighlight()
    {
        if (_metadata.HairHighlight.Length == 0)
        {
            return null;
        }
        string name = "hair_highlights\\" + _metadata.HairHighlight;
        byte[]? bytes = ReadOverride(name);

        return bytes is null ? null : new AssetFile(_metadata.HairHighlight, bytes);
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
        var edited = ReadEditedOverride(null, name);
        if (edited is not null)
        {
            return edited;
        }

        string folder = kind == ExternalTextureKind.Highlight ? "hilight" : "eye";
        string path = $"texture/{folder}/{name}";
        byte[]? bytes = ReadLooseAsset(path) ?? CharacterExternalTextures.ReadPackedIris(path);

        return bytes is null ? null : new AssetFile(name, bytes);
    }

    public XxOutline? Outline(
        string model,
        string frame,
        string material,
        XxOutline? original)
    {
        if (original is not { } effectiveOutline)
        {
            return null;
        }

        foreach (var rule in _metadata.Outlines)
        {
            if (Matches(rule.Model, model) && Matches(rule.Frame, frame) && Matches(rule.Material, material))
            {
                effectiveOutline = effectiveOutline with
                {
                    Color = rule.Color,
                    Rate = rule.Rate
                };
            }
        }

        return effectiveOutline;

        static bool Matches(string selector, string actualName)
        {
            return selector.Length == 0 || selector == actualName;
        }
    }

    private byte[]? ReadOverride(string name)
    {
        string path = $"override/{name}";

        return ReadLooseAsset(path);
    }
}
