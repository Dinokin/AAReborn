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
    internal static string? Filename(
        ReadOnlySpan<byte> table,
        int preset,
        int speakerHeight,
        int listenerHeight)
    {
        if ((uint)preset >= 15 || (uint)speakerHeight >= 3 || (uint)listenerHeight >= 3)
        {
            return null;
        }
        // Original member names are ASCII even when the table itself uses CP932.
        using var reader = new StringReader(Encoding.ASCII.GetString(table));
        int target = preset * 3 + speakerHeight;
        for (int row = 0; reader.ReadLine() is { } line; row++)
        {
            if (row == target)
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
        return (uint)preset < 15 && (uint)speakerHeight < 3 && (uint)listenerHeight < 3
            ? string.Create(CultureInfo.InvariantCulture,
                $"js_{preset:D2}_{speakerHeight:D2}_{listenerHeight:D2}.icf") : null;
    }

    // 0x4F2100 reads eight floats; the optional sixteen-float tail is not consumed.
    internal static CharacterConversationCamera? Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 32)
        {
            return null;
        }

        Span<float> values = stackalloc float[8];
        for (int i = 0; i < 8; i++)
        {
            values[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes[(i * 4)..]);
            if (!float.IsFinite(values[i]))
            {
                return null;
            }
        }

        return new(
            values[0],
            values[1],
            values[2],
            values[3],
            values[4],
            values[5],
            values[6],
            values[7]);
    }
}
