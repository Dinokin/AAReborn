using System.Buffers.Binary;
using System.Text;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Formats.Original;

internal static class CharacterPose
{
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

    internal const int ClipSize = 108;
    internal const int ClipCount = 1024;
    internal const int KeySize = 52;


    internal static IEnumerable<Track> ReadTracks(byte[] animationBytes, int minimumCount, string invalidCount, int clipTableOffset = AnimationHeaderBytes)
    {
        using var stream = new MemoryStream(animationBytes, false);
        using var reader = new BinaryReader(stream);
        int trackCount = ReadTrackCount(reader, minimumCount, invalidCount, clipTableOffset);

        for (var trackIndex = 0; trackIndex < trackCount; trackIndex++)
        {
            Track track = ReadTrack(reader);

            if (track.KeyCount > 0)
                yield return track;

            stream.Position += track.KeyCount * (long)KeySize;
        }
    }

    internal static bool IsClipIndex(int clip) => clip is >= 0 and < ClipCount;

    internal static int LastAuthoredClip(byte[] animation)
    {
        if (!IsAnimationOnly(animation))
            return 0;

        for (int clip = ClipCount - 1; clip > 0; clip--)
        {
            int offset = AnimationHeaderBytes + clip * ClipSize;

            // The clip name is XOR-encoded, so 0xff marks an empty name.
            if (animation[offset] != byte.MaxValue)
                return clip;

            ClipFields fields = ReadClip(animation, clip);

            if (fields.StartFrame > 0 || fields.EndFrame > 0 || fields.Duration > 0)
                return clip;
        }

        return 0;
    }

    internal static ClipFields ReadClip(ReadOnlySpan<byte> animation, int slot, int clipTableOffset = AnimationHeaderBytes)
    {
        ReadOnlySpan<byte> clip = animation.Slice(clipTableOffset + slot * ClipSize, ClipSize);

        return new ClipFields(Float(clip, ClipDurationOffset), Float(clip, ClipStartOffset), Float(clip, ClipEndOffset)) { LoopFlag = clip[ClipLoopOffset], LoopLimit = clip[ClipLoopLimitOffset], HasSuccessor = clip[ClipSuccessorFlagOffset] == 1, Successor = BinaryPrimitives.ReadInt32LittleEndian(clip[ClipSuccessorOffset..]), Reverse = clip[ClipReverseOffset] == 1, FadeMilliseconds = BinaryPrimitives.ReadUInt32LittleEndian(clip[ClipFadeOffset..]), Easing = clip[ClipEasingOffset] };
    }

    private static int ReadTrackCount(BinaryReader reader, int minimum, string failure, int clipTableOffset)
    {
        reader.BaseStream.Position = clipTableOffset + ClipCount * ClipSize;
        int count = reader.ReadInt32();

        if (count < minimum || count > MaximumTrackCount)
            throw new InvalidDataException(failure);

        return count;
    }

    public static Dictionary<string, Transform3D>? Read(byte[] animationBytes, int clip)
    {
        // The native SchoolIn HAE/HSE files use XA v3 with only an animation section.
        if (!IsClipIndex(clip) || !IsAnimationOnly(animationBytes))
            return null;

        ClipFields fields = ReadClip(animationBytes, clip);
        float sampleFrame = fields.Reverse ? fields.EndFrame : fields.StartFrame;

        if (!float.IsFinite(sampleFrame) || sampleFrame < 0)
            return null;

        var boneTransforms = new Dictionary<string, Transform3D>(StringComparer.Ordinal);

        foreach (Track track in ReadTracks(animationBytes, 0, "Invalid character pose track count."))
            SampleTrack(animationBytes, track, sampleFrame, boneTransforms);

        return boneTransforms;
    }

    private static void SampleTrack(byte[] animationBytes, Track track, float sampleFrame, Dictionary<string, Transform3D> boneTransforms)
    {
        int previousFrame = -1;

        for (var index = 0; index < track.KeyCount; index++)
        {
            Span<byte> keyBytes = animationBytes.AsSpan(track.KeyOffset(index));
            int frame = ReadKeyFrame(keyBytes);

            if (frame < sampleFrame)
            {
                previousFrame = frame;

                continue;
            }

            Transform3D transform = ReadKeyTransform(keyBytes);

            if (previousFrame >= 0)
            {
                Transform3D previous = ReadKeyTransform(animationBytes.AsSpan(track.KeyOffset(index - 1)));
                float progress = (sampleFrame - previousFrame) / (frame - previousFrame);
                transform = previous.InterpolateWith(transform, progress);
            }

            boneTransforms[track.Name] = transform;

            return;
        }

        if (previousFrame >= 0)
            boneTransforms.TryAdd(track.Name, ReadKeyTransform(animationBytes.AsSpan(track.KeyOffset(track.KeyCount - 1))));
    }

