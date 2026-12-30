using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original;

namespace AAReborn.Rendering.Characters.LowDetail;

internal static class OriginalCampusAvatarTables
{
    private const int LowSkinColumns = 3;
    private const int WardrobeMaterialRow = 4;
    private const int WardrobeTextureRow = 5;
    private const int HosieryColumn = 5;
    private const int SecondaryHosieryColumn = 7;
    private const int HosieryUnderwearColumn = 9;

    internal static PartsTable ReadParts(int gender, CardModelOverrides? overrides, bool includeFrameGroups)
    {
        string name = gender == 0 ? "jg2pl_00_00_00_03.lst" : "jg2pl_00_01_00_03.lst";
        byte[]? skinTableBytes = overrides is null ? Assets.Instance.ReadSharedMember(OriginalTableFiles.Play, name) : overrides.ReadArchive(OriginalTableFiles.Play, name)?.Bytes;

        if (skinTableBytes is null)
            throw new FileNotFoundException("The campus skin table is missing.", name);

        string[] lines = OriginalTableFormat.ReadAsciiLines(skinTableBytes);

        if (lines.Length < 2)
            throw new InvalidDataException("The campus skin table is incomplete.");

        var rows = new string[2][];

        for (var rowIndex = 0; rowIndex < rows.Length; rowIndex++)
        {
            rows[rowIndex] = OriginalTableFormat.ReadWhitespaceColumns(lines[rowIndex]);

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
            byte[]? frameBytes = overrides is null ? Assets.Instance.ReadSharedMember(OriginalTableFiles.Play, frameTable) : overrides.ReadArchive(OriginalTableFiles.Play, frameTable)?.Bytes;

            if (frameBytes is null)
                throw new InvalidDataException($"Missing campus avatar frame table '{frameTable}'.");

            lines = OriginalTableFormat.ReadAsciiLines(frameBytes);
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

        string[] materials = OriginalTableFormat.ReadWhitespaceColumns(lines[WardrobeMaterialRow]);
        string[] textures = OriginalTableFormat.ReadWhitespaceColumns(lines[WardrobeTextureRow]);

        if (materials.Length <= HosieryUnderwearColumn || textures.Length <= HosieryUnderwearColumn)
            return [];

        return
        [
            new WardrobeCompositePart(materials[HosieryColumn], textures[HosieryColumn], WardrobeCompositeMode.Hosiery),
            new WardrobeCompositePart(materials[SecondaryHosieryColumn], textures[SecondaryHosieryColumn], WardrobeCompositeMode.Hosiery),
            new WardrobeCompositePart(materials[HosieryUnderwearColumn], textures[HosieryUnderwearColumn], WardrobeCompositeMode.UnderwearWithHosiery)
        ];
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