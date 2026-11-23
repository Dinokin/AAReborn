using System.Text;
using Godot;

namespace AAReborn.Formats.Original;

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

    internal readonly record struct TrackHeader(string Name, int KeyCount, int TransformEncoding);
    internal const int ClipSize = 108;
    internal const int ClipCount = 1024;
    internal const int KeySize = 52;

    internal static bool IsClipIndex(int clip)
    {
        return clip is >= 0 and < ClipCount;
    }

    public static Dictionary<string, Transform3D>? Read(byte[] animationBytes, int clip)
    {
        // The native SchoolIn HAE/HSE files use XA v3 with only an animation section.
        if (!IsClipIndex(clip) || !IsAnimationOnly(animationBytes))
        {
            return null;
        }

        using var stream = new MemoryStream(animationBytes, writable: false);
        using var reader = new BinaryReader(stream);
        int clipOffset = AnimationHeaderBytes + clip * ClipSize;
        stream.Position = clipOffset + ClipStartOffset;
        float sampleFrame = reader.ReadSingle();
        float endFrame = reader.ReadSingle();
        if (animationBytes[clipOffset + ClipUseEndOffset] == 1)
        {
            sampleFrame = endFrame;
        }

        if (!float.IsFinite(sampleFrame) || sampleFrame < 0)
        {
            return null;
        }

        stream.Position = AnimationHeaderBytes + ClipCount * ClipSize;
        int trackCount = reader.ReadInt32();
        if (trackCount is < 0 or > MaximumTrackCount)
        {
            throw new InvalidDataException("Invalid character pose track count.");
        }

        var boneTransforms = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
        for (int trackIndex = 0; trackIndex < trackCount; trackIndex++)
        {
            var (name, keys, _) = ReadTrackHeader(reader);
            long trackEndByteOffset = stream.Position + keys * (long)KeySize;
            int previousIndex = -1;
            Transform3D previousTransform = Transform3D.Identity;
            for (int keyIndex = 0; keyIndex < keys; keyIndex++)
            {
                int frameIndex = reader.ReadInt32();
                float rotationX = reader.ReadSingle();
                float rotationY = reader.ReadSingle();
                float rotationZ = reader.ReadSingle();
                float rotationW = reader.ReadSingle();
                var rotation = new Quaternion(
                    rotationX,
                    rotationY,
                    rotationZ,
                    rotationW);
                stream.Position += KeyReservedBytes;
                var position = ReadVector(reader);
                var scale = ReadVector(reader);
                var normalizedRotation = rotation.Normalized();
                global::Godot.Basis keyframeBasis = new Basis(normalizedRotation) * Basis.FromScale(scale);
                var transform = new Transform3D(keyframeBasis, position);
                if (frameIndex >= sampleFrame)
                {
                    if (previousIndex >= 0 && frameIndex > previousIndex)
                    {
                        float progress = (sampleFrame - previousIndex) / (frameIndex - previousIndex);
                        transform = previousTransform.InterpolateWith(transform, progress);
                    }

                    boneTransforms[name] = transform;
                    break;
                }
                previousIndex = frameIndex;
                previousTransform = transform;
            }
            if (previousIndex >= 0)
            {
                boneTransforms.TryAdd(name, previousTransform);
            }

            stream.Position = trackEndByteOffset;
        }

        return boneTransforms;
    }

    internal static bool IsAnimationOnly(byte[] animationBytes)
    {
        return animationBytes.Length >= MinimumAnimationBytes + ClipCount * ClipSize &&
        animationBytes.AsSpan().StartsWith("\x03\0\0\0\0\0\0\0\0\x01"u8);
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
        for (int nameByteIndex = 0; nameByteIndex < nameBytes.Length; nameByteIndex++)
        {
            nameBytes[nameByteIndex] ^= byte.MaxValue;
        }

        string name = Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
        int keys = reader.ReadInt32();
        int transformEncoding = reader.ReadInt32();
        if (keys < 0 || keys > (stream.Length - stream.Position) / KeySize)
        {
            throw new InvalidDataException("Invalid character pose key count.");
        }

        return new TrackHeader(name, keys, transformEncoding);
    }

    internal static Vector3 ReadVector(BinaryReader reader)
    {
        float vectorX = reader.ReadSingle();
        float vectorY = reader.ReadSingle();
        float vectorZ = reader.ReadSingle();

        return new(vectorX, vectorY, vectorZ);
    }
}
