using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Textures;

namespace AAReborn.Characters.Appearance.Overrides;

internal readonly record struct AauTanEdits(string? Name, uint? Color);

internal sealed partial class CardModelOverrides
{
    internal const uint DefaultTanColor = 0xff8c4b2a;
    private static readonly byte[] EmptyTan = Convert.FromHexString("424D7E000000000000007A0000006C0000000100000001000000010018000000000004000000130B0000130B00000000000000000000424752730000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000200000000000000000000000000000000000000");
    internal AauTanEdits TanEdits { get; set; }
    private string TanName => TanEdits.Name ?? _metadata.Tan;
    internal uint CustomTanColor => TanEdits.Color ?? (_metadata.HasTanColor ? _metadata.TanColor : DefaultTanColor);

    private AssetFile? ReadTan(int component)
    {
        if (TanName.Length == 0)
            return null;

        var stem = $"tan/{TanName}/{component.ToString("D2", CultureInfo.InvariantCulture)}";

        foreach (string extension in CharacterTextureFormat.Extensions)
        {
            string path = stem + extension;

            if (ReadOverride(path, true) is { } bytes)
                return new AssetFile(path, bytes);
        }

        return new AssetFile(stem + ".bmp", EmptyTan);
    }

    private static int? TryTanComponent(string member)
    {
        string[] parts = Path.GetFileNameWithoutExtension(member).Split('_');

        if (parts.Length != 5 || !parts[0].Equals("A00", StringComparison.OrdinalIgnoreCase) || parts[1] != "00" || parts[2] != "00")
            return null;

        string extension = Path.GetExtension(member);

        if (!extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase))
            return null;

        return int.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out int component) && component >= 0 && component < AauCardMetadata.TanComponentCount ? component : null;
    }
}