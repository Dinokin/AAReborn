using System.Runtime.CompilerServices;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const string Maker = "jg2e01_00_00";
    private const string Clothing = "jg2p01_00_00";

    private static readonly ConditionalWeakTable<byte[], OriginalHairCatalog.Row?[]> StockHair = new();

    private static XxModel ReadModel(string name, CardModelOverrides? overrides)
    {
        AssetFile? file = ReadModelAsset(Maker, name, null, overrides);

        return ParseModelAsset(name, file, overrides);
    }

    private static XxModel? ReadSkirtModel(int style, int figure, CardModelOverrides? overrides, XxModel? current = null)
    {
        string name = FormattableString.Invariant($"A02_{style:D2}_00_{figure:D2}.xx");

        if (current?.Name == name)
            return current;

        if (ReadModelAsset(style == 0 ? Maker : Clothing, name, "jg2p01_", overrides) is not { } file)
            return null;

        // Native clothing loads resolve A02 by style and figure. Skirtless outfits can supply an empty model.
        XxModel model = ParseModelAsset(name, file, overrides);

        return Frames(model.Root).Any(static frame => frame.Surfaces.Length != 0) ? model : null;
    }

    internal static byte[]? ReadModelBytes(string pack, string name, string? registry, CardModelOverrides? overrides) => ReadModelAsset(pack, name, registry, overrides)?.Bytes;

    private static bool ReportedMissingRedirect(CardModelOverrides overrides, string pack, string name)
    {
        ArchiveMember resolved = overrides.ResolveArchive(pack, name);

        if (resolved.Pack.Equals(pack, StringComparison.OrdinalIgnoreCase) && resolved.Member.Equals(name, StringComparison.OrdinalIgnoreCase))
            return false;

        if (resolved.Pack.Length != 0 && resolved.Member.Length != 0)
            Assets.Instance.ReportMissingAsset(resolved.Member, resolved.Pack);

        return true;
    }

    private static AssetFile? ReadModelAsset(string pack, string name, string? registry, CardModelOverrides? overrides)
    {
        AssetFile? file = ReadModelMember(pack, name, overrides, registry is not null);

        if (file is not null || registry is null)
            return file;

        if (overrides is not null && ReportedMissingRedirect(overrides, pack, name))
            return null;

        foreach (string candidate in Assets.Instance.MemberPacks(registry, name))
        {
            if (ReadModelMember(candidate, name, overrides, true) is { } member)
                return member;
        }

        Assets.Instance.ReportMissingAsset(name, pack);

        return null;
    }

    private static AssetFile? ReadModelMember(string archive, string name, CardModelOverrides? overrides, bool optional)
    {
        if (overrides is not null)
            return overrides.ReadArchive(archive, name, optional);

        return Assets.Instance.ReadSharedMember(archive, name, optional) is { } bytes ? new AssetFile(name, bytes) : null;
    }

    private static XxModel ParseModelAsset(string name, AssetFile? file, CardModelOverrides? overrides)
    {
        XxModel model = ParseModel(name, file?.Bytes, overrides);

        return file!.IsReplacement
            ? model with
            {
                IsReplacement = true
            }
            : model;
    }

    internal static XxModel ParseModel(string name, byte[]? modelBytes, CardModelOverrides? overrides = null)
    {
        if (modelBytes is null)
        {
            var missingModelMessage = $"Missing character model '{name}'.";

            throw new InvalidDataException(missingModelMessage);
        }

        try
        {
            return Assets.Instance.ReadModel(modelBytes, overrides, name);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            var modelParseMessage = $"Could not read character model '{name}'. {error.Message}";

            throw new InvalidDataException(modelParseMessage, error);
        }
    }

    private static OriginalHairCatalog.Row?[] IndexStockHair(byte[] bytes)
    {
        var rows = new OriginalHairCatalog.Row?[byte.MaxValue + 1];

        foreach (OriginalHairCatalog.Row row in OriginalHairCatalog.Stock(bytes))
            rows[row.Id] = row;

        return rows;
    }

    internal static HairPart? ReadHair(HairKey key, CardModelOverrides? overrides, bool lowDetail = false, CampusResources? resources = null)
    {
        return ReadSlot(key.Slot);

        HairPart? ReadSlot(int slot)
        {
            if (slot <= byte.MaxValue)
            {
                if (OriginalHairCatalog.ReadStock(key.Part) is not { } stock)
                    return null;

                if (slot >= 0 && StockHair.GetValue(stock, IndexStockHair)[slot] is { } row && ReadPart(row.Archive, row.Model, row.Motion, slot == 0) is { } part)
                    return part;
            }

            if (slot == 0)
                return null;

            foreach (OriginalHairCatalog.Row row in OriginalHairCatalog.Extensions(key.Part))
            {
                if (row.Id == slot && ReadPart(row.Archive, row.Model, row.Motion) is { } part)
                    return part;
            }

            return null;
        }

        HairPart? ReadPart(string archive, string template, string motionTemplate, bool optional = false)
        {
            string archiveDetailSuffix = lowDetail ? "l" : "";
            string pack = archive.Replace("%s", archiveDetailSuffix, StringComparison.Ordinal);
            FormattableString flipSuffixFormat = $"{key.Flip:D2}";
            string flipSuffix = FormattableString.Invariant(flipSuffixFormat);
            string modelPrefix = lowDetail ? "L" : "AS";
            string name = template.Replace("%s", modelPrefix, StringComparison.Ordinal).Replace("%02d", flipSuffix, StringComparison.Ordinal);
            AssetFile? hair = ReadModelMember(pack, name, overrides, optional);

            if (hair is null)
                return null;

            XxModel hairModel = ParseModelAsset(name, hair, overrides);

            if (lowDetail)
                return new HairPart(hairModel, null)
                {
                    Kys = ReadModelBytes(pack, Path.ChangeExtension(name, ".kys"), null, overrides)
                };

            string motionName = motionTemplate.Replace("%s", "", StringComparison.Ordinal).Replace("%02d", flipSuffix, StringComparison.Ordinal);
            byte[]? motion = motionName.EndsWith(".xa", StringComparison.OrdinalIgnoreCase) ? overrides is null ? Assets.Instance.ReadSharedMember(pack, motionName) : overrides.ReadArchive(pack, motionName)?.Bytes : null;

            return new HairPart(hairModel, motion, ReadPhysics(pack, Path.ChangeExtension(name, ".bps"), resources, overrides));
        }
    }

    private static XxModel ReadSkeleton(string prefix, int height, CampusResources? resources, CardModelOverrides? overrides)
    {
        string name = FormattableString.Invariant($"{prefix}_00_{height:D2}_00h.xx");

        return resources is not null && overrides is null ? resources.StockSkeleton(name) : ReadModel(name, overrides);
    }

    private static BodyAsset ReadBodyAsset(BodyModelKey key, CardModelOverrides? overrides)
    {
        (string prefix, int height, int slot, int variant) = key;
        string archive = variant == 0 ? Maker : Clothing;
        string name = FormattableString.Invariant($"{prefix}_{slot:D2}_{height:D2}_{variant:D2}.xx");
        AssetFile? file = ReadModelAsset(archive, name, "jg2p01_", overrides);

        if (file is not null)
            return new BodyAsset(slot, name, file);

        name = FormattableString.Invariant($"{prefix}_00_{height:D2}_{variant:D2}.xx");

        return new BodyAsset(0, name, ReadModelAsset(archive, name, "jg2p01_", overrides));
    }

    private static BpsModel? ReadPhysics(string pack, string name, CampusResources? resources, CardModelOverrides? overrides)
    {
        if (ReadModelBytes(pack, name, null, overrides) is not { } physicsBytes)
            return null;

        try
        {
            return resources?.Physics.GetValue(physicsBytes, BpsModel.Read) ?? BpsModel.Read(physicsBytes);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            var physicsLoadWarning = $"Could not load character physics '{name}'. {error.Message}";
            Assets.Log?.Warn(physicsLoadWarning);

            return null;
        }
    }

    internal readonly record struct HairKey(int Part, int Slot, byte Flip)
    {
        internal static HairKey FromPiece(int part, AauExtraHair piece) => new(part, piece.Slot, piece.Flip);

        internal static HairKey FromCard(ReadOnlySpan<byte> fields, int part)
        {
            byte nativeSlot = fields[OriginalCardFields.Hair0 + part];

            return new HairKey(part, nativeSlot, fields[OriginalCardFields.HairFlip0 + part]);
        }
    }

    internal readonly record struct BodyModelKey(string Prefix, int Height, int Slot, int Variant)
    {
        internal bool Male => Prefix == "S00";
    }

    internal readonly record struct BodyAsset(int Slot, string Name, AssetFile? File);

    internal readonly record struct HairPart(XxModel Model, byte[]? Motion, BpsModel? Physics = null)
    {
        internal byte[]? Kys { get; init; }
        internal byte SampledLength { get; init; }
        internal IReadOnlyDictionary<string, Transform3D>? SampledPose { get; init; }
    }
}