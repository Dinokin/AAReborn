using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.AA2U.Cards;
using AAReborn.Formats.Original.Cards;
using AAReborn.Rendering.Creator;

namespace AAReborn.Characters.Creator;

internal sealed record ComposedCreatorCard(byte[] Bytes, CharacterEmbeddedAsset[] LooseAssets);

internal sealed partial class CreatorDocument
{
    private Lazy<CharacterEmbeddedAsset[]>? _importedAssets;

    public bool EmbedCharacterAssets { get; set; }

    public CharacterEmbeddedAsset[] EmbeddedAssets { get; set; } = [];

    internal bool HasSaveName => !string.IsNullOrWhiteSpace(Family) || !string.IsNullOrWhiteSpace(Given);

    internal static CreatorDocument Import(byte[] cardBytes, string name)
    {
        RosterCard.CreatorCardSnapshot snapshot = RosterCard.ReadCreator(cardBytes, name, Fields);
        byte[] native = snapshot.Member.NativeCard!;
        byte[] imported = snapshot.Member.ImportedCardData ?? native;
        IReadOnlyList<AauCardStyle> styles = AauCardMetadata.ReadStyles(imported);
        byte[] projectionBase = styles.Count > 1 ? RosterCard.CreateStyleProjectionBase(native, CreatorPhotoImage.BlankPreview()) : [];

        return new CreatorDocument
        {
            Family = snapshot.Member.Family,
            Given = snapshot.Member.Given,
            EmbedCharacterAssets = AauCardEnvelope.HasEmbeddedAssets(imported),
            Cover = snapshot.Cover,
            Portrait = snapshot.Portrait,
            Description = snapshot.Description,
            _defaultLook = ReadLook(snapshot, imported),
            _alternateStyles = styles.Skip(1).Select(ImportStyle).ToArray(),
            _importedAssets = new Lazy<CharacterEmbeddedAsset[]>(ReadEmbeddedAssets),
            _importedPrograms = new Lazy<AauModuleCardData>(ReadPrograms)
        };

        CreatorStyle ImportStyle(AauCardStyle style) => ReadStyle(imported, projectionBase, style);

        CharacterEmbeddedAsset[] ReadEmbeddedAssets()
        {
            if (!AauCardEnvelope.HasEmbeddedAssets(imported))
                return [];

            var overrides = CardModelOverrides.Read(imported, RosterCard.PreviewLength(imported));

            return overrides?.EmbeddedAssets().ToArray() ?? [];
        }

        AauModuleCardData ReadPrograms() => AauCardMetadata.ReadEditablePrograms(imported);
    }

    internal static void ValidateOverwrite(byte[] card)
    {
        RosterCard.NativeCardLayout layout = RosterCard.ReadLayout(card);
        IReadOnlyList<AauCardStyle> styles = AauCardMetadata.ReadStyles(card);

        if (styles.Count < 2)
            return;

        byte[] native = layout.Version == RosterCard.NativeVersion.V103 ? card : RosterCard.UpgradeNative(card.AsSpan(0, layout.PreviewBytes + layout.NativeBytes), layout);
        byte[] projectionBase = RosterCard.CreateStyleProjectionBase(native, CreatorPhotoImage.BlankPreview());

        for (var index = 1; index < styles.Count; index++)
        {
            byte[] projection = AauCardMetadata.ProjectStyleCard(card, projectionBase, styles[index]);
            RosterCard.ReadLayout(projection);
        }
    }

    internal RosterMember ToMember(string filename = "") => ToMember(CurrentLook, filename);

    internal RosterMember ToBaseMember() => ToMember(_defaultLook);

