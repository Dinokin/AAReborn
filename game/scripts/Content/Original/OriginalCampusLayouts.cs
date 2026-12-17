using System.Globalization;
using AAReborn.Formats.Original;
using Godot;

namespace AAReborn.Content.Original;

internal sealed record OriginalCampusSprite(string File, string Label, Rect2 Bounds);

internal static class OriginalCampusLayouts
{
    private const string LayoutPack = "jg2p00_00_00";
    private const int TextureDefinitionFieldCount = 3;
    private const int SpriteFieldCount = 6;
    private const int TextureLabelColumn = 0;
    private const int TextureFileColumn = 2;
    private const int SpriteNameColumn = 0;
    private const int SpriteTextureColumn = 1;
    private const int SpriteWidthColumn = 2;
    private const int SpriteHeightColumn = 3;
    private const int SpriteXColumn = 4;
    private const int SpriteYColumn = 5;

    internal static Dictionary<string, OriginalCampusSprite> ReadMap(Func<string, string, byte[]?> readMember) => Read(readMember(LayoutPack, "2DMap.lst"), true);

    internal static Dictionary<string, OriginalCampusSprite> ReadClothesSelector(Func<string, string, byte[]?> readMember) => Read(readMember(LayoutPack, "ClothSelectUI.lst"), false);

    private static string MapLabel(string name)
    {
        int first = name.IndexOf('_');

        if (first < 0)
            return name;

        int second = name.IndexOf('_', first + 1);

        return name[(second < 0 ? first + 1 : second + 1)..];
    }

    private static Dictionary<string, OriginalCampusSprite> Read(byte[]? bytes, bool map)
    {
        var sprites = new Dictionary<string, OriginalCampusSprite>(StringComparer.Ordinal);
        var textures = new List<TextureRow>();
        var spriteRows = false;

        foreach (string line in OriginalTableFormat.ReadLines(bytes))
        {
            if (line == "SP")
                spriteRows = true;

            string[] columns = line.Split('\t');

            if (!spriteRows && columns.Length >= TextureDefinitionFieldCount)
            {
                textures.Add(new TextureRow(columns[TextureLabelColumn], columns[TextureFileColumn]));
            }
            else if (spriteRows &&
                columns.Length >= SpriteFieldCount &&
                int.TryParse(columns[SpriteTextureColumn], CultureInfo.InvariantCulture, out int texture) &&
                texture >= 0 &&
                texture < textures.Count &&
                int.TryParse(columns[SpriteWidthColumn], CultureInfo.InvariantCulture, out int width) &&
                int.TryParse(columns[SpriteHeightColumn], CultureInfo.InvariantCulture, out int height) &&
                int.TryParse(columns[SpriteXColumn], CultureInfo.InvariantCulture, out int x) &&
                int.TryParse(columns[SpriteYColumn], CultureInfo.InvariantCulture, out int y))
            {
                TextureRow row = textures[texture];
                string name = columns[SpriteNameColumn];

                if (map && name.StartsWith("BG_", StringComparison.Ordinal))
                    name = "BG";

                sprites[name] = new OriginalCampusSprite(row.File, map ? row.Label : "", new Rect2(x, y, width, height));
            }
        }

        return sprites;
    }

    private sealed record TextureRow(string Name, string File)
    {
        private string? _label;
        internal string Label => _label ??= MapLabel(Name);
    }
}