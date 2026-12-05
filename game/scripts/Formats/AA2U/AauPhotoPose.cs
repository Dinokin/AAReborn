using System.Buffers.Binary;
using System.Text.Json;
using Godot;

namespace AAReborn.Formats.AA2U;

internal sealed record AauPhotoFace(int Eye, float EyeOpen, int Brow, int Mouth, float MouthOpen, float Blush, int Tears, float Tongue)
{
    internal float? RightEyeOpen { get; init; }
    internal Vector2 GazeDegrees { get; init; }
    internal float? ExtendedMouthOpen { get; init; }
    internal float? TongueSample { get; init; }
    internal float BlushLines { get; init; }
}
internal sealed record AauPhotoPose(int? Clip, float? Frame, Dictionary<string, Transform3D> Joints, AauPhotoFace? Face)
{
    private const int MaximumBytes = 8 * 1024 * 1024;
    private const int PngTrailerBytes = 12;
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];

    internal sealed class Source(JsonElement poses)
    {
        internal int Count => poses.ValueKind == JsonValueKind.Array ? poses.GetArrayLength() : 1;

        internal AauPhotoPose ReadCharacter(int index)
        {
            if (poses.ValueKind != JsonValueKind.Array)
                return ParsePose(poses);

            var character = poses[index];
            if (character.ValueKind != JsonValueKind.Object || !character.TryGetProperty("pose", out var pose))
                throw new InvalidDataException($"Character {index + 1} has no pose in this scene.");

            return ParsePose(pose);
        }
    }

    internal static Source ReadSource(string path)
    {
        using var file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read)
            ?? throw new IOException($"Could not open the pose or scene ({Godot.FileAccess.GetOpenError()}).");
        ulong length = file.GetLength();
        ulong size = length;
        bool scene = false;
        if (length >= (ulong)PngSignature.Length && file.GetBuffer(PngSignature.Length).AsSpan().SequenceEqual(PngSignature))
        {
            if (length < PngTrailerBytes)
                throw new InvalidDataException("This PNG contains no embedded AA2U pose or scene.");
            file.SeekEnd(-PngTrailerBytes);
            var trailer = file.GetBuffer(PngTrailerBytes);
            if (trailer.Length != PngTrailerBytes)
                throw new EndOfStreamException();

            scene = trailer.AsSpan(4).SequenceEqual("SCENE\0\0\0"u8);
            if (!scene && !trailer.AsSpan(4).SequenceEqual("POSE\0\0\0\0"u8))
                throw new InvalidDataException("This PNG contains no embedded AA2U pose or scene.");

            size = BinaryPrimitives.ReadUInt32LittleEndian(trailer);
            if (size > length - PngTrailerBytes)
                throw new InvalidDataException("Invalid embedded AA2U pose or scene length.");
            file.Seek(length - PngTrailerBytes - size);
        }
        else
        {
            file.Seek(0);
        }

        if (size is 0 or > MaximumBytes)
            throw new InvalidDataException("Invalid AA2U pose or scene size.");
        var json = file.GetBuffer((long)size);
        if ((ulong)json.Length != size)
            throw new EndOfStreamException();
        var root = JsonElement.Parse(json);
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Choose an AA2U pose or scene.");
        if (!root.TryGetProperty("characters", out var characters) && !scene)
            return new(root);
        if (!root.TryGetProperty("VERSION", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number != 1)
            throw new InvalidDataException("Choose an AA2U version 1 scene.");
        if (characters.ValueKind != JsonValueKind.Array || characters.GetArrayLength() == 0)
            throw new InvalidDataException("This AA2U scene contains no character poses.");

        return new(characters);
    }

    private static AauPhotoPose ParsePose(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("_VERSION_", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number != 2)
            throw new InvalidDataException("Choose an AA2U version 2 pose.");

        var joints = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
        if (root.TryGetProperty("sliders", out var sliders) && sliders.ValueKind == JsonValueKind.Object)
        {
            foreach (var joint in sliders.EnumerateObject())
            {
                var items = joint.Value;
                if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() != 10)
                    throw new InvalidDataException("Invalid joint in pose.");
                var q = new Quaternion(Number(items[0]), Number(items[1]), Number(items[2]), Number(items[3]));
                var position = new Vector3(Number(items[4]), Number(items[5]), Number(items[6]));
                var scale = new Vector3(Number(items[7]), Number(items[8]), Number(items[9]));
                if (q.LengthSquared() < .000001f || !float.IsFinite(q.LengthSquared()))
                    throw new InvalidDataException("Invalid joint rotation.");
                var local = new Transform3D(new Basis(q.Normalized()).ScaledLocal(scale), position);
                if (!local.IsEqualApprox(Transform3D.Identity))
                    joints[joint.Name] = local;
            }
        }
        AauPhotoFace? face = null;
        if (root.TryGetProperty("face", out var f) && f.ValueKind == JsonValueKind.Object)
            face = new((int)Field(f, "eye", 0), Field(f, "eyeopen", 9), (int)Field(f, "eyebrow", 0), (int)Field(f, "mouth", 0), Field(f, "mouthopen", 0), Field(f, "blush", 0), (int)Field(f, "tears", 0), Field(f, "tongueExtension", 0))
            {
                TongueSample = f.TryGetProperty("tongue", out var tongue) ? Number(tongue) : null,
                RightEyeOpen = f.TryGetProperty("rightEyeOpen", out var rightEye) ? Number(rightEye) : null,
                GazeDegrees = new(Field(f, "gazeYaw", 0), Field(f, "gazePitch", 0)),
                ExtendedMouthOpen = f.TryGetProperty("extendedMouthOpen", out var mouthOpen) ? Number(mouthOpen) : null,
                BlushLines = Field(f, "blushlines", 0)
            };
        return new(root.TryGetProperty("pose", out var clip) ? (int)Number(clip) : null, root.TryGetProperty("frame", out var frame) ? Number(frame) : null, joints, face);
    }

    private static float Number(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Number || !item.TryGetSingle(out float number) || !float.IsFinite(number))
            throw new InvalidDataException("Invalid pose number.");
        return number;
    }

    private static float Field(JsonElement parent, string name, float fallback)
    {
        return parent.TryGetProperty(name, out var item) ? Number(item) : fallback;
    }

    internal void Save(string path)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = File.Open(temporary, FileMode.CreateNew, System.IO.FileAccess.Write))
            using (var writer = new Utf8JsonWriter(file))
            {
                writer.WriteStartObject();
                writer.WriteNumber("_VERSION_", 2);
                if (Clip.HasValue)
                    writer.WriteNumber("pose", Clip.Value);
                if (Frame.HasValue)
                    writer.WriteNumber("frame", Frame.Value);
                writer.WriteStartObject("sliders");
                foreach (var (name, local) in Joints)
                {
                    var q = local.Basis.GetRotationQuaternion();
                    writer.WriteStartArray(name);
                    writer.WriteNumberValue(q.X);
                    writer.WriteNumberValue(q.Y);
                    writer.WriteNumberValue(q.Z);
                    writer.WriteNumberValue(q.W);
                    Vector(local.Origin);
                    Vector(local.Basis.Scale);
                    writer.WriteEndArray();
                }
                writer.WriteEndObject();
                if (Face is { } face)
                {
                    writer.WriteStartObject("face");
                    writer.WriteNumber("eye", face.Eye);
                    writer.WriteNumber("eyeopen", face.EyeOpen);
                    writer.WriteNumber("eyebrow", face.Brow);
                    writer.WriteNumber("mouth", face.Mouth);
                    writer.WriteNumber("mouthopen", face.MouthOpen);
                    writer.WriteNumber("blush", face.Blush);
                    writer.WriteNumber("blushlines", face.BlushLines);
                    if (face.RightEyeOpen is { } rightEye)
                        writer.WriteNumber("rightEyeOpen", rightEye);
                    if (face.GazeDegrees != Vector2.Zero)
                    {
                        writer.WriteNumber("gazeYaw", face.GazeDegrees.X);
                        writer.WriteNumber("gazePitch", face.GazeDegrees.Y);
                    }
                    if (face.ExtendedMouthOpen is { } mouthOpen)
                        writer.WriteNumber("extendedMouthOpen", mouthOpen);
                    writer.WriteNumber("tears", face.Tears);
                    writer.WriteNumber("tongueExtension", face.Tongue);
                    if (face.TongueSample is { } tongue)
                        writer.WriteNumber("tongue", tongue);
                    writer.WriteEndObject();
                }
                writer.WriteEndObject();

                void Vector(Vector3 vector)
                {
                    writer.WriteNumberValue(vector.X);
                    writer.WriteNumberValue(vector.Y);
                    writer.WriteNumberValue(vector.Z);
                }
            }
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
