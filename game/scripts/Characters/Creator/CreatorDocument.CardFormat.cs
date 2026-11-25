using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

internal sealed record ComposedCreatorCard(byte[] Bytes, CharacterEmbeddedAsset[] LooseAssets);

internal sealed partial class CreatorDocument
{
    internal bool HasSaveName => !string.IsNullOrWhiteSpace(Family) || !string.IsNullOrWhiteSpace(Given);

    internal CreatorDocument CreateSaveSnapshot()
    {
        var snapshot = Clone();
        snapshot.SelectAauStyle(DefaultAauStyle);

        return snapshot;
    }

    internal static CreatorDocument Import(byte[] cardBytes, string name)
    {
        var snapshot = RosterCard.ReadCreator(cardBytes, name, Fields);

        return new CreatorDocument
        {
            Family = snapshot.Member.Family,
            Given = snapshot.Member.Given,
            Gender = snapshot.Member.Gender,
            Appearance = snapshot.Member.Appearance,
            ImportedCard = cardBytes.ToArray(),
            EmbedCharacterAssets = RosterCard.HasEmbeddedAssets(cardBytes),
            Cover = snapshot.Cover,
            Portrait = snapshot.Portrait,
            Wardrobe = snapshot.Member.Wardrobe!,
            Description = snapshot.Description,
            Values = snapshot.Values,
            _importedEyeTextures = snapshot.NativeEyes
        };
    }

    internal RosterMember ToMember(string filename = "")
    {
        if (Gender is not (0 or 1) || Wardrobe.Length != CharacterAppearanceState.OutfitSlotCount)
            throw new InvalidDataException("Invalid character data.");

        var member = new RosterMember(Family, Given, Gender, 0, "", filename)
        {
            Wardrobe = Wardrobe.ToArray(),
            AauStyleIndex = AauStyleIndex,
            EditedAauSliders = EditedAauSliders,
            Personality = Personality,
            EditedAauEyes = SelectedEyeEdits,
            Appearance = Appearance,
            EmbeddedAssets = EmbeddedAssets
        };
        var values = new Dictionary<string, uint>(StringComparer.Ordinal);
        foreach (var field in Fields)
        {
            if (field.Key != PersonalityField)
                values[field.Key] = Get(field.Key);
        }

        var itemEdits = new Dictionary<CreatorItem, string>();
        foreach (var item in CreatorPersonality.Items)
        {
            if (EditedItem(item.Item) is not null)
                itemEdits[item.Item] = GetItem(item.Item);
        }

        var snapshot = new RosterCard.CreatorCardSnapshot
        {
            Member = member,
            Description = Description,
            Cover = Cover.Length > 0 ? Cover : BlankPreview(),
            Portrait = Portrait,
            Values = values,
            ItemEdits = itemEdits,
            EyeEdits = new(SelectedEyeEdits?.LeftIris, SelectedEyeEdits?.Highlight)
        };

        return RosterCard.WriteCreator(snapshot, Fields, ImportedCard, ImportedCard.Length > 0 ? SelectedAauStyleData() : null);
    }

