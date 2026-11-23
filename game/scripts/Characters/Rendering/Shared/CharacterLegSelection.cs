using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

/// <summary>Resolves the native shoe/sock table to complete leg branches.</summary>
internal sealed class CharacterLegSelection
{
    private const int SockCount = 6;
    private const int ShoeCount = 5;
    private const int FirstShoeRow = 12;
    private readonly HashSet<string>?[,] _branches = new HashSet<string>?[ShoeCount, SockCount];
    private readonly HashSet<string> _controlledFrames = new(StringComparer.Ordinal);

    internal CharacterLegSelection(XxFrame root, bool male)
    {
        // AA2Play 52FFD0 reads rows 12..16 into a five-by-six frame table.
        // 5415C0 selects a whole branch, including pantyhose skin companions.
        string file = $"jg2p_00_{(male ? 0 : 1):00}_00_03.lst";
        var legTableBytes = Assets.Instance.ReadMember("jg2e00_00_00", file);
        if (legTableBytes is null)
        {
            return;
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
                if (name == "0" || Find(root, name) is not { } branch)
                {
                    continue;
                }

                var names = new HashSet<string>(StringComparer.Ordinal);
                Collect(branch, names);
                _branches[shoes, socks] = names;
                _controlledFrames.UnionWith(names);
            }
        }
    }

    internal HashSet<string>? Frames(int socks, int shoes)
    {
        if ((uint)socks >= SockCount || (uint)shoes >= ShoeCount)
        {
            return null;
        }

        return _branches[shoes, socks];
    }

    internal bool Controls(string name)
    {
        return _controlledFrames.Contains(name);
    }

    private static XxFrame? Find(XxFrame frame, string name)
    {
        if (frame.Name == name)
        {
            return frame;
        }

        foreach (var childFrame in frame.Children)
        {
            if (Find(childFrame, name) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static void Collect(XxFrame frame, HashSet<string> names)
    {
        if (frame.Surfaces.Length > 0)
        {
            names.Add(frame.Name);
        }

        foreach (var childFrame in frame.Children)
        {
            Collect(childFrame, names);
        }
    }
}
