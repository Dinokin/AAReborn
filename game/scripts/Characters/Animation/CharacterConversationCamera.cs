using System.Buffers.Binary;
using System.Globalization;
using System.Text;

// AA2Play 0x4727B0 -> jsCViewPortThird::+20 (0x4F2EF0).
internal readonly record struct CharacterConversationCamera(
    float Pitch,
    float Yaw,
    float Roll,
    float Distance,
    float Fov,
    float AnchorX,
    float AnchorY,
    float AnchorZ)
{
    internal const int PresetCount = 15;
    internal const int HeightCount = 3;
    private const int CameraFloatCount = 8;
    private const int CameraBytes = CameraFloatCount * sizeof(float);

    internal static string? Filename(
        ReadOnlySpan<byte> table,
        int preset,
        int speakerHeight,
        int listenerHeight)
    {
        if ((uint)preset >= PresetCount || (uint)speakerHeight >= HeightCount || (uint)listenerHeight >= HeightCount)
        {
            return null;
        }
        // Original member names are ASCII even when the table itself uses CP932.
        string tableText = Encoding.ASCII.GetString(table);
        using var reader = new StringReader(tableText);
        int cameraTableRowIndex = preset * HeightCount + speakerHeight;
        for (int tableRowIndex = 0; reader.ReadLine() is { } line; tableRowIndex++)
        {
            if (tableRowIndex == cameraTableRowIndex)
            {
                var columns = line.TrimEnd('\0').Split('\t');

                return listenerHeight < columns.Length && columns[listenerHeight].Length > 0
                    ? columns[listenerHeight] : null;
            }
        }

        return null;
    }

    internal static string? Filename(int preset, int speakerHeight, int listenerHeight)
    {
        return (uint)preset < PresetCount && (uint)speakerHeight < HeightCount && (uint)listenerHeight < HeightCount
            ? string.Create(CultureInfo.InvariantCulture,
                $"js_{preset:D2}_{speakerHeight:D2}_{listenerHeight:D2}.icf") : null;
    }

    // 0x4F2100 reads eight floats; the optional sixteen-float tail is not consumed.
    internal static CharacterConversationCamera? Read(ReadOnlySpan<byte> presetBytes)
    {
        if (presetBytes.Length < CameraBytes)
        {
            return null;
        }

        Span<float> cameraParameters = stackalloc float[CameraFloatCount];
        for (int parameterIndex = 0; parameterIndex < CameraFloatCount; parameterIndex++)
        {
            var parameterBytes = presetBytes[(parameterIndex * sizeof(float))..];
            cameraParameters[parameterIndex] = BinaryPrimitives.ReadSingleLittleEndian(parameterBytes);
            if (!float.IsFinite(cameraParameters[parameterIndex]))
            {
                return null;
            }
        }

        return new(
            cameraParameters[0],
            cameraParameters[1],
            cameraParameters[2],
            cameraParameters[3],
            cameraParameters[4],
            cameraParameters[5],
            cameraParameters[6],
            cameraParameters[7]);
    }
}