    internal ComposedCreatorCard ComposeSavedCard(Func<string, byte[]?> readAsset, Func<string, byte[]?> readPackedIris, byte[]? existingCard)
    {
        AauCardMetadata.ValidateCardAssets(Appearance, EmbeddedAssets);
        if (AauAssetReferencesEdited)
        {
            foreach (var rule in AauFileRules(allStyles: true))
            {
                if (string.IsNullOrWhiteSpace(rule.InputPath) || string.IsNullOrWhiteSpace(rule.OutputPath))
                    throw new InvalidDataException("Each AA2U file override needs an input and replacement.");
            }
        }
        var styleSave = WriteAauStyleData(ToMember());
        var member = styleSave.Member;
        byte[] native = member.NativeCard!;
        int preview = RosterCard.PreviewLength(native);
        byte[] sourceCardBytes = ImportedCard;
        int sourcePreview = sourceCardBytes.Length == 0 ? 0 : RosterCard.PreviewLength(sourceCardBytes);
        if (sourceCardBytes.Length > 0 && RosterCard.CardGender(sourceCardBytes) != Gender)
        {
            sourceCardBytes = [];
            sourcePreview = 0;
        }
        var aauChunk = RosterCard.AauChunk(sourceCardBytes.AsSpan(0, sourcePreview));
        if (styleSave.UpdatedChunk is not null)
            aauChunk = styleSave.UpdatedChunk;
        aauChunk = WriteAauSliderEdits(aauChunk);
        aauChunk = WriteAauEyeEdits(aauChunk);
        var blob = RosterCard.CompressedAssets(sourceCardBytes, sourcePreview);
        bool unchangedBlob = EmbedCharacterAssets && !blob.IsEmpty && EmbeddedAssets.Length == 0 &&
            Appearance is null && !HasAauEyeEdits && !AauAssetReferencesEdited;
        CharacterEmbeddedAsset[] looseAssets = [];
        if (!unchangedBlob)
        {
            var overrides = CardModelOverrides.Read(sourceCardBytes, sourcePreview);
            if (overrides is null && !blob.IsEmpty)
            {
                throw new InvalidDataException("Could not read embedded AAU assets.");
            }
            overrides ??= new CardModelOverrides();
            var originalReferences = overrides.ReferencedAssetPaths();
            overrides.WithEmbeddedAssets(EmbeddedAssets);
            var assets = overrides.EmbeddedAssets().ToDictionary(
                asset => asset.Path,
                StringComparer.OrdinalIgnoreCase);
            var references = HasAauEyeEdits ? AauCardMetadata.ReadReferencedAssetPaths(aauChunk) : originalReferences;
            if (EmbedCharacterAssets)
            {
                int originalAssetCount = assets.Count;
                foreach (string path in ReferencedPaths(references))
                {
                    if (!assets.ContainsKey(path))
                    {
                        byte[]? asset = readAsset(path) ?? readPackedIris(path);
                        if (asset is not null)
                        {
                            assets.Add(path, new(path, asset));
                        }
                        else if (blob.IsEmpty || !originalReferences.Contains(path, StringComparer.OrdinalIgnoreCase))
                        {
                            throw new InvalidDataException($"Character asset is missing: {path}");
                        }
                    }
                }
                if (blob.IsEmpty || assets.Count != originalAssetCount || EmbeddedAssets.Length > 0)
                {
                    var block = AauCardMetadata.BuildAssetBlock(aauChunk, assets.Values);
                    aauChunk = block.Chunk;
                    blob = block.Compressed;
                }
            }
            else
            {
                foreach (string path in references)
                {
                    if (!assets.ContainsKey(path) && readPackedIris(path) is { } texture)
                        assets.Add(path, new(path, texture));
                }
                looseAssets = [.. assets.Values];
                blob = [];
            }
        }

        if (AauCardMetadata.CreatorSaveChunk(aauChunk, existingCard) is { } rewritten)
            aauChunk = rewritten;

        return new(RosterCard.WriteStandalone(member, native.AsSpan(0, preview), aauChunk, blob), looseAssets);
    }

    private IEnumerable<string> ReferencedPaths(IReadOnlyList<string> references)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in references)
        {
            string effective = EffectiveTexturePath(path, Appearance);
            paths.Add(effective);
        }
        foreach (var rule in Appearance?.FileOverrides ?? [])
        {
            paths.Add("override/" + rule.OutputPath.Replace('\\', '/'));
        }
        var member = ToMember();
        var selections = RosterCard.ReadEyeTexturePaths(RosterCard.NativeFields(member.NativeCard!));
        foreach (string path in CharacterExternalTextures.ReferencedPaths(selections))
        {
            string effective = EffectiveTexturePath(path, Appearance);
            paths.Add(effective);
        }

        return paths;
    }

    private static string EffectiveTexturePath(string path, CharacterAppearanceSettings? appearance)
    {
        if (!path.StartsWith("texture/", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }
        string name = Path.GetFileName(path);
        CharacterFileOverride[] rules = appearance?.FileOverrides ?? [];
        foreach (var rule in rules.Reverse())
        {
            if (rule.InputPath.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return "override/" + rule.OutputPath.Replace('\\', '/');
            }
        }

        return path;
    }
}
