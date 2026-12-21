using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AAReborn.Characters.Rendering.HighDetail;

namespace AAReborn.Formats.Reborn;

internal static class PoserMotionFormat
{
    private const int JsonStart = 20;
    private const int ChunkHeader = 8;

    internal static MemoryStream Pack(byte[] bytes, Dictionary<int, int> takes)
    {
        if (AccessoryGlb.ReadDocument(bytes, null).Length != bytes.Length || bytes.Length <= JsonStart)
            throw new InvalidDataException("Expected a binary GLB or VRMA.");

        try
        {
            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12));
            using var document = JsonDocument.Parse(bytes.AsMemory(JsonStart, length));
            JsonElement root = document.RootElement;
            int start = checked(JsonStart + length + ChunkHeader);
            using var binary = new MemoryStream();
            var nodes = new JsonArray();
            var animations = new JsonNode?[takes.Count];
            var accessors = new JsonArray();
            var views = new JsonArray();
            var indices = new Dictionary<int, int>();

            foreach (JsonElement node in root.GetProperty("nodes").EnumerateArray())
            {
                var joint = new JsonObject();

                foreach (JsonProperty field in node.EnumerateObject())
                {
                    if (field.Name is "name" or "children" or "translation" or "rotation" or "scale" or "matrix")
                        joint.Add(field.Name, JsonSerializer.SerializeToNode(field.Value));
                }

                nodes.Add(joint);
            }

            JsonElement source = root.GetProperty("animations");

            foreach ((int original, int packed) in takes)
            {
                JsonElement animation = source[original];
                var samplers = new JsonArray();

                foreach (JsonElement sampler in animation.GetProperty("samplers").EnumerateArray())
                {
                    var curve = new JsonObject
                    {
                        ["input"] = CopyAccessor(sampler.GetProperty("input").GetInt32()),
                        ["output"] = CopyAccessor(sampler.GetProperty("output").GetInt32())
                    };

                    if (sampler.TryGetProperty("interpolation", out JsonElement mode))
                        curve["interpolation"] = mode.GetString();

                    samplers.Add(curve);
                }

                animations[packed] = new JsonObject
                {
                    ["name"] = animation.TryGetProperty("name", out JsonElement name) ? name.GetString() : $"Take {original + 1}",
                    ["channels"] = JsonSerializer.SerializeToNode(animation.GetProperty("channels")),
                    ["samplers"] = samplers
                };
            }

            var motion = new JsonObject
            {
                ["asset"] = new JsonObject
                {
                    ["version"] = "2.0"
                },
                ["nodes"] = nodes,
                ["animations"] = new JsonArray(animations),
                ["accessors"] = accessors,
                ["bufferViews"] = views,
                ["buffers"] = new JsonArray(new JsonObject
                {
                    ["byteLength"] = binary.Length
                })
            };

            const string vrma = "VRMC_vrm_animation";

            if (root.TryGetProperty("extensions", out JsonElement extensions) && extensions.TryGetProperty(vrma, out JsonElement metadata))
            {
                motion["extensionsUsed"] = new JsonArray(vrma);

                motion["extensions"] = new JsonObject
                {
                    [vrma] = JsonSerializer.SerializeToNode(metadata)
                };
            }

            return Write(motion, binary);

            int CopyAccessor(int index)
            {
                if (indices.TryGetValue(index, out int mapped))
                    return mapped;

                JsonElement accessor = root.GetProperty("accessors")[index];
                JsonElement view = root.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()];
                int count = accessor.GetProperty("count").GetInt32();
                string? type = accessor.GetProperty("type").GetString();

                int width = sizeof(float) *
                    type switch
                    {
                        "SCALAR" => 1,
                        "VEC3" => 3,
                        "VEC4" => 4,
                        _ => throw new InvalidDataException("Unsupported motion accessor.")
                    };

                int stride = view.TryGetProperty("byteStride", out JsonElement step) ? step.GetInt32() : width;
                const int floatComponent = 5126;

                if (count <= 0 || stride < width || accessor.GetProperty("componentType").GetInt32() != floatComponent || view.GetProperty("buffer").GetInt32() != 0 || accessor.TryGetProperty("sparse", out _))
                    throw new InvalidDataException("Invalid motion accessor.");

                ReadOnlySpan<byte> samples = bytes.AsSpan(start).Slice(Offset(view), view.GetProperty("byteLength").GetInt32()).Slice(Offset(accessor), checked((count - 1) * stride + width));
                mapped = accessors.Count;
                indices.Add(index, mapped);

                var compact = new JsonObject
                {
                    ["bufferView"] = mapped,
                    ["componentType"] = floatComponent,
                    ["type"] = type,
                    ["count"] = count
                };

                if (accessor.TryGetProperty("min", out JsonElement minimum))
                    compact["min"] = JsonSerializer.SerializeToNode(minimum);

                if (accessor.TryGetProperty("max", out JsonElement maximum))
                    compact["max"] = JsonSerializer.SerializeToNode(maximum);

                accessors.Add(compact);

                views.Add(new JsonObject
                {
                    ["buffer"] = 0,
                    ["byteOffset"] = binary.Position,
                    ["byteLength"] = count * width
                });

                if (stride == width)
                    binary.Write(samples);
                else
                    for (var i = 0; i < count; i++)
                        binary.Write(samples.Slice(i * stride, width));

                return mapped;
            }
        }
        catch (Exception error) when (error is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException or OverflowException or FormatException)
        {
            throw new InvalidDataException("Invalid motion or missing animation take.", error);
        }
    }

    private static int Offset(JsonElement element) => element.TryGetProperty("byteOffset", out JsonElement offset) ? offset.GetInt32() : 0;

    private static MemoryStream Write(JsonObject motion, MemoryStream binary)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(motion);
        int padding = -json.Length & 3;
        int total = checked(JsonStart + json.Length + padding + ChunkHeader + (int)binary.Length);
        var output = new MemoryStream(total);
        using var writer = new BinaryWriter(output, Encoding.UTF8, true);
        writer.Write("glTF"u8);
        writer.Write(2);
        writer.Write(total);
        writer.Write(json.Length + padding);
        writer.Write("JSON"u8);
        writer.Write(json);
        writer.Write("   "u8[..padding]);
        writer.Write((int)binary.Length);
        writer.Write("BIN\0"u8);
        binary.WriteTo(output);

        return output;
    }
}