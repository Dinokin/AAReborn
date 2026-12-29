using System.Globalization;
using System.Runtime.CompilerServices;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original;

namespace AAReborn.Characters.Appearance;

internal sealed class OriginalSkinTextures
{
    private const int MaterialColumns = 8;
    private const int BodyFamilies = 4;
    private const int LiquidNameRow = 10;
    private const int FirstTanRow = 4;
    private const int InitialTanRows = 2;
    private const int ExtendedTanRowOffset = LiquidNameRow + 1 - InitialTanRows;
    private static readonly ConditionalWeakTable<byte[], OriginalSkinTextures> Tables = new();
    private readonly Dictionary<string, int> _materialColumns = new(StringComparer.Ordinal);
    private readonly string[][] _rows;

    private OriginalSkinTextures(string[][] rows)
    {
        _rows = rows;

        for (var column = 1; column <= MaterialColumns; column++)
            _materialColumns.TryAdd(MaterialPart(rows[0][column]), column);
    }

    internal int TanSlots => Math.Max(InitialTanRows, _rows.Length - ExtendedTanRowOffset);

    internal static OriginalSkinTextures Read(bool male, CardModelOverrides? overrides)
    {
        string member = male ? "jg2p_00_00_00_02.lst" : "jg2p_00_01_00_02.lst";
        byte[]? tableBytes = overrides is null ? Assets.Instance.ReadSharedMember(OriginalTableFiles.Maker, member) : overrides.ReadArchive(OriginalTableFiles.Maker, member)?.Bytes;

        if (tableBytes is null)
            throw new FileNotFoundException("The character skin table is missing.", member);

        return Tables.GetValue(tableBytes, Parse);
    }

    internal static OriginalSkinTextures Parse(byte[] tableBytes)
    {
        string[] lines = OriginalTableFormat.ReadAsciiLines(tableBytes, StringSplitOptions.RemoveEmptyEntries);
        var rows = new string[lines.Length][];

        for (var rowIndex = 0; rowIndex < lines.Length; rowIndex++)
        {
            rows[rowIndex] = OriginalTableFormat.ReadWhitespaceColumns(lines[rowIndex]);

            if (rows[rowIndex].Length < MaterialColumns + 1)
                throw new InvalidDataException("The character skin table has an incomplete row.");
        }

        if (rows.Length <= LiquidNameRow)
            throw new InvalidDataException("The character skin table is incomplete.");

        return new OriginalSkinTextures(rows);
    }

    internal string? TexturePattern(string part)
    {
        int column = FindMaterialColumn(part);

        return column < 0 || _rows[1][column] == "0" ? null : _rows[1][column];
    }

    internal string? Texture(string part, int height, int areolaType, int areolaColor)
    {
        string? name = TexturePattern(part);

        if (name is null)
            return null;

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
        int tanRow = slot < InitialTanRows ? slot + FirstTanRow : slot + ExtendedTanRowOffset;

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

        return new LiquidFamily(name, width, height, atlasOffsetX, atlasOffsetY);
    }

    private int FindMaterialColumn(string part) => _materialColumns.GetValueOrDefault(part, -1);

    private static string MaterialPart(string materialName)
    {
        const string separator = "_M_";
        int separatorOffset = materialName.IndexOf(separator, StringComparison.Ordinal);

        return separatorOffset < 0 ? materialName : materialName[(separatorOffset + separator.Length)..];
    }

    private int ReadIntegerCell(int tableRow, int tableColumn) => int.Parse(_rows[tableRow][tableColumn], CultureInfo.InvariantCulture);

    private static string Substitute(string name, int selectionIndex)
    {
        const string placeholder = "%02d";
        int placeholderOffset = name.IndexOf(placeholder, StringComparison.Ordinal);

        if (placeholderOffset < 0)
            return name;

        var formatted = selectionIndex.ToString("D2", CultureInfo.InvariantCulture);

        return string.Concat(name.AsSpan(0, placeholderOffset), formatted, name.AsSpan(placeholderOffset + placeholder.Length));
    }

    internal sealed record LiquidFamily(string Name, int Width, int Height, int AtlasOffsetX, int AtlasOffsetY);
}