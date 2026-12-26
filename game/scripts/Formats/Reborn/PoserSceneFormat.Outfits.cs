using System.Collections.Immutable;
using AAReborn.Characters.Appearance;
using AAReborn.Poser;

namespace AAReborn.Formats.Reborn;

internal static partial class PoserSceneFormat
{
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
        for (int i = 0; i < presets.Length; i++)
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
        writer.Write((byte)((int)effects.UpperBack | (int)effects.LowerFront << 2 | (int)effects.LowerBack << 4 | (int)effects.Head << 6));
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

        for (int i = 0; i < count; i++)
        {
            int key = CheckCount(reader.ReadInt32(), available - 1);
            bool outdoor = reader.ReadBoolean();
            OutfitGarments? garments = reader.ReadBoolean() ? new OutfitGarments(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte()) : null;
            int meshes = CheckCount(reader.ReadInt32(), MaximumItems);
            var visibility = ImmutableDictionary.CreateBuilder<string, bool>(StringComparer.Ordinal);

            for (int j = 0; j < meshes; j++)
                visibility.Add(reader.ReadString(), reader.ReadBoolean());

            changes = changes.Add(key, new OutfitEdits { Outdoor = outdoor, Garments = garments, Meshes = visibility.ToImmutable() });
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
}