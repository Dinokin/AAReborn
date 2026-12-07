using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;

namespace AAReborn.Characters.Rendering.Shared;

internal enum ExternalTextureKind
{
    LeftEye = 0,
    RightEye = 1,
    Highlight = 2
}

internal sealed record CharacterExternalTextures(AssetFile? LeftEye, AssetFile? RightEye, AssetFile? Highlight)
{
    internal const string IrisDirectory = "texture/eye";
    private const string StockIrisArchive = "jg2e03_00_00";

    internal static string StockIrisFile(int gender, int slot)
    {
        char prefix = gender == 0 ? 'S' : 'A';

        return $"{prefix}00_12_00_00_{slot:D2}.bmp";
    }

    internal static int StockIrisIndex(string name)
    {
        const string prefix = "A00_12_00_00_";
        if (name.Length > prefix.Length + 4 && name.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase) &&
            byte.TryParse(name.AsSpan(prefix.Length, name.Length - prefix.Length - 4), out byte slot) &&
            name.Equals(StockIrisFile(char.ToUpperInvariant(name[0]) == 'S' ? 0 : 1, slot), StringComparison.OrdinalIgnoreCase))
            return slot;

        return -1;
    }

    internal static bool MatchesStockIris(int gender, string name, byte[]? embedded)
    {
        if (StockIrisIndex(name) < 0 || char.ToUpperInvariant(name[0]) != (gender == 0 ? 'S' : 'A') || PackedTexture(name) is not { } packed)
            return false;

        byte[]? external = embedded ?? Assets.Instance?.ReadDataFile($"{IrisDirectory}/{name}", optional: true);

        return external is null || external.AsSpan().SequenceEqual(packed);
    }

    internal static byte[]? ReadPackedIris(string path)
    {
        if (!path.StartsWith(IrisDirectory + "/", StringComparison.OrdinalIgnoreCase))
            return null;

        string name = path[(IrisDirectory.Length + 1)..];
        return StockIrisIndex(name) < 0 ? null : PackedTexture(name);
    }

    private static byte[]? PackedTexture(string name)
    {
        return Assets.Instance?.ReadGlobalTexture(name) ?? Assets.Instance?.ReadMember(StockIrisArchive, name, optional: true) ?? Assets.Instance?.ReadRegisteredMember("jg2e03_", name, optional: true);
    }

    internal static CharacterExternalTextures Resolve(NativeEyeTexturePaths selections, CardModelOverrides? overrides)
    {
        var eye = ReadTexture(selections.Iris, IrisDirectory, overrides);
        var highlight = ReadTexture(selections.Highlight, "texture/hilight", overrides);
        var leftEye = overrides?.FindEyeTexture(ExternalTextureKind.LeftEye) ?? eye;
        var rightEye = overrides?.FindEyeTexture(ExternalTextureKind.RightEye) ?? eye;
        highlight = overrides?.FindEyeTexture(ExternalTextureKind.Highlight) ?? highlight;

        return new(leftEye, rightEye, highlight);
    }

    private static AssetFile? ReadTexture(string? selection, string directory, CardModelOverrides? overrides)
    {
        if (selection is null)
            return null;

        string path = $"{directory}/{selection}";
        string name = Path.GetFileName(path);
        var edited = overrides?.FindTexture(name);
        if (edited is not null)
            return edited;

        byte[]? textureBytes = overrides is null ? Assets.Instance.ReadDataFile(path) : overrides.ReadLooseAsset(path);

        return textureBytes is null ? null : new AssetFile(name, textureBytes);
    }

    internal static IReadOnlyList<string> ReferencedPaths(NativeEyeTexturePaths selections)
    {
        var paths = new List<string>();
        if (selections.Iris is { } eye)
            paths.Add($"{IrisDirectory}/{eye}");

        if (selections.Highlight is { } highlight)
            paths.Add($"texture/hilight/{highlight}");

        return paths;
    }
}
