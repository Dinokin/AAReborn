using System.Buffers.Binary;

namespace AAReborn.Formats.Original;

// AA2Play 0x4727B0 -> jsCViewPortThird::+20 (0x4F2EF0).
internal readonly record struct IcfCamera(float Pitch, float Yaw, float Roll, float Distance, float Fov, float AnchorX, float AnchorY, float AnchorZ)
{
    private const int CameraFloatCount = 8;
    private const int CameraBytes = CameraFloatCount * sizeof(float);

    // 0x4F2100 reads eight floats; the optional sixteen-float tail is not consumed.
    internal static IcfCamera? Read(ReadOnlySpan<byte> presetBytes)
    {
        if (presetBytes.Length < CameraBytes)
            return null;

        return ReadFields(presetBytes) is { Fov: > 0 and < MathF.PI } camera ? camera : null;
    }

    internal static IcfCamera ReadEncounter(ReadOnlySpan<byte> presetBytes, string member)
    {
        if (presetBytes.Length < CameraBytes)
            throw new InvalidDataException($"The original encounter camera '{member}' is truncated.");

        IcfCamera camera = ReadFields(presetBytes) ?? throw new InvalidDataException($"The original encounter camera '{member}' has invalid coordinates.");

        if (camera.Fov is <= 0 or >= MathF.PI)
            throw new InvalidDataException($"The original encounter camera '{member}' has an invalid field of view.");

        return camera;
    }

    private static IcfCamera? ReadFields(ReadOnlySpan<byte> presetBytes)
    {
        Span<float> cameraParameters = stackalloc float[CameraFloatCount];

        for (var parameterIndex = 0; parameterIndex < CameraFloatCount; parameterIndex++)
        {
            ReadOnlySpan<byte> parameterBytes = presetBytes[(parameterIndex * sizeof(float))..];
            cameraParameters[parameterIndex] = BinaryPrimitives.ReadSingleLittleEndian(parameterBytes);

            if (!float.IsFinite(cameraParameters[parameterIndex]))
                return null;
        }

        return new IcfCamera(cameraParameters[0], cameraParameters[1], cameraParameters[2], cameraParameters[3], cameraParameters[4], cameraParameters[5], cameraParameters[6], cameraParameters[7]);
    }
}