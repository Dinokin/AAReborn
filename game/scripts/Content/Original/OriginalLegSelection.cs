using System.Text;
using AAReborn.AssetLoading;

namespace AAReborn.Content.Original;

internal static class OriginalLegSelection
{
    internal const int SockCount = 6;
    internal const int ShoeCount = 5;
    internal const int IntegratedSockSelection = 5;
    private const int FirstShoeRow = 12;

    internal sealed record Branch(int Shoes, int Socks, string Name);

    internal static IEnumerable<Branch> Read(bool male)
    {
        string file = $"jg2p_00_{(male ? 0 : 1):00}_00_03.lst";
        var legTableBytes = Assets.Instance.ReadMember("jg2e00_00_00", file);
        if (legTableBytes is null)
        {
            yield break;
        }

        foreach (string line in Encoding.ASCII.GetString(legTableBytes).Split('\n'))
        {
            var tableColumns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tableColumns.Length == 0 || !int.TryParse(tableColumns[0], out int shoeRowId) || shoeRowId is < FirstShoeRow or >= FirstShoeRow + ShoeCount)
            {
                continue;
            }

            int shoes = shoeRowId - FirstShoeRow;
            for (int socks = 0; socks < SockCount && socks + 1 < tableColumns.Length; socks++)
            {
                string name = tableColumns[socks + 1];
                if (name != "0")
                    yield return new(shoes, socks, name);
            }
        }
    }
}
