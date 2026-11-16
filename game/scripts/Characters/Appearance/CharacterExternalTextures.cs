using System.Text;

internal enum ExternalTextureKind
{
    LeftEye = 0,
    RightEye = 1,
    Highlight = 2
}

internal sealed record CharacterExternalTextures(AssetFile? LeftEye, AssetFile? RightEye, AssetFile? Highlight)
{
    private const int EyeEnabledOffset = 0x454;
    private const int HighlightEnabledOffset = 0x455;
    private const int EyeNameOffset = 0x456;
    private const int HighlightNameOffset = 0x55a;
    private const int NameBytes = 260;
    private const int ShiftJisCodePage = 932;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

    internal static CharacterExternalTextures Read(ReadOnlySpan<byte> card, CardModelOverrides? overrides)
    {
        var eye = ReadNative(
            card,
            EyeEnabledOffset,
            EyeNameOffset,
            "eye",
            overrides);
        var highlight = ReadNative(
            card,
            HighlightEnabledOffset,
            HighlightNameOffset,
            "hilight",
            overrides);
        var left = overrides?.FindEyeTexture(ExternalTextureKind.LeftEye) ?? eye;
        var right = overrides?.FindEyeTexture(ExternalTextureKind.RightEye) ?? eye;
        highlight = overrides?.FindEyeTexture(ExternalTextureKind.Highlight) ?? highlight;

        return new(left, right, highlight);
    }

    private static AssetFile? ReadNative(
        ReadOnlySpan<byte> card,
        int enabledOffset,
        int nameOffset,
        string folder,
        CardModelOverrides? overrides)
    {
        string? path = NativePath(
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
        byte[]? bytes = overrides?.ReadLooseAsset(path) ?? Assets.Instance.ReadDataFile(path);

        return bytes is null ? null : new AssetFile(name, bytes);
    }

    internal static IReadOnlyList<string> ReferencedPaths(ReadOnlySpan<byte> card)
    {
        var paths = new List<string>();
        string? eye = NativePath(
            card,
            EyeEnabledOffset,
            EyeNameOffset,
            "eye");
        string? highlight = NativePath(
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

    private static string? NativePath(
        ReadOnlySpan<byte> card,
        int enabledOffset,
        int nameOffset,
        string folder)
    {
        if (card[enabledOffset] == 0)
        {
            return null;
        }

        byte[] field = card.Slice(nameOffset, NameBytes).ToArray();
        for (int index = 0; index < field.Length; index++)
        {
            field[index] ^= byte.MaxValue;
        }
        int terminator = field.AsSpan().IndexOf((byte)0);
        string name = ShiftJis.GetString(terminator < 0 ? field : field.AsSpan(0, terminator));
        string relative = $"texture/{folder}/{name}";
        return relative;
    }
}
