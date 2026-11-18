internal sealed partial class CreatorDocument
{
    private const int ExternalEyeEnabledOffset = 0x454;
    private const int ExternalHighlightEnabledOffset = 0x455;
    private const int ExternalHighlightPathOffset = 0x55a;

    public string? EyeTextureFile
    {
        get;
        set;
    }

    public string? EyeHighlightFile
    {
        get;
        set;
    }

    internal string GetEyeTextureFile(bool highlight)
    {
        string? edited = highlight ? EyeHighlightFile : EyeTextureFile;
        if (edited is not null)
        {
            return edited;
        }

        if (ImportedCard.Length == 0)
        {
            return "";
        }

        int preview = RosterCard.PreviewLength(ImportedCard);
        var overrides = CardModelOverrides.ReadStyle(ImportedCard, preview, AauStyleIndex);
        ExternalTextureKind textureKind = highlight ? ExternalTextureKind.Highlight : ExternalTextureKind.LeftEye;
        string? overrideName = overrides?.EyeTextureName(textureKind);
        if (!string.IsNullOrEmpty(overrideName))
        {
            return overrideName;
        }

        if (AauStyleIndex == DefaultAauStyle)
            return ReadNativeEyeTexture(ImportedCard, preview, highlight);

        byte[] native = ToMember().NativeCard!;
        int nativePreview = RosterCard.PreviewLength(native);

        return ReadNativeEyeTexture(native, nativePreview, highlight);
    }

    private static string ReadNativeEyeTexture(byte[] card, int preview, bool highlight)
    {
        int enabledOffset = highlight ? ExternalHighlightEnabledOffset : ExternalEyeEnabledOffset;
        if (card[preview + enabledOffset] == 0)
        {
            return "";
        }

        int nameOffset = highlight ? ExternalHighlightPathOffset : ExternalEyePathsOffset;
        var texturePathBytes = card.AsSpan(preview + nameOffset, NameBufferBytes);

        return ReadText(texturePathBytes);
    }

    internal void SetEyeTextureFile(bool highlight, string filename)
    {
        if (highlight)
        {
            EyeHighlightFile = filename;
        }
        else
        {
            EyeTextureFile = filename;
        }
    }

    private void WriteEyeTextureFiles(byte[] payload)
    {
        if (EyeTextureFile is not null)
        {
            payload[ExternalEyeEnabledOffset] = EyeTextureFile.Length > 0 ? (byte)1 : (byte)0;
            var eyePathBytes = payload.AsSpan(ExternalEyePathsOffset, NameBufferBytes);
            WriteText(eyePathBytes, EyeTextureFile);
        }

        if (EyeHighlightFile is not null)
        {
            payload[ExternalHighlightEnabledOffset] = EyeHighlightFile.Length > 0 ? (byte)1 : (byte)0;
            var highlightPathBytes = payload.AsSpan(ExternalHighlightPathOffset, NameBufferBytes);
            WriteText(highlightPathBytes, EyeHighlightFile);
        }
    }
}
