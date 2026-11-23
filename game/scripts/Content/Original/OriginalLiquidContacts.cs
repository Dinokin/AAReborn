using System.Text;
using AAReborn.AssetLoading;

namespace AAReborn.Content.Original;

internal static class OriginalLiquidContacts
{
    internal enum HitGroup
    {
        Head = 0,
        Upper = 1,
        Lower = 2,
    }
    internal enum HitSide
    {
        PositiveX = 0,
        NegativeX = 1,
        PositiveY = 2,
        NegativeY = 3,
        PositiveZ = 4,
        NegativeZ = 5,
        Front = 6,
        Back = 7,
    }
    internal sealed record HitPart(HitGroup Group, HitSide Side);

    internal static Dictionary<string, HitPart> ReadHitParts()
    {
        var hitPartTableBytes = Assets.Instance.ReadMember("jg2p09_00_00", "H_EjaHitParts.lst") ??
            throw new FileNotFoundException("The original liquid contact table is missing.");
        var parts = new Dictionary<string, HitPart>(StringComparer.Ordinal);
        foreach (string line in Encoding.ASCII.GetString(hitPartTableBytes).Split('\n'))
        {
            var hitPartColumns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (hitPartColumns.Length == 0)
            {
                continue;
            }

            var group = hitPartColumns[1] switch
            {
                "HEAD" => HitGroup.Head,
                "UPPER" => HitGroup.Upper,
                "LOWER" => HitGroup.Lower,
                _ => throw new InvalidDataException("Unknown original liquid contact group."),
            };
            var side = hitPartColumns[2] switch
            {
                "X+" => HitSide.PositiveX,
                "X-" => HitSide.NegativeX,
                "Y+" => HitSide.PositiveY,
                "Y-" => HitSide.NegativeY,
                "Z+" => HitSide.PositiveZ,
                "Z-" => HitSide.NegativeZ,
                "FF" => HitSide.Front,
                "BB" => HitSide.Back,
                _ => throw new InvalidDataException("Unknown original liquid contact side."),
            };
            parts.Add(hitPartColumns[0], new HitPart(group, side));
        }

        return parts;
    }
}
