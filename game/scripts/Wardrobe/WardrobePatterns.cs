using System.Buffers.Binary;

internal static class WardrobePatterns
{
    internal const int MinHue = -359;
    internal const int MaxHue = 359;
    internal const int MinLightness = -100;
    internal const int MaxLightness = 100;

    internal readonly record struct Choice(int Id, string Label);
    internal readonly record struct Settings(
        int Id,
        int Hue,
        int Lightness,
        int ShadowHue,
        int ShadowLightness);

    internal static IReadOnlyList<Choice> List(int style, bool skirt)
    {
        var result = new List<Choice>
        {
            new(0, "Plain")
        };
        foreach (int id in Assets.Instance.ClothingPatternIds(style, skirt))
        {
            result.Add(new Choice(id, FormattableString.Invariant($"{id:D3}")));
        }

        return result;
    }

    internal static Settings Read(ReadOnlySpan<byte> record, bool skirt)
    {
        int offset = skirt ? 0 : 8;

        return new Settings(
            BinaryPrimitives.ReadInt32LittleEndian(record[(skirt ? 0x30 : 0x34)..]),
            BinaryPrimitives.ReadInt32LittleEndian(record[(0x38 + offset)..]),
            BinaryPrimitives.ReadInt32LittleEndian(record[(0x3c + offset)..]),
            BinaryPrimitives.ReadInt32LittleEndian(record[(0x4b + offset)..]),
            BinaryPrimitives.ReadInt32LittleEndian(record[(0x4f + offset)..]));
    }

    internal static void Write(Span<byte> record, bool skirt, Settings settings)
    {
        // The card stores both texture adjustments before the selection flags and both shadow adjustments after.
        int offset = skirt ? 0 : 8;
        BinaryPrimitives.WriteInt32LittleEndian(record[(skirt ? 0x30 : 0x34)..], settings.Id);
        BinaryPrimitives.WriteInt32LittleEndian(record[(0x38 + offset)..], settings.Hue);
        BinaryPrimitives.WriteInt32LittleEndian(record[(0x3c + offset)..], settings.Lightness);
        BinaryPrimitives.WriteInt32LittleEndian(record[(0x4b + offset)..], settings.ShadowHue);
        BinaryPrimitives.WriteInt32LittleEndian(record[(0x4f + offset)..], settings.ShadowLightness);
    }
}