    private RosterMember ToMember(CreatorLook look, string filename = "", bool preview = false)
    {
        if (look.Gender is not (0 or 1) || look.Wardrobe.Length != CharacterAppearanceState.OutfitSlotCount)
            throw new InvalidDataException("Invalid character data.");

        CharacterEmbeddedAsset[] assets = EmbeddedAssets;

        if (look != _defaultLook && _importedAssets?.Value is { Length: > 0 } packed)
            assets = assets.Length == 0
                ? packed
                :
                [
                    .. packed,
                    .. assets
                ];

        var member = new RosterMember(Family, Given, look.Gender, 0, "", filename)
        {
            Wardrobe = look.Wardrobe.ToArray(),
            EditedAauSliders = look.Sliders?.Updated,
            Personality = Personality,
            EditedAauEyes = look.EyeEdits,
            EditedHairHighlight = look.EditedHairHighlight,
            EditedExtraHair = look.EditedExtraHair,
            EditedTan = look.TanEdits,
            EmbeddedAssets = assets
        };

        var values = new Dictionary<string, uint>(StringComparer.Ordinal);

        foreach (RosterCard.CreatorCardField field in Fields)
        {
            if (field.Key != PersonalityField)
                values[field.Key] = GetField(look, field);
        }

        var itemEdits = new Dictionary<CreatorItem, string>();

        foreach ((CreatorItem Item, string Label) item in CreatorPersonality.Items)
        {
            if (EditedItem(item.Item) is not null)
                itemEdits[item.Item] = GetItem(item.Item);
        }

        var snapshot = new RosterCard.CreatorCardSnapshot
        {
            Member = member,
            Description = Description,
            Cover = preview ? RosterCard.CompactPreview : Cover.Length > 0 ? Cover : CreatorPhotoImage.BlankPreview(),
            Portrait = preview ? [] : Portrait,
            Values = values,
            ItemEdits = itemEdits,
            EyeEdits = new NativeEyeTexturePaths(look.EyeEdits?.LeftIris, look.EyeEdits?.Highlight)
        };

        return RosterCard.WriteCreator(snapshot, Fields, look.Card);
    }

    internal ComposedCreatorCard ComposeSavedCard(Func<string, byte[]?> readAsset, Func<string, byte[]?> readPackedIris, byte[]? existingCard, bool packImportedCard)
    {
        RosterCard.ValidateNameLength(Family);
        RosterCard.ValidateNameLength(Given);
        AauCardMetadata.ValidateCardAssets(EmbeddedAssets);
        RosterMember member = ToMember(_defaultLook);
        byte[] native = member.NativeCard!;
        int preview = RosterCard.PreviewLength(native);
        int sourcePreview = ImportedCard.Length == 0 ? 0 : RosterCard.PreviewLength(ImportedCard);
        byte[] baseChunk = AppearanceChunk(_defaultLook);
        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tanComponents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AauCardMetadata? baseMetadata = AddReferences(baseChunk, native);
        IReadOnlyDictionary<string, AauCardMetadata.Blob>? packedAssets = baseMetadata?.Blobs;
        var alternates = new List<AauStyleWrite>(_alternateStyles.Length);
        bool refreshAssets = _defaultLook.HasEditedAssetReferences || MissingPackedHighlight(baseMetadata);

        foreach (CreatorStyle alternate in _alternateStyles)
        {
            byte[] appearanceChunk = AppearanceChunk(alternate.Look);
            RosterMember style = ToMember(alternate.Look);
            byte[] styleCard = style.NativeCard!;
            AauCardMetadata? styleMetadata = AddReferences(appearanceChunk, styleCard);
            alternates.Add(new AauStyleWrite(alternate.Name, AauCardStyle.CaptureNative(styleCard, alternate.PackedNative), appearanceChunk));
            refreshAssets |= alternate.Look.HasEditedAssetReferences || MissingPackedHighlight(styleMetadata);
        }

        byte[] aauChunk = AauCardMetadata.WriteStyles(baseChunk, native, alternates);

        if (_editedPrograms is { } programs)
            aauChunk = AauCardMetadata.WritePrograms(aauChunk, programs);

        ReadOnlySpan<byte> blob = AauCardEnvelope.CompressedAssets(ImportedCard, sourcePreview);
        bool unchangedBlob = EmbedCharacterAssets && !blob.IsEmpty && EmbeddedAssets.Length == 0 && !refreshAssets;

        if (packImportedCard)
        {
            if (tanComponents.Count == 0 && (references.Count == 0 || (unchangedBlob && packedAssets is not null && references.All(packedAssets.ContainsKey))))
                return new ComposedCreatorCard(ImportedCard, []);

            unchangedBlob = false;
        }

        CharacterEmbeddedAsset[] looseAssets = [];

        if (!unchangedBlob)
        {
            var overrides = CardModelOverrides.Read(ImportedCard, sourcePreview);

            if (overrides is null && !blob.IsEmpty)
                throw new InvalidDataException("Could not read embedded AAU assets.");

            overrides ??= new CardModelOverrides();
            IReadOnlySet<string> originalReferences = overrides.ReferencedAssetPaths;
            var assets = new Dictionary<string, CharacterEmbeddedAsset>(StringComparer.OrdinalIgnoreCase);

            if (!blob.IsEmpty)
                foreach (CharacterEmbeddedAsset asset in overrides.EmbeddedAssets())
                    assets[asset.Path] = asset;

            foreach (CharacterEmbeddedAsset asset in EmbeddedAssets)
                assets[asset.Path] = asset;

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

                        if (asset is not null)
                            assets.Add(path, new CharacterEmbeddedAsset(path, asset));
                        else if (!tanComponents.Contains(path) && (packImportedCard || blob.IsEmpty || !originalReferences.Contains(path)))
                            throw new InvalidDataException($"Character asset is missing: {path}");
                    }
                }

