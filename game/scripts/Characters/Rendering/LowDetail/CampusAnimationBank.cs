using System.IO.Compression;
using System.Runtime.InteropServices;
using Godot;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Characters.Rendering.LowDetail;

internal sealed class CampusAnimationBank
{
    private const int HeaderBufferBytes = 8 * 1024;
    private const byte MissingClip = byte.MaxValue;
    private const int Vector3Bytes = 3 * sizeof(float);
    private const int QuaternionBytes = 4 * sizeof(float);
    internal const int BodyCount = 63;
    internal const int SourceCount = 17;
    private static readonly Dictionary<BodyType, CampusAnimationBank> Banks = [];
    internal readonly Vector3 HipOffset;
    internal readonly string[] Names;
    internal readonly float Size;
    internal readonly SourceJoint[] Source = new SourceJoint[SourceCount];
    internal readonly TargetJoint[] Target = new TargetJoint[BodyCount];
    private readonly Clip?[] _clips;
    private readonly byte[] _idles;
    private readonly ClipRange[] _ranges;
    private readonly string _resource;
    private readonly byte[] _slots;

    private CampusAnimationBank(string resource)
    {
        _resource = resource;
        using FileAccess bank = Open();
        using var header = new MemoryStream(bank.GetBuffer(HeaderBufferBytes), false);
        using var reader = new BinaryReader(header);
        Size = reader.ReadSingle();
        HipOffset = ReadVector(reader);

        for (var i = 0; i < Source.Length; i++)
            Source[i] = new SourceJoint(reader.ReadString(), ReadRotation(reader));

        Names = new string[reader.ReadByte()];

        for (var i = 0; i < Names.Length; i++)
            Names[i] = reader.ReadString();

        for (var i = 0; i < Target.Length; i++)
        {
            var joint = new TargetJoint(reader.ReadSByte(), reader.ReadSByte(), reader.ReadSByte(), ReadVector(reader), ReadRotation(reader));

            if (joint.Parent < -1 || joint.Parent >= i || joint.Source is < -1 or >= SourceCount || joint.Blend is < -1 or >= SourceCount)
                throw new InvalidDataException(resource);

            Target[i] = joint;
        }

        _slots = ReadIndex(reader);
        _idles = ReadIndex(reader);
        _ranges = new ClipRange[reader.ReadByte()];
        _clips = new Clip?[_ranges.Length];
        var offset = (uint)header.Position;
        ulong bankLength = bank.GetLength();

        for (var i = 0; i < _ranges.Length; i++)
        {
            bank.Seek(offset);
            uint length = bank.Get32();
            offset += sizeof(uint);
            _ranges[i] = new ClipRange(offset, length);
            offset = checked(offset + length);

            if (offset > bankLength)
                throw new InvalidDataException(resource);
        }
    }

    internal static void Clear()
    {
        Banks.Clear();
    }

    internal static CampusAnimationBank Get(bool female, int variant)
    {
        var body = new BodyType(female, variant);

        if (!Banks.TryGetValue(body, out CampusAnimationBank? bank))
        {
            bank = new CampusAnimationBank($"res://game/animations/{(female ? 'F' : 'M')}{variant}.bank");
            Banks.Add(body, bank);
        }

        return bank;
    }

    private FileAccess Open() => FileAccess.Open(_resource, FileAccess.ModeFlags.Read) ?? throw new FileNotFoundException(_resource);

    private static Vector3 ReadVector(BinaryReader reader) => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static Quaternion ReadRotation(BinaryReader reader) => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private static byte[] ReadIndex(BinaryReader reader)
    {
        int count = reader.ReadByte();
        var index = new byte[byte.MaxValue + 1];
        Array.Fill(index, MissingClip);

        for (var i = 0; i < count; i++)
        {
            byte key = reader.ReadByte();

            if (index[key] != MissingClip)
                throw new InvalidDataException("Duplicate campus animation mapping.");

            index[key] = reader.ReadByte();
        }

        return index;
    }

    internal Clip? Find(int slot, int personality)
    {
        int index = (uint)personality <= byte.MaxValue ? _idles[personality] : MissingClip;

        if (index == MissingClip && (uint)slot <= byte.MaxValue)
            index = _slots[slot];

        if (index == MissingClip)
            return null;

        if (_clips[index] is { } clip)
            return clip;

        using FileAccess bank = Open();
        ClipRange range = _ranges[index];
        bank.Seek(range.Offset);
        using var stream = new MemoryStream(bank.GetBuffer(range.Length), false);
        using var compressed = new ZLibStream(stream, CompressionMode.Decompress);
        using var reader = new BinaryReader(compressed);
        int frames = reader.ReadInt32();
        int count = reader.ReadByte();
        int moving = reader.ReadByte();
        int turning = reader.ReadByte();

        if (frames < 1 || (count != BodyCount && count != Names.Length) || moving > count || turning > count)
            throw new InvalidDataException(_resource);

        int restBytes = count * (Vector3Bytes + QuaternionBytes);
        int channels = moving + turning;
        int length = checked(restBytes + channels + frames * (moving * Vector3Bytes + turning * QuaternionBytes));
        // A batch holds pointers to multiple clips until all native workers finish.
        byte[] payload = GC.AllocateUninitializedArray<byte>(length, true);
        compressed.ReadExactly(payload);

        foreach (byte joint in payload.AsSpan(restBytes, channels))
        {
            if (joint >= count)
                throw new InvalidDataException(_resource);
        }

        return _clips[index] = new Clip(frames, count, moving, turning, payload);
    }

    private readonly record struct BodyType(bool Female, int Variant);
    private readonly record struct ClipRange(uint Offset, uint Length);

    internal readonly record struct SourceJoint(string Name, Quaternion Bind);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct TargetJoint(int Parent, int Source, int Blend, Vector3 Offset, Quaternion Axes);

    internal sealed record Clip(int Frames, int Count, int Moving, int Turning, byte[] Payload);
}