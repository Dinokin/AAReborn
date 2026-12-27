using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Textures;
using AAReborn.Storage.Cards;
using AAReborn.Storage.Installation;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
    private IReadOnlyDictionary<int, AauExtraHair[]>? _importedExtraHair;

    internal ImmutableDictionary<int, ImmutableArray<AauExtraHair>>? EditedExtraHair => CurrentLook.EditedExtraHair;

    public bool EmbedCharacterAssets { get; set; }

    public CharacterEmbeddedAsset[] EmbeddedAssets { get; set; } = [];

    internal AauTanEdits EditedTan => CurrentLook.TanEdits;

    private AauExtraHair[] ImportedExtraHair(int part)
    {
        ReadImportedEyesAndHair();

        return _importedExtraHair?.GetValueOrDefault(part) ?? [];
    }

    internal IReadOnlyList<AauExtraHair> ExtraHair(int part) => EditedExtraHair is { } edits && edits.TryGetValue(part, out ImmutableArray<AauExtraHair> layers) ? layers : ImportedExtraHair(part);

    internal void AddExtraHair(int part, int slot)
    {
        const byte neutralAdjustment = 50;
        SetExtraHair(part, ExtraHair(part).Count, new AauExtraHair(checked((byte)slot), 0, neutralAdjustment));
    }

    internal void SetExtraHair(int part, int index, AauExtraHair? piece)
    {
        if ((uint)part >= AauExtraHair.PartCount)
            throw new ArgumentOutOfRangeException(nameof(part));

        AauExtraHair[] imported = ImportedExtraHair(part);
        ImmutableDictionary<int, ImmutableArray<AauExtraHair>> edits = EditedExtraHair ?? ImmutableDictionary<int, ImmutableArray<AauExtraHair>>.Empty;
        ImmutableArray<AauExtraHair> layers = edits.TryGetValue(part, out ImmutableArray<AauExtraHair> edited) ? edited : ImmutableCollectionsMarshal.AsImmutableArray(imported);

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

        foreach ((int part, ImmutableArray<AauExtraHair> layers) in first)
        {
            if (!second.TryGetValue(part, out ImmutableArray<AauExtraHair> other) || (layers != other && !layers.AsSpan().SequenceEqual(other.AsSpan())))
                return false;
        }

        return true;
    }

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
        string directory = CharacterCardAssets.AssetPath(Assets.DataDirectory, folder);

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

    internal IReadOnlyList<AauFileOverride> AauFileRules()
    {
        if (AppearanceCard.Length == 0)
            return [];

        return AauCardMetadata.Read(AppearanceCard, RosterCard.PreviewLength(AppearanceCard), false)?.ImportedFileOverrides ?? [];
    }

    internal void UpdateAauFileRules(AauFileOverrideKind kind, IReadOnlyList<AauFileOverride> rules)
    {
        CurrentLook.Card = AauCardMetadata.RewriteFileRules(AppearanceCard, kind, rules);
        CurrentLook.FileRulesEdited = true;
    }

    internal IReadOnlyList<AauModelRule> ModelRules() => AauCardMetadata.ReadModelRules(AppearanceCard);

    internal int EditModelRule(int index, AauModelRule? rule)
    {
        AauCardMetadata.ModelRuleEdit edit = AauCardMetadata.EditModelRule(AppearanceCard, index, rule);
        CurrentLook.Card = edit.Card;

        return edit.Index;
    }

    internal AauCardMetadata.CounterpartChange? EditModelTransform(int index, AauModelRule updated, string? counterpart)
    {
        if (counterpart is null)
        {
            EditModelRule(index, updated);

            return null;
        }

        AauCardMetadata.PairedTransformEdit edit = AauCardMetadata.EditPairedModelTransform(AppearanceCard, index, updated.Transform, counterpart);
        CurrentLook.Card = edit.Card;

        return edit.Counterpart;
    }

    internal void ValidateOverrideFile(AauFileOverride rule)
    {
        if (rule.Kind == AauFileOverrideKind.ArchiveRedirect)
            return;

        string relative = AauCardMetadata.NormalizeAssetPath("override/" + rule.OutputPath);
        string path = CharacterCardAssets.AssetPath(Assets.Files.DataDirectory, relative);
        var bitmap = false;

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
                using FileStream stream = Assets.Files.OpenRead(path);
                Span<byte> header = stackalloc byte[6];
                stream.ReadExactly(header);
                ValidateBitmap(header, stream.Length);
            }

            return;
        }

        CharacterEmbeddedAsset? embedded = Array.Find(EmbeddedAssets, Matches) ?? Array.Find(_importedAssets?.Value ?? [], Matches);

        if (embedded is null)
            throw new FileNotFoundException($"Override file not found: {rule.OutputPath}");

        if (bitmap)
            ValidateBitmap(embedded.Bytes, embedded.Bytes.Length);

        bool Matches(CharacterEmbeddedAsset asset) => asset.Path.Equals(relative, StringComparison.OrdinalIgnoreCase);

        static void ValidateBitmap(ReadOnlySpan<byte> header, long length)
        {
            if (header.Length < 6 || !header.StartsWith("BM"u8) || BinaryPrimitives.ReadUInt32LittleEndian(header[2..]) != length)
                throw new InvalidDataException("Invalid override bitmap.");
        }
    }

    internal void CopyOutfit(WardrobeSlot sourceSlot, WardrobeSlot destination)
    {
        Wardrobe[(int)destination] = Wardrobe[(int)sourceSlot];
    }

    internal void SelectOutfitStyle(WardrobeSlot slot, OriginalWardrobeCatalog.Style style)
    {
        Wardrobe[(int)slot] = Wardrobe[(int)slot].SelectStyle(style);
    }

    internal void SetOutfitPattern(WardrobeSlot slot, bool skirt, WardrobePattern pattern)
    {
        Wardrobe[(int)slot] = Wardrobe[(int)slot].WithPattern(skirt, pattern);
    }

    internal void SetOutfitGarments(WardrobeSlot slot, OutfitGarments garments)
    {
        Wardrobe[(int)slot] = Wardrobe[(int)slot] with
        {
            Garments = garments
        };
    }

    internal ImmutableArray<uint> OutfitPalette(WardrobeSlot slot) => Wardrobe[(int)slot].Palette;

    internal void SetOutfitColor(WardrobeSlot slot, int part, uint rgb)
    {
        Wardrobe[(int)slot] = Wardrobe[(int)slot].WithRgb(part, rgb);
    }

    internal byte PantyhoseOpacity(WardrobeSlot slot) => Wardrobe[(int)slot].PantyhoseOpacity;

    internal void SetPantyhoseOpacity(WardrobeSlot slot, byte opacity)
    {
        Wardrobe[(int)slot] = Wardrobe[(int)slot].WithPantyhoseOpacity(opacity);
    }

    internal readonly record struct TanSelection(string Name, uint Color);
}