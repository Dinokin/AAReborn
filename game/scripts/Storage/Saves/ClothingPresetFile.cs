using System.Buffers.Binary;

internal static class ClothingPresetFile
{
    private const int FileSize = 1 + WardrobeFile.RecordSize;
    private const string Extension = ".cloth";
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

        if (name.Length is 0 or > 249 || name.EndsWith('.') || name.EndsWith(' ') ||
            name.Any(char.IsControl) || name.IndexOfAny("<>:\"/\\|?*".ToCharArray()) >= 0 ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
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
                    presets.Add(new Preset(file, File.GetLastWriteTime(path), BinaryPrimitives.ReadInt32LittleEndian(record)));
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
        return PresetFolderExists() && File.Exists(PresetPath(file));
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

        string temporary = Path.Combine(Folder, $"{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporary, Encode(record, gender));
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
            File.Delete(PresetPath(file));
        }
    }

    internal static byte[]? Decode(ReadOnlySpan<byte> packed, byte gender)
    {
        if (packed.Length != FileSize || gender > 1 || packed[0] != gender)
        {
            return null;
        }

        var record = new byte[WardrobeFile.RecordSize];
        packed[1..9].CopyTo(record);
        // Standalone presets put the three garment flags before the palette.
        packed[9..12].CopyTo(record.AsSpan(0x48));
        packed[12..76].CopyTo(record.AsSpan(8));
        packed[76..].CopyTo(record.AsSpan(0x4b));

        int style = BinaryPrimitives.ReadInt32LittleEndian(record);
        if (gender == 0 && style == 2)
        {
            record[0x48] = 1;
        }

        if (gender == 1 && style < 4)
        {
            record[0x4a] = style == 0 ? (byte)1 : (byte)0;
        }

        return record;
    }

    internal static byte[] Encode(ReadOnlySpan<byte> record, byte gender)
    {
        var packed = new byte[FileSize];
        packed[0] = gender;
        record[..8].CopyTo(packed.AsSpan(1));
        record[0x48..0x4b].CopyTo(packed.AsSpan(9));
        record[8..0x48].CopyTo(packed.AsSpan(12));
        record[0x4b..].CopyTo(packed.AsSpan(76));

        return packed;
    }

    private static bool ValidFileName(string file)
    {
        return string.Equals(FileName(file), file, StringComparison.OrdinalIgnoreCase);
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
