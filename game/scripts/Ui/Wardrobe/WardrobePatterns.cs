using System.Buffers.Binary;
using Godot;

internal static class WardrobePatterns
{
    internal const int MinHue = -359;
    internal const int MaxHue = 359;
    internal const int MinLightness = -100;
    internal const int MaxLightness = 100;
    private const int PatternOffset = 0x30;
    private const int ShirtPatternOffset = 0x34;
    private const int HueOffset = 0x38;
    private const int LightnessOffset = 0x3c;
    private const int ShadowHueOffset = 0x4b;
    private const int ShadowLightnessOffset = 0x4f;
    private const int ShirtAdjustmentOffset = 8;
    private const int MinimumThumbnailDimension = 1;

    internal readonly record struct Choice(int Id, string Label);
    internal readonly record struct Settings(
        int Id,
        int Hue,
        int Lightness,
        int ShadowHue,
        int ShadowLightness);

    internal static IReadOnlyList<Choice> List(int style, bool skirt)
    {
        var choices = new List<Choice>
        {
            new(0, "Plain")
        };
        foreach (int id in Assets.Instance.ClothingPatternIds(style, skirt))
        {
            global::System.FormattableString patternLabelFormat = $"{id:D3}";
            string label = FormattableString.Invariant(patternLabelFormat);
            var choice = new Choice(id, label);
            choices.Add(choice);
        }

        return choices;
    }

    internal static Image ReadThumbnail(
        int slot,
        int pattern,
        bool skirt,
        Vector2I thumbnailSize)
    {
        var bytes = Assets.Instance.ReadClothingPattern(slot, pattern, skirt)
            ?? throw new FileNotFoundException($"Clothing texture {slot}/{pattern} is missing.");
        using var source = new Image();
        bool bitmap = bytes.AsSpan().StartsWith("BM"u8);
        var status = bitmap ? CharacterBitmap.Load(source, bytes) : source.LoadPngFromBuffer(bytes);
        if (status != Error.Ok || source.IsEmpty())
        {
            throw new InvalidDataException($"Could not decode clothing texture {slot}/{pattern} ({status}).");
        }

        source.Convert(Image.Format.Rgba8);
        float widthScale = (float)thumbnailSize.X / source.GetWidth();
        float heightScale = (float)thumbnailSize.Y / source.GetHeight();
        float scale = Mathf.Min(widthScale, heightScale);
        int scaledWidth = Mathf.RoundToInt(source.GetWidth() * scale);
        int scaledHeight = Mathf.RoundToInt(source.GetHeight() * scale);
        int width = Mathf.Max(MinimumThumbnailDimension, scaledWidth);
        int height = Mathf.Max(MinimumThumbnailDimension, scaledHeight);
        source.Resize(width, height, Image.Interpolation.Lanczos);
        var image = Image.CreateEmpty(
            thumbnailSize.X,
            thumbnailSize.Y,
            false,
            Image.Format.Rgba8);
        image.Fill(Colors.Transparent);
        var scaledSize = new Vector2I(width, height);
        var sourceRect = new Rect2I(Vector2I.Zero, scaledSize);
        var destination = (thumbnailSize - scaledSize) / 2;
        image.BlitRect(source, sourceRect, destination);

        return image;
    }

    internal static Settings Read(ReadOnlySpan<byte> record, bool skirt)
    {
        int adjustmentOffset = skirt ? 0 : ShirtAdjustmentOffset;
        int patternOffset = skirt ? PatternOffset : ShirtPatternOffset;
        var pattern = record[patternOffset..];
        int id = BinaryPrimitives.ReadInt32LittleEndian(pattern);
        var hueBytes = record[(HueOffset + adjustmentOffset)..];
        int hue = BinaryPrimitives.ReadInt32LittleEndian(hueBytes);
        var lightnessBytes = record[(LightnessOffset + adjustmentOffset)..];
        int lightness = BinaryPrimitives.ReadInt32LittleEndian(lightnessBytes);
        var shadowHueBytes = record[(ShadowHueOffset + adjustmentOffset)..];
        int shadowHue = BinaryPrimitives.ReadInt32LittleEndian(shadowHueBytes);
        var shadowLightnessBytes = record[(ShadowLightnessOffset + adjustmentOffset)..];
        int shadowLightness = BinaryPrimitives.ReadInt32LittleEndian(shadowLightnessBytes);

        return new Settings(
            id,
            hue,
            lightness,
            shadowHue,
            shadowLightness);
    }

    internal static void Write(Span<byte> record, bool skirt, Settings settings)
    {
        // The card stores both texture adjustments before the selection flags and both shadow adjustments after.
        int adjustmentOffset = skirt ? 0 : ShirtAdjustmentOffset;
        int patternOffset = skirt ? PatternOffset : ShirtPatternOffset;
        var pattern = record[patternOffset..];
        BinaryPrimitives.WriteInt32LittleEndian(pattern, settings.Id);
        var hue = record[(HueOffset + adjustmentOffset)..];
        BinaryPrimitives.WriteInt32LittleEndian(hue, settings.Hue);
        var lightness = record[(LightnessOffset + adjustmentOffset)..];
        BinaryPrimitives.WriteInt32LittleEndian(lightness, settings.Lightness);
        var shadowHue = record[(ShadowHueOffset + adjustmentOffset)..];
        BinaryPrimitives.WriteInt32LittleEndian(shadowHue, settings.ShadowHue);
        var shadowLightness = record[(ShadowLightnessOffset + adjustmentOffset)..];
        BinaryPrimitives.WriteInt32LittleEndian(shadowLightness, settings.ShadowLightness);
    }
}
