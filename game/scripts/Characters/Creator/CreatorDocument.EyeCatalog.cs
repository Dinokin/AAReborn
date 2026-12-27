using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Textures;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    internal IrisOptions IrisChoices()
    {
        const string prefix = CharacterExternalTextures.IrisDirectory + "/";
        string left = NamedIris(ExternalTextureKind.LeftEye);
        string right = NamedIris(ExternalTextureKind.RightEye);
        var sources = new SortedDictionary<string, CharacterEmbeddedAsset?>(StringComparer.OrdinalIgnoreCase);

        foreach (string name in Assets.Instance.DataFileNames(CharacterExternalTextures.IrisDirectory))
        {
            if (CharacterTextureFormat.IsSupported(name))
                sources.TryAdd(name, null);
        }

        foreach (CharacterEmbeddedAsset asset in EmbeddedIrisTextures())
            sources[asset.Path[prefix.Length..]] = asset;

        if (left.Length > 0)
            sources.TryAdd(left, null);

        if (right.Length > 0)
            sources.TryAdd(right, null);

        List<CreatorCatalog.Choice> choices = CreatorCatalog.PackedFaceChoices("eyeTexture", Gender);
        int nextId = choices.Count == 0 ? 0 : choices[^1].Id + 1;
        int leftId = left.Length == 0 ? (int)Get("eyeTexture") : CharacterExternalTextures.StockIrisIndex(left);
        int rightId = right.Length == 0 ? (int)Get("eyeTexture") : CharacterExternalTextures.StockIrisIndex(right);

        foreach ((string name, CharacterEmbeddedAsset? embedded) in sources)
        {
            if (name.Length == 0 || CharacterExternalTextures.MatchesStockIris(Gender, name, embedded?.Bytes))
                continue;

            if (name.Equals(left, StringComparison.OrdinalIgnoreCase))
                leftId = nextId;

            if (name.Equals(right, StringComparison.OrdinalIgnoreCase))
                rightId = nextId;

            choices.Add(new CreatorCatalog.Choice(nextId++, name)
            {
                FileName = name,
                EmbeddedTexture = embedded
            });
        }

        return new IrisOptions(choices, leftId, rightId);
    }

    internal void SelectIris(ExternalTextureKind kind, List<CreatorCatalog.Choice> choices, int id)
    {
        string name = choices.Find(choice => choice.Id == id).FileName ?? CharacterExternalTextures.StockIrisFile(Gender, id);
        SetIrisTexture(kind, name);
    }

    internal HighlightOptions EyeHighlightChoices()
    {
        const int nativeChoiceCount = 7;
        string label = FieldsByKey["eyeHighlight"].Label;
        string current = GetEyeTextureFile(ExternalTextureKind.Highlight);
        var selected = (int)Get("eyeHighlight");
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string name in Assets.Instance.DataFileNames("texture/hilight"))
        {
            if (CharacterTextureFormat.IsSupported(name))
                names.Add(name);
        }

        if (current.Length > 0)
            names.Add(current);

        var choices = new List<CreatorCatalog.Choice>(nativeChoiceCount + names.Count);

        for (var slot = 0; slot < nativeChoiceCount; slot++)
            choices.Add(new CreatorCatalog.Choice(slot, $"{label} {slot + 1}"));

        foreach (string name in names)
        {
            if (name.Equals(current, StringComparison.OrdinalIgnoreCase))
                selected = choices.Count;

            choices.Add(new CreatorCatalog.Choice(choices.Count, name)
            {
                FileName = name
            });
        }

        return new HighlightOptions(choices, selected);
    }

    internal void SelectEyeHighlight(CreatorCatalog.Choice choice)
    {
        if (choice.FileName is null)
            Set("eyeHighlight", (uint)choice.Id);

        SetEyeTextureFile(ExternalTextureKind.Highlight, choice.FileName ?? "");
    }

    internal readonly record struct IrisOptions(List<CreatorCatalog.Choice> Choices, int Left, int Right);
    internal readonly record struct HighlightOptions(List<CreatorCatalog.Choice> Choices, int Selected);
}