using System.Buffers.Binary;
using System.Text;
using Godot;

namespace AAReborn.Formats.Original;

internal static class CharacterPose
{
    internal enum TrackMode
    {
        Quaternion = 0,
        Basis = 1,
        Euler = 2
    }

    internal readonly record struct Track(
        string Name,
        int KeysByteOffset,
        int KeyCount,
        TrackMode TransformEncoding)
    {
        internal int KeyOffset(int index)
        {
            return KeysByteOffset + index * KeySize;
        }
    }


    internal static IEnumerable<Track> ReadTracks(byte[] animationBytes, int minimumCount, string invalidCount)
    {
        using var stream = new MemoryStream(animationBytes, writable: false);
        using var reader = new BinaryReader(stream);
        int trackCount = ReadTrackCount(reader, minimumCount, invalidCount);

        for (int trackIndex = 0; trackIndex < trackCount; trackIndex++)
        {
            var (name, keys, rawTransformEncoding) = CharacterPose.ReadTrackHeader(reader);
            if (keys > 0)
            {
                yield return new(name, (int)stream.Position, keys, (TrackMode)rawTransformEncoding);
            }

            stream.Position += keys * (long)KeySize;
        }
    }

    private const int MaximumBoneNameBytes = 1024;
    private const int TrackCountFieldsBytes = 2 * sizeof(int);
    private const int AnimationHeaderBytes = 10;
    private const int MinimumAnimationBytes = AnimationHeaderBytes + sizeof(int);
    private const int MaximumTrackCount = 8192;
    private const int ClipDurationOffset = 0x40;
    private const int ClipStartOffset = 0x48;
    private const int ClipEndOffset = 0x4c;
    private const int ClipLoopOffset = 0x50;
    private const int ClipLoopLimitOffset = 0x51;
    private const int ClipSuccessorFlagOffset = 0x52;
    private const int ClipSuccessorOffset = 0x53;
    private const int ClipReverseOffset = 0x57;
    private const int ClipFadeOffset = 0x58;
    private const int ClipEasingOffset = 0x5c;
    private const int KeyFirstFieldOffset = sizeof(int);
    private const int VectorBytes = 3 * sizeof(float);
    private const int KeySecondFieldOffset = KeyFirstFieldOffset + VectorBytes;
    private const int KeyThirdFieldOffset = KeySecondFieldOffset + VectorBytes;
    private const int KeyFourthFieldOffset = KeyThirdFieldOffset + VectorBytes;

    internal readonly record struct TrackHeader(string Name, int KeyCount, int TransformEncoding);
    internal readonly record struct ClipFields(float Duration, float StartFrame, float EndFrame)
    {
        internal byte LoopFlag
        {
            get; init;
        }
        internal byte LoopLimit
        {
            get; init;
        }
        internal bool HasSuccessor
        {
            get; init;
        }
        internal int Successor
        {
            get; init;
        }
        internal bool Reverse
        {
            get; init;
        }
        internal uint FadeMilliseconds
        {
            get; init;
        }
        internal byte Easing
        {
            get; init;
        }
    }
    internal readonly record struct QuaternionKey(int Frame, Quaternion Rotation, Vector3 Position, Vector3 Scale);
    internal readonly record struct EulerKey(Vector3 Position, Vector3 Rotation, Vector3 Scale, Vector3 Pivot);

    internal const int ClipSize = 108;
    internal const int ClipCount = 1024;
    internal const int KeySize = 52;

    internal static bool IsClipIndex(int clip)
    {
        return clip is >= 0 and < ClipCount;
    }

