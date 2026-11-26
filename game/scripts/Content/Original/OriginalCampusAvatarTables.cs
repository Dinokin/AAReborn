using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;

namespace AAReborn.Content.Original;

internal enum CampusFootwearMode
{
    Indoor = 0,
    Outdoor = 1,
    SocksOnly = 2,
    Barefoot = 3,
}

internal static class OriginalCampusAvatarTables
{
    private const int LowSkinColumns = 3;
    // Native 0x4E0DC0 maps rooms to indoor, outdoor, sock-only or barefoot footwear.
    private static readonly byte[] RoomFootwear =
    [
        1, 1, 1, 1, 2, 2, 3, 3, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 3, 1, 1, 3,
        0, 0, 0, 2, 1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 3, 0,
        0, 0, 0, 2, 1,
    ];

    internal sealed record SkinPart(string Material, string Texture);

    internal static CampusFootwearMode FootwearInRoom(int room)
    {
        return (uint)room < RoomFootwear.Length ? (CampusFootwearMode)RoomFootwear[room] : CampusFootwearMode.Indoor;
    }

    internal static SkinPart[] ReadSkinTable(bool male, CardModelOverrides? overrides)
    {
        string name = male ? "jg2pl_00_00_00_03.lst" : "jg2pl_00_01_00_03.lst";
        byte[]? skinTableBytes = overrides is null ? Assets.Instance.ReadMember("jg2p00_00_00", name) : overrides.ReadArchive("jg2p00_00_00", name)?.Bytes;
        if (skinTableBytes is null)
            throw new FileNotFoundException("The campus skin table is missing.", name);

        var lines = Encoding.ASCII.GetString(skinTableBytes).Split('\n');
        if (lines.Length < 2)
            throw new InvalidDataException("The campus skin table is incomplete.");

        var rows = new string[2][];
        for (int rowIndex = 0; rowIndex < rows.Length; rowIndex++)
        {
            rows[rowIndex] = lines[rowIndex].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (rows[rowIndex].Length <= LowSkinColumns)
                throw new InvalidDataException("The campus skin table has an incomplete skin row.");
        }

        return Enumerable.Range(1, LowSkinColumns).Select(column => new SkinPart(rows[0][column], rows[1][column])).ToArray();
    }

    internal static Dictionary<int, string[]> ReadFrameGroups(string name, CardModelOverrides? overrides)
    {
        var frameGroupTableBytes = overrides is null ? Assets.Instance.ReadMember("jg2p00_00_00", name) : overrides.ReadArchive("jg2p00_00_00", name)?.Bytes;
        if (frameGroupTableBytes is null)
        {
            string message = $"Missing campus avatar frame table '{name}'.";
            throw new InvalidDataException(message);
        }
        var groups = new Dictionary<int, string[]>();
        foreach (var tableRow in Encoding.ASCII.GetString(frameGroupTableBytes).Split('\n'))
        {
            var columns = tableRow.TrimEnd('\r', '\0').Split('\t');
            if (columns.Length > 1 && int.TryParse(columns[0], out int group))
            {
                groups[group] = columns.Skip(1)
                    .Where(
                        frameNameCell => frameNameCell is not ("" or "0"))
                    .ToArray();
            }
        }

        return groups;
    }
}
