using System.Text;
using Godot;

internal static class CharacterPose
{
    private const int ClipSize = 108;
    private const int ClipCount = 1024;
    private const int KeySize = 52;

    internal static bool IsClipIndex(int clip) => clip is >= 0 and < ClipCount;

    public static Dictionary<string, Transform3D>? Read(byte[] bytes, int clip)
    {
        // The native SchoolIn HAE/HSE files use XA v3 with only an animation section.
        if (!IsClipIndex(clip) || bytes.Length < 14 + ClipCount * ClipSize ||
            !bytes.AsSpan().StartsWith("\x03\0\0\0\0\0\0\0\0\x01"u8))
            return null;

        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream);
        int clipOffset = 10 + clip * ClipSize;
        stream.Position = clipOffset + 72;
        float start = reader.ReadSingle();
        float endFrame = reader.ReadSingle();
        if (bytes[clipOffset + 0x57] == 1)
            start = endFrame;
        if (!float.IsFinite(start) || start < 0)
            return null;
        stream.Position = 10 + ClipCount * ClipSize;
        int tracks = reader.ReadInt32();
        if (tracks is < 0 or > 8192)
            throw new InvalidDataException("Invalid character pose track count.");
        var result = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
        for (int i = 0; i < tracks; i++)
        {
            int nameLength = reader.ReadInt32();
            if (nameLength is < 0 or > 1024 || nameLength > stream.Length - stream.Position - 8)
                throw new InvalidDataException("Invalid character pose bone name.");
            var nameBytes = reader.ReadBytes(nameLength);
            for (int j = 0; j < nameBytes.Length; j++)
                nameBytes[j] ^= 0xff;
            string name = Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
            int keys = reader.ReadInt32();
            reader.ReadInt32();
            if (keys < 0 || keys > (stream.Length - stream.Position) / KeySize)
                throw new InvalidDataException("Invalid character pose key count.");
            long end = stream.Position + keys * (long)KeySize;
            int previousIndex = -1;
            Transform3D previous = Transform3D.Identity;
            for (int key = 0; key < keys; key++)
            {
                int index = reader.ReadInt32();
                var rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                stream.Position += 8;
                var position = ReadVector(reader);
                var scale = ReadVector(reader);
                var transform = new Transform3D(new Basis(rotation.Normalized()) * Basis.FromScale(scale), position);
                if (index >= start)
                {
                    if (previousIndex >= 0 && index > previousIndex)
                        transform = previous.InterpolateWith(transform, (start - previousIndex) / (index - previousIndex));
                    result[name] = transform;
                    break;
                }
                previousIndex = index;
                previous = transform;
            }
            if (previousIndex >= 0)
                result.TryAdd(name, previous);
            stream.Position = end;
        }
        return result;
    }

    private static Vector3 ReadVector(BinaryReader reader) =>
        new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
}
