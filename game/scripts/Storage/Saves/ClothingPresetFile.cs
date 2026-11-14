using System.Buffers.Binary;

internal static class ClothingPresetFile
{
    private const int FileSize = 1 + WardrobeFile.RecordSize;
    private const string Extension = ".cloth";
    private const int MaximumFileStemCharacters = 249;
    private const int PresetHeaderBytes = 8;
    private const int PresetFlagsOffset = 9;
    private const int PresetPaletteOffset = 12;
    private const int PresetShadowOffset = 76;
    private const int RecordFlagsOffset = 0x48;
    private const int RecordShadowOffset = 0x4b;
    private const int RecordSkirtOffset = 0x4a;
    private const int MaleOnePieceStyle = 2;
    private const int FemaleSkirtStyleLimit = 4;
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
                    global::System.Collections.Generic.List<global::ClothingPresetFile.Preset> receiverPresets = presets;
                    string computedFileName2 = file;
                    global::System.DateTime computedModifiedAt = File.GetLastWriteTime(path);
                    int computedStyle = BinaryPrimitives.ReadInt32LittleEndian(record);
                    global::ClothingPresetFile.Preset computedItem = new Preset(computedFileName2, computedModifiedAt, computedStyle);
                    receiverPresets.Add(computedItem);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A preset may have been moved or locked since enumeration.
            }
        }

        return presets;
    }

    internal static byte[]? Read(string file, byte gender)
    {
        string path = PresetPath(file);
        if (!PresetFolderExists() || !File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            return null;
        }

        using var stream = File.OpenRead(path);
        if (stream.Length != FileSize)
        {
            return null;
        }

        Span<byte> packed = stackalloc byte[FileSize];
        stream.ReadExactly(packed);

        return Decode(packed, gender);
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
        ReadOnlySpan<byte> record,
        byte gender,
        bool overwrite)
    {
        string path = PresetPath(file);
        Directory.CreateDirectory(Folder);
        if (!PresetFolderExists())
        {
            throw new IOException("The costume folder is a link.");
        }

        string computedPath1 = Folder;
        string computedPath2 = $"{Guid.NewGuid():N}.tmp";
        string temporary = Path.Combine(computedPath1, computedPath2);
        try
        {
            string computedPath = temporary;
            byte[] computedBytes = Encode(record, gender);
            File.WriteAllBytes(computedPath, computedBytes);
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
            string computedPath3 = PresetPath(file);
            File.Delete(computedPath3);
        }
    }

    internal static byte[]? Decode(ReadOnlySpan<byte> packed, byte gender)
    {
        if (packed.Length != FileSize || gender > 1 || packed[0] != gender)
        {
            return null;
        }

        var record = new byte[WardrobeFile.RecordSize];
        packed[1..PresetFlagsOffset].CopyTo(record);
        // Standalone presets put the three garment flags before the palette.
        var flags = packed[PresetFlagsOffset..PresetPaletteOffset];
        var flagsDestination = record.AsSpan(RecordFlagsOffset);
        flags.CopyTo(flagsDestination);
        var palette = packed[PresetPaletteOffset..PresetShadowOffset];
        var paletteDestination = record.AsSpan(PresetHeaderBytes);
        palette.CopyTo(paletteDestination);
        var shadows = packed[PresetShadowOffset..];
        var shadowDestination = record.AsSpan(RecordShadowOffset);
        shadows.CopyTo(shadowDestination);

        int style = BinaryPrimitives.ReadInt32LittleEndian(record);
        if (gender == 0 && style == MaleOnePieceStyle)
        {
            record[RecordFlagsOffset] = 1;
        }

        if (gender == 1 && style < FemaleSkirtStyleLimit)
        {
            record[RecordSkirtOffset] = style == 0 ? (byte)1 : (byte)0;
        }

        return record;
    }

    internal static byte[] Encode(ReadOnlySpan<byte> record, byte gender)
    {
        var packed = new byte[FileSize];
        packed[0] = gender;
        var header = record[..PresetHeaderBytes];
        var headerDestination = packed.AsSpan(1);
        header.CopyTo(headerDestination);
        var flags = record[RecordFlagsOffset..RecordShadowOffset];
        var flagsDestination = packed.AsSpan(PresetFlagsOffset);
        flags.CopyTo(flagsDestination);
        var palette = record[PresetHeaderBytes..RecordFlagsOffset];
        var paletteDestination = packed.AsSpan(PresetPaletteOffset);
        palette.CopyTo(paletteDestination);
        var shadows = record[RecordShadowOffset..];
        var shadowDestination = packed.AsSpan(PresetShadowOffset);
        shadows.CopyTo(shadowDestination);

        return packed;
    }

    private static bool ValidFileName(string file)
    {
        string? computedA = FileName(file);

        return string.Equals(computedA, file, StringComparison.OrdinalIgnoreCase);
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