                if (packImportedCard && assets.Count == originalAssetCount)
                    return new ComposedCreatorCard(ImportedCard, []);

                if (blob.IsEmpty || assets.Count != originalAssetCount || EmbeddedAssets.Length > 0)
                {
                    AauCardMetadata.AssetBlock block = AauCardMetadata.BuildAssetBlock(aauChunk, assets.Values);
                    aauChunk = block.Chunk;
                    blob = block.Compressed.Span;
                }
            }
            else
            {
                foreach (string path in references)
                {
                    if (!assets.ContainsKey(path) && readPackedIris(path) is { } texture)
                        assets.Add(path, new CharacterEmbeddedAsset(path, texture));
                }

                looseAssets = [.. assets.Values];
                blob = [];
            }
        }

        byte[] finalChunk = AauCardMetadata.CreatorSaveChunk(aauChunk, existingCard) ?? aauChunk;

        return new ComposedCreatorCard(RosterCard.WriteStandalone(native.AsSpan(0, preview), native.AsSpan(preview), finalChunk, blob), looseAssets);

        bool MissingPackedHighlight(AauCardMetadata? metadata) => packedAssets is { Count: > 0 } && metadata is { HairHighlight.Length: > 0 } && !packedAssets.ContainsKey($"{AauCardMetadata.HairHighlightDirectory}/{metadata.HairHighlight}");

        AauCardMetadata? AddReferences(ReadOnlyMemory<byte> chunk, byte[] card)
        {
            NativeEyeTexturePaths eyes = RosterCard.ReadEyeTexturePaths(RosterCard.NativeFields(card));

            return AauCardMetadata.AddReferencedAssetPaths(chunk, CharacterEyeTextures.ReferencedPaths(eyes), new AauCardMetadata.CardAssetReferences(references, tanComponents));
        }
    }

    private static byte[] AppearanceChunk(CreatorLook look)
    {
        int preview = look.Card.Length == 0 ? 0 : RosterCard.PreviewLength(look.Card);
        ReadOnlyMemory<byte> chunk = AauCardEnvelope.AauChunkMemory(look.Card, preview);

        if (look.Sliders is { } sliders)
            chunk = AauCardMetadata.WriteSliders(chunk, sliders.Updated);

        if (look.TanEdits != default)
            chunk = AauCardMetadata.WriteTan(chunk, look.TanEdits);

        if (look.EditedExtraHair is { } extraHair)
            chunk = AauCardMetadata.WriteExtraHair(chunk, extraHair);

        return look.EyeEdits is not null || look.EditedHairHighlight is not null ? AauCardMetadata.WriteNamedTextures(chunk, look.EyeEdits, look.EditedHairHighlight) : chunk.ToArray();
    }
}