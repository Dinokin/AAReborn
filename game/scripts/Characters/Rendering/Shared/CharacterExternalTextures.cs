using System.Text;

internal enum ExternalTextureKind
{
    LeftEye = 0,
    RightEye = 1,
    Highlight = 2
}

internal sealed record CharacterExternalTextures(AssetFile? LeftEye, AssetFile? RightEye, AssetFile? Highlight)
{
    internal const int StockIrisCount = 7;
    internal const string IrisDirectory = "texture/eye";
    private const string StockIrisArchive = "jg2e03_00_00";
    private const int EyeEnabledOffset = 0x454;
    private const int HighlightEnabledOffset = 0x455;
    private const int EyeNameOffset = 0x456;
    private const int HighlightNameOffset = 0x55a;
    private const int NameBytes = 260;
    private const int ShiftJisCodePage = 932;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

    internal static string StockIrisFile(int gender, int slot)
    {
        char prefix = gender == 0 ? 'S' : 'A';

        return $"{prefix}00_12_00_00_{slot:D2}.bmp";
    }

    internal static int StockIrisIndex(string name)
    {
        for (int slot = 0; slot < StockIrisCount; slot++)
        {
            if (name.Equals(StockIrisFile(0, slot), StringComparison.OrdinalIgnoreCase) ||
                name.Equals(StockIrisFile(1, slot), StringComparison.OrdinalIgnoreCase))
                return slot;
        }

        return -1;
    }

    internal static bool MatchesStockIris(string name, byte[]? embedded)
    {
        if (StockIrisIndex(name) < 0)
            return false;

        byte[]? external = embedded ?? Assets.Instance?.ReadDataFile($"{IrisDirectory}/{name}");

        return external is null || external.AsSpan().SequenceEqual(Assets.Instance?.ReadMember(StockIrisArchive, name));
    }

    internal static byte[]? ReadPackedIris(string path)
    {
        if (!path.StartsWith(IrisDirectory + "/", StringComparison.OrdinalIgnoreCase))
            return null;

        string name = path[(IrisDirectory.Length + 1)..];
        return StockIrisIndex(name) < 0 ? null : Assets.Instance?.ReadMember(StockIrisArchive, name);
    }

    internal static CharacterExternalTextures Read(ReadOnlySpan<byte> card, CardModelOverrides? overrides)
    {
        var eye = ReadCardTexture(
            card,
            EyeEnabledOffset,
            EyeNameOffset,
            "eye",
            overrides);
        var highlight = ReadCardTexture(
            card,
            HighlightEnabledOffset,
            HighlightNameOffset,
            "hilight",
            overrides);
        var leftEyeTexture = overrides?.FindEyeTexture(ExternalTextureKind.LeftEye) ?? eye;
        var rightEyeTexture = overrides?.FindEyeTexture(ExternalTextureKind.RightEye) ?? eye;
        highlight = overrides?.FindEyeTexture(ExternalTextureKind.Highlight) ?? highlight;

        return new(leftEyeTexture, rightEyeTexture, highlight);
    }

    private static AssetFile? ReadCardTexture(
        ReadOnlySpan<byte> card,
        int enabledOffset,
        int nameOffset,
        string folder,
        CardModelOverrides? overrides)
    {
        string? path = CardTexturePath(
            card,
            enabledOffset,
            nameOffset,
            folder);
        if (path is null)
        {
            return null;
        }
        string name = Path.GetFileName(path);
        var edited = overrides?.FindTexture(name);
        if (edited is not null)
        {
            return edited;
        }
        byte[]? textureBytes = overrides?.ReadLooseAsset(path) ?? Assets.Instance.ReadDataFile(path);

        return textureBytes is null ? null : new AssetFile(name, textureBytes);
    }

    internal static IReadOnlyList<string> ReferencedPaths(ReadOnlySpan<byte> card)
    {
        var paths = new List<string>();
        string? eye = CardTexturePath(
            card,
            EyeEnabledOffset,
            EyeNameOffset,
            "eye");
        string? highlight = CardTexturePath(
            card,
            HighlightEnabledOffset,
            HighlightNameOffset,
            "hilight");
        if (eye is not null)
        {
            paths.Add(eye);
        }
        if (highlight is not null)
        {
            paths.Add(highlight);
        }

        return paths;
    }

    private static string? CardTexturePath(
        ReadOnlySpan<byte> card,
        int enabledOffset,
        int nameOffset,
        string folder)
    {
        if (card[enabledOffset] == 0)
        {
            return null;
        }

        byte[] encodedNameBytes = card.Slice(nameOffset, NameBytes).ToArray();
        for (int byteIndex = 0; byteIndex < encodedNameBytes.Length; byteIndex++)
        {
            encodedNameBytes[byteIndex] ^= byte.MaxValue;
        }
        int terminator = encodedNameBytes.AsSpan().IndexOf((byte)0);
        string name = ShiftJis.GetString(terminator < 0 ? encodedNameBytes : encodedNameBytes.AsSpan(0, terminator));
        string relative = $"texture/{folder}/{name}";
        return relative;
    }
}
