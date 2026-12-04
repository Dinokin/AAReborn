using System.Collections.Immutable;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Characters.Creator;

internal sealed record ComposedCreatorCard(byte[] Bytes, CharacterEmbeddedAsset[] LooseAssets);

internal sealed partial class CreatorDocument
{
    private bool _hadFileOverridesOnImport;

    internal bool HasSaveName => !string.IsNullOrWhiteSpace(Family) || !string.IsNullOrWhiteSpace(Given);

    internal static CreatorDocument Import(byte[] cardBytes, string name)
    {
        var snapshot = RosterCard.ReadCreator(cardBytes, name, Fields);
        var native = snapshot.Member.NativeCard!;
        var imported = snapshot.Member.ImportedCardData ?? (native.Length == cardBytes.Length ? native : cardBytes.ToArray());
        var styles = AauCardMetadata.ReadStyles(imported);
        var projectionBase = styles.Count > 1 ? RosterCard.CreateStyleProjectionBase(snapshot.Member.NativeCard!, BlankPreview()) : [];

        return new CreatorDocument
        {
            Family = snapshot.Member.Family,
            Given = snapshot.Member.Given,
            Appearance = snapshot.Member.Appearance,
            _hadFileOverridesOnImport = snapshot.Member.Appearance?.FileOverrides is { Length: > 0 },
            EmbedCharacterAssets = RosterCard.HasEmbeddedAssets(imported),
            Cover = snapshot.Cover,
            Portrait = snapshot.Portrait,
            Description = snapshot.Description,
            _defaultLook = ReadLook(snapshot, imported, snapshot.Member.HairForLook(0)),
            _alternateStyles = styles.Skip(1).Select(ImportStyle).ToArray(),
            _importedAssets = new(ReadEmbeddedAssets),
            _importedPrograms = new(ReadPrograms)
        };

        CreatorStyle ImportStyle(AauCardStyle style, int index)
        {
            return ReadStyle(imported, projectionBase, style, snapshot.Member.HairForLook(index + 1, style.NativeData.Length == 0));
        }

        CharacterEmbeddedAsset[] ReadEmbeddedAssets()
        {
            if (!RosterCard.HasEmbeddedAssets(imported))
                return [];

            var overrides = CardModelOverrides.Read(imported, RosterCard.PreviewLength(imported));

            return overrides?.EmbeddedAssets().ToArray() ?? [];
        }

        AauModuleCardData ReadPrograms()
        {
            return AauCardMetadata.ReadEditablePrograms(imported);
        }
    }

    internal static void ValidateOverwrite(byte[] card)
    {
        RosterCard.ReadLayout(card);
        var styles = AauCardMetadata.ReadStyles(card);
        if (styles.Count < 2)
            return;

        var projectionBase = RosterCard.CreateStyleProjectionBase(card, BlankPreview());
        for (int index = 1; index < styles.Count; index++)
        {
            var projection = AauCardMetadata.ProjectStyleCard(card, projectionBase, styles[index]);
            RosterCard.ReadLayout(projection);
        }
    }

    internal RosterMember ToMember(string filename = "")
    {
        return ToMember(CurrentLook, filename);
    }

    internal RosterMember ToBaseMember()
    {
        return ToMember(_defaultLook);
    }

    private RosterMember ToMember(CreatorLook look, string filename = "")
    {
        if (look.Gender is not (0 or 1) || look.Wardrobe.Length != CharacterAppearanceState.OutfitSlotCount)
            throw new InvalidDataException("Invalid character data.");

        var assets = EmbeddedAssets;
        if (look != _defaultLook && _importedAssets?.Value is { Length: > 0 } packed)
            assets = assets.Length == 0 ? packed : [.. packed, .. assets];

        var member = new RosterMember(Family, Given, look.Gender, 0, "", filename)
        {
            Wardrobe = look.Wardrobe.ToArray(),
            EditedAauSliders = look.Sliders?.Updated,
            Personality = Personality,
            EditedAauEyes = look.EyeEdits,
            Appearance = Appearance,
            EmbeddedAssets = assets
        };
        var values = new Dictionary<string, uint>(StringComparer.Ordinal);
        foreach (var field in Fields)
        {
            if (field.Key != PersonalityField)
                values[field.Key] = GetField(look, field);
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
            EyeEdits = new(look.EyeEdits?.LeftIris, look.EyeEdits?.Highlight)
        };

        return RosterCard.WriteCreator(snapshot, Fields, look.Card, look.ImportedHair);
    }

