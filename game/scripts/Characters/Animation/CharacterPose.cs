using System.Text;
using Godot;

internal static class CharacterPose
{
    private const int MaximumBoneNameBytes = 1024;
    private const int TrackCountFieldsBytes = 2 * sizeof(int);
    private const int AnimationHeaderBytes = 10;
    private const int MinimumAnimationBytes = AnimationHeaderBytes + sizeof(int);
    private const int ClipStartOffset = 72;
    private const int ClipUseEndOffset = 0x57;
    private const int MaximumTrackCount = 8192;
    private const int KeyReservedBytes = 8;

    internal readonly record struct TrackHeader(string Name, int KeyCount, int Mode);
    internal const int ClipSize = 108;
    internal const int ClipCount = 1024;
    internal const int KeySize = 52;

    internal static bool IsClipIndex(int clip)
    {
        return clip is >= 0 and < ClipCount;
    }

    public static Dictionary<string, Transform3D>? Read(byte[] bytes, int clip)
    {
        // The native SchoolIn HAE/HSE files use XA v3 with only an animation section.
        if (!IsClipIndex(clip) || !IsAnimationOnly(bytes))
        {
            return null;
        }

        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream);
        int clipOffset = AnimationHeaderBytes + clip * ClipSize;
        stream.Position = clipOffset + ClipStartOffset;
        float start = reader.ReadSingle();
        float endFrame = reader.ReadSingle();
        if (bytes[clipOffset + ClipUseEndOffset] == 1)
        {
            start = endFrame;
        }

        if (!float.IsFinite(start) || start < 0)
        {
            return null;
        }

        stream.Position = AnimationHeaderBytes + ClipCount * ClipSize;
        int tracks = reader.ReadInt32();
        if (tracks is < 0 or > MaximumTrackCount)
        {
            throw new InvalidDataException("Invalid character pose track count.");
        }

        var result = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
        for (int i = 0; i < tracks; i++)
        {
            var (name, keys, _) = ReadTrackHeader(reader);
            long end = stream.Position + keys * (long)KeySize;
            int previousIndex = -1;
            Transform3D previous = Transform3D.Identity;
            for (int key = 0; key < keys; key++)
            {
                int index = reader.ReadInt32();
                float computedX = reader.ReadSingle();
                float computedY = reader.ReadSingle();
                float computedZ = reader.ReadSingle();
                float computedW = reader.ReadSingle();
                var rotation = new Quaternion(
                    computedX,
                    computedY,
                    computedZ,
                    computedW);
                stream.Position += KeyReservedBytes;
                var position = ReadVector(reader);
                var scale = ReadVector(reader);
                var normalizedRotation = rotation.Normalized();
                global::Godot.Basis computedBasis = new Basis(normalizedRotation) * Basis.FromScale(scale);
                var transform = new Transform3D(computedBasis, position);
                if (index >= start)
                {
                    if (previousIndex >= 0 && index > previousIndex)
                    {
                        float progress = (start - previousIndex) / (index - previousIndex);
                        transform = previous.InterpolateWith(transform, progress);
                    }

                    result[name] = transform;
                    break;
                }
                previousIndex = index;
                previous = transform;
            }
            if (previousIndex >= 0)
            {
                result.TryAdd(name, previous);
            }

            stream.Position = end;
        }

        return result;
    }

    internal static bool IsAnimationOnly(byte[] bytes)
    {
        return bytes.Length >= MinimumAnimationBytes + ClipCount * ClipSize &&
        bytes.AsSpan().StartsWith("\x03\0\0\0\0\0\0\0\0\x01"u8);
    }

    internal static TrackHeader ReadTrackHeader(BinaryReader reader)
    {
        var stream = reader.BaseStream;
        int nameLength = reader.ReadInt32();
        if (nameLength is < 0 or > MaximumBoneNameBytes || nameLength > stream.Length - stream.Position - TrackCountFieldsBytes)
        {
            throw new InvalidDataException("Invalid character pose bone name.");
        }

        var nameBytes = reader.ReadBytes(nameLength);
        for (int i = 0; i < nameBytes.Length; i++)
        {
            nameBytes[i] ^= byte.MaxValue;
        }

        string name = Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
        int keys = reader.ReadInt32();
        int mode = reader.ReadInt32();
        if (keys < 0 || keys > (stream.Length - stream.Position) / KeySize)
        {
            throw new InvalidDataException("Invalid character pose key count.");
        }

        return new TrackHeader(name, keys, mode);
    }

    internal static Vector3 ReadVector(BinaryReader reader)
    {
        float computedX2 = reader.ReadSingle();
        float computedY2 = reader.ReadSingle();
        float computedZ2 = reader.ReadSingle();

        return new(computedX2, computedY2, computedZ2);
    }
}
