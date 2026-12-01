using System.Globalization;
using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;

namespace AAReborn.Content.Original;

internal sealed class OriginalSkinTextures
{
    private const string TableArchive = "jg2e00_00_00";
    private const int MaterialColumns = 8;
    private const int BodyFamilies = 4;
    private const int LiquidNameRow = 10;
    internal sealed record LiquidFamily(string Name, int Width, int Height, int AtlasOffsetX, int AtlasOffsetY);
    private readonly string[][] _rows;
    private readonly Dictionary<string, int> _materialColumns = new(StringComparer.Ordinal);

    private OriginalSkinTextures(string[][] rows)
    {
        _rows = rows;
        for (int column = 1; column <= MaterialColumns; column++)
            _materialColumns.TryAdd(MaterialPart(rows[0][column]), column);
    }

    internal static OriginalSkinTextures Read(bool male, CardModelOverrides? overrides)
    {
        string member = male ? "jg2p_00_00_00_02.lst" : "jg2p_00_01_00_02.lst";
        byte[]? tableBytes = overrides is null ? Assets.Instance.ReadMember(TableArchive, member) : overrides.ReadArchive(TableArchive, member)?.Bytes;
        if (tableBytes is null)
            throw new FileNotFoundException("The character skin table is missing.", member);

        return Parse(tableBytes);
    }

    internal static OriginalSkinTextures Parse(byte[] tableBytes)
    {
        var lines = Encoding.ASCII.GetString(tableBytes).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var rows = new string[lines.Length][];
        for (int rowIndex = 0; rowIndex < lines.Length; rowIndex++)
        {
            rows[rowIndex] = lines[rowIndex].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (rows[rowIndex].Length < MaterialColumns + 1)
                throw new InvalidDataException("The character skin table has an incomplete row.");
        }
        if (rows.Length <= LiquidNameRow)
            throw new InvalidDataException("The character skin table is incomplete.");

        return new OriginalSkinTextures(rows);
    }

    internal string? Texture(
        string part,
        int height,
        int areolaType,
        int areolaColor)
    {
        int materialColumn = FindMaterialColumn(part);
        if (materialColumn < 0 || _rows[1][materialColumn] == "0")
            return null;

        string name = _rows[1][materialColumn];
        if (part == "tikubi_00")
        {
            name = Substitute(name, areolaType);

            return Substitute(name, areolaColor);
        }

        return Substitute(name, height);
    }

    internal int AtlasSize(string part)
    {
        int materialColumn = FindMaterialColumn(part);

        return materialColumn < 0 ? 0 : ReadIntegerCell(3, materialColumn);
    }

    internal string? Ramp(string materialName)
    {
        int materialColumn = FindMaterialColumn(MaterialPart(materialName));

        return materialColumn < 0 || _rows[2][materialColumn] == "0" ? null : _rows[2][materialColumn];
    }

    internal string? Tan(string part, int slot)
    {
        int materialColumn = FindMaterialColumn(part);
        int tanRow = slot < 2 ? slot + 4 : slot + 9;
        if (materialColumn < 0 || tanRow >= _rows.Length || _rows[tanRow][materialColumn] == "0")
            return null;

        return _rows[tanRow][materialColumn];
    }

    internal LiquidFamily Liquid(int family)
    {
        int familyDimensionsRow = family < BodyFamilies ? 6 : 7;
        int familyDimensionsColumn = (family < BodyFamilies ? family : family - BodyFamilies) * 2 + 1;
        string name = _rows[LiquidNameRow][family + 1];
        int width = ReadIntegerCell(familyDimensionsRow, familyDimensionsColumn);
        int height = ReadIntegerCell(familyDimensionsRow, familyDimensionsColumn + 1);
        int atlasOffsetX = ReadIntegerCell(familyDimensionsRow + 2, familyDimensionsColumn);
        int atlasOffsetY = ReadIntegerCell(familyDimensionsRow + 2, familyDimensionsColumn + 1);

        return new LiquidFamily(
            name,
            width,
            height,
            atlasOffsetX,
            atlasOffsetY);
    }

    private int FindMaterialColumn(string part)
    {
        return _materialColumns.GetValueOrDefault(part, -1);
    }

    private static string MaterialPart(string materialName)
    {
        const string separator = "_M_";
        int separatorOffset = materialName.IndexOf(separator, StringComparison.Ordinal);

        return separatorOffset < 0 ? materialName : materialName[(separatorOffset + separator.Length)..];
    }

    private int ReadIntegerCell(int tableRow, int tableColumn)
    {
        return int.Parse(_rows[tableRow][tableColumn], CultureInfo.InvariantCulture);
    }

    private static string Substitute(string name, int selectionIndex)
    {
        const string placeholder = "%02d";
        int placeholderOffset = name.IndexOf(placeholder, StringComparison.Ordinal);
        if (placeholderOffset < 0)
            return name;

        string formatted = selectionIndex.ToString("D2", CultureInfo.InvariantCulture);

        return string.Concat(name.AsSpan(0, placeholderOffset), formatted, name.AsSpan(placeholderOffset + placeholder.Length));
    }
}