    internal static ClipFields ReadClip(ReadOnlySpan<byte> animation, int slot)
    {
        var clip = animation.Slice(AnimationHeaderBytes + slot * ClipSize, ClipSize);

        return new(Float(clip, ClipDurationOffset), Float(clip, ClipStartOffset), Float(clip, ClipEndOffset))
        {
            LoopFlag = clip[ClipLoopOffset],
            LoopLimit = clip[ClipLoopLimitOffset],
            HasSuccessor = clip[ClipSuccessorFlagOffset] == 1,
            Successor = BinaryPrimitives.ReadInt32LittleEndian(clip[ClipSuccessorOffset..]),
            Reverse = clip[ClipReverseOffset] == 1,
            FadeMilliseconds = BinaryPrimitives.ReadUInt32LittleEndian(clip[ClipFadeOffset..]),
            Easing = clip[ClipEasingOffset]
        };
    }

    internal static int ReadTrackCount(BinaryReader reader, int minimum, string failure)
    {
        reader.BaseStream.Position = AnimationHeaderBytes + ClipCount * ClipSize;
        int count = reader.ReadInt32();
        if (count < minimum || count > MaximumTrackCount)
            throw new InvalidDataException(failure);

        return count;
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
        var fields = ReadClip(animationBytes, clip);
        float sampleFrame = fields.Reverse ? fields.EndFrame : fields.StartFrame;

        if (!float.IsFinite(sampleFrame) || sampleFrame < 0)
        {
            return null;
        }

        int trackCount = ReadTrackCount(reader, 0, "Invalid character pose track count.");

        var boneTransforms = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
        for (int trackIndex = 0; trackIndex < trackCount; trackIndex++)
        {
            var (name, keys, _) = ReadTrackHeader(reader);
            long trackEndByteOffset = stream.Position + keys * (long)KeySize;
            int previousIndex = -1;
            Transform3D previousTransform = Transform3D.Identity;
            for (int keyIndex = 0; keyIndex < keys; keyIndex++)
            {
                var key = ReadQuaternionKey(reader);
                int frameIndex = key.Frame;
                var keyframeBasis = new Basis(key.Rotation.Normalized()) * Basis.FromScale(key.Scale);
                var transform = new Transform3D(keyframeBasis, key.Position);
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

    internal static QuaternionKey ReadQuaternionKey(BinaryReader reader)
    {
        Span<byte> bytes = stackalloc byte[KeySize];
        reader.BaseStream.ReadExactly(bytes);

        return ReadQuaternionKey(bytes);
    }

    internal static QuaternionKey ReadQuaternionKey(ReadOnlySpan<byte> bytes)
    {
        var rotation = new Quaternion(Float(bytes, KeyFirstFieldOffset), Float(bytes, KeyFirstFieldOffset + sizeof(float)),
            Float(bytes, KeyFirstFieldOffset + 2 * sizeof(float)), Float(bytes, KeyFirstFieldOffset + 3 * sizeof(float)));

        return new(ReadKeyFrame(bytes), rotation, Vector(bytes, KeyThirdFieldOffset), Vector(bytes, KeyFourthFieldOffset));
    }

    internal static Basis ReadBasisKey(ReadOnlySpan<byte> bytes)
    {
        return new(Vector(bytes, KeyFirstFieldOffset), Vector(bytes, KeySecondFieldOffset), Vector(bytes, KeyThirdFieldOffset));
    }

    internal static EulerKey ReadEulerKey(ReadOnlySpan<byte> bytes)
    {
        return new(Vector(bytes, KeyFirstFieldOffset), Vector(bytes, KeySecondFieldOffset), Vector(bytes, KeyThirdFieldOffset), Vector(bytes, KeyFourthFieldOffset));
    }

    internal static int ReadKeyFrame(ReadOnlySpan<byte> bytes)
    {
        return BinaryPrimitives.ReadInt32LittleEndian(bytes);
    }

    private static Vector3 Vector(ReadOnlySpan<byte> bytes, int offset)
    {
        return new(Float(bytes, offset), Float(bytes, offset + sizeof(float)), Float(bytes, offset + 2 * sizeof(float)));
    }

    private static float Float(ReadOnlySpan<byte> bytes, int offset)
    {
        return BinaryPrimitives.ReadSingleLittleEndian(bytes[offset..]);
    }
}
