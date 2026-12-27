using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;

namespace AAReborn.Content.Original;

internal enum CampusFootwearMode
{
    Indoor = 0,
    Outdoor = 1,
    SocksOnly = 2,
    Barefoot = 3
}

internal static class OriginalCampusAvatarTables
{
    private const int LowSkinColumns = 3;
    private const int WardrobeMaterialRow = 4;
    private const int WardrobeTextureRow = 5;
    private const int HosieryColumn = 5;
    private const int SecondaryHosieryColumn = 7;

    private const int HosieryUnderwearColumn = 9;

    // Native 0x4E0DC0 maps rooms to indoor, outdoor, sock-only or barefoot footwear.
    private static readonly byte[] RoomFootwear = [1, 1, 1, 1, 2, 2, 3, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 3, 1, 1, 3, 0, 0, 0, 2, 1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 3, 0, 0, 0, 0, 2, 1];

    internal static CampusFootwearMode FootwearInRoom(int room) => (uint)room < RoomFootwear.Length ? (CampusFootwearMode)RoomFootwear[room] : CampusFootwearMode.Indoor;

    internal static PartsTable ReadParts(int gender, CardModelOverrides? overrides, bool includeFrameGroups)
    {
        string name = gender == 0 ? "jg2pl_00_00_00_03.lst" : "jg2pl_00_01_00_03.lst";
        byte[]? skinTableBytes = overrides is null ? Assets.Instance.ReadSharedMember("jg2p00_00_00", name) : overrides.ReadArchive("jg2p00_00_00", name)?.Bytes;

        if (skinTableBytes is null)
            throw new FileNotFoundException("The campus skin table is missing.", name);

        string[] lines = Encoding.ASCII.GetString(skinTableBytes).Split('\n');

        if (lines.Length < 2)
            throw new InvalidDataException("The campus skin table is incomplete.");

        var rows = new string[2][];

        for (var rowIndex = 0; rowIndex < rows.Length; rowIndex++)
        {
            rows[rowIndex] = lines[rowIndex].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

            if (rows[rowIndex].Length <= LowSkinColumns)
                throw new InvalidDataException("The campus skin table has an incomplete skin row.");
        }

        var skins = new SkinPart[LowSkinColumns];

        for (var column = 0; column < skins.Length; column++)
            skins[column] = new SkinPart(rows[0][column + 1], rows[1][column + 1]);

        WardrobeCompositePart[] wardrobeComposites = ReadWardrobeComposites(lines);

        if (!includeFrameGroups)
            return new PartsTable(skins, wardrobeComposites, null);

        string frameTable = FormattableString.Invariant($"jg2pl_00_{gender:D2}_00_03.lst");

        if (frameTable != name)
        {
            byte[]? frameBytes = overrides is null ? Assets.Instance.ReadSharedMember("jg2p00_00_00", frameTable) : overrides.ReadArchive("jg2p00_00_00", frameTable)?.Bytes;

            if (frameBytes is null)
                throw new InvalidDataException($"Missing campus avatar frame table '{frameTable}'.");

            lines = Encoding.ASCII.GetString(frameBytes).Split('\n');
        }

        var groups = new Dictionary<int, string[]>();

        foreach (string tableRow in lines)
        {
            string[] columns = tableRow.TrimEnd('\r', '\0').Split('\t');

            if (columns.Length > 1 && int.TryParse(columns[0], out int group))
                groups[group] = columns.Skip(1).Where(frameNameCell => frameNameCell is not ("" or "0")).ToArray();
        }

        return new PartsTable(skins, wardrobeComposites, groups);
    }

    private static WardrobeCompositePart[] ReadWardrobeComposites(string[] lines)
    {
        if (lines.Length <= WardrobeTextureRow)
            return [];

        string[] materials = lines[WardrobeMaterialRow].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string[] textures = lines[WardrobeTextureRow].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        if (materials.Length <= HosieryUnderwearColumn || textures.Length <= HosieryUnderwearColumn)
            return [];

        return [new WardrobeCompositePart(materials[HosieryColumn], textures[HosieryColumn], WardrobeCompositeMode.Hosiery), new WardrobeCompositePart(materials[SecondaryHosieryColumn], textures[SecondaryHosieryColumn], WardrobeCompositeMode.Hosiery), new WardrobeCompositePart(materials[HosieryUnderwearColumn], textures[HosieryUnderwearColumn], WardrobeCompositeMode.UnderwearWithHosiery)];
    }

    internal enum WardrobeCompositeMode
    {
        Hosiery,
        UnderwearWithHosiery
    }

    internal sealed record SkinPart(string Material, string Texture);
    internal sealed record WardrobeCompositePart(string Material, string Texture, WardrobeCompositeMode Mode);
    internal sealed record PartsTable(SkinPart[] Skins, WardrobeCompositePart[] WardrobeComposites, Dictionary<int, string[]>? FrameGroups);
}