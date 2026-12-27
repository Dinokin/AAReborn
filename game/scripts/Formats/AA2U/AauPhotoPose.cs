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

internal sealed partial record AauPhotoPose(int? Clip, float? Frame, Dictionary<string, Transform3D> Joints, AauPhotoFace? Face)
{
    internal byte[]? RemakeFace { get; init; }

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

    internal void Write(Stream file)
    {
        using var writer = new Utf8JsonWriter(file);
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