using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Reborn;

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

        var options = new EnumerationOptions
        {
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        foreach (string path in Directory.EnumerateFiles(Folder, "*", options))
        {
            string file = Path.GetFileName(path);
            if (!ValidFileName(file))
            {
                continue;
            }

            try
            {
                if (Read(file, gender) is { } record)
                {
                    global::System.Collections.Generic.List<global::AAReborn.Storage.Presets.ClothingPresetFile.Preset> presetCatalog = presets;
                    string presetFileName = file;
                    global::System.DateTime modifiedAt = File.GetLastWriteTime(path);
                    int styleId = record.Style;
                    global::AAReborn.Storage.Presets.ClothingPresetFile.Preset preset = new Preset(presetFileName, modifiedAt, styleId);
                    presetCatalog.Add(preset);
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
        string path = PresetPath(file);
        if (!PresetFolderExists() || !File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            return null;
        }

        using var stream = File.OpenRead(path);
        if (stream.Length != ClothingPresetFormat.FileSize)
        {
            return null;
        }

        Span<byte> packed = stackalloc byte[ClothingPresetFormat.FileSize];
        stream.ReadExactly(packed);

        return ClothingPresetFormat.Decode(packed, gender);
    }

    internal static bool Exists(string file)
    {
        if (!PresetFolderExists())
        {
            return false;
        }

        string path = PresetPath(file);

        return File.Exists(path);
    }

    internal static void Save(
        string file,
        WardrobeOutfit outfit,
        byte gender,
        bool overwrite)
    {
        string path = PresetPath(file);
        Directory.CreateDirectory(Folder);
        if (!PresetFolderExists())
        {
            throw new IOException("The costume folder is a link.");
        }

        string presetDirectory = Folder;
        string temporaryFileName = $"{Guid.NewGuid():N}.tmp";
        string temporary = Path.Combine(presetDirectory, temporaryFileName);
        try
        {
            string temporaryPath = temporary;
            byte[] packedPresetBytes = ClothingPresetFormat.Encode(outfit, gender);
            File.WriteAllBytes(temporaryPath, packedPresetBytes);
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static void Delete(string file)
    {
        if (PresetFolderExists())
        {
            string presetPath = PresetPath(file);
            File.Delete(presetPath);
        }
    }

    private static bool ValidFileName(string file)
    {
        string? normalizedFileName = FileName(file);

        return string.Equals(normalizedFileName, file, StringComparison.OrdinalIgnoreCase);
    }

    private static bool PresetFolderExists()
    {
        return Directory.Exists(Folder) && (File.GetAttributes(Folder) & FileAttributes.ReparsePoint) == 0;
    }

    private static string PresetPath(string file)
    {
        return ValidFileName(file)
        ? Path.Combine(Folder, file)
        : throw new ArgumentException("Invalid outfit preset filename.", nameof(file));
    }
}
