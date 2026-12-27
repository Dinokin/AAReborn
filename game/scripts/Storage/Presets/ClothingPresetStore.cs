using System.Buffers;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Reborn;
using AAReborn.Storage.Installation;

namespace AAReborn.Storage.Presets;

internal static class ClothingPresetStore
{
    internal const string Extension = ".cloth";
    internal const int MaximumFileStemCharacters = 249;
    private static readonly SearchValues<char> InvalidSymbols = SearchValues.Create("<>:\"/\\|?*" + new string(Path.GetInvalidFileNameChars()));

    private static string PresetFolder(IInstallationFiles files) => Path.Combine(files.DataDirectory, "save", "cloth");

    internal static string? FileName(string name)
    {
        ReadOnlySpan<char> stem = name.AsSpan().Trim();

        if (stem.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
            stem = stem[..^Extension.Length];

        return ValidStem(stem) ? string.Concat(stem, Extension) : null;
    }

    internal static List<Preset> Catalog(byte gender)
    {
        var presets = new List<Preset>();
        IInstallationFiles files = Assets.Files;
        string folder = PresetFolder(files);

        if (!PresetFolderExists(files, folder))
            return presets;

        Span<byte> packed = stackalloc byte[ClothingPresetFormat.FileSize];

        foreach (InstallationEntry entry in files.List(folder))
        {
            if (entry.IsDirectory || entry.IsLink)
                continue;

            ReadOnlySpan<char> file = Path.GetFileName(entry.Path.AsSpan());

            if (!ValidFileName(file) || !Path.GetDirectoryName(entry.Path.AsSpan()).SequenceEqual(folder))
                continue;

            try
            {
                if (ReadPacked(files, folder, entry.Path, packed) && ClothingPresetFormat.MatchesGender(packed, gender))
                    presets.Add(new Preset(file.ToString(), files.ModifiedUtc(entry.Path).ToLocalTime()));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A preset may have been moved or locked since enumeration.
            }
        }

        return presets;
    }

    internal static WardrobeOutfit? Read(Stream stream, byte gender)
    {
        Span<byte> packed = stackalloc byte[ClothingPresetFormat.FileSize];
        stream.ReadExactly(packed);

        return stream.ReadByte() == -1 ? ClothingPresetFormat.Decode(packed, gender) : null;
    }

    internal static WardrobeOutfit? Read(string file, byte gender)
    {
        IInstallationFiles files = Assets.Files;
        string folder = PresetFolder(files);
        Span<byte> packed = stackalloc byte[ClothingPresetFormat.FileSize];

        return ReadPacked(files, folder, PresetPath(folder, file), packed) ? ClothingPresetFormat.Decode(packed, gender) : null;
    }

    private static bool ReadPacked(IInstallationFiles files, string folder, string path, Span<byte> packed)
    {
        if (!PresetFolderExists(files, folder) || !files.FileExists(path) || files.IsLink(path))
            return false;

        using FileStream stream = files.OpenRead(path);

        if (stream.Length != ClothingPresetFormat.FileSize)
            return false;

        stream.ReadExactly(packed);

        return true;
    }

    internal static bool Exists(string file)
    {
        IInstallationFiles files = Assets.Files;
        string folder = PresetFolder(files);

        return PresetFolderExists(files, folder) && files.FileExists(PresetPath(folder, file));
    }

    internal static void Save(string file, WardrobeOutfit outfit, byte gender, bool overwrite)
    {
        IInstallationFiles files = Assets.Files;
        string folder = PresetFolder(files);
        string path = PresetPath(folder, file);
        files.CreateDirectory(folder);

        if (!PresetFolderExists(files, folder))
            throw new IOException("The costume folder is a link.");

        string temporary = Path.Combine(folder, $"{Guid.NewGuid():N}.tmp");

        try
        {
            byte[] packedPresetBytes = ClothingPresetFormat.Encode(outfit, gender);
            files.WriteNewFile(temporary, packedPresetBytes);
            files.MoveFile(temporary, path, overwrite);
        }
        finally
        {
            files.TryDeleteFile(temporary);
        }
    }

    internal static void Delete(string file)
    {
        IInstallationFiles files = Assets.Files;
        string folder = PresetFolder(files);

        if (PresetFolderExists(files, folder))
            files.DeleteFile(PresetPath(folder, file));
    }

    private static bool ValidFileName(ReadOnlySpan<char> file) => file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) && !char.IsWhiteSpace(file[0]) && ValidStem(file[..^Extension.Length]);

    private static bool ValidStem(ReadOnlySpan<char> stem)
    {
        if (stem.Length is 0 or > MaximumFileStemCharacters || stem[^1] is '.' or ' ' || stem.ContainsAny(InvalidSymbols))
            return false;

        foreach (char symbol in stem)
        {
            if (char.IsControl(symbol))
                return false;
        }

        return true;
    }

    private static bool PresetFolderExists(IInstallationFiles files, string folder) => files.DirectoryExists(folder) && !files.IsLink(folder);

    private static string PresetPath(string folder, string file) => ValidFileName(file) ? Path.Combine(folder, file) : throw new ArgumentException("Invalid outfit preset filename.", nameof(file));

    internal sealed record Preset(string FileName, DateTime ModifiedAt)
    {
        internal string Name => Path.GetFileNameWithoutExtension(FileName);
    }
}