using System.Globalization;
using AAReborn.Formats.Original.Textures;
using AAReborn.Storage.Hardlinker;
using AAReborn.Storage.Installation;

namespace AAReborn.AssetLoading;

public partial class Assets
{
    private const int PatternIdDigits = 3;
    private const int MaximumPatternId = 999;

    internal void ReloadHardlinker()
    {
        if (_installation is null)
            return;

        if (_installation.Files is AndroidInstallationFiles android)
            android.ResetDirectoryCache(false);

        _installation.ResetPatternPaths();
    }

    internal AssetFile? ReadClothingPattern(int slot, int pattern, bool skirt)
    {
        AssetFile? file = _installation?.ReadClothingPattern(slot, pattern, skirt);
        Recording?.RecordPattern(slot, pattern, skirt, file);

        if (file is null && !_suppressMissingAssetLog)
            ReportMissingAsset(string.Create(CultureInfo.InvariantCulture, $"texture/{ClothingPatternDirectoryName(slot, skirt)}/tx_{pattern:D3}.*"));

        return file;
    }

    private static string ClothingPatternDirectoryName(int slot, bool skirt) => string.Create(CultureInfo.InvariantCulture, $"{(skirt ? "skirt" : "sitagi")}{slot:D2}");

    internal IReadOnlyList<int> ClothingPatternIds(int slot, bool skirt)
    {
        try
        {
            return _installation?.ClothingPatternIds(slot, skirt) ?? [];
        }
        catch (Exception error) when (IsAssetError(error))
        {
            var patternListFailureMessage = $"Could not list AA2 clothing patterns. {error.Message}";
            Log?.Warn(patternListFailureMessage);

            return [];
        }
    }

    private sealed partial class Installation
    {
        private Lazy<Dictionary<string, string>?> _patternPaths;

        internal void ResetPatternPaths()
        {
            _patternPaths = new Lazy<Dictionary<string, string>?>(LoadPatternPaths);
            InvalidatePatternRevisions();
        }

        private Dictionary<string, string>? LoadPatternPaths()
        {
            try
            {
                return TextureDirectory(HardlinkerPaths.TextureFolder) is null ? null : HardlinkerMap.Load(Files);
            }
            catch (Exception error) when (IsAssetError(error))
            {
                return null;
            }
        }

        private string? TextureDirectory(string name)
        {
            string? directory = OperatingSystem.IsWindows()
                ? Path.Combine(DataPath, "texture", name)
                : Files.ResolveLoosePath(DataPath, [
                    "texture",
                    name
                ]);

            return directory is not null && Files.DirectoryExists(directory) ? directory : null;
        }

        private string? ClothingPatternDirectory(int slot, bool skirt)
        {
            string patternDirectoryName = ClothingPatternDirectoryName(slot, skirt);

            if (TextureDirectory(patternDirectoryName) is { } original)
                return original;

            if (_patternPaths.Value is not { } paths || !paths.TryGetValue(patternDirectoryName, out string? mapped))
                return null;

            return OperatingSystem.IsWindows()
                ? Path.Combine(DataPath, "texture", HardlinkerPaths.TextureFolder, mapped)
                : Files.ResolveLoosePath(DataPath, [
                    "texture",
                    HardlinkerPaths.TextureFolder,
                    mapped
                ]);
        }

        private static string ClothingPatternPrefix(bool skirt) => skirt ? "スカート_" : "下着_";

        public AssetFile? ReadClothingPattern(int slot, int pattern, bool skirt, bool shareBytes = false)
        {
            if (ClothingPatternDirectory(slot, skirt) is not { } directory)
                return null;

            var digits = pattern.ToString("D3", CultureInfo.InvariantCulture);
            string modStem = "tx_" + digits;
            string nativeStem = ClothingPatternPrefix(skirt) + digits;
            string png = Path.Combine(directory, modStem + ".png");

            if (ReadLoose(png, shareBytes: shareBytes) is { } pngBytes)
                return new AssetFile(png, pngBytes);

            string bitmap = Path.Combine(directory, nativeStem + ".bmp");

            if (OperatingSystem.IsWindows() && ReadLoose(bitmap, shareBytes: shareBytes) is { } bitmapBytes)
                return new AssetFile(bitmap, bitmapBytes);

            if (!Files.DirectoryExists(directory))
                return null;

            const int legacyPngPriority = -2;
            const int legacyBitmapPriority = -1;
            string? selected = null;
            int bestPriority = int.MaxValue;

            foreach (string path in Files.FilesIn(directory))
            {
                ReadOnlySpan<char> stem = Path.GetFileNameWithoutExtension(path.AsSpan());
                bool mod = stem.Equals(modStem, StringComparison.OrdinalIgnoreCase);

                if (!mod && !stem.Equals(nativeStem, StringComparison.OrdinalIgnoreCase))
                    continue;

                ReadOnlySpan<char> extension = Path.GetExtension(path.AsSpan());
                int priority = TextureFormat.ExtensionPriority(extension);

                if (priority == TextureFormat.Extensions.Length)
                    continue;

                if (mod && extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
                    priority = legacyPngPriority;
                else if (!mod && extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase))
                    priority = legacyBitmapPriority;
                else if (!mod)
                    priority += TextureFormat.Extensions.Length;

                if (priority < bestPriority)
                {
                    selected = path;
                    bestPriority = priority;
                }
            }

            return selected is not null && ReadLoose(selected, shareBytes: shareBytes) is { } bytes ? new AssetFile(selected, bytes) : null;
        }

        public IReadOnlyList<int> ClothingPatternIds(int slot, bool skirt)
        {
            if (ClothingPatternDirectory(slot, skirt) is not { } directory)
                return [];

            Span<bool> present = stackalloc bool[MaximumPatternId + 1];
            present.Clear();
            var count = 0;
            string nativePrefix = ClothingPatternPrefix(skirt);
            IReadOnlyList<InstallationEntry> entries = Files.List(directory);

            for (var index = 0; index < entries.Count; index++)
            {
                InstallationEntry entry = entries[index];

                if (entry.IsDirectory || !TextureFormat.IsSupported(entry.Path))
                    continue;

                ReadOnlySpan<char> stem = Path.GetFileNameWithoutExtension(entry.Path.AsSpan());

                if (stem.Length <= PatternIdDigits)
                    continue;

                ReadOnlySpan<char> prefix = stem[..^PatternIdDigits];

                if (!prefix.Equals("tx_", StringComparison.OrdinalIgnoreCase) && !prefix.Equals(nativePrefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!int.TryParse(stem[^PatternIdDigits..], NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id is <= 0 or > MaximumPatternId || present[id])
                    continue;

                present[id] = true;
                count++;
            }

            if (count == 0)
                return [];

            var ids = new int[count];
            var start = 1;

            for (var index = 0; index < count; index++)
            {
                int id = start + present[start..].IndexOf(true);
                ids[index] = id;
                start = id + 1;
            }

            return ids;
        }
    }
}