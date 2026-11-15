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
    internal sealed record LiquidFamily(string Name, int Width, int Height, int X, int Y);
    private readonly string[][] _rows;

    private CharacterSkinTextures(string[][] rows)
    {
        _rows = rows;
    }

    internal static CharacterSkinTextures Read(bool male, CardModelOverrides? overrides)
    {
        string member = male ? "jg2p_00_00_00_02.lst" : "jg2p_00_01_00_02.lst";
        byte[]? bytes = overrides is null ? Assets.Instance.ReadMember(TableArchive, member) : overrides.ReadArchive(TableArchive, member)?.Bytes;
        if (bytes is null)
            throw new FileNotFoundException("The character skin table is missing.", member);

        return Parse(bytes);
    }

    internal static CharacterSkinTextures Parse(byte[] bytes)
    {
        var lines = Encoding.ASCII.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var rows = new string[lines.Length][];
        for (int index = 0; index < lines.Length; index++)
        {
            rows[index] = lines[index].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (rows[index].Length < MaterialColumns + 1)
                throw new InvalidDataException("The character skin table has an incomplete row.");
        }
        if (rows.Length <= LiquidNameRow)
            throw new InvalidDataException("The character skin table is incomplete.");

        return new CharacterSkinTextures(rows);
    }

    internal static Image? DecodeImage(AssetFile file)
    {
        byte[] bytes = file.Bytes;
        string extension = CharacterTextureFormat.Extension(file.Name, bytes);
        if (extension == ".bmp" && bytes.Length >= BitmapHeaderBytes && bytes[0] == 0 && bytes[1] == 0)
        {
            bytes = (byte[])bytes.Clone();
            bytes[0] = (byte)'B';
            bytes[1] = (byte)'M';
        }
        var image = new Image();
        Error result = extension switch
        {
            ".bmp" => CharacterBitmap.Load(image, bytes),
            ".tga" => image.LoadTgaFromBuffer(bytes),
            ".png" => image.LoadPngFromBuffer(bytes),
            ".dds" => CharacterDds.Load(image, bytes),
            _ => Error.FileUnrecognized,
        };
        if (result == Error.Ok)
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
        int column = Column(part);
        if (column < 0 || _rows[1][column] == "0")
            return null;

        string name = _rows[1][column];
        if (part == "tikubi_00")
        {
            name = Substitute(name, areolaType);

            return Substitute(name, areolaColor);
        }

        return Substitute(name, height);
    }

    internal int AtlasSize(string part)
    {
        int column = Column(part);

        return column < 0 ? 0 : Number(3, column);
    }

    internal string? Tan(string part, int slot)
    {
        int column = Column(part);
        int row = slot < 2 ? slot + 4 : slot + 9;
        if (column < 0 || row >= _rows.Length || _rows[row][column] == "0")
            return null;

        return _rows[row][column];
    }

    internal LiquidFamily Liquid(int family)
    {
        int row = family < BodyFamilies ? 6 : 7;
        int column = (family < BodyFamilies ? family : family - BodyFamilies) * 2 + 1;
        string name = _rows[LiquidNameRow][family + 1];
        int width = Number(row, column);
        int height = Number(row, column + 1);
        int x = Number(row + 2, column);
        int y = Number(row + 2, column + 1);

        return new LiquidFamily(
            name,
            width,
            height,
            x,
            y);
    }

    private int Column(string part)
    {
        for (int column = 1; column <= MaterialColumns; column++)
        {
            string material = _rows[0][column];
            int separator = material.IndexOf("_M_", StringComparison.Ordinal);
            string name = separator >= 0 ? material[(separator + 3)..] : material;
            if (name == part)
                return column;
        }

        return -1;
    }

    private int Number(int row, int column)
    {
        return int.Parse(_rows[row][column], CultureInfo.InvariantCulture);
    }

    private static string Substitute(string name, int value)
    {
        const string placeholder = "%02d";
        int index = name.IndexOf(placeholder, StringComparison.Ordinal);
        if (index < 0)
            return name;

        string formatted = value.ToString("D2", CultureInfo.InvariantCulture);

        return string.Concat(name.AsSpan(0, index), formatted, name.AsSpan(index + placeholder.Length));
    }
}
