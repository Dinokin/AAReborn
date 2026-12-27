using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Textures;
using AAReborn.Storage.Cards;

namespace AAReborn.Characters.Creator;

internal sealed partial class CreatorDocument
{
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
        string path = CharacterAssetFiles.AssetPath(Assets.Files.DataDirectory, relative);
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
                Span<byte> header = stackalloc byte[CharacterBitmap.SignatureAndSizeBytes];
                stream.ReadExactly(header);
                CharacterBitmap.ValidateOverrideHeader(header, stream.Length);
            }

            return;
        }

        CharacterEmbeddedAsset? embedded = Array.Find(EmbeddedAssets, Matches) ?? Array.Find(_importedAssets?.Value ?? [], Matches);

        if (embedded is null)
            throw new FileNotFoundException($"Override file not found: {rule.OutputPath}");

        if (bitmap)
            CharacterBitmap.ValidateOverrideHeader(embedded.Bytes, embedded.Bytes.Length);

        bool Matches(CharacterEmbeddedAsset asset) => asset.Path.Equals(relative, StringComparison.OrdinalIgnoreCase);
    }
}