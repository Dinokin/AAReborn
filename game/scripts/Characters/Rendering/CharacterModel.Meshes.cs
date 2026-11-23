using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private static XxModel ReadModel(
        string pack,
        string name,
        CardModelOverrides? overrides = null)
    {
        var file = ReadModelAsset(
            pack,
            name,
            null,
            overrides);

        return ParseModelAsset(name, file, overrides);
    }

    internal static byte[]? ReadModelBytes(
        string pack,
        string name,
        string? registry,
        CardModelOverrides? overrides)
    {
        return ReadModelAsset(
            pack,
            name,
            registry,
            overrides)?.Bytes;
    }

    private static AssetFile? ReadModelAsset(
        string pack,
        string name,
        string? registry,
        CardModelOverrides? overrides)
    {
        var file = ReadMember(pack);
        if (file is not null || registry is null)
        {
            return file;
        }
        if (overrides is not null)
        {
            var resolved = overrides.ResolveArchive(pack, name);
            if (!resolved.Pack.Equals(pack, StringComparison.OrdinalIgnoreCase) || !resolved.Member.Equals(name, StringComparison.OrdinalIgnoreCase))
                return null;
        }

        foreach (string candidate in Assets.Instance.MemberPacks(registry, name))
        {
            if (ReadMember(candidate) is { } member)
            {
                return member;
            }
        }

        return null;

        AssetFile? ReadMember(string archive)
        {
            if (overrides is not null)
            {
                return overrides.ReadArchive(archive, name);
            }

            return Assets.Instance.ReadMember(archive, name) is { } registeredMemberBytes ? new AssetFile(name, registeredMemberBytes) : null;
        }
    }

    private static XxModel ParseModelAsset(string name, AssetFile? file, CardModelOverrides? overrides)
    {
        var model = ParseModel(name, file?.Bytes, overrides);

        return file!.IsReplacement ? model with
        {
            IsReplacement = true
        } : model;
    }

    internal static XxModel ParseModel(string name, byte[]? modelBytes, CardModelOverrides? overrides = null)
    {
        if (modelBytes is null)
        {
            string missingModelMessage = $"Missing character model '{name}'.";
            throw new InvalidDataException(missingModelMessage);
        }

        try
        {
            return Assets.Instance.ReadModel(modelBytes, overrides, name);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            string modelParseMessage = $"Could not read character model '{name}'. {error.Message}";
            throw new InvalidDataException(modelParseMessage, error);
        }
    }

    internal static HairPart? ReadHair(
        int hairPartIndex,
        byte slot,
        byte flip,
        CardModelOverrides? overrides,
        bool lowDetail = false)
    {
        global::System.FormattableString hairTableNameFormat = $"jg2e_00_02_{hairPartIndex:D2}_00.lst";
        string table = FormattableString.Invariant(hairTableNameFormat);
        if (Assets.Instance.ReadMember("jg2e00_00_00", table) is not { } hairTableBytes)
        {
            return null;
        }

        var rows = ShiftJis.GetString(hairTableBytes).Split('\n');
        if (slot + 1 < rows.Length)
        {
            var stockHairColumns = rows[slot + 1].Split('\t');
            if (stockHairColumns.Length > 3 && stockHairColumns[2].EndsWith(".xx", StringComparison.OrdinalIgnoreCase) &&
                ReadPart(stockHairColumns[1], stockHairColumns[2], stockHairColumns[3]) is { } part)
            {
                return part;
            }
        }
        if (slot == 0)
        {
            return null;
        }

        // Extended slots are registered by the corresponding play archives.
        global::System.FormattableString hairPackPrefixFormat = $"jg2e02_{hairPartIndex:D2}_";
        string group = FormattableString.Invariant(hairPackPrefixFormat);
        const string registry = "jg2p_00_00_00_00.lst";
        foreach (string candidate in Assets.Instance.MemberPacks(group, registry))
        {
            if (Assets.Instance.ReadMember(candidate, registry) is not { } hairRegistryBytes)
            {
                continue;
            }

            foreach (string line in ShiftJis.GetString(hairRegistryBytes).Split('\n'))
            {
                var registeredHairColumns = line.TrimEnd('\r').Split('\t');
                if (registeredHairColumns.Length > 9 && int.TryParse(registeredHairColumns[1], out int hairStyleSlot) && hairStyleSlot == slot &&
                    registeredHairColumns[6].EndsWith(".xx", StringComparison.OrdinalIgnoreCase) && ReadPart(registeredHairColumns[5], registeredHairColumns[6], registeredHairColumns[9]) is { } part)
                {
                    return part;
                }
            }
        }

        return null;

        HairPart? ReadPart(string archive, string template, string motionTemplate)
        {
            string archiveTemplate = archive;
            string archiveDetailSuffix = lowDetail ? "l" : "";
            string pack = archiveTemplate.Replace("%s", archiveDetailSuffix, StringComparison.Ordinal);
            global::System.FormattableString flipSuffixFormat = $"{flip:D2}";
            string flipSuffix = FormattableString.Invariant(flipSuffixFormat);
            string modelPrefix = lowDetail ? "L" : "AS";
            string name = template.Replace("%s", modelPrefix, StringComparison.Ordinal)
                .Replace("%02d", flipSuffix, StringComparison.Ordinal);
            var hair = ReadModelAsset(
                pack,
                name,
                null,
                overrides);
            if (hair is null)
            {
                return null;
            }

            if (lowDetail)
            {
                global::AAReborn.Formats.Original.Models.XxModel lowDetailHairModel = ParseModelAsset(name, hair, overrides);

                return new HairPart(lowDetailHairModel, null, null)
                {
                    Kys = ReadModelBytes(pack, Path.ChangeExtension(name, ".kys"), null, overrides),
                };
            }

            string motionName = motionTemplate.Replace("%s", "", StringComparison.Ordinal).Replace("%02d", flipSuffix, StringComparison.Ordinal);
            byte[]? motion = motionName.EndsWith(".xa", StringComparison.OrdinalIgnoreCase)
                ? (overrides is null ? Assets.Instance.ReadMember(pack, motionName) : overrides.ReadArchive(pack, motionName)?.Bytes)
                : null;

            global::AAReborn.Formats.Original.Models.XxModel hairModel = ParseModelAsset(name, hair, overrides);
            byte[]? hairMotionBytes = motion;
            string hairArchive = pack;
            string hairPhysicsName = Path.ChangeExtension(name, ".bps");
            global::AAReborn.Formats.Original.Models.BpsModel? hairPhysics = ReadPhysics(
                hairArchive,
                hairPhysicsName,
                null,
                overrides);

            return new HairPart(hairModel, hairMotionBytes, hairPhysics);
        }
    }

    private static XxFrame Attachment(XxModel model, string name)
    {
        var attachment = Frames(model.Root).FirstOrDefault(
            frame => frame.Name == name || (frame.AauTransformParent && frame.Children[0].Name == name));
        if (attachment is not null)
        {
            return attachment;
        }
        string message = $"Missing character attachment '{name}'.";
        throw new InvalidDataException(message);
    }

    internal static IEnumerable<MeshInstance3D> Meshes(Node model)
    {
        foreach (var modelChild in model.GetChildren())
        {
            if (modelChild is MeshInstance3D mesh)
            {
                yield return mesh;
            }
            else if (modelChild is CharacterTongue tongue)
            {
                foreach (var nested in tongue.GetChildren().OfType<MeshInstance3D>())
                {
                    yield return nested;
                }
            }
        }
    }

    internal static IEnumerable<XxFrame> Frames(XxFrame frame)
    {
        yield return frame;
        foreach (var childFrame in frame.Children)
        {
            foreach (var descendant in Frames(childFrame))
            {
                yield return descendant;
            }
        }
    }

    // AA2Play 0x52DBC0: adjust only this global frame, leaving descendant globals intact.

    internal static void AddSurface(
        ArrayMesh mesh,
        XxSurface surface,
        Dictionary<int, Transform3D> bones,
        Transform3D frame,
        Material material,
        Dictionary<int, int>? slots,
        int fallback,
        XxVertex[]? closed,
        Dictionary<int, Transform3D>? closedBones,
        Transform3D closedFrame)
    {
        if (surface.Vertices.Length == 0 || surface.Indices.Length == 0)
        {
            return;
        }

        var positions = new Vector3[surface.Vertices.Length];
        var normals = new Vector3[positions.Length];
        var uvs = new Vector2[positions.Length];
        var skinIndices = slots is null ? [] : new int[positions.Length * MaximumBoneInfluences];
        var skinWeights = slots is null ? [] : new float[positions.Length * MaximumBoneInfluences];
        bool animateBlink = mesh.GetBlendShapeCount() != 0;
        var closedPositions = animateBlink ? new Vector3[positions.Length] : [];
        var closedNormals = animateBlink ? new Vector3[positions.Length] : [];
        for (int vertexIndex = 0; vertexIndex < positions.Length; vertexIndex++)
        {
            var vertex = surface.Vertices[vertexIndex];
            var closedVertex = closed?[vertexIndex] ?? vertex;
            float total = 0;
            for (int influenceIndex = 0; influenceIndex < MaximumBoneInfluences; influenceIndex++)
            {
                int bone = (byte)(vertex.BoneIndices >> (BoneIndexBits * influenceIndex));
                float influenceWeight = influenceIndex == MaximumBoneInfluences - 1 ? 1 - vertex.Weights.X - vertex.Weights.Y - vertex.Weights.Z : vertex.Weights[influenceIndex];
                if (bone == byte.MaxValue || influenceWeight <= 0)
                {
                    continue;
                }

                if (slots is not null)
                {
                    if (!slots.TryGetValue(bone, out int slot))
                    {
                        continue;
                    }

                    skinIndices[vertexIndex * MaximumBoneInfluences + influenceIndex] = slot;
                    skinWeights[vertexIndex * MaximumBoneInfluences + influenceIndex] = influenceWeight;
                }
                else
                {
                    if (!bones.TryGetValue(bone, out var transform))
                    {
                        continue;
                    }

                    positions[vertexIndex] += (transform * vertex.Position) * influenceWeight;
                    normals[vertexIndex] += (transform.Basis * vertex.Normal) * influenceWeight;
                    if (animateBlink)
                    {
                        var blinkTransform = closedBones?.GetValueOrDefault(bone, transform) ?? transform;
                        closedPositions[vertexIndex] += (blinkTransform * closedVertex.Position) * influenceWeight;
                        closedNormals[vertexIndex] += (blinkTransform.Basis * closedVertex.Normal) * influenceWeight;
                    }
                }
                total += influenceWeight;
            }
            if (slots is not null)
            {
                positions[vertexIndex] = vertex.Position;
                normals[vertexIndex] = vertex.Normal.Normalized();
                if (animateBlink)
                {
                    closedPositions[vertexIndex] = closedVertex.Position;
                    closedNormals[vertexIndex] = closedVertex.Normal.Normalized();
                }
                if (total == 0)
                {
                    skinIndices[vertexIndex * MaximumBoneInfluences] = fallback;
                    skinWeights[vertexIndex * MaximumBoneInfluences] = 1;
                }
                else
                {
                    for (int influenceIndex = 0; influenceIndex < MaximumBoneInfluences; influenceIndex++)
                    {
                        skinWeights[vertexIndex * MaximumBoneInfluences + influenceIndex] /= total;
                    }
                }
            }
            else
            {
                positions[vertexIndex] = total > 0 ? positions[vertexIndex] / total : frame * vertex.Position;
                normals[vertexIndex] = (total > 0 ? normals[vertexIndex] : frame.Basis * vertex.Normal).Normalized();
                if (animateBlink)
                {
                    closedPositions[vertexIndex] = total > 0 ? closedPositions[vertexIndex] / total : closedFrame * closedVertex.Position;
                    closedNormals[vertexIndex] = (total > 0 ? closedNormals[vertexIndex] : closedFrame.Basis * closedVertex.Normal).Normalized();
                }
            }
            uvs[vertexIndex] = vertex.Uv;
        }
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = positions;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = surface.Indices;
        if (slots is not null)
        {
            arrays[(int)Mesh.ArrayType.Bones] = skinIndices;
            arrays[(int)Mesh.ArrayType.Weights] = skinWeights;
        }
        var shapes = new Godot.Collections.Array<Godot.Collections.Array>();
        if (animateBlink)
        {
            using var shape = new Godot.Collections.Array();
            shape.Resize((int)Mesh.ArrayType.Max);
            shape[(int)Mesh.ArrayType.Vertex] = closedPositions;
            shape[(int)Mesh.ArrayType.Normal] = closedNormals;
            shapes.Add(shape);
        }
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, shapes);
        global::Godot.ArrayMesh targetMesh = mesh;
        int surfaceIndex = mesh.GetSurfaceCount() - 1;
        targetMesh.SurfaceSetMaterial(surfaceIndex, material);
    }
}
