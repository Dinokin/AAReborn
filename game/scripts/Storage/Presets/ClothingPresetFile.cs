using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Reborn;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Presets;

internal static class ClothingPresetFile
{
    private const string Extension = ".cloth";
    private const int MaximumFileStemCharacters = 249;
    private static string Folder
    {
        get
        {
            return Path.Combine(Assets.DataDirectory, "save", "cloth");
        }
    }

    internal sealed record Preset(string FileName, DateTime ModifiedAt, int Style)
    {
        internal string Name
        {
            get
            {
                return Path.GetFileNameWithoutExtension(FileName);
            }
        }
    }

    internal static string? FileName(string name)
    {
        name = name.Trim();
        if (Path.GetExtension(name).Equals(Extension, StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^Extension.Length];
        }

        if (name.Length is 0 or > MaximumFileStemCharacters || name.EndsWith('.') || name.EndsWith(' ') ||
            name.Any(
                char.IsControl))
        {
            return null;
        }
        var invalidSymbols = "<>:\"/\\|?*".ToCharArray();
        if (name.IndexOfAny(invalidSymbols) >= 0)
        {
            return null;
        }
        var invalidFileNameCharacters = Path.GetInvalidFileNameChars();
        if (name.IndexOfAny(invalidFileNameCharacters) >= 0)
        {
            return null;
        }

        return name + Extension;
    }

    internal static List<Preset> Catalog(byte gender)
    {
        var presets = new List<Preset>();
        if (!PresetFolderExists())
        {
            return presets;
        }

        Span<byte> packed = stackalloc byte[ClothingPresetFormat.FileSize];
        foreach (string path in Assets.Files.FilesIn(Folder))
        {
            string file = Path.GetFileName(path);
            if (!ValidFileName(file) || Assets.Files.IsLink(path))
            {
                continue;
            }

            try
            {
                if (ReadPacked(file, packed) && ClothingPresetFormat.ReadStyle(packed, gender) is { } style)
                {
                    var modifiedAt = Assets.Files.ModifiedUtc(path).ToLocalTime();
                    presets.Add(new Preset(file, modifiedAt, style));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A preset may have been moved or locked since enumeration.
            }
        }

        return presets;
    }

    internal static WardrobeOutfit? Read(string file, byte gender)
    {
        Span<byte> packed = stackalloc byte[ClothingPresetFormat.FileSize];

        return ReadPacked(file, packed) ? ClothingPresetFormat.Decode(packed, gender) : null;
    }

    private static bool ReadPacked(string file, Span<byte> packed)
    {
        string path = PresetPath(file);
        if (!PresetFolderExists() || !Assets.Files.FileExists(path) || Assets.Files.IsLink(path))
            return false;

        using var stream = Assets.Files.OpenRead(path);
        if (stream.Length != ClothingPresetFormat.FileSize)
            return false;

        stream.ReadExactly(packed);

        return true;
    }

    internal static bool Exists(string file)
    {
        if (!PresetFolderExists())
        {
            return false;
        }

        string path = PresetPath(file);

        return Assets.Files.FileExists(path);
    }

    internal static void Save(
        string file,
        WardrobeOutfit outfit,
        byte gender,
        bool overwrite)
    {
        string path = PresetPath(file);
        Assets.Files.CreateDirectory(Folder);
        if (!PresetFolderExists())
        {
            throw new IOException("The costume folder is a link.");
        }

        string temporary = Path.Combine(Folder, $"{Guid.NewGuid():N}.tmp");
        try
        {
            byte[] packedPresetBytes = ClothingPresetFormat.Encode(outfit, gender);
            Assets.Files.WriteNewFile(temporary, packedPresetBytes);
            Assets.Files.MoveFile(temporary, path, overwrite);
        }
        finally
        {
            Assets.Files.TryDeleteFile(temporary);
        }
    }

    internal static void Delete(string file)
    {
        if (PresetFolderExists())
        {
            string presetPath = PresetPath(file);
            Assets.Files.DeleteFile(presetPath);
        }
    }

    private static bool ValidFileName(string file)
    {
        string? normalizedFileName = FileName(file);

        return string.Equals(normalizedFileName, file, StringComparison.OrdinalIgnoreCase);
    }

    private static bool PresetFolderExists()
    {
        return Assets.Files.DirectoryExists(Folder) && !Assets.Files.IsLink(Folder);
    }

    private static string PresetPath(string file)
    {
        return ValidFileName(file)
        ? Path.Combine(Folder, file)
        : throw new ArgumentException("Invalid outfit preset filename.", nameof(file));
    }
}
