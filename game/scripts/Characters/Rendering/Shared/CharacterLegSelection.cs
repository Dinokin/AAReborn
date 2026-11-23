using AAReborn.Content.Original;
using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering.Shared;

/// <summary>Resolves the native shoe/sock table to complete leg branches.</summary>
internal sealed class CharacterLegSelection
{
    private readonly HashSet<string>?[,] _branches = new HashSet<string>?[OriginalLegSelection.ShoeCount, OriginalLegSelection.SockCount];
    private readonly HashSet<string> _controlledFrames = new(StringComparer.Ordinal);

    internal CharacterLegSelection(XxFrame root, bool male)
    {
        // AA2Play 52FFD0 reads rows 12..16 into a five-by-six frame table.
        // 5415C0 selects a whole branch, including pantyhose skin companions.
        foreach (var row in OriginalLegSelection.Read(male))
        {
            if (Find(root, row.Name) is not { } branch)
                continue;

            var names = new HashSet<string>(StringComparer.Ordinal);
            Collect(branch, names);
            _branches[row.Shoes, row.Socks] = names;
            _controlledFrames.UnionWith(names);
        }
    }

    internal HashSet<string>? Frames(int socks, int shoes)
    {
        if ((uint)socks >= OriginalLegSelection.SockCount || (uint)shoes >= OriginalLegSelection.ShoeCount)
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
