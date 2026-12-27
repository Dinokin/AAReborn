using System.Runtime.CompilerServices;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Rendering.Characters.Shared;

internal static class OriginalBodyVisibility
{
    private const string OverlayMaterialRow = "2";
    private const int OverlayMaterialCount = 2;
    private const int FemaleOverlayCount = 5;
    private const int MosaicSkinCoverCount = 2;
    private const int BodyEffectCount = 6;
    private const int BloodOverlayColumn = 4;

    private static readonly ConditionalWeakTable<byte[], string[][]> Parsed = new();

    private static string[][] Rows(byte[] bytes)
    {
        return Parsed.GetValue(bytes, Parse);

        static string[][] Parse(byte[] source)
        {
            string[] lines = OriginalTableFormat.ReadAsciiLines(source);

            return Array.ConvertAll(lines, OriginalTableFormat.ReadWhitespaceColumns);
        }
    }

    internal static IEnumerable<string> BloodFrames()
    {
        if (Assets.Instance.ReadSharedMember(OriginalTableFiles.Maker, OriginalBodyFrames.FemaleTable) is not { } frameTableBytes)
            yield break;

        foreach (string[] columns in Rows(frameTableBytes))
        {
            if (columns.Length <= BloodOverlayColumn || !int.TryParse(columns[0], out int frameRowId) || frameRowId != (int)PreviewFrameRow.FemaleOverlay)
                continue;

            yield return columns[BloodOverlayColumn];
        }
    }

    internal static HashSet<string> TransparentMaterials(bool male)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        if (male)
            return names;

        // 50EFD0 binds row2 to materialcache5/6; 511B70 calls516110(0),
        // setting both overlay material alphas to zero in an ordinary preview.
        if (Assets.Instance.ReadSharedMember(OriginalTableFiles.Maker, "jg2p_00_01_00_01.lst") is { } materialTableBytes)
            foreach (string[] columns in Rows(materialTableBytes))
            {
                if (columns.Length > OverlayMaterialCount && columns[0] == OverlayMaterialRow)
                    foreach (string name in columns.Skip(1).Take(OverlayMaterialCount))
                        names.Add(name);
            }

        return names;
    }

    internal static IEnumerable<Branch> HiddenFrames(bool male, bool hideAccessory, bool showStockFemaleMosaic)
    {
        string table = male ? OriginalBodyFrames.MaleTable : OriginalBodyFrames.FemaleTable;

        if (Assets.Instance.ReadSharedMember(OriginalTableFiles.Maker, table) is not { } frameTableBytes)
            yield break;

        // Native initialization 509670 calls 50D2F0(1) for the accessory subtree
        // and 50D450(0) for the six body effect layers. 609C10 propagates hiding.
        foreach (string[] columns in Rows(frameTableBytes))
        {
            if (columns.Length < 2 || !int.TryParse(columns[0], out int frameRowId))
                continue;

            // Female body initialization 511B70 disables cached frames12..16:
            // row4's overlay roots. Their uninitialized placeholder textures
            // otherwise cover skin with opaque patches in custom body banks.
            switch ((PreviewFrameRow)frameRowId)
            {
                case PreviewFrameRow.Accessory:
                    if (hideAccessory)
                        yield return new Branch(columns[1], true);

                    break;
                case PreviewFrameRow.FemaleOverlay:
                    if (!male)
                        foreach (string name in columns.Skip(1).Take(FemaleOverlayCount))
                            yield return new Branch(name, false);

                    break;
                case PreviewFrameRow.MosaicSkinCover when showStockFemaleMosaic:
                    foreach (string name in columns.Skip(1).Take(MosaicSkinCoverCount))
                        yield return new Branch(name, false);

                    break;
                case PreviewFrameRow.BodyEffects:
                    foreach (string name in columns.Skip(1).Take(BodyEffectCount))
                        yield return new Branch(name, false);

                    break;
                default:
                    continue;
            }
        }
    }

    private enum PreviewFrameRow
    {
        Accessory = 2,
        FemaleOverlay = 4,
        MosaicSkinCover = 9,
        BodyEffects = 10
    }

    internal sealed record Branch(string Name, bool Accessory);
}