    internal ComposedCreatorCard ComposeSavedCard(Func<string, byte[]?> readAsset, Func<string, byte[]?> readPackedIris, byte[]? existingCard)
    {
        AauCardMetadata.ValidateCardAssets(Appearance, EmbeddedAssets);
        var member = ToBaseMember();
        byte[] native = member.NativeCard!;
        int preview = RosterCard.PreviewLength(native);
        int sourcePreview = ImportedCard.Length == 0 ? 0 : RosterCard.PreviewLength(ImportedCard);
        var baseChunk = AppearanceChunk(_defaultLook);
        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddReferences(baseChunk, native);
        var alternates = new List<AauStyleWrite>(_alternateStyles.Length);
        var extendedHair = member.ExtendedHair;
        int lookIndex = 1;
        bool editedAssetReferences = _defaultLook.EyeEdits is not null || _defaultLook.FileRulesEdited;
        foreach (var alternate in _alternateStyles)
        {
            var appearanceChunk = AppearanceChunk(alternate.Look);
            var style = ToMember(alternate.Look);
            var styleCard = style.NativeCard!;
            if (style.ExtendedHair is not null)
                extendedHair = (extendedHair ?? ImmutableDictionary<int, ExtendedHairSlots>.Empty).Add(lookIndex, style.HairForLook(0));

            lookIndex++;
            AddReferences(appearanceChunk, styleCard);
            alternates.Add(new(alternate.Name, AauCardStyle.CaptureNative(styleCard, alternate.PackedNative), appearanceChunk));
            editedAssetReferences |= alternate.Look.EyeEdits is not null || alternate.Look.FileRulesEdited;
        }

        var aauChunk = AauCardMetadata.WriteStyles(baseChunk, native, alternates);
        if (_editedPrograms is { } programs)
            aauChunk = AauCardMetadata.WritePrograms(aauChunk, programs);
        foreach (var rule in Appearance?.FileOverrides ?? [])
            references.Add("override/" + rule.OutputPath.Replace('\\', '/'));

        var blob = RosterCard.CompressedAssets(ImportedCard, sourcePreview);
        bool unchangedBlob = EmbedCharacterAssets && !blob.IsEmpty && EmbeddedAssets.Length == 0 &&
            !_hadFileOverridesOnImport && Appearance?.FileOverrides is not { Length: > 0 } && !editedAssetReferences;
        CharacterEmbeddedAsset[] looseAssets = [];
        if (!unchangedBlob)
        {
            var overrides = CardModelOverrides.Read(ImportedCard, sourcePreview);
            if (overrides is null && !blob.IsEmpty)
            {
                throw new InvalidDataException("Could not read embedded AAU assets.");
            }
            overrides ??= new CardModelOverrides();
            var originalReferences = overrides.ReferencedAssetPaths;
            var assets = new Dictionary<string, CharacterEmbeddedAsset>(StringComparer.OrdinalIgnoreCase);
            if (!blob.IsEmpty)
                foreach (var asset in overrides.EmbeddedAssets())
                    assets[asset.Path] = asset;
            foreach (var asset in EmbeddedAssets)
                assets[asset.Path] = asset;
            if (EmbedCharacterAssets)
            {
                int originalAssetCount = assets.Count;
                foreach (string path in references)
                {
                    if (!assets.ContainsKey(path))
                    {
                        byte[]? asset = readAsset(path) ?? readPackedIris(path);
                        if (asset is not null)
                        {
                            assets.Add(path, new(path, asset));
                        }
                        else if (blob.IsEmpty || !originalReferences.Contains(path))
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

        var finalChunk = AauCardMetadata.CreatorSaveChunk(aauChunk, existingCard) ?? aauChunk;

        if (!ReferenceEquals(extendedHair, member.ExtendedHair))
            member = member with { ExtendedHair = extendedHair };

        return new(RosterCard.WriteStandalone(member, native.AsSpan(0, preview), finalChunk, blob), looseAssets);

        void AddReferences(ReadOnlyMemory<byte> chunk, byte[] card)
        {
            foreach (string path in AauCardMetadata.ReadReferencedAssetPaths(chunk))
                references.Add(EffectiveTexturePath(path, Appearance));

            var eyes = RosterCard.ReadEyeTexturePaths(RosterCard.NativeFields(card));
            foreach (string path in CharacterExternalTextures.ReferencedPaths(eyes))
                references.Add(EffectiveTexturePath(path, Appearance));
        }
    }

    private static byte[] AppearanceChunk(CreatorLook look)
    {
        int preview = look.Card.Length == 0 ? 0 : RosterCard.PreviewLength(look.Card);
        var chunk = RosterCard.AauChunkMemory(look.Card, preview);
        if (look.FileRulesEdited)
        {
            var rules = AauCardMetadata.Read(look.Card, preview, loadAssets: false)?.ImportedFileOverrides ?? [];
            foreach (var rule in rules)
                if (string.IsNullOrWhiteSpace(rule.InputPath) || string.IsNullOrWhiteSpace(rule.OutputPath))
                    throw new InvalidDataException("Each AA2U file override needs an input and replacement.");
        }

        if (look.Sliders is { } sliders)
            chunk = AauCardMetadata.WriteSliders(chunk, sliders.Updated);

        return look.EyeEdits is { } eyes ? AauCardMetadata.WriteEyeTextures(chunk, eyes) : chunk.ToArray();
    }

    private static string EffectiveTexturePath(string path, CharacterAppearanceSettings? appearance)
    {
        if (!path.StartsWith("texture/", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }
        string name = Path.GetFileName(path);
        CharacterFileOverride[] rules = appearance?.FileOverrides ?? [];
        for (int index = rules.Length - 1; index >= 0; index--)
        {
            var rule = rules[index];
            if (rule.InputPath.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return "override/" + rule.OutputPath.Replace('\\', '/');
            }
        }

        return path;
    }
}
