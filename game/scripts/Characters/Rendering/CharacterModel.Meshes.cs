using AAReborn.Content.Original;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private static XxModel ReadModel(string name, CardModelOverrides? overrides)
    {
        var file = ReadModelAsset(Maker, name, null, overrides);

        return ParseModelAsset(name, file, overrides);
    }

    private static XxModel? ReadSkirtModel(int style, int figure, CardModelOverrides? overrides)
    {
        var name = FormattableString.Invariant($"A02_{style:D2}_00_{figure:D2}.xx");
        if (ReadModelAsset(style == 0 ? Maker : Clothing, name, "jg2p01_", overrides) is not { } file)
            return null;

        // Native clothing loads resolve A02 by style and figure. Skirtless outfits can supply an empty model.
        var model = ParseModelAsset(name, file, overrides);

        return Frames(model.Root).Any(static frame => frame.Surfaces.Length != 0) ? model : null;
    }

    internal static byte[]? ReadModelBytes(string pack, string name, string? registry, CardModelOverrides? overrides)
    {
        return ReadModelAsset(pack, name, registry, overrides)?.Bytes;
    }

    private static AssetFile? ReadModelAsset(string pack, string name, string? registry, CardModelOverrides? overrides)
    {
        var file = ReadModelMember(pack, name, overrides, optional: registry is not null);
        if (file is not null || registry is null)
            return file;

        if (overrides is not null)
        {
            var resolved = overrides.ResolveArchive(pack, name);
            if (!resolved.Pack.Equals(pack, StringComparison.OrdinalIgnoreCase) || !resolved.Member.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                if (resolved.Pack.Length != 0 && resolved.Member.Length != 0)
                    Assets.Instance.ReportMissingAsset(resolved.Member, resolved.Pack);

                return null;
            }
        }

        foreach (string candidate in Assets.Instance.MemberPacks(registry, name))
        {
            if (ReadModelMember(candidate, name, overrides, optional: true) is { } member)
                return member;
        }

        Assets.Instance.ReportMissingAsset(name, pack);

        return null;
    }

    private static AssetFile? ReadModelMember(string archive, string name, CardModelOverrides? overrides, bool optional)
    {
        if (overrides is not null)
            return overrides.ReadArchive(archive, name, optional);

        return Assets.Instance.ReadMember(archive, name, optional) is { } bytes ? new AssetFile(name, bytes) : null;
    }

    private static XxModel ParseModelAsset(string name, AssetFile? file, CardModelOverrides? overrides)
    {
        var model = ParseModel(name, file?.Bytes, overrides);

        return file!.IsReplacement ? model with
        {
            IsReplacement = true
        } : model;
    }

    private static XxModel ParseFaceModelAsset(string name, AssetFile? file, CardModelOverrides? overrides)
    {
        var face = ParseModelAsset(name, file, overrides);
        ApplyFaceHairMask(face.Root, overrides?.Appearance?.VisibleThroughHair ?? FaceThroughHair.None);
        return face;
    }

    internal static void ApplyFaceHairMask(XxFrame root, FaceThroughHair features)
    {
        if (features == FaceThroughHair.None)
            return;

        bool useBrowOutline = (features & FaceThroughHair.Eyebrows) != 0 && Frames(root).Any(HasBrowOutline);
        foreach (var frame in Frames(root))
        {
            if ((features & FaceHairFeature(frame, useBrowOutline)) == 0)
                continue;

            for (int index = 0; index < frame.Surfaces.Length; index++)
            {
                var surface = frame.Surfaces[index];
                if (surface.Stencil == default)
                    frame.Surfaces[index] = surface with { Stencil = XxMeshStencil.FaceHairWriter };
            }
        }
    }

    private static FaceThroughHair FaceHairFeature(XxFrame frame, bool useBrowOutline)
    {
        if (frame.Surfaces.Length == 0 || frame.Name.Length <= FramePartNameOffset || frame.Name.AsSpan(0, FramePartNameOffset) is not ("A00_O_" or "S00_O_" or "LPA_O_" or "LPS_O_"))
            return FaceThroughHair.None;

        var part = frame.Name.AsSpan(FramePartNameOffset);
        return part switch
        {
            "mayuline" => FaceThroughHair.Eyebrows,
            "mayu" when !useBrowOutline => FaceThroughHair.Eyebrows,
            "sirome" or "siromeL" or "siromeR" or "meL" or "meR" or "me_hi00L" or "me_hi00R" or "matugeL" or "matugeR" or "hutaeL" or "hutaeR" => FaceThroughHair.Eyes,
            _ => NumberedFaceLayer(part) is null ? FaceThroughHair.None : FaceThroughHair.Eyes
        };
    }

    private static bool HasBrowOutline(XxFrame frame)
    {
        if (frame.Name is not ("A00_O_mayuline" or "S00_O_mayuline" or "LPA_O_mayuline" or "LPS_O_mayuline") || frame.Hidden)
            return false;

        foreach (var surface in frame.Surfaces)
            if (!surface.Disabled && surface.MaterialIndex >= 0 && surface.Indices.Length > 0)
                return true;

        return false;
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

    internal static HairPart? ReadHair(HairKey key, CardModelOverrides? overrides, bool lowDetail = false, bool editableDye = false)
    {
        return ReadSlot(key.Slot) ?? (key.Slot > byte.MaxValue ? ReadSlot(key.Fallback) : null);

        HairPart? ReadSlot(int slot)
        {
            if (slot <= byte.MaxValue)
            {
                if (OriginalHairCatalog.ReadStock(key.Part) is not { } stock)
                    return null;

                foreach (var row in OriginalHairCatalog.Stock(stock))
                    if (row.Id == slot && ReadPart(row.Archive, row.Model, row.Motion, optional: slot == 0) is { } part)
                        return part;
            }

            if (slot == 0)
                return null;

            foreach (var row in OriginalHairCatalog.Extensions(key.Part))
                if (row.Id == slot && ReadPart(row.Archive, row.Model, row.Motion) is { } part)
                    return part;

            return null;
        }

        HairPart? ReadPart(string archive, string template, string motionTemplate, bool optional = false)
        {
            string archiveDetailSuffix = lowDetail ? "l" : "";
            string pack = archive.Replace("%s", archiveDetailSuffix, StringComparison.Ordinal);
            FormattableString flipSuffixFormat = $"{key.Flip:D2}";
            string flipSuffix = FormattableString.Invariant(flipSuffixFormat);
            string modelPrefix = lowDetail ? "L" : "AS";
            string name = template.Replace("%s", modelPrefix, StringComparison.Ordinal)
                .Replace("%02d", flipSuffix, StringComparison.Ordinal);
            var hair = ReadModelMember(pack, name, overrides, optional);
            if (hair is null)
            {
                return null;
            }

            var hairModel = ParseModelAsset(name, hair, overrides);
            if (editableDye || overrides?.Appearance?.HairDyes.ContainsKey(key.Part) == true)
                PrepareHairDye(hairModel, key.Part, lowDetail);
            if (lowDetail)
            {
                return new HairPart(hairModel, null, null)
                {
                    Kys = ReadModelBytes(pack, Path.ChangeExtension(name, ".kys"), null, overrides),
                };
            }

            string motionName = motionTemplate.Replace("%s", "", StringComparison.Ordinal).Replace("%02d", flipSuffix, StringComparison.Ordinal);
            byte[]? motion = motionName.EndsWith(".xa", StringComparison.OrdinalIgnoreCase)
                ? (overrides is null ? Assets.Instance.ReadMember(pack, motionName) : overrides.ReadArchive(pack, motionName)?.Bytes)
                : null;

            string hairPhysicsName = Path.ChangeExtension(name, ".bps");
            BpsModel? hairPhysics = ReadPhysics(
                pack,
                hairPhysicsName,
                null,
                overrides);

            return new HairPart(hairModel, motion, hairPhysics);
        }
    }

    internal static XxFrame Attachment(XxModel model, string name)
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
            else if (modelChild is CharacterTongue or EditorOutfitMeshes)
            {
                foreach (var nested in modelChild.GetChildren().OfType<MeshInstance3D>())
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

    internal readonly record struct SurfaceArrays(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, int[] SkinIndices, float[] SkinWeights, Vector3[] ClosedPositions, Vector3[] ClosedNormals);
    private readonly record struct SurfacePose(Dictionary<int, Transform3D>? Bones, Transform3D Frame, XxVertex[]? Vertices = null);
    private readonly record struct SkinPalette(Dictionary<int, int>? Slots, int Fallback);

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

        SurfacePose? blink = mesh.GetBlendShapeCount() != 0 ? new(closedBones, closedFrame, closed) : null;
        var arrays = PrepareSurface(surface, new(bones, frame), new(slots, fallback), blink);
        InstallSurface(mesh, surface, material, arrays);
    }

    private static SurfaceArrays PrepareSurface(XxSurface surface, SurfacePose pose, SkinPalette palette, SurfacePose? blink = null)
    {
        var slots = palette.Slots;
        bool animateBlink = blink.HasValue;
        var closed = blink.GetValueOrDefault();
        var positions = new Vector3[surface.Vertices.Length];
        var normals = new Vector3[positions.Length];
        var uvs = new Vector2[positions.Length];
        var skinIndices = slots is null ? [] : new int[positions.Length * MaximumBoneInfluences];
        var skinWeights = slots is null ? [] : new float[positions.Length * MaximumBoneInfluences];
        var closedPositions = animateBlink ? new Vector3[positions.Length] : [];
        var closedNormals = animateBlink ? new Vector3[positions.Length] : [];
        int influenceCount = slots is null && pose.Bones?.Count is not > 0 ? 0 : MaximumBoneInfluences;
        for (int vertexIndex = 0; vertexIndex < positions.Length; vertexIndex++)
        {
            var vertex = surface.Vertices[vertexIndex];
            var closedVertex = closed.Vertices?[vertexIndex] ?? vertex;
            float total = 0;
            for (int influenceIndex = 0; influenceIndex < influenceCount; influenceIndex++)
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
                    if (!pose.Bones!.TryGetValue(bone, out var transform))
                    {
                        continue;
                    }

                    positions[vertexIndex] += (transform * vertex.Position) * influenceWeight;
                    normals[vertexIndex] += (transform.Basis * vertex.Normal) * influenceWeight;
                    if (animateBlink)
                    {
                        var blinkTransform = closed.Bones?.GetValueOrDefault(bone, transform) ?? transform;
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
                    skinIndices[vertexIndex * MaximumBoneInfluences] = palette.Fallback;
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
                positions[vertexIndex] = total > 0 ? positions[vertexIndex] / total : pose.Frame * vertex.Position;
                normals[vertexIndex] = (total > 0 ? normals[vertexIndex] : pose.Frame.Basis * vertex.Normal).Normalized();
                if (animateBlink)
                {
                    closedPositions[vertexIndex] = total > 0 ? closedPositions[vertexIndex] / total : closed.Frame * closedVertex.Position;
                    closedNormals[vertexIndex] = (total > 0 ? closedNormals[vertexIndex] : closed.Frame.Basis * closedVertex.Normal).Normalized();
                }
            }
            uvs[vertexIndex] = vertex.Uv;
        }
        return new(positions, normals, uvs, skinIndices, skinWeights, closedPositions, closedNormals);
    }

    private static void InstallSurface(ArrayMesh mesh, XxSurface source, Material material, SurfaceArrays surface)
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = surface.Positions;
        arrays[(int)Mesh.ArrayType.Normal] = surface.Normals;
        arrays[(int)Mesh.ArrayType.TexUV] = surface.Uvs;
        arrays[(int)Mesh.ArrayType.Index] = source.Indices;
        if (source.DyeCoordinates is { } dyeCoordinates)
            arrays[(int)Mesh.ArrayType.TexUV2] = dyeCoordinates;
        if (surface.SkinIndices.Length != 0)
        {
            arrays[(int)Mesh.ArrayType.Bones] = surface.SkinIndices;
            arrays[(int)Mesh.ArrayType.Weights] = surface.SkinWeights;
        }
        var shapes = new Godot.Collections.Array<Godot.Collections.Array>();
        if (surface.ClosedPositions.Length != 0)
        {
            using var shape = new Godot.Collections.Array();
            shape.Resize((int)Mesh.ArrayType.Max);
            shape[(int)Mesh.ArrayType.Vertex] = surface.ClosedPositions;
            shape[(int)Mesh.ArrayType.Normal] = surface.ClosedNormals;
            shapes.Add(shape);
        }
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, shapes);
        int surfaceIndex = mesh.GetSurfaceCount() - 1;
        mesh.SurfaceSetMaterial(surfaceIndex, material);
    }

    private static SurfaceArrays PrepareSkinnedBlink(SurfaceArrays surface, XxVertex[]? vertices)
    {
        if (vertices is null)
            return surface with { ClosedPositions = surface.Positions, ClosedNormals = surface.Normals };

        var positions = new Vector3[surface.Positions.Length];
        var normals = new Vector3[positions.Length];
        for (int index = 0; index < positions.Length; index++)
        {
            positions[index] = vertices[index].Position;
            normals[index] = vertices[index].Normal.Normalized();
        }

        return surface with { ClosedPositions = positions, ClosedNormals = normals };
    }
}
