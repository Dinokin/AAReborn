using System.Buffers.Binary;
using System.Text.Json;
using Godot;
using Microsoft.Win32.SafeHandles;
using FileAccess = Godot.FileAccess;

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
    internal byte[]? RemakeFace { get; init; }
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
    private static ReadOnlySpan<byte> SceneMarker => "SCENE\0\0\0"u8;
    private static ReadOnlySpan<byte> PoseMarker => "POSE\0\0\0\0"u8;

    internal static bool HasEmbeddedPose(string path)
    {
        try
        {
            using SafeFileHandle file = File.OpenHandle(path);
            Span<byte> marker = stackalloc byte[SceneMarker.Length];
            long length = RandomAccess.GetLength(file);

            return length >= PngTrailerBytes && RandomAccess.Read(file, marker, length - marker.Length) == marker.Length && (marker.SequenceEqual(SceneMarker) || marker.SequenceEqual(PoseMarker));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static Source ReadSource(string path)
    {
        using FileAccess file = FileAccess.Open(path, FileAccess.ModeFlags.Read) ?? throw new IOException($"Could not open the pose or scene ({FileAccess.GetOpenError()}).");
        ulong length = file.GetLength();
        ulong size = length;
        var scene = false;

        if (length >= (ulong)PngSignature.Length && file.GetBuffer(PngSignature.Length).AsSpan().SequenceEqual(PngSignature))
        {
            if (length < PngTrailerBytes)
                throw new InvalidDataException("This PNG contains no embedded AA2U pose or scene.");

            file.SeekEnd(-PngTrailerBytes);
            byte[] trailer = file.GetBuffer(PngTrailerBytes);

            if (trailer.Length != PngTrailerBytes)
                throw new EndOfStreamException();

            scene = trailer.AsSpan(sizeof(uint)).SequenceEqual(SceneMarker);

            if (!scene && !trailer.AsSpan(sizeof(uint)).SequenceEqual(PoseMarker))
                throw new InvalidDataException("This PNG contains no embedded AA2U pose or scene.");

            size = EmbeddedSize(trailer, length);

            file.Seek(length - PngTrailerBytes - size);
        }
        else
        {
            file.Seek(0);
        }

        if (size is 0 or > MaximumBytes)
            throw new InvalidDataException("Invalid AA2U pose or scene size.");

        byte[] json = file.GetBuffer((long)size);

        if ((ulong)json.Length != size)
            throw new EndOfStreamException();

        return ParseSource(json, scene);
    }

    private static uint EmbeddedSize(ReadOnlySpan<byte> trailer, ulong available)
    {
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(trailer);

        if (size > available - PngTrailerBytes)
            throw new InvalidDataException("Invalid embedded AA2U pose or scene length.");

        return size;
    }

    internal static Source ReadScene(Stream stream, bool embedded)
    {
        long size = stream.Length - stream.Position;

        if (embedded)
        {
            if (size < PngTrailerBytes)
                throw new InvalidDataException("This PNG contains no AA2U scene.");

            Span<byte> trailer = stackalloc byte[PngTrailerBytes];
            stream.Seek(-PngTrailerBytes, SeekOrigin.End);
            stream.ReadExactly(trailer);

            if (!trailer[sizeof(uint)..].SequenceEqual(SceneMarker))
                throw new InvalidDataException("This PNG contains no AA2U scene.");

            size = EmbeddedSize(trailer, (ulong)size);
            stream.Seek(-PngTrailerBytes - size, SeekOrigin.End);
        }

        if (size is <= 0 or > MaximumBytes)
            throw new InvalidDataException("Invalid AA2U scene size.");

        byte[] json = GC.AllocateUninitializedArray<byte>((int)size);
        stream.ReadExactly(json);

        return ParseSource(json, true);
    }

    private static Source ParseSource(byte[] json, bool scene)
    {
        var root = JsonElement.Parse(json);

        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Choose an AA2U pose or scene.");

        if (!root.TryGetProperty("characters", out JsonElement characters) && !scene)
            return new Source(root);

        if (!root.TryGetProperty("VERSION", out JsonElement version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number != 1)
            throw new InvalidDataException("Choose an AA2U version 1 scene.");

        if (characters.ValueKind != JsonValueKind.Array || characters.GetArrayLength() == 0)
            throw new InvalidDataException("This AA2U scene contains no character poses.");

        return new Source(characters, root);
    }

    private static AauPhotoPose ParsePose(JsonElement root, bool selective, bool prop = false)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Choose an AA2U pose.");

        int number = prop ? 2 : 1;

        if (root.TryGetProperty("_VERSION_", out JsonElement version) && (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out number)))
            throw new InvalidDataException("Invalid AA2U pose version.");

        if (number != 2 && (!selective || number != 1))
            throw new InvalidDataException("Unsupported AA2U pose version.");

        var joints = new Dictionary<string, Transform3D>(StringComparer.Ordinal);

        if (root.TryGetProperty("sliders", out JsonElement sliders) && sliders.ValueKind == JsonValueKind.Object)
        {
            int translation = number == 1 ? 3 : 4;

            foreach (JsonProperty joint in sliders.EnumerateObject())
            {
                JsonElement items = joint.Value;

                if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() != translation + 6)
                    throw new InvalidDataException("Invalid joint in pose.");

                Vector3 xyz = Vector(items, 0);
                Basis rotation;

                if (number == 1)
                {
                    // AA2U SetValues calls D3DXQuaternionRotationYawPitchRoll(y, x, z) in radians.
                    rotation = Basis.FromEuler(xyz);
                }
                else
                {
                    var q = new Quaternion(xyz.X, xyz.Y, xyz.Z, Number(items[3]));
                    float length = q.LengthSquared();

                    if (length < .000001f || !float.IsFinite(length))
                        throw new InvalidDataException("Invalid joint rotation.");

                    rotation = new Basis(q.Normalized());
                }

                var local = new Transform3D(rotation.ScaledLocal(Vector(items, translation + 3)), Vector(items, translation));

                if (selective || !local.IsEqualApprox(Transform3D.Identity))
                    joints[joint.Name] = local;
            }
        }
        else if (selective && sliders.ValueKind != JsonValueKind.Undefined)
        {
            throw new InvalidDataException("Invalid AA2U pose sliders.");
        }

        AauPhotoFace? face = null;

        if (root.TryGetProperty("face", out JsonElement f) && f.ValueKind == JsonValueKind.Object)
            face = new AauPhotoFace((int)Field(f, "eye", 0), Field(f, "extendedEyeOpen", Field(f, "eyeopen", 9)), (int)Field(f, "eyebrow", 0), (int)Field(f, "mouth", 0), Field(f, "mouthopen", 0), Field(f, "blush", 0), (int)Field(f, "tears", 0), Field(f, "tongueExtension", 0))
            {
                TongueSample = f.TryGetProperty("tongue", out JsonElement tongue) ? Number(tongue) : null,
                RightEyeOpen = f.TryGetProperty("rightEyeOpen", out JsonElement rightEye) ? Number(rightEye) : null,
                GazeDegrees = new Vector2(Field(f, "gazeYaw", 0), Field(f, "gazePitch", 0)),
                ExtendedMouthOpen = f.TryGetProperty("extendedMouthOpen", out JsonElement mouthOpen) ? Number(mouthOpen) : null,
                BlushLines = Field(f, "blushlines", 0)
            };

        int? clip = root.TryGetProperty("pose", out JsonElement pose) ? (int)Number(pose) : null;
        float? frame = root.TryGetProperty("frame", out JsonElement position) ? Number(position) : null;

        if (number == 1 && !clip.HasValue && !frame.HasValue && face is null && sliders.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException("Choose an AA2U pose.");

        byte[]? extension = null;

        if (selective && face is not null && root.TryGetProperty("remakeFace", out JsonElement encoded) && (encoded.ValueKind != JsonValueKind.String || !encoded.TryGetBytesFromBase64(out extension)))
            throw new InvalidDataException("Invalid Remake expression.");

        return new AauPhotoPose(clip, frame, joints, face)
        {
            RemakeFace = extension
        };

        static Vector3 Vector(JsonElement items, int start) => new(Number(items[start]), Number(items[start + 1]), Number(items[start + 2]));
    }

    private static float Number(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Number || !item.TryGetSingle(out float number) || !float.IsFinite(number))
            throw new InvalidDataException("Invalid pose number.");

        return number;
    }

    private static float Field(JsonElement parent, string name, float fallback) => parent.TryGetProperty(name, out JsonElement item) ? Number(item) : fallback;

    internal void Save(string path)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            using (FileStream file = File.Open(temporary, FileMode.CreateNew, System.IO.FileAccess.Write))
            {
                using (var writer = new Utf8JsonWriter(file))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("_VERSION_", 2);

                    if (Clip.HasValue)
                        writer.WriteNumber("pose", Clip.Value);

                    if (Frame.HasValue)
                        writer.WriteNumber("frame", Frame.Value);

                    writer.WriteStartObject("sliders");

                    foreach ((string name, Transform3D local) in Joints)
                    {
                        Quaternion q = local.Basis.GetRotationQuaternion();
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
                        writer.WriteNumber("eyeopen", Math.Min(9, face.EyeOpen));

                        if (face.EyeOpen > 9)
                            writer.WriteNumber("extendedEyeOpen", face.EyeOpen);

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

                    if (RemakeFace is not null)
                        writer.WriteBase64String("remakeFace", RemakeFace);

                    writer.WriteEndObject();

                    void Vector(Vector3 vector)
                    {
                        writer.WriteNumberValue(vector.X);
                        writer.WriteNumberValue(vector.Y);
                        writer.WriteNumberValue(vector.Z);
                    }
                }
            }

            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal readonly record struct Shot(Transform3D View, float Fov);
    internal sealed record Prop(string Name, Dictionary<string, Transform3D> Joints);

    internal readonly record struct SceneCharacter(int Index, JsonElement Entry)
    {
        internal AauPhotoPose ReadPose(bool selective)
        {
            if (Entry.ValueKind != JsonValueKind.Object || !Entry.TryGetProperty("pose", out JsonElement pose))
                throw new InvalidDataException($"Character {Index + 1} has no pose in this scene.");

            return ParsePose(pose, selective);
        }
    }

    internal sealed class Source(JsonElement poses, JsonElement scene = default)
    {
        internal int Count => poses.ValueKind == JsonValueKind.Array ? poses.GetArrayLength() : 1;

        internal bool IsScene => scene.ValueKind == JsonValueKind.Object;

        internal IEnumerable<Prop> Props()
        {
            if (!scene.TryGetProperty("props", out JsonElement props) || (props.ValueKind == JsonValueKind.Object && !props.EnumerateObject().Any()))
                yield break;

            if (props.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("Invalid AA2U prop list.");

            foreach (JsonElement prop in props.EnumerateArray())
            {
                if (prop.ValueKind != JsonValueKind.Object || !prop.TryGetProperty("name", out JsonElement name) || name.ValueKind != JsonValueKind.String || name.GetString() is not { } model || string.IsNullOrWhiteSpace(model))
                    throw new InvalidDataException("Invalid AA2U prop name.");

                yield return new Prop(model, ParsePose(prop, true, true).Joints);
            }
        }

        internal Shot? ReadShot()
        {
            if (!scene.TryGetProperty("camera", out JsonElement camera) || camera.ValueKind != JsonValueKind.Object)
                return null;

            var rotation = Basis.FromEuler(new Vector3(Field(camera, "rotx", 0), Field(camera, "roty", 0), Field(camera, "rotz", 0)));
            // AA2U's Snap Camera maps matrix translation X/Y/Z to shiftz/shifty/shiftx.
            var focus = new Vector3(Field(camera, "shiftz", 0), Field(camera, "shifty", 0), Field(camera, "shiftx", 0));
            Vector3 position = focus + rotation.Z * Field(camera, "dist_to_mid", 0);
            float fov = Mathf.RadToDeg(Field(camera, "fov", 0));

            if (!position.IsFinite() || fov is not (> 0 and < 180))
                return null;

            return new Shot(new Transform3D(rotation, position), fov);
        }

        internal Vector3? ReadDirection()
        {
            if (!scene.TryGetProperty("light", out JsonElement light) || light.ValueKind != JsonValueKind.Object || !light.TryGetProperty("direction", out JsonElement direction) || direction.ValueKind != JsonValueKind.Array || direction.GetArrayLength() != 4)
                return null;

            // AA2U reads row 2 of the light matrix, including its homogeneous component.
            var axis = new Vector3(Number(direction[0]), Number(direction[1]), Number(direction[2]));

            return axis.IsZeroApprox() ? null : axis.Normalized();
        }

        internal AauPhotoPose ReadCharacter(int index, bool selective = false)
        {
            if (poses.ValueKind != JsonValueKind.Array)
                return ParsePose(poses, selective);

            return new SceneCharacter(index, poses[index]).ReadPose(selective);
        }

        internal IEnumerable<SceneCharacter> Characters()
        {
            var index = 0;

            foreach (JsonElement entry in poses.EnumerateArray())
                yield return new SceneCharacter(index++, entry);
        }
    }
}