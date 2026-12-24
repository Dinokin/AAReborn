using System.Runtime.CompilerServices;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private static readonly ConditionalWeakTable<byte[], OriginalHairCatalog.Row?[]> StockHair = new();

    private static XxModel ReadModel(string name, CardModelOverrides? overrides)
    {
        AssetFile? file = ReadModelAsset(Maker, name, null, overrides);

        return ParseModelAsset(name, file, overrides);
    }

    private static XxModel? ReadSkirtModel(int style, int figure, CardModelOverrides? overrides, XxModel? current = null)
    {
        string name = FormattableString.Invariant($"A02_{style:D2}_00_{figure:D2}.xx");

        if (current?.Name == name)
            return current;

        if (ReadModelAsset(style == 0 ? Maker : Clothing, name, "jg2p01_", overrides) is not { } file)
            return null;

        // Native clothing loads resolve A02 by style and figure. Skirtless outfits can supply an empty model.
        XxModel model = ParseModelAsset(name, file, overrides);

        return Frames(model.Root).Any(static frame => frame.Surfaces.Length != 0) ? model : null;
    }

    internal static byte[]? ReadModelBytes(string pack, string name, string? registry, CardModelOverrides? overrides) => ReadModelAsset(pack, name, registry, overrides)?.Bytes;

    private static bool ReportedMissingRedirect(CardModelOverrides overrides, string pack, string name)
    {
        ArchiveMember resolved = overrides.ResolveArchive(pack, name);

        if (resolved.Pack.Equals(pack, StringComparison.OrdinalIgnoreCase) && resolved.Member.Equals(name, StringComparison.OrdinalIgnoreCase))
            return false;

        if (resolved.Pack.Length != 0 && resolved.Member.Length != 0)
            Assets.Instance.ReportMissingAsset(resolved.Member, resolved.Pack);

        return true;
    }

    private static AssetFile? ReadModelAsset(string pack, string name, string? registry, CardModelOverrides? overrides)
    {
        AssetFile? file = ReadModelMember(pack, name, overrides, registry is not null);

        if (file is not null || registry is null)
            return file;

        if (overrides is not null && ReportedMissingRedirect(overrides, pack, name))
            return null;

        foreach (string candidate in Assets.Instance.MemberPacks(registry, name))
        {
            if (ReadModelMember(candidate, name, overrides, true) is { } member)
                return member;
        }

        Assets.Instance.ReportMissingAsset(name, pack);

        return null;
    }

    private static AssetFile? ReadModelMember(string archive, string name, CardModelOverrides? overrides, bool optional)
    {
        if (overrides is not null)
            return overrides.ReadArchive(archive, name, optional);

        return Assets.Instance.ReadSharedMember(archive, name, optional) is { } bytes ? new AssetFile(name, bytes) : null;
    }

    private static XxModel ParseModelAsset(string name, AssetFile? file, CardModelOverrides? overrides)
    {
        XxModel model = ParseModel(name, file?.Bytes, overrides);

        return file!.IsReplacement
            ? model with
            {
                IsReplacement = true
            }
            : model;
    }

    private static XxModel ParseFaceModelAsset(string name, AssetFile? file, CardModelOverrides? overrides)
    {
        XxModel face = ParseModelAsset(name, file, overrides);

        return face;
    }

    internal static XxModel ParseModel(string name, byte[]? modelBytes, CardModelOverrides? overrides = null)
    {
        if (modelBytes is null)
        {
            var missingModelMessage = $"Missing character model '{name}'.";

            throw new InvalidDataException(missingModelMessage);
        }

        try
        {
            return Assets.Instance.ReadModel(modelBytes, overrides, name);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            var modelParseMessage = $"Could not read character model '{name}'. {error.Message}";

            throw new InvalidDataException(modelParseMessage, error);
        }
    }

    private static OriginalHairCatalog.Row?[] IndexStockHair(byte[] bytes)
    {
        var rows = new OriginalHairCatalog.Row?[byte.MaxValue + 1];

        foreach (OriginalHairCatalog.Row row in OriginalHairCatalog.Stock(bytes))
            rows[row.Id] = row;

        return rows;
    }

    internal static HairPart? ReadHair(HairKey key, CardModelOverrides? overrides, bool lowDetail = false, CampusResources? resources = null)
    {
        return ReadSlot(key.Slot);

        HairPart? ReadSlot(int slot)
        {
            if (slot <= byte.MaxValue)
            {
                if (OriginalHairCatalog.ReadStock(key.Part) is not { } stock)
                    return null;

                if (slot >= 0 && StockHair.GetValue(stock, IndexStockHair)[slot] is { } row && ReadPart(row.Archive, row.Model, row.Motion, slot == 0) is { } part)
                    return part;
            }

            if (slot == 0)
                return null;

            foreach (OriginalHairCatalog.Row row in OriginalHairCatalog.Extensions(key.Part))
            {
                if (row.Id == slot && ReadPart(row.Archive, row.Model, row.Motion) is { } part)
                    return part;
            }

            return null;
        }

        HairPart? ReadPart(string archive, string template, string motionTemplate, bool optional = false)
        {
            string archiveDetailSuffix = lowDetail ? "l" : "";
            string pack = archive.Replace("%s", archiveDetailSuffix, StringComparison.Ordinal);
            FormattableString flipSuffixFormat = $"{key.Flip:D2}";
            string flipSuffix = FormattableString.Invariant(flipSuffixFormat);
            string modelPrefix = lowDetail ? "L" : "AS";
            string name = template.Replace("%s", modelPrefix, StringComparison.Ordinal).Replace("%02d", flipSuffix, StringComparison.Ordinal);
            AssetFile? hair = ReadModelMember(pack, name, overrides, optional);

            if (hair is null)
                return null;

            XxModel hairModel = ParseModelAsset(name, hair, overrides);

            if (lowDetail)
                return new HairPart(hairModel, null)
                {
                    Kys = ReadModelBytes(pack, Path.ChangeExtension(name, ".kys"), null, overrides)
                };

            string motionName = motionTemplate.Replace("%s", "", StringComparison.Ordinal).Replace("%02d", flipSuffix, StringComparison.Ordinal);
            byte[]? motion = motionName.EndsWith(".xa", StringComparison.OrdinalIgnoreCase) ? overrides is null ? Assets.Instance.ReadSharedMember(pack, motionName) : overrides.ReadArchive(pack, motionName)?.Bytes : null;

            return new HairPart(hairModel, motion, ReadPhysics(pack, Path.ChangeExtension(name, ".bps"), resources, overrides));
        }
    }

    internal static XxFrame Attachment(XxModel model, string name)
    {
        XxFrame? attachment = Frames(model.Root).FirstOrDefault(frame => frame.Name == name || (frame.AauTransformParent && frame.Children[0].Name == name));

        if (attachment is not null)
            return attachment;

        var message = $"Missing character attachment '{name}'.";

        throw new InvalidDataException(message);
    }

    internal static IEnumerable<MeshInstance3D> Meshes(Node model)
    {
        foreach (Node modelChild in model.GetChildren())
        {
            if (modelChild is MeshInstance3D mesh)
                yield return mesh;
            else if (modelChild is CharacterTongue or EditorOutfitMeshes)
                foreach (MeshInstance3D nested in modelChild.GetChildren().OfType<MeshInstance3D>())
                    yield return nested;
        }
    }

    internal static IEnumerable<XxFrame> Frames(XxFrame frame)
    {
        yield return frame;

        if (frame.Children.Length == 0)
            yield break;

        var pending = new Stack<XxFrame>();

        while (true)
        {
            for (int index = frame.Children.Length - 1; index >= 0; index--)
                pending.Push(frame.Children[index]);

            if (!pending.TryPop(out frame!))
                yield break;

            yield return frame;
        }
    }

    internal static void AddSurface(ArrayMesh mesh, XxSurface surface, System.Collections.Generic.Dictionary<int, Transform3D>? bones, Transform3D frame, Material? material, System.Collections.Generic.Dictionary<int, int>? slots, int fallback, XxVertex[]? closed, System.Collections.Generic.Dictionary<int, Transform3D>? closedBones, Transform3D closedFrame)
    {
        if (surface.Vertices.Length == 0 || surface.Indices.Length == 0)
            return;

        SurfacePose? blink = mesh.GetBlendShapeCount() != 0 ? new SurfacePose(closedBones, closedFrame, closed) : null;
        PrepareVertices(surface, new SurfacePose(bones, frame), new SkinPalette(slots, fallback), new SurfaceOutput(default, blink, mesh, material));
    }

    private static SurfaceArrays PrepareSurface(XxSurface surface, SurfacePose pose, SkinPalette palette, SurfacePose? blink = null, SurfaceArrays scratch = default)
    {
        System.Collections.Generic.Dictionary<int, int>? slots = palette.Slots;
        bool animateBlink = blink.HasValue;
        int count = surface.Vertices.Length;
        SurfaceArrays arrays;

        if (scratch.Positions is { } positions && positions.Length >= count && scratch.SkinIndices.Length != 0 == slots is not null && scratch.ClosedPositions.Length != 0 == animateBlink)
        {
            arrays = scratch;

            // Native skinning skips unused influences and CPU poses accumulate weighted vertices.
            if (slots is not null)
            {
                arrays.SkinIndices.AsSpan(0, count * MaximumBoneInfluences).Clear();
                arrays.SkinWeights.AsSpan(0, count * MaximumBoneInfluences).Clear();
            }
            else if (pose.Bones is { Count: > 0 })
            {
                arrays.Positions.AsSpan(0, count).Clear();
                arrays.Normals.AsSpan(0, count).Clear();

                if (animateBlink)
                {
                    arrays.ClosedPositions.AsSpan(0, count).Clear();
                    arrays.ClosedNormals.AsSpan(0, count).Clear();
                }
            }
        }
        else
        {
            int influences = slots is null ? 0 : count * MaximumBoneInfluences;
            arrays = new SurfaceArrays(new Vector3[count], new Vector3[count], new Vector2[count], influences == 0 ? [] : new int[influences], influences == 0 ? [] : new float[influences], animateBlink ? new Vector3[count] : [], animateBlink ? new Vector3[count] : []);
        }

        PrepareVertices(surface, pose, palette, new SurfaceOutput(arrays, blink));

        return arrays;
    }

    private static unsafe void PrepareVertices(XxSurface surface, SurfacePose pose, SkinPalette palette, SurfaceOutput output)
    {
        XxVertex[] vertices = surface.Vertices;
        SurfaceArrays arrays = output.Arrays;
        SurfacePose closed = output.Closed.GetValueOrDefault();

        if (closed.Vertices is not null && closed.Vertices.Length < vertices.Length)
            throw new InvalidDataException("Missing blink vertices.");

        const int boneLimit = byte.MaxValue;
        int boneCount = palette.Slots is null ? Math.Min(boneLimit, pose.Bones?.Count ?? 0) : 0;
        Span<int> slots = palette.Slots is not null || boneCount != 0 ? stackalloc int[boneLimit] : [];
        Span<Transform3D> bones = stackalloc Transform3D[boneCount];
        Span<Transform3D> blink = closed.Bones is null ? [] : stackalloc Transform3D[boneCount];
        slots.Fill(-1);

        if (palette.Slots is not null)
        {
            foreach ((int bone, int index) in palette.Slots)
            {
                if ((uint)bone < boneLimit)
                    slots[bone] = index;
            }
        }
        else if (boneCount > 0)
        {
            var index = 0;

            foreach ((int bone, Transform3D transform) in pose.Bones!)
            {
                if ((uint)bone >= boneLimit)
                    continue;

                slots[bone] = index;
                bones[index] = transform;

                if (closed.Bones is not null)
                    blink[index] = closed.Bones.GetValueOrDefault(bone, transform);

                index++;
            }
        }

        fixed (XxVertex* source = vertices, alternate = closed.Vertices)
        {
            fixed (Vector3* positions = arrays.Positions, normals = arrays.Normals, closedPositions = arrays.ClosedPositions, closedNormals = arrays.ClosedNormals)
            {
                fixed (Vector2* uvs = arrays.Uvs)
                {
                    fixed (int* joints = arrays.SkinIndices, indices = slots)
                    {
                        fixed (float* weights = arrays.SkinWeights)
                        {
                            fixed (Transform3D* transforms = bones, blinkTransforms = blink)
                            {
                                var request = new NativeFace.SurfaceInput
                                {
                                    Open = new NativeFace.Geometry
                                    {
                                        Vertices = source,
                                        Positions = positions,
                                        Normals = normals,
                                        Frame = pose.Frame
                                    },
                                    Closed = new NativeFace.Geometry
                                    {
                                        Vertices = alternate != null ? alternate : output.Closed.HasValue ? source : null,
                                        Positions = closedPositions,
                                        Normals = closedNormals,
                                        Frame = closed.Frame
                                    },
                                    Uvs = uvs,
                                    Joints = joints,
                                    Weights = weights,
                                    Slots = indices,
                                    Bones = transforms,
                                    Blink = blinkTransforms,
                                    Count = vertices.Length,
                                    Fallback = palette.Fallback
                                };

                                if (output.Mesh is { } mesh)
                                    fixed (int* triangles = surface.Indices)
                                    {
                                        NativeFace.Runtime->AddSurface(request, new NativeFace.MeshTarget(mesh.GetInstanceId(), (nint)triangles, surface.Indices.Length, palette.Slots is null ? 0 : 1));
                                    }
                                else
                                    NativeFace.Runtime->PrepareSurface(request);
                            }
                        }
                    }
                }
            }
        }

        if (output.Mesh is { } target)
            BindSurfaceMaterial(target, output.Material);
    }

    private static void BindSurfaceMaterial(ArrayMesh mesh, Material? material)
    {
        if (material is not null)
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);

        GC.KeepAlive(mesh);
    }

    private static Array? InstallSurface(ArrayMesh mesh, XxSurface source, Material? material, SurfaceArrays surface, bool retainChannels = false)
    {
        using var arrays = new Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        int count = source.Vertices.Length;
        SetChannel(arrays, Mesh.ArrayType.Vertex, surface.Positions.AsSpan(0, count));
        SetChannel(arrays, Mesh.ArrayType.Normal, surface.Normals.AsSpan(0, count));
        SetChannel(arrays, Mesh.ArrayType.TexUV, surface.Uvs.AsSpan(0, count));
        SetChannel(arrays, Mesh.ArrayType.Index, source.Indices);

        if (surface.SkinIndices.Length != 0)
        {
            SetChannel(arrays, Mesh.ArrayType.Bones, surface.SkinIndices.AsSpan(0, count * MaximumBoneInfluences));
            SetChannel(arrays, Mesh.ArrayType.Weights, surface.SkinWeights.AsSpan(0, count * MaximumBoneInfluences));
        }

        if (surface.ClosedPositions.Length == 0)
        {
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        }
        else
        {
            var shapes = new Array<Array>();
            using var shape = new Array();
            shape.Resize((int)Mesh.ArrayType.Max);
            SetChannel(shape, Mesh.ArrayType.Vertex, surface.ClosedPositions.AsSpan(0, count));
            SetChannel(shape, Mesh.ArrayType.Normal, surface.ClosedNormals.AsSpan(0, count));
            shapes.Add(shape);
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, shapes);
            shapes.Clear();
        }

        BindSurfaceMaterial(mesh, material);

        return retainChannels ? arrays.Duplicate() : null;

        // Godot retains the packed array on assignment. Release the temporary reference before the next surface.
        static void SetChannel(Array target, Mesh.ArrayType channel, Variant buffer)
        {
            using (buffer)
            {
                target[(int)channel] = buffer;
            }
        }
    }

    private static SurfaceArrays PrepareSkinnedBlink(SurfaceArrays surface, XxVertex[]? vertices)
    {
        if (vertices is null)
            return surface with
            {
                ClosedPositions = surface.Positions,
                ClosedNormals = surface.Normals
            };

        var positions = new Vector3[surface.Positions.Length];
        var normals = new Vector3[positions.Length];

        NativeFace.CopyGeometry(vertices, positions, normals);

        return surface with
        {
            ClosedPositions = positions,
            ClosedNormals = normals
        };
    }

    private readonly record struct SurfaceOutput(SurfaceArrays Arrays, SurfacePose? Closed, ArrayMesh? Mesh = null, Material? Material = null);

    // AA2Play 0x52DBC0: adjust only this global frame, leaving descendant globals intact.

    internal readonly record struct SurfaceArrays(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, int[] SkinIndices, float[] SkinWeights, Vector3[] ClosedPositions, Vector3[] ClosedNormals);
    internal readonly record struct SurfacePose(System.Collections.Generic.Dictionary<int, Transform3D>? Bones, Transform3D Frame, XxVertex[]? Vertices = null);
    internal readonly record struct SkinPalette(System.Collections.Generic.Dictionary<int, int>? Slots, int Fallback);
}