    private static Transform3D ReadKeyTransform(ReadOnlySpan<byte> bytes)
    {
        QuaternionKey key = ReadQuaternionKey(bytes);
        Basis basis = new Basis(key.Rotation.Normalized()) * Basis.FromScale(key.Scale);

        return new Transform3D(basis, key.Position);
    }

    internal static bool IsAnimationOnly(byte[] animationBytes) => animationBytes.Length >= MinimumAnimationBytes + ClipCount * ClipSize && animationBytes.AsSpan().StartsWith("\x03\0\0\0\0\0\0\0\0\x01"u8);

    internal static int? ReadClipTableOffset(byte[] animationBytes)
    {
        if (IsAnimationOnly(animationBytes))
            return AnimationHeaderBytes;

        int? clipTableOffset = XaAppearance.ReadVersion3ClipTableOffset(animationBytes);

        return clipTableOffset <= animationBytes.Length - ClipCount * ClipSize - sizeof(int) ? clipTableOffset : null;
    }

    internal static Track ReadTrack(BinaryReader reader)
    {
        Stream stream = reader.BaseStream;
        int nameLength = reader.ReadInt32();

        if (nameLength is < 0 or > MaximumBoneNameBytes || nameLength > stream.Length - stream.Position - TrackCountFieldsBytes)
            throw new InvalidDataException("Invalid character pose bone name.");

        byte[] nameBytes = reader.ReadBytes(nameLength);

        for (var nameByteIndex = 0; nameByteIndex < nameBytes.Length; nameByteIndex++)
            nameBytes[nameByteIndex] ^= byte.MaxValue;

        string name = Encoding.ASCII.GetString(nameBytes.AsSpan().TrimEnd((byte)0));
        int keys = reader.ReadInt32();
        int transformEncoding = reader.ReadInt32();

        if (keys < 0 || keys > (stream.Length - stream.Position) / KeySize)
            throw new InvalidDataException("Invalid character pose key count.");

        return new Track(name, (int)stream.Position, keys, (TrackMode)transformEncoding);
    }

    internal static QuaternionKey ReadQuaternionKey(ReadOnlySpan<byte> bytes)
    {
        var rotation = new Quaternion(Float(bytes, KeyFirstFieldOffset), Float(bytes, KeyFirstFieldOffset + sizeof(float)), Float(bytes, KeyFirstFieldOffset + 2 * sizeof(float)), Float(bytes, KeyFirstFieldOffset + 3 * sizeof(float)));

        return new QuaternionKey(ReadKeyFrame(bytes), rotation, Vector(bytes, KeyThirdFieldOffset), Vector(bytes, KeyFourthFieldOffset));
    }

    internal static int ReadKeyFrame(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadInt32LittleEndian(bytes);

    private static Vector3 Vector(ReadOnlySpan<byte> bytes, int offset) => new(Float(bytes, offset), Float(bytes, offset + sizeof(float)), Float(bytes, offset + 2 * sizeof(float)));

    private static float Float(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadSingleLittleEndian(bytes[offset..]);

    internal enum TrackMode
    {
        Quaternion = 0,
        Basis = 1,
        Euler = 2
    }

    internal readonly record struct Track(string Name, int KeysByteOffset, int KeyCount, TrackMode TransformEncoding)
    {
        internal int KeyOffset(int index) => KeysByteOffset + index * KeySize;

        internal int SamplingKeyCount(ReadOnlySpan<byte> bytes)
        {
            if (KeyCount <= 1 || TransformEncoding != TrackMode.Quaternion)
                return KeyCount;

            const int transformSize = KeySize - sizeof(int);
            ReadOnlySpan<byte> first = bytes.Slice(KeysByteOffset + sizeof(int), transformSize);

            for (var index = 1; index < KeyCount; index++)
            {
                if (!bytes.Slice(KeyOffset(index) + sizeof(int), transformSize).SequenceEqual(first))
                    return KeyCount;
            }

            Vector3 scale = ReadQuaternionKey(bytes[KeysByteOffset..]).Scale;

            return scale.X > 0 && scale.Y > 0 && scale.Z > 0 ? 1 : KeyCount;
        }
    }

    internal readonly record struct ClipFields(float Duration, float StartFrame, float EndFrame)
    {
        internal float InitialFrame => Reverse ? EndFrame : StartFrame;

        internal byte LoopFlag { get; init; }

        internal byte LoopLimit { get; init; }

        internal bool HasSuccessor { get; init; }

        internal int Successor { get; init; }

        internal bool Reverse { get; init; }

        internal uint FadeMilliseconds { get; init; }

        internal byte Easing { get; init; }
    }

    internal readonly record struct QuaternionKey(int Frame, Quaternion Rotation, Vector3 Position, Vector3 Scale);
}