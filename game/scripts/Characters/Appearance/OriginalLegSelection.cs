using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Characters.Appearance;

internal static class OriginalLegSelection
{
    internal const int SockCount = 6;
    internal const int ShoeCount = 5;
    internal const int IntegratedSockSelection = 5;
    private const int FirstShoeRow = 12;

    internal static IEnumerable<Branch> Read(bool male)
    {
        var file = $"jg2p_00_{(male ? 0 : 1):00}_00_03.lst";
        byte[]? legTableBytes = Assets.Instance.ReadMember(OriginalTableFiles.Maker, file);

        if (legTableBytes is null)
            yield break;

        foreach (string line in OriginalTableFormat.ReadAsciiLines(legTableBytes))
        {
            string[] tableColumns = OriginalTableFormat.ReadWhitespaceColumns(line);

            if (tableColumns.Length == 0 || !int.TryParse(tableColumns[0], out int shoeRowId) || shoeRowId is < FirstShoeRow or >= FirstShoeRow + ShoeCount)
                continue;

            int shoes = shoeRowId - FirstShoeRow;

            for (var socks = 0; socks < SockCount && socks + 1 < tableColumns.Length; socks++)
            {
                string name = tableColumns[socks + 1];

                if (name != "0")
                    yield return new Branch(shoes, socks, name);
            }
        }
    }

    internal sealed record Branch(int Shoes, int Socks, string Name);
}