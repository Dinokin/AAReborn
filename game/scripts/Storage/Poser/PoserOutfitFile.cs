using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Poser;
using AAReborn.Storage.Presets;

namespace AAReborn.Storage.Poser;

internal static class PoserOutfitFile
{
    internal static PoserOutfit Read(string path, byte gender)
    {
        using var asset = new PoserAssetSource(path);
        using Stream stream = asset.OpenRead();
        WardrobeOutfit outfit = ClothingPresetStore.Read(stream, gender) ?? throw new InvalidDataException("Choose a compatible clothing preset for this character.");
        WardrobeOutfit compatible = outfit.CompatiblePreset(gender, OriginalWardrobeCatalog.Styles(gender, Assets.Instance.ReadMember, Assets.Instance.MemberPacks)) ?? throw new InvalidDataException("This clothing style is not installed.");

        return new PoserOutfit(Path.GetFileNameWithoutExtension(asset.Name), gender, compatible);
    }
}