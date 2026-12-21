using System.Buffers.Binary;
using System.Text.Json;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using Godot;
using Interpolation = AAReborn.Characters.Rendering.Shared.NativeSequence.Interpolation;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserMotion
{
    private readonly List<Joint> _body = [];
    private readonly HashSet<string> _warnings = new(StringComparer.Ordinal);
    private Vector4[] _samples = [];
    private float[] _times = [];
    internal string[] Takes { get; private init; } = [];
    internal float Duration { get; private set; }
    internal bool Body => _body.Count != 0;
    internal string Warning => _warnings.Count == 0 ? "" : $"Unsupported VRMA channels include {string.Join(", ", _warnings)}.";
    internal bool Vrma { get; private set; }

    internal static PoserMotion Read(byte[] bytes, int take = 0)
    {
        try
        {
            const int jsonStart = 20;
            const int chunkHeader = 8;

            if (AccessoryGlb.ReadDocument(bytes, null).Length != bytes.Length || bytes.Length <= jsonStart)
                throw new InvalidDataException("Motion needs a self-contained binary GLB or VRMA.");

            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12));
            using var document = JsonDocument.Parse(bytes.AsMemory(jsonStart, length));
            JsonElement root = document.RootElement;

            if (!root.TryGetProperty("animations", out JsonElement animations) || animations.GetArrayLength() == 0)
                throw new InvalidDataException("The file has no animation. Choose a GLB with a baked action or load a separate motion file.");

            if ((uint)take >= animations.GetArrayLength())
                throw new InvalidDataException($"Animation take {take + 1} is missing.");

            JsonElement animation = default;
            var takes = new string[animations.GetArrayLength()];
            var takeIndex = 0;

            foreach (JsonElement entry in animations.EnumerateArray())
            {
                if (takeIndex == take)
                    animation = entry;

                takes[takeIndex] = entry.TryGetProperty("name", out JsonElement name) ? name.GetString()! : $"Take {takeIndex + 1}";
                takeIndex++;
            }

            var motion = new PoserMotion
            {
                Takes = takes
            };

            var reader = new Reader(root, bytes.AsMemory(jsonStart + length + chunkHeader));
            motion.Decode(reader, animation);

            return motion;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or OverflowException or FormatException)
        {
            throw new InvalidDataException($"Invalid GLB animation or missing take {take + 1}. {error.Message}", error);
        }
    }

    private static Joint ReadJoint(JsonElement node, int index)
    {
        Transform3D rest;

        if (node.TryGetProperty("matrix", out JsonElement matrix))
        {
            rest = new Transform3D(Vector(matrix), Vector(matrix, 4), Vector(matrix, 8), Vector(matrix, 12));
        }
        else
        {
            Quaternion orientation = node.TryGetProperty("rotation", out JsonElement rotation) ? new Quaternion(rotation[0].GetSingle(), rotation[1].GetSingle(), rotation[2].GetSingle(), rotation[3].GetSingle()).Normalized() : Quaternion.Identity;
            Vector3 size = node.TryGetProperty("scale", out JsonElement scale) ? Vector(scale) : Vector3.One;
            rest = new Transform3D(new Basis(orientation) * Basis.FromScale(size), node.TryGetProperty("translation", out JsonElement translation) ? Vector(translation) : Vector3.Zero);
        }

        if (!rest.IsFinite() || rest.Basis.Determinant() == 0)
            throw new InvalidDataException("Invalid GLB rest transform.");

        return new Joint(JointName(node.TryGetProperty("name", out JsonElement name) ? name.GetString() : null, index), rest);

        static Vector3 Vector(JsonElement array, int offset = 0) => new(array[offset].GetSingle(), array[offset + 1].GetSingle(), array[offset + 2].GetSingle());
    }

    private void Decode(Reader reader, JsonElement animation)
    {
        JsonElement nodes = reader.Root.GetProperty("nodes");
        var joints = new Joint[nodes.GetArrayLength()];

        var index = 0;

        foreach (JsonElement node in nodes.EnumerateArray())
        {
            joints[index] = ReadJoint(node, index);
            index++;
        }

        index = 0;

        foreach (JsonElement node in nodes.EnumerateArray())
        {
            Joint parent = joints[index++];

            if (!node.TryGetProperty("children", out JsonElement children))
                continue;

            foreach (JsonElement child in children.EnumerateArray())
            {
                Joint joint = joints[child.GetInt32()];

                if (joint.Parent != null)
                    throw new InvalidDataException($"Multiple parents for '{joint.Name}'.");

                joint.Parent = parent;
            }
        }

        foreach (Joint joint in joints)
            joint.ValidateHierarchy();

        JsonElement samplers = animation.GetProperty("samplers");

        Dictionary<int, Curve> curves = [];

        foreach (JsonElement channel in animation.GetProperty("channels").EnumerateArray())
        {
            JsonElement target = channel.GetProperty("target");
            int node = target.GetProperty("node").GetInt32();

            if ((uint)node >= joints.Length)
                throw new InvalidDataException($"Animation references missing node {node}.");

            Joint joint = joints[node];
            string? path = target.GetProperty("path").GetString();

            if (path == "weights")
                throw new InvalidDataException($"Morph weight animation on '{joint.Name}' is unsupported. Choose a skeletal or transform action.");

            int sampler = channel.GetProperty("sampler").GetInt32();

            if (!curves.TryGetValue(sampler, out Curve? curve))
            {
                curve = reader.ReadCurve(samplers[sampler], path == "rotation");
                curves.Add(sampler, curve);
            }
            else if (curve.Rotation != (path == "rotation"))
            {
                throw new InvalidDataException($"Incompatible sampler on '{joint.Name}'.");
            }

            Duration = Math.Max(Duration, reader.Times[curve.Range.Time + curve.Range.Count - 1]);

            switch (path)
            {
                case "translation" when joint.Position == null:
                    joint.Position = curve;

                    break;
                case "rotation" when joint.Rotation == null:
                    joint.Rotation = curve;

                    break;
                case "scale" when joint.Scale == null:
                    joint.Scale = curve;

                    break;
                default:
                    throw new InvalidDataException($"Unsupported or duplicate {path} on '{joint.Name}'.");
            }
        }

        if (reader.Root.TryGetProperty("extensions", out JsonElement extensions) && extensions.TryGetProperty("VRMC_vrm_animation", out JsonElement metadata))
        {
            Vrma = true;
            ReadAvatar(metadata, joints);
            BindFace();
        }
        else
        {
            foreach (Joint joint in joints)
            {
                if (joint.Animated)
                    _body.Add(joint);
            }
        }

        _times = reader.Times.ToArray();
        _samples = reader.Samples.ToArray();

        if (!Body && !Gaze && !Lips && !Expression)
            throw new InvalidDataException($"No playable motion. {Warning}");
    }

    private sealed record Curve(NativeSequence.Curve Range, bool Rotation);

    private sealed class Joint(string name, Transform3D rest)
    {
        internal readonly string Name = name;
        internal readonly Transform3D Rest = rest;
        internal string? Human;
        internal Joint? Parent;
        internal Curve? Position, Rotation, Scale;

        private int _depth = -1;
        internal bool Animated => Position != null || Rotation != null || Scale != null;

        internal void ValidateHierarchy()
        {
            const int maximumDepth = 512;
            var depth = 0;
            Joint? ancestor = this;

            while (ancestor is { _depth: < 0 })
            {
                if (depth++ > maximumDepth)
                    throw new InvalidDataException($"Cyclic or too deep motion hierarchy at '{Name}'.");

                ancestor = ancestor.Parent;
            }

            depth += ancestor?._depth ?? -1;

            if (depth > maximumDepth)
                throw new InvalidDataException($"Cyclic or too deep motion hierarchy at '{Name}'.");

            for (Joint? joint = this; joint is { _depth: < 0 }; joint = joint.Parent)
                joint._depth = depth--;
        }
    }

    private sealed class Reader(JsonElement root, ReadOnlyMemory<byte> binary)
    {
        private const int MaximumSamples = 8 * 1024 * 1024;
        internal readonly List<Vector4> Samples = [];

        internal readonly List<float> Times = [];
        private readonly Dictionary<int, TimeRange> _timeRanges = [];

        private JsonElement[]? _accessors;
        private int _remaining = MaximumSamples;
        private JsonElement[]? _views;
        internal JsonElement Root => root;

        private FloatSamples ReadFloats(JsonElement reference, int components)
        {
            _accessors ??= root.GetProperty("accessors").EnumerateArray().ToArray();
            _views ??= root.GetProperty("bufferViews").EnumerateArray().ToArray();
            JsonElement accessor = _accessors[reference.GetInt32()];
            JsonElement view = _views[accessor.GetProperty("bufferView").GetInt32()];
            int count = accessor.GetProperty("count").GetInt32();
            int width = components * sizeof(float);
            int stride = view.TryGetProperty("byteStride", out JsonElement step) ? step.GetInt32() : width;

            string type = components switch
            {
                1 => "SCALAR",
                3 => "VEC3",
                4 => "VEC4",
                _ => throw new InvalidDataException("Unknown motion component type.")
            };

            if (count <= 0 || stride < width || accessor.GetProperty("componentType").GetInt32() != 5126 || accessor.GetProperty("type").GetString() != type || view.GetProperty("buffer").GetInt32() != 0 || accessor.TryGetProperty("sparse", out _))
                throw new InvalidDataException("Expected a dense float animation sampler in GLB buffer zero.");

            ReadOnlySpan<byte> source = binary.Span.Slice(Offset(view), view.GetProperty("byteLength").GetInt32()).Slice(Offset(accessor), checked((count - 1) * stride + width));

            if (count > _remaining / components)
                throw new InvalidDataException("Animation exceeds the decoded sample limit.");

            _remaining -= count * components;

            return new FloatSamples(source, stride, count);

            static int Offset(JsonElement element) => element.TryGetProperty("byteOffset", out JsonElement offset) ? offset.GetInt32() : 0;
        }

        private TimeRange ReadTimes(JsonElement input)
        {
            int accessor = input.GetInt32();

            if (_timeRanges.TryGetValue(accessor, out TimeRange range))
            {
                // The input budget counts logical samples even when their storage is shared.
                if (range.Count > _remaining)
                    throw new InvalidDataException("Animation exceeds the decoded sample limit.");

                _remaining -= range.Count;

                return range;
            }

            FloatSamples times = ReadFloats(input, 1);
            range = new TimeRange(Times.Count, times.Count);
            Times.EnsureCapacity(Times.Count + times.Count);

            for (var index = 0; index < times.Count; index++)
            {
                float time = times.Read(index, 0);

                if (time < 0 || (index > 0 && time <= Times[^1]))
                    throw new InvalidDataException("Animation timestamps must be increasing.");

                Times.Add(time);
            }

            _timeRanges.Add(accessor, range);

            return range;
        }

        internal Curve ReadCurve(JsonElement sampler, bool rotation)
        {
            Interpolation mode = sampler.TryGetProperty("interpolation", out JsonElement interpolation)
                ? interpolation.GetString() switch
                {
                    "LINEAR" => Interpolation.Linear,
                    "STEP" => Interpolation.Step,
                    "CUBICSPLINE" => Interpolation.Cubic,
                    _ => throw new InvalidDataException("Unsupported interpolation.")
                }
                : Interpolation.Linear;

            TimeRange times = ReadTimes(sampler.GetProperty("input"));
            int width = rotation ? 4 : 3;
            FloatSamples samples = ReadFloats(sampler.GetProperty("output"), width);

            if (samples.Count != checked(times.Count * (mode == Interpolation.Cubic ? 3 : 1)))
                throw new InvalidDataException("Animation key count mismatch.");

            var range = new NativeSequence.Curve(times.Start, Samples.Count, times.Count, mode);
            Samples.EnsureCapacity(Samples.Count + samples.Count);

            for (var index = 0; index < samples.Count; index++)
            {
                Vector4 key = new(samples.Read(index, 0), samples.Read(index, 1), samples.Read(index, 2), rotation ? samples.Read(index, 3) : 0);

                if (rotation && (mode != Interpolation.Cubic || index % 3 == 1))
                {
                    if (MathF.Abs(key.LengthSquared() - 1) > .01f)
                        throw new InvalidDataException("Invalid GLB rotation.");

                    key = key.Normalized();
                }

                Samples.Add(key);
            }

            return new Curve(range, rotation);
        }

        private readonly ref struct FloatSamples(ReadOnlySpan<byte> bytes, int stride, int count)
        {
            private readonly ReadOnlySpan<byte> _bytes = bytes;
            internal int Count => count;

            internal float Read(int index, int component)
            {
                float sample = BinaryPrimitives.ReadSingleLittleEndian(_bytes[(index * stride + component * sizeof(float))..]);

                if (!float.IsFinite(sample))
                    throw new InvalidDataException("Non-finite GLB animation sample.");

                return sample;
            }
        }

        private readonly record struct TimeRange(int Start, int Count);
    }
}