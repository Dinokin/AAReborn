using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Content.Original;
using AAReborn.Poser;
using AAReborn.Storage.Presets;
using Godot;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Storage.Poser;

internal static class PoserLibrary
{
    private static string Thumbnail(string path) => $"user://pose-{path.Sha256Text()}.png";

    internal static void SavePreview(string path, Image image)
    {
        image.Resize(160, 90);
        image.SavePng(Thumbnail(path));
    }

    internal static Image? LoadPreview(string path)
    {
        string thumbnail = Thumbnail(path);

        return FileAccess.FileExists(thumbnail) ? Image.LoadFromFile(thumbnail) : null;
    }

    internal static bool Delete(string path)
    {
        if (DirAccess.RemoveAbsolute(path) != Error.Ok)
            return false;

        string thumbnail = Thumbnail(path);

        if (FileAccess.FileExists(thumbnail))
            DirAccess.RemoveAbsolute(thumbnail);

        return true;
    }

    internal static void List(string folder, List<string> files)
    {
        if (!Directory.Exists(folder))
            return;

        foreach (string file in Directory.EnumerateFiles(folder))
        {
            if (file.EndsWith(".pose", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".scene", StringComparison.OrdinalIgnoreCase) || (file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && PoseFiles.HasEmbeddedPose(file)))
                files.Add(file);
        }
    }

    internal static PoserOutfit ReadOutfit(string path, byte gender)
    {
        using var asset = new PoserAssetSource(path);
        using Stream stream = asset.OpenRead();
        WardrobeOutfit outfit = ClothingPresetFile.Read(stream, gender) ?? throw new InvalidDataException("Choose a compatible clothing preset for this character.");
        WardrobeOutfit compatible = outfit.CompatiblePreset(gender, OriginalWardrobeCatalog.Styles(gender, Assets.Instance.ReadMember, Assets.Instance.MemberPacks)) ?? throw new InvalidDataException("This clothing style is not installed.");

        return new PoserOutfit(Path.GetFileNameWithoutExtension(asset.Name), gender, compatible);
    }
}