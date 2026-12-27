using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Textures;
using AAReborn.Storage.Cards;
using AAReborn.Storage.Installation;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    internal AauTanEdits EditedTan => CurrentLook.TanEdits;

    internal TanSelection CurrentTan()
    {
        AauCardMetadata? metadata = AppearanceCard.Length == 0 ? null : AauCardMetadata.Read(AppearanceCard, RosterCard.PreviewLength(AppearanceCard), false);

        return new TanSelection(CurrentLook.TanEdits.Name ?? metadata?.Tan ?? "", CurrentLook.TanEdits.Color ?? (metadata is { HasTanColor: true } ? metadata.TanColor : CardModelOverrides.DefaultTanColor));
    }

    internal void SelectBodyTexture(string field, CreatorCatalog.Choice choice)
    {
        Set(field, (uint)choice.Id);

        if (field == "nippleType" && choice.NippleColor is { } color)
            Set("nippleColor", color);
    }

    internal void SetTanPattern(CreatorCatalog.Choice choice)
    {
        CurrentLook.TanEdits = CurrentLook.TanEdits with
        {
            Name = choice.TanMasks is null ? "" : choice.Name
        };

        Set("tanType", choice.TanMasks is null ? (uint)choice.Id : 0);
    }

    internal void SetTanColor(uint color)
    {
        CurrentLook.TanEdits = CurrentLook.TanEdits with
        {
            Color = color
        };
    }

    internal void AddCustomTans(List<CreatorCatalog.Choice> choices, string selectedName)
    {
        const string folder = "override/tan";
        var sets = new SortedDictionary<string, SortedDictionary<int, CreatorCatalog.TanMask>>(StringComparer.OrdinalIgnoreCase);
        string directory = CharacterAssetFiles.AssetPath(Assets.DataDirectory, folder);

        foreach (string path in Assets.Files.DirectoriesIn(directory))
        {
            string name = Path.GetFileName(path);

            foreach (string file in Assets.Files.FilesIn(path))
                AddMask($"{folder}/{name}/{Path.GetFileName(file)}", null);
        }

        if (_importedAssets is { IsValueCreated: true })
        {
            foreach (CharacterEmbeddedAsset asset in _importedAssets.Value)
            {
                if (asset.Path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase) && MissingTanMask(asset.Path))
                    AddMask(asset.Path, asset);
            }
        }
        else if (RosterCard.HasEmbeddedAssets(ImportedCard))
        {
            var metadata = AauCardMetadata.Read(ImportedCard, RosterCard.PreviewLength(ImportedCard), false);

            if (metadata is not null && metadata.Blobs.Keys.Any(MissingTanMask))
            {
                var packed = CardModelOverrides.Read(ImportedCard, RosterCard.PreviewLength(ImportedCard));

                if (packed is not null)
                    foreach (CharacterEmbeddedAsset asset in packed.EmbeddedAssets(folder))
                    {
                        if (MissingTanMask(asset.Path))
                            AddMask(asset.Path, asset);
                    }
            }
        }

        foreach (CharacterEmbeddedAsset asset in EmbeddedAssets)
            AddMask(asset.Path, asset);

        if (selectedName.Length > 0)
            sets.TryAdd(selectedName, []);

        int id = byte.MaxValue + 1;

        foreach ((string name, SortedDictionary<int, CreatorCatalog.TanMask> components) in sets)
        {
            choices.Add(new CreatorCatalog.Choice(id++, name)
            {
                FileName = $"{folder}/{name}",
                TanMasks = [.. components.Values],
                IsEmpty = components.Count == 0
            });
        }

        bool MissingTanMask(string path)
        {
            if (!path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))
                return false;

            string name = Path.GetFileName(Path.GetDirectoryName(path)) ?? "";

            return !sets.TryGetValue(name, out SortedDictionary<int, CreatorCatalog.TanMask>? components) || !components.Values.Any(mask => mask.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        }

        void AddMask(string path, CharacterEmbeddedAsset? asset)
        {
            if (!path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))
                return;

            ReadOnlySpan<char> relative = path.AsSpan(folder.Length + 1);
            int slash = relative.IndexOf('/');

            if (slash <= 0)
                return;

            ReadOnlySpan<char> file = relative[(slash + 1)..];

            if (file.Length < 3 || file[0] != '0' || file[1] < '0' || file[1] >= '0' + AauCardMetadata.TanComponentCount)
                return;

            int priority = CharacterTextureFormat.ExtensionPriority(file[2..]);

            if (priority == CharacterTextureFormat.Extensions.Length)
                return;

            var name = relative[..slash].ToString();

            if (!sets.TryGetValue(name, out SortedDictionary<int, CreatorCatalog.TanMask>? components))
                sets.Add(name, components = []);

            int component = file[1] - '0';

            if (!components.TryGetValue(component, out CreatorCatalog.TanMask previous) || priority <= CharacterTextureFormat.ExtensionPriority(Path.GetExtension(previous.Path.AsSpan())))
                components[component] = new CreatorCatalog.TanMask(path, asset);
        }
    }

    internal readonly record struct TanSelection(string Name, uint Color);
}