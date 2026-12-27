using System.Buffers.Binary;
using System.Text.Json;
using AAReborn.Formats.Images;
using Godot;
using FileAccess = Godot.FileAccess;

namespace AAReborn.Formats.AA2U;

internal sealed partial record AauPhotoPose
{
    private const int MaximumBytes = 8 * 1024 * 1024;
    internal const int PngTrailerBytes = 12;
    private static ReadOnlySpan<byte> SceneMarker => "SCENE\0\0\0"u8;
    private static ReadOnlySpan<byte> PoseMarker => "POSE\0\0\0\0"u8;

    internal static int MarkerLength => SceneMarker.Length;

    internal static bool IsPoseMarker(ReadOnlySpan<byte> marker) => marker.SequenceEqual(SceneMarker) || marker.SequenceEqual(PoseMarker);

    internal static Source ReadSource(FileAccess file)
    {
        ulong length = file.GetLength();
        ulong size = length;
        var scene = false;

        if (length >= (ulong)PngFormat.Signature.Length && file.GetBuffer(PngFormat.Signature.Length).AsSpan().SequenceEqual(PngFormat.Signature))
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