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
            AuthorName = snapshot.Member.AuthorName,
            Appearance = snapshot.Member.Appearance,
            _importedDecals = snapshot.Member.Appearance?.Decals ?? [],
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
            int lookIndex = index + 1;
            var alternate = ReadStyle(imported, projectionBase, style, snapshot.Member.HairForLook(lookIndex, style.NativeData.Length == 0));
            alternate.Look.ImportedExtendedHairPieces = snapshot.Member.ExtendedHairPieces?.GetValueOrDefault(lookIndex);
            alternate.Look.Accessories = snapshot.Member.AccessoriesForLook(lookIndex);

            return alternate;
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

    private RosterMember ToMember(CreatorLook look, string filename = "", bool saving = false)
    {
        if (look.Gender is not (0 or 1) || look.Wardrobe.Length != CharacterAppearanceState.OutfitSlotCount)
            throw new InvalidDataException("Invalid character data.");

        var assets = EmbeddedAssets;
        if (look != _defaultLook && _importedAssets?.Value is { Length: > 0 } packed)
            assets = assets.Length == 0 ? packed : [.. packed, .. assets];

        var extendedHairPieces = saving ? SavedExtendedHairPieces(look) : look.ImportedExtendedHairPieces;
        var member = new RosterMember(Family, Given, look.Gender, 0, "", filename)
        {
            Wardrobe = look.Wardrobe.ToArray(),
            AuthorName = AuthorName.Trim(),
            EditedAauSliders = look.Sliders?.Updated,
            Personality = Personality,
            EditedAauEyes = look.EyeEdits,
            EditedHairHighlight = look.EditedHairHighlight,
            EditedExtraHair = look.EditedExtraHair,
            ExtendedHairPieces = extendedHairPieces is null ? null : ImmutableDictionary<int, ImmutableDictionary<HairPieceIndex, int>>.Empty.Add(0, extendedHairPieces),
            EditedTan = look.TanEdits,
            Appearance = Appearance,
            AccessoriesByLook = look.Accessories.IsEmpty ? null : ImmutableDictionary<int, ImmutableArray<CharacterAccessory>>.Empty.Add(0, look.Accessories),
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

    internal ComposedCreatorCard ComposeSavedCard(Func<string, byte[]?> readAsset, Func<string, byte[]?> readPackedIris, byte[]? existingCard, bool packImportedCard)
    {
        AauCardMetadata.ValidateCardAssets(EmbeddedAssets);
        var member = ToMember(_defaultLook, saving: true);
        byte[] native = member.NativeCard!;
        int preview = RosterCard.PreviewLength(native);
        int sourcePreview = ImportedCard.Length == 0 ? 0 : RosterCard.PreviewLength(ImportedCard);
        var baseChunk = AppearanceChunk(_defaultLook);
        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tanComponents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string>? removedDecals = null;
        if (!_importedDecals.IsEmpty && _importedDecals != Decals)
        {
            removedDecals = new(StringComparer.OrdinalIgnoreCase);
            foreach (var original in _importedDecals)
                removedDecals.Add("override/" + original.Source);
            foreach (var decal in Decals)
                removedDecals.Remove("override/" + decal.Source);
        }
        var baseMetadata = AddReferences(baseChunk, native);
        var packedAssets = baseMetadata?.Blobs;
        var alternates = new List<AauStyleWrite>(_alternateStyles.Length);
        var extendedHair = member.ExtendedHair;
        var extendedHairPieces = member.ExtendedHairPieces;
        var accessories = member.AccessoriesByLook;
        int lookIndex = 1;
        bool refreshAssets = _defaultLook.HasEditedAssetReferences || MissingPackedHighlight(baseMetadata);
        foreach (var alternate in _alternateStyles)
        {
            var appearanceChunk = AppearanceChunk(alternate.Look);
            var style = ToMember(alternate.Look, saving: true);
            var styleCard = style.NativeCard!;
            if (style.ExtendedHair is not null)
                extendedHair = (extendedHair ?? ImmutableDictionary<int, ExtendedHairSlots>.Empty).Add(lookIndex, style.HairForLook(0));
            if (style.ExtendedHairPieces is { } pieceLooks)
                extendedHairPieces = (extendedHairPieces ?? ImmutableDictionary<int, ImmutableDictionary<HairPieceIndex, int>>.Empty).Add(lookIndex, pieceLooks[0]);
            if (!alternate.Look.Accessories.IsEmpty)
                accessories = (accessories ?? ImmutableDictionary<int, ImmutableArray<CharacterAccessory>>.Empty).Add(lookIndex, alternate.Look.Accessories);

            lookIndex++;
            var styleMetadata = AddReferences(appearanceChunk, styleCard);
            alternates.Add(new(alternate.Name, AauCardStyle.CaptureNative(styleCard, alternate.PackedNative), appearanceChunk));
            refreshAssets |= alternate.Look.HasEditedAssetReferences || MissingPackedHighlight(styleMetadata);
        }

        var aauChunk = AauCardMetadata.WriteStyles(baseChunk, native, alternates);
        if (_editedPrograms is { } programs)
            aauChunk = AauCardMetadata.WritePrograms(aauChunk, programs);

        var blob = RosterCard.CompressedAssets(ImportedCard, sourcePreview);
        removedDecals?.ExceptWith(references);
        bool unchangedBlob = EmbedCharacterAssets && !blob.IsEmpty && EmbeddedAssets.Length == 0 &&
            !refreshAssets && removedDecals is not { Count: > 0 };

        if (accessories is not null || !Decals.IsEmpty)
        {
            foreach (var decal in Decals)
                AddReference("override/" + decal.Source);
            if (accessories is not null)
            {
                foreach (var attachments in accessories.Values)
                    foreach (var accessory in attachments)
                        AddReference(accessory.Source.Replace('\\', '/'));
            }

            void AddReference(string path)
            {
                references.Add(path);
                if (unchangedBlob && packedAssets?.ContainsKey(path) != true)
                    unchangedBlob = false;
            }
        }

        if (packImportedCard)
        {
            if (tanComponents.Count == 0 && (references.Count == 0 || unchangedBlob && packedAssets is not null && references.All(packedAssets.ContainsKey)))
                return new(ImportedCard, []);

            unchangedBlob = false;
        }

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
            bool removedPackedDecal = false;
            if (removedDecals is not null)
                foreach (string path in removedDecals)
                    removedPackedDecal |= assets.Remove(path);
            if (EmbedCharacterAssets)
            {
                int originalAssetCount = assets.Count;
                tanComponents.ExceptWith(references);
                references.UnionWith(tanComponents);
                foreach (string path in references)
                {
                    if (!assets.ContainsKey(path))
                    {
                        byte[]? asset = readAsset(path) ?? readPackedIris(path);
                        if (asset is null && AccessoryCatalog.ArchiveSource(path) is { } archiveModel)
                            asset = AccessoryCatalog.ReadArchive(archiveModel, overrides);
                        if (asset is not null)
                        {
                            assets.Add(path, new(path, asset));
                        }
                        else if (!tanComponents.Contains(path) && (packImportedCard || blob.IsEmpty || !originalReferences.Contains(path)))
                        {
                            throw new InvalidDataException($"Character asset is missing: {path}");
                        }
                    }
                }
                if (packImportedCard && assets.Count == originalAssetCount)
                    return new(ImportedCard, []);

                if (blob.IsEmpty || assets.Count != originalAssetCount || EmbeddedAssets.Length > 0 || removedPackedDecal)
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
            if (blob.IsEmpty && removedDecals is { Count: > 0 })
                aauChunk = AauCardMetadata.RemoveBlobPaths(aauChunk, removedDecals);
        }

        var finalChunk = AauCardMetadata.CreatorSaveChunk(aauChunk, existingCard) ?? aauChunk;

        if (!ReferenceEquals(extendedHair, member.ExtendedHair) || !ReferenceEquals(extendedHairPieces, member.ExtendedHairPieces) || !ReferenceEquals(accessories, member.AccessoriesByLook))
            member = member with { ExtendedHair = extendedHair, ExtendedHairPieces = extendedHairPieces, AccessoriesByLook = accessories };

        return new(RosterCard.WriteStandalone(member, native.AsSpan(0, preview), finalChunk, blob), looseAssets);

        bool MissingPackedHighlight(AauCardMetadata? metadata)
        {
            return packedAssets is { Count: > 0 } && metadata is { HairHighlight.Length: > 0 } && !packedAssets.ContainsKey($"{CardModelOverrides.HairHighlightDirectory}/{metadata.HairHighlight}");
        }

        AauCardMetadata? AddReferences(ReadOnlyMemory<byte> chunk, byte[] card)
        {
            var eyes = RosterCard.ReadEyeTexturePaths(RosterCard.NativeFields(card));

            return AauCardMetadata.AddReferencedAssetPaths(chunk, CharacterExternalTextures.ReferencedPaths(eyes), new(references, tanComponents, removedDecals));
        }
    }

    private static byte[] AppearanceChunk(CreatorLook look)
    {
        int preview = look.Card.Length == 0 ? 0 : RosterCard.PreviewLength(look.Card);
        var chunk = RosterCard.AauChunkMemory(look.Card, preview);

        if (look.Sliders is { } sliders)
            chunk = AauCardMetadata.WriteSliders(chunk, sliders.Updated);

        if (look.TanEdits != default)
            chunk = AauCardMetadata.WriteTan(chunk, look.TanEdits);

        if (look.EditedExtraHair is { } extraHair)
            chunk = AauCardMetadata.WriteExtraHair(chunk, extraHair);

        return look.EyeEdits is not null || look.EditedHairHighlight is not null ? AauCardMetadata.WriteNamedTextures(chunk, look.EyeEdits, look.EditedHairHighlight) : chunk.ToArray();
    }

}
