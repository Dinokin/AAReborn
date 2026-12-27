using AAReborn.Formats.Original;

namespace AAReborn.AssetLoading;

internal static class OriginalEncounterTables
{
    internal static IEnumerable<string[]> ReadRows(string member, Func<string, string, byte[]?> readMember) => OriginalTableFormat.ReadEncounterRows(ReadTable(member, readMember));

    internal static TableSource ReadSource(string member, Func<string, string, byte[]?> readMember)
    {
        if (readMember.Target is Assets assets && readMember == assets.ReadMember)
        {
            byte[] bytes = assets.ReadSharedMember(OriginalTableFiles.Encounters, member) ?? throw new FileNotFoundException($"Original encounter table '{member}' is missing.", member);

            return new TableSource(bytes, true);
        }

        return new TableSource(ReadTable(member, readMember), false);
    }

    private static byte[] ReadTable(string member, Func<string, string, byte[]?> readMember) => readMember(OriginalTableFiles.Encounters, member) ?? throw new FileNotFoundException($"Original encounter table '{member}' is missing.", member);

    internal readonly record struct TableSource(byte[] Bytes, bool Shared);
}