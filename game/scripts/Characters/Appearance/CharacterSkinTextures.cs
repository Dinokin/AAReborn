using System.Globalization;
using System.Text;
using Godot;

internal sealed class CharacterSkinTextures
{
    private const string TableArchive = "jg2e00_00_00";
    private const int MaterialColumns = 8;
    private const int BodyFamilies = 4;
    private const int LiquidNameRow = 10;
    private const int BitmapHeaderBytes = 54;
    internal sealed record LiquidFamily(string Name, int Width, int Height, int AtlasOffsetX, int AtlasOffsetY);
    private readonly string[][] _rows;

    private CharacterSkinTextures(string[][] rows)
    {
        _rows = rows;
    }

    internal static CharacterSkinTextures Read(bool male, CardModelOverrides? overrides)
    {
        string member = male ? "jg2p_00_00_00_02.lst" : "jg2p_00_01_00_02.lst";
        byte[]? tableBytes = overrides is null ? Assets.Instance.ReadMember(TableArchive, member) : overrides.ReadArchive(TableArchive, member)?.Bytes;
        if (tableBytes is null)
            throw new FileNotFoundException("The character skin table is missing.", member);

        return Parse(tableBytes);
    }

    internal static CharacterSkinTextures Parse(byte[] tableBytes)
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

        return new CharacterSkinTextures(rows);
    }

    internal static Image? DecodeImage(AssetFile file)
    {
        byte[] textureBytes = file.Bytes;
        string extension = CharacterTextureFormat.Extension(file.Name, textureBytes);
        if (extension == ".bmp" && textureBytes.Length >= BitmapHeaderBytes && textureBytes[0] == 0 && textureBytes[1] == 0)
        {
            textureBytes = (byte[])textureBytes.Clone();
            textureBytes[0] = (byte)'B';
            textureBytes[1] = (byte)'M';
        }
        var image = new Image();
        Error decodeResult = extension switch
        {
            ".bmp" => CharacterBitmap.Load(image, textureBytes),
            ".tga" => image.LoadTgaFromBuffer(textureBytes),
            ".png" => image.LoadPngFromBuffer(textureBytes),
            ".dds" => CharacterDds.Load(image, textureBytes),
            _ => Error.FileUnrecognized,
        };
        if (decodeResult == Error.Ok)
            return image;

        image.Dispose();

        return null;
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
        for (int candidateColumn = 1; candidateColumn <= MaterialColumns; candidateColumn++)
        {
            string material = _rows[0][candidateColumn];
            int separator = material.IndexOf("_M_", StringComparison.Ordinal);
            string name = separator >= 0 ? material[(separator + 3)..] : material;
            if (name == part)
                return candidateColumn;
        }

        return -1;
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
