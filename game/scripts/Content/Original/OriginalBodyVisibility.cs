using System.Text;
using AAReborn.AssetLoading;

namespace AAReborn.Content.Original;

internal static class OriginalBodyVisibility
{
    private enum PreviewFrameRow
    {
        Accessory = 2,
        FemaleOverlay = 4,
        MosaicSkinCover = 9,
        BodyEffects = 10
    }

    private const string OverlayMaterialRow = "2";
    private const int OverlayMaterialCount = 2;
    private const int FemaleOverlayCount = 5;
    private const int MosaicSkinCoverCount = 2;
    private const int BodyEffectCount = 6;
    private const int BloodOverlayColumn = 4;
    internal sealed record Branch(string Name, bool Accessory);

    internal static IEnumerable<string> BloodFrames()
    {
        if (Assets.Instance.ReadMember("jg2e00_00_00", "jg2p_00_01_00_00.lst") is not { } frameTableBytes)
        {
            yield break;
        }

        foreach (string line in Encoding.ASCII.GetString(frameTableBytes).Split('\n'))
        {
            var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (columns.Length <= BloodOverlayColumn || !int.TryParse(columns[0], out int frameRowId) || frameRowId != (int)PreviewFrameRow.FemaleOverlay)
            {
                continue;
            }

            yield return columns[BloodOverlayColumn];
        }
    }

    internal static HashSet<string> TransparentMaterials(bool male)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (male)
        {
            return names;
        }
        // 50EFD0 binds row2 to materialcache5/6; 511B70 calls516110(0),
        // setting both overlay material alphas to zero in an ordinary preview.
        if (Assets.Instance.ReadMember("jg2e00_00_00", "jg2p_00_01_00_01.lst") is { } materialTableBytes)
        {
            foreach (string line in Encoding.ASCII.GetString(materialTableBytes).Split('\n'))
            {
                var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (columns.Length > OverlayMaterialCount && columns[0] == OverlayMaterialRow)
                {
                    foreach (string name in columns.Skip(1).Take(OverlayMaterialCount))
                    {
                        names.Add(name);
                    }
                }
            }
        }

        return names;
    }

    internal static IEnumerable<Branch> HiddenFrames(bool male, bool hideAccessory, bool showStockFemaleMosaic)
    {
        string table = male ? "jg2p_00_00_00_00.lst" : "jg2p_00_01_00_00.lst";
        if (Assets.Instance.ReadMember("jg2e00_00_00", table) is not { } frameTableBytes)
        {
            yield break;
        }
        // Native initialization 509670 calls 50D2F0(1) for the accessory subtree
        // and 50D450(0) for the six body effect layers. 609C10 propagates hiding.
        foreach (string line in Encoding.ASCII.GetString(frameTableBytes).Split('\n'))
        {
            var columns = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (columns.Length < 2 || !int.TryParse(columns[0], out int frameRowId))
            {
                continue;
            }

            // Female body initialization 511B70 disables cached frames12..16:
            // row4's overlay roots. Their uninitialized placeholder textures
            // otherwise cover skin with opaque patches in custom body banks.
            switch ((PreviewFrameRow)frameRowId)
            {
                case PreviewFrameRow.Accessory:
                    if (hideAccessory)
                    {
                        yield return new(columns[1], true);
                    }
                    break;
                case PreviewFrameRow.FemaleOverlay:
                    if (!male)
                    {
                        foreach (string name in columns.Skip(1).Take(FemaleOverlayCount))
                            yield return new(name, false);
                    }
                    break;
                case PreviewFrameRow.MosaicSkinCover when showStockFemaleMosaic:
                    foreach (string name in columns.Skip(1).Take(MosaicSkinCoverCount))
                        yield return new(name, false);
                    break;
                case PreviewFrameRow.BodyEffects:
                    foreach (string name in columns.Skip(1).Take(BodyEffectCount))
                        yield return new(name, false);
                    break;
                default:
                    continue;
            }
        }

    }
}
