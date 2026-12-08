using System.Collections.Immutable;
using System.Runtime.InteropServices;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Textures;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;
using AAReborn.Storage.Cards;
using AAReborn.Storage.Installation;
using System.Buffers.Binary;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private ImmutableArray<SkinDecal> _importedDecals = [];
    private IReadOnlyDictionary<int, AauExtraHair[]>? _importedExtraHair;

    internal ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? EditedExtraHair => CurrentLook.EditedExtraHair;

    private AauExtraHair[] ImportedExtraHair(int part)
    {
        ReadImportedEyesAndHair();
        return _importedExtraHair?.GetValueOrDefault(part) ?? [];
    }

    internal IReadOnlyList<AauExtraHair> ExtraHair(int part)
    {
        return EditedExtraHair is { } edits && edits.TryGetValue(part, out var layers) ? layers : ImportedExtraHair(part);
    }

    internal void SetExtraHair(int part, int index, AauExtraHair? piece)
    {
        if ((uint)part >= ExtendedHairSlots.Count)
            throw new ArgumentOutOfRangeException(nameof(part));

        var imported = ImportedExtraHair(part);
        var edits = EditedExtraHair ?? ImmutableDictionary<int, ImmutableArray<AauExtraHair>>.Empty;
        var layers = edits.TryGetValue(part, out var edited) ? edited : ImmutableCollectionsMarshal.AsImmutableArray(imported);
        if (piece is null)
            layers = layers.RemoveAt(index);
        else if (index == layers.Length)
            layers = layers.Add(piece);
        else if (layers[index] != piece)
            layers = layers.SetItem(index, piece);
        else
            return;

        edits = layers.AsSpan().SequenceEqual(imported) ? edits.Remove(part) : edits.SetItem(part, layers);
        CurrentLook.EditedExtraHair = edits.IsEmpty ? null : edits;
    }

    private static bool SameExtraHair(ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? first, ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? second)
    {
        if (ReferenceEquals(first, second))
            return true;
        if (first is null || second is null || first.Count != second.Count)
            return false;

        foreach (var (part, layers) in first)
            if (!second.TryGetValue(part, out var other) || (layers != other && !layers.AsSpan().SequenceEqual(other.AsSpan())))
                return false;

        return true;
    }

    private static ImmutableDictionary<HairPieceIndex, int>? SavedExtendedHairPieces(CreatorLook look)
    {
        if (look.EditedExtraHair is not { } edits)
            return look.ImportedExtendedHairPieces;

        var selections = look.ImportedExtendedHairPieces?.ToBuilder();
        if (look.ImportedExtendedHairPieces is { } imported)
            foreach (var piece in imported.Keys)
                if (edits.ContainsKey(piece.Part))
                    selections!.Remove(piece);

        foreach (var (part, layers) in edits)
        {
            for (int index = 0; index < layers.Length; index++)
            {
                int slot = layers[index].Slot;
                if (slot <= byte.MaxValue)
                    continue;

                selections ??= ImmutableDictionary.CreateBuilder<HairPieceIndex, int>();
                selections.Add(new(part, index), slot);
            }
        }

        return selections is { Count: > 0 } ? selections.ToImmutable() : null;
    }

    internal ImmutableArray<CharacterAccessory> Accessories => CurrentLook.Accessories;

    internal ImmutableArray<SkinDecal> Decals
    {
        get => Appearance?.Decals ?? [];
        set
        {
            Appearance = (Appearance ?? new CharacterAppearanceSettings()) with { Decals = value };
        }
    }

    internal CharacterEmbeddedAsset? EmbeddedDecal(string source)
    {
        if (EmbeddedAssets.Length == 0 && !RosterCard.HasEmbeddedAssets(ImportedCard))
            return null;

        string path = "override/" + source;
        if (SkinDecalCatalog.InstallationPath(path) is { } installed && Assets.Files.FileExists(installed))
            return null;

        foreach (var asset in EmbeddedAssets)
            if (asset.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
                return asset;
        foreach (var asset in _importedAssets?.Value ?? [])
            if (asset.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
                return asset;

        return null;
    }

    internal void AddAccessory(CharacterAccessory accessory, int? index = null)
    {
        CurrentLook.Accessories = CurrentLook.Accessories.Insert(index ?? CurrentLook.Accessories.Length, accessory);
    }

    internal void SetAccessory(int index, CharacterAccessory accessory)
    {
        CurrentLook.Accessories = CurrentLook.Accessories.SetItem(index, accessory);
    }

    internal void RemoveAccessory(int index)
    {
        CurrentLook.Accessories = CurrentLook.Accessories.RemoveAt(index);
    }

    public bool EmbedCharacterAssets
    {
        get; set;
    }

    public CharacterEmbeddedAsset[] EmbeddedAssets
    {
        get; set;
    } = [];

    public CharacterAppearanceSettings? Appearance
    {
        get;
        set;
    }

    internal AauTanEdits EditedTan => CurrentLook.TanEdits;

    internal readonly record struct TanSelection(string Name, uint Color);

    internal TanSelection CurrentTan()
    {
        var metadata = AppearanceCard.Length == 0 ? null : AauCardMetadata.Read(AppearanceCard, RosterCard.PreviewLength(AppearanceCard), loadAssets: false);

        return new(CurrentLook.TanEdits.Name ?? metadata?.Tan ?? "", CurrentLook.TanEdits.Color ?? (metadata is { HasTanColor: true } ? metadata.TanColor : CardModelOverrides.DefaultTanColor));
    }

    internal void SetTanPattern(string name, int nativeSlot)
    {
        CurrentLook.TanEdits = CurrentLook.TanEdits with { Name = name };
        Set("tanType", (uint)nativeSlot);
    }

    internal void SetTanColor(uint color)
    {
        CurrentLook.TanEdits = CurrentLook.TanEdits with { Color = color };
    }

    internal void AddCustomTans(List<CreatorCatalog.Choice> choices, string selectedName)
    {
        const string folder = "override/tan";
        var sets = new SortedDictionary<string, SortedDictionary<int, CreatorCatalog.TanMask>>(StringComparer.OrdinalIgnoreCase);
        string directory = CharacterCardAssets.AssetPath(Assets.DataDirectory, folder);
        foreach (string path in Assets.Files.DirectoriesIn(directory))
        {
            string name = Path.GetFileName(path);
            foreach (string file in Assets.Files.FilesIn(path))
                AddMask($"{folder}/{name}/{Path.GetFileName(file)}", null);
        }

        if (RosterCard.HasEmbeddedAssets(ImportedCard))
        {
            var metadata = AauCardMetadata.Read(ImportedCard, RosterCard.PreviewLength(ImportedCard), loadAssets: false);
            if (metadata is not null && metadata.Blobs.Keys.Any(MissingTanMask))
            {
                var packed = CardModelOverrides.Read(ImportedCard, RosterCard.PreviewLength(ImportedCard));
                if (packed is not null)
                    foreach (var asset in packed.EmbeddedAssets(folder))
                        if (MissingTanMask(asset.Path))
                            AddMask(asset.Path, asset);
            }
        }
        foreach (var asset in EmbeddedAssets)
            AddMask(asset.Path, asset);

        if (selectedName.Length > 0)
            sets.TryAdd(selectedName, []);
        int id = byte.MaxValue + 1;
        foreach (var (name, components) in sets)
            choices.Add(new(id++, name) { FileName = $"{folder}/{name}", TanMasks = [.. components.Values], IsEmpty = components.Count == 0 });

        bool MissingTanMask(string path)
        {
            if (!path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))
                return false;

            string name = Path.GetFileName(Path.GetDirectoryName(path)) ?? "";
            return !sets.TryGetValue(name, out var components) || !components.Values.Any(mask => mask.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        }

        void AddMask(string path, CharacterEmbeddedAsset? asset)
        {
            if (!path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))
                return;

            var relative = path.AsSpan(folder.Length + 1);
            int slash = relative.IndexOf('/');
            if (slash <= 0)
                return;

            var file = relative[(slash + 1)..];
            if (file.Length < 3 || file[0] != '0' || file[1] < '0' || file[1] >= '0' + AauCardMetadata.TanComponentCount)
                return;

            int priority = CharacterTextureFormat.ExtensionPriority(file[2..]);
            if (priority == CharacterTextureFormat.Extensions.Length)
                return;

            string name = relative[..slash].ToString();
            if (!sets.TryGetValue(name, out var components))
                sets.Add(name, components = []);
            int component = file[1] - '0';
            if (!components.TryGetValue(component, out var previous) || priority <= CharacterTextureFormat.ExtensionPriority(Path.GetExtension(previous.Path.AsSpan())))
                components[component] = new(path, asset);
        }
    }

    internal IReadOnlyList<AauFileOverride> AauFileRules()
    {
        if (AppearanceCard.Length == 0)
            return [];

        return AauCardMetadata.Read(AppearanceCard, RosterCard.PreviewLength(AppearanceCard), loadAssets: false)?.ImportedFileOverrides ?? [];
    }

    internal void UpdateAauFileRules(AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        CurrentLook.Card = AauCardMetadata.RewriteFileRules(AppearanceCard, kind, rules);
        CurrentLook.FileRulesEdited = true;
    }

    internal IReadOnlyList<AauModelRule> ModelRules()
    {
        return AauCardMetadata.ReadModelRules(AppearanceCard);
    }

    internal int EditModelRule(int index, AauModelRule? rule)
    {
        var edit = AauCardMetadata.EditModelRule(AppearanceCard, index, rule);
        CurrentLook.Card = edit.Card;
        return edit.Index;
    }

    internal void EditModelTransform(int index, AauModelRule updated, string? counterpart)
    {
        CurrentLook.Card = counterpart is null
            ? AauCardMetadata.EditModelRule(AppearanceCard, index, updated).Card
            : AauCardMetadata.EditPairedModelTransform(AppearanceCard, index, updated.Transform, counterpart);
    }

    internal void ValidateOverrideFile(AauFileOverride rule)
    {
        if (rule.Kind == AauFileOverrideKind.ArchiveRedirect)
            return;

        string relative = AauCardMetadata.NormalizeAssetPath("override/" + rule.OutputPath);
        string path = CharacterCardAssets.AssetPath(Assets.Files.DataDirectory, relative);
        bool bitmap = false;
        if (rule.Kind == AauFileOverrideKind.TextureReplacement)
        {
            if (!CharacterTextureFormat.IsSupported(relative))
                throw new InvalidDataException("Choose a PNG, JPEG, WebP, BMP, TGA, or DDS texture.");
            bitmap = Path.GetExtension(relative.AsSpan()).Equals(".bmp", StringComparison.OrdinalIgnoreCase);
        }
        if (Assets.Files.FileExists(path))
        {
            if (bitmap)
            {
                using var stream = Assets.Files.OpenRead(path);
                Span<byte> header = stackalloc byte[6];
                stream.ReadExactly(header);
                ValidateBitmap(header, stream.Length);
            }
            return;
        }
        var embedded = Array.Find(EmbeddedAssets, Matches) ?? Array.Find(_importedAssets?.Value ?? [], Matches);
        if (embedded is null)
            throw new FileNotFoundException($"Override file not found: {rule.OutputPath}");
        if (bitmap)
            ValidateBitmap(embedded.Bytes, embedded.Bytes.Length);

        bool Matches(CharacterEmbeddedAsset asset)
        {
            return asset.Path.Equals(relative, StringComparison.OrdinalIgnoreCase);
        }

        static void ValidateBitmap(ReadOnlySpan<byte> header, long length)
        {
            if (header.Length < 6 || !header.StartsWith("BM"u8) || BinaryPrimitives.ReadUInt32LittleEndian(header[2..]) != length)
                throw new InvalidDataException("Invalid override bitmap.");
        }
    }

    internal void CopyOutfit(WardrobeSlot sourceSlot, WardrobeSlot destination)
    {
        Wardrobe[(int)destination] = Wardrobe[(int)sourceSlot];
        if (Appearance is { AdditionalOutfits.IsEmpty: false } appearance)
            Appearance = appearance.WithOutfits(destination, appearance.OutfitsFor(sourceSlot));
        if (Appearance?.MeshVisibility is not { } rules)
        {
            return;
        }

        var remaining = rules.Where(
            rule => rule.UseCase != destination);
        var copied = rules.Where(
            rule => rule.UseCase == sourceSlot).Select(
            rule => rule with { UseCase = destination });
        var visibility = remaining.Concat(copied).ToArray();
        Appearance = Appearance with
        {
            MeshVisibility = visibility.Length == 0 ? null : visibility
        };
    }

    internal bool? GetMeshVisibility(CharacterMeshPart part, WardrobeSlot useCase)
    {
        return Appearance?.MeshOverride(useCase, part);
    }

    internal void AddOutfit(WardrobeSlot slot, OriginalWardrobeCatalog.Style style)
    {
        var appearance = Appearance ?? new CharacterAppearanceSettings();
        var palette = OriginalWardrobeCatalog.DefaultPalette(Gender == 0, style.Id, Assets.Instance.ReadOptionalMember, Assets.Instance.ReadRegisteredMember) ?? Wardrobe[(int)slot].Palette;
        Appearance = appearance.WithOutfits(slot, appearance.OutfitsFor(slot).Add(new(style.Id, palette, []) { Garments = OutfitGarments.ForStyle(style) }));
    }

    internal void RemoveOutfit(WardrobeSlot slot, int outfitIndex)
    {
        Appearance = Appearance!.WithOutfits(slot, Appearance.OutfitsFor(slot).RemoveAt(outfitIndex - 1));
    }

    internal void SetOutfitGarments(WardrobeSlot slot, int outfitIndex, OutfitGarments garments)
    {
        if (outfitIndex == 0)
        {
            var outfit = Wardrobe[(int)slot];
            if (outfit.Garments != garments)
                Wardrobe[(int)slot] = outfit with { Garments = garments };

            return;
        }

        var outfits = Appearance!.OutfitsFor(slot);
        var added = outfits[outfitIndex - 1];
        if (added.Garments != garments)
            Appearance = Appearance.WithOutfits(slot, outfits.SetItem(outfitIndex - 1, added with { Garments = garments }));
    }

    internal ImmutableArray<uint> OutfitPalette(WardrobeSlot slot, int outfitIndex)
    {
        return outfitIndex == 0 ? Wardrobe[(int)slot].Palette : Appearance!.OutfitsFor(slot)[outfitIndex - 1].Palette;
    }

    internal void SetOutfitColor(WardrobeSlot slot, int outfitIndex, int part, uint rgb)
    {
        SetPackedOutfitColor(slot, outfitIndex, part, WardrobeOutfit.ReplaceRgb(OutfitPalette(slot, outfitIndex)[part], rgb));
    }

    private const int PaletteAlphaShift = 24;

    internal byte PantyhoseOpacity(WardrobeSlot slot, int outfitIndex)
    {
        return (byte)(OutfitPalette(slot, outfitIndex)[(int)GarmentPart.Socks] >> PaletteAlphaShift);
    }

    internal void SetPantyhoseOpacity(WardrobeSlot slot, int outfitIndex, byte opacity)
    {
        uint socks = OutfitPalette(slot, outfitIndex)[(int)GarmentPart.Socks];
        SetPackedOutfitColor(slot, outfitIndex, (int)GarmentPart.Socks, WardrobeOutfit.ReplaceRgb((uint)opacity << PaletteAlphaShift, socks));
    }

    private void SetPackedOutfitColor(WardrobeSlot slot, int outfitIndex, int part, uint packed)
    {
        if (outfitIndex == 0)
        {
            Wardrobe[(int)slot] = Wardrobe[(int)slot].WithColor(part, packed);
            return;
        }

        var outfits = Appearance!.OutfitsFor(slot);
        var outfit = outfits[outfitIndex - 1];
        if (packed != outfit.Palette[part])
            Appearance = Appearance.WithOutfits(slot, outfits.SetItem(outfitIndex - 1, outfit with { Palette = outfit.Palette.SetItem(part, packed) }));
    }

    internal void SetMeshVisibility(CharacterMeshPart part, WardrobeSlot useCase, bool visible)
    {
        if (GetMeshVisibility(part, useCase) == visible)
        {
            return;
        }
        var currentAppearance = Appearance ?? new CharacterAppearanceSettings();
        if (part.OutfitIndex != 0)
        {
            var outfits = currentAppearance.OutfitsFor(useCase);
            var outfit = outfits[part.OutfitIndex - 1];
            var updated = new CharacterMeshVisibilityOverride(part.Model, part.Path, visible);
            var rules = outfit.MeshVisibility;
            int index = rules.Length - 1;
            while (index >= 0 && !rules[index].Matches(part.Model, part.Path))
                index--;
            var selection = index < 0 ? rules.Add(updated) : rules.SetItem(index, updated);
            Appearance = currentAppearance.WithOutfits(useCase, outfits.SetItem(part.OutfitIndex - 1, outfit with { MeshVisibility = selection }));
            return;
        }

        var baseRules = currentAppearance.MeshVisibility?.Where(
            rule => rule.UseCase != useCase || !rule.Model.Equals(part.Model, StringComparison.OrdinalIgnoreCase) || rule.Frame != part.Path).ToList() ?? [];
        baseRules.Add(new CharacterMeshVisibilityOverride(part.Model, part.Path, visible) { UseCase = useCase });
        Appearance = currentAppearance with
        {
            MeshVisibility = baseRules.ToArray()
        };
    }

    internal void ResetMeshVisibility(string model, WardrobeSlot useCase, int outfitIndex = 0)
    {
        if (outfitIndex != 0)
        {
            var outfits = Appearance!.OutfitsFor(useCase);
            var outfit = outfits[outfitIndex - 1];
            var selection = outfit.MeshVisibility.RemoveAll(rule => rule.Model.Equals(model, StringComparison.OrdinalIgnoreCase));
            if (selection != outfit.MeshVisibility)
                Appearance = Appearance.WithOutfits(useCase, outfits.SetItem(outfitIndex - 1, outfit with { MeshVisibility = selection }));
            return;
        }

        if (Appearance?.MeshVisibility is not { } currentVisibility)
        {
            return;
        }
        var remaining = currentVisibility.Where(
            rule => rule.UseCase != useCase || !rule.Model.Equals(model, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (remaining.Length == currentVisibility.Length)
        {
            return;
        }
        Appearance = Appearance with
        {
            MeshVisibility = remaining.Length == 0 ? null : remaining
        };
    }
}
