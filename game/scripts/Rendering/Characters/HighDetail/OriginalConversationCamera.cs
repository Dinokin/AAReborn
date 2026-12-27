using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Rendering.Characters.HighDetail;

internal static class OriginalConversationCamera
{
    private const int CameraPresetCount = 15;
    private const int CameraHeightCount = 3;

    internal static string? CameraFilename(int preset, int speakerHeight, int listenerHeight)
    {
        if ((uint)preset >= CameraPresetCount || (uint)speakerHeight >= CameraHeightCount || (uint)listenerHeight >= CameraHeightCount)
            return null;

        byte[]? table = Assets.Instance.ReadSharedMember(OriginalTableFiles.Play, "jg2_00_00_02.lst", true) ?? Assets.Instance.ReadSharedRegisteredMember("jg2p00_", "jg2_00_00_02.lst");

        // Original member names are ASCII even when the table itself uses CP932.
        // 4F2EF0 selects the row by listener height and the column by speaker height.
        int row = preset * CameraHeightCount + listenerHeight;

        if (table is null || OriginalTableFormat.FindRow(table, row, true) is not { } range)
            return null;

        ReadOnlySpan<byte> filename = OriginalTableFormat.Column(((ReadOnlySpan<byte>)table)[range].TrimEnd((byte)0), speakerHeight);

        return filename.IsEmpty ? null : Encoding.ASCII.GetString(filename);
    }
}