using System.Collections.Immutable;
using AAReborn.Characters.Appearance;
using AAReborn.Poser;

namespace AAReborn.Formats.Reborn.Poser;

internal static partial class PoserSceneFormat
{
    private const int OutfitShift = 4;

    private const int ClothingMask = 0b0000_0011;
    private const int OutfitMask = 0b0011_0000;
    private const int BloodMask = 1 << 3;

    private const int MouthLiquidMask = 1 << 6;

    private const int CoverageLow = 1 << 7;
    private const int CoverageHigh = 1 << 2;

    private static void WriteOutfits(BinaryWriter writer, IReadOnlyList<PoserOutfit> presets)
    {
        writer.Write(CheckCount(presets.Count, MaximumItems));

        foreach (PoserOutfit preset in presets)
        {
            writer.Write(preset.Name);
            writer.Write(ClothingPresetFormat.Encode(preset.Outfit, preset.Gender));
        }
    }

    private static PoserOutfit[] ReadOutfits(BinaryReader reader)
    {
        var presets = new PoserOutfit[CheckCount(reader.ReadInt32(), MaximumItems)];
        Span<byte> packed = stackalloc byte[ClothingPresetFormat.FileSize];

        for (var i = 0; i < presets.Length; i++)
        {
            string name = reader.ReadString();
            reader.BaseStream.ReadExactly(packed);
            WardrobeOutfit outfit = ClothingPresetFormat.Decode(packed, packed[0]) ?? throw new InvalidDataException("Invalid outfit.");
            presets[i] = new PoserOutfit(name, packed[0], outfit);
        }

        return presets;
    }

    private static void WriteClothing(BinaryWriter writer, PoserItem item)
    {
        PoserBodyEffects effects = item.BodyEffects;
        writer.Write((byte)((int)effects.UpperBack | ((int)effects.LowerFront << 2) | ((int)effects.LowerBack << 4) | ((int)effects.Head << 6)));
        writer.Write(item.CustomSlot);
        writer.Write(item.OutfitChanges.Count);

        foreach ((int key, OutfitEdits edits) in item.OutfitChanges)
        {
            writer.Write(key);
            writer.Write(edits.Outdoor);
            writer.Write(edits.Garments.HasValue);

            if (edits.Garments is { } garments)
            {
                writer.Write(garments.Socks);
                writer.Write(garments.IndoorShoes);
                writer.Write(garments.OutdoorShoes);
                writer.Write(garments.SkirtLength);
            }

            writer.Write(CheckCount(edits.Meshes.Count, MaximumItems));

            foreach ((string name, bool visible) in edits.Meshes)
            {
                writer.Write(name);
                writer.Write(visible);
            }
        }
    }

    private static PoserItem ReadClothing(BinaryReader reader, PoserItem item, int presets)
    {
        byte regions = reader.ReadByte();
        int slot = reader.ReadInt32();

        if (slot < -1 || slot >= presets)
            throw new InvalidDataException("Missing custom outfit.");

        int available = CharacterAppearanceState.OutfitSlotCount + presets;
        int count = CheckCount(reader.ReadInt32(), available);
        ImmutableDictionary<int, OutfitEdits> changes = ImmutableDictionary<int, OutfitEdits>.Empty;

        for (var i = 0; i < count; i++)
        {
            int key = CheckCount(reader.ReadInt32(), available - 1);
            bool outdoor = reader.ReadBoolean();
            OutfitGarments? garments = reader.ReadBoolean() ? new OutfitGarments(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte()) : null;
            int meshes = CheckCount(reader.ReadInt32(), MaximumItems);
            ImmutableDictionary<string, bool>.Builder visibility = ImmutableDictionary.CreateBuilder<string, bool>(StringComparer.Ordinal);

            for (var j = 0; j < meshes; j++)
                visibility.Add(reader.ReadString(), reader.ReadBoolean());

            changes = changes.Add(key, new OutfitEdits
            {
                Outdoor = outdoor,
                Garments = garments,
                Meshes = visibility.ToImmutable()
            });
        }

        return item with
        {
            CustomSlot = slot,
            OutfitChanges = changes,
            BodyEffects = item.BodyEffects with
            {
                UpperBack = (PoserLiquidCoverage)(regions & 3),
                LowerFront = (PoserLiquidCoverage)((regions >> 2) & 3),
                LowerBack = (PoserLiquidCoverage)((regions >> 4) & 3),
                Head = (PoserLiquidCoverage)(regions >> 6)
            }
        };
    }

    private static byte WardrobeByte(PoserItem item)
    {
        int wardrobe = ((int)item.Outfit << OutfitShift) | (int)item.Clothing;

        if (item.BodyEffects.Blood)
            wardrobe |= BloodMask;

        if (item.BodyEffects.MouthLiquid)
            wardrobe |= MouthLiquidMask;

        int coverage = item.BodyEffects.Coverage switch
        {
            PoserLiquidCoverage.Off => 0,
            PoserLiquidCoverage.Light => CoverageLow,
            PoserLiquidCoverage.Medium => CoverageHigh,
            PoserLiquidCoverage.Heavy => CoverageLow | CoverageHigh,
            _ => throw new InvalidDataException("Invalid body liquid coverage.")
        };

        return (byte)(wardrobe | coverage);
    }

    private static PoserItem ReadCharacter(PoserItem item, BinaryReader reader, Directories directories, bool hasAppearance)
    {
        string source = ReadSource(reader, directories);
        int styleIndex = hasAppearance ? reader.ReadInt32() : 0;
        byte wardrobe = hasAppearance ? reader.ReadByte() : (byte)ClothingPreviewState.Dressed;

        PoserLiquidCoverage coverage = (wardrobe & (CoverageLow | CoverageHigh)) switch
        {
            0 => PoserLiquidCoverage.Off,
            CoverageLow => PoserLiquidCoverage.Light,
            CoverageHigh => PoserLiquidCoverage.Medium,
            _ => PoserLiquidCoverage.Heavy
        };

        return item with
        {
            Source = source,
            StyleIndex = styleIndex,
            BodyEffects = new PoserBodyEffects((wardrobe & BloodMask) != 0, (wardrobe & MouthLiquidMask) != 0, coverage),
            Outfit = (WardrobeSlot)((wardrobe & OutfitMask) >> OutfitShift),
            Clothing = (ClothingPreviewState)(wardrobe & ClothingMask),
            Pose = ReadPose(reader)
        };
    }
}