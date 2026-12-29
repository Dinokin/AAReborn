using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Settings;
using Godot;
using Godot.Collections;
using Array = Godot.Collections.Array;
using CharacterDisplaySettings = AAReborn.Rendering.Characters.Shared.Materials.CharacterDisplaySettings;
using OrderedCharacterMesh = AAReborn.Rendering.Characters.Shared.Materials.OrderedCharacterMesh;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const int MaximumBoneInfluences = 4;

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

    private static string SourceFrame(MeshInstance3D mesh) => mesh is OrderedCharacterMesh ordered ? ordered.SourceFrame : "";

    private static System.Collections.Generic.Dictionary<string, Transform3D> AddMeshes(
        Node3D model, XxModel sourceModel, XxFrame rootFrame, Transform3D origin, Appearance appearance, Func<string, bool> visible, IReadOnlyDictionary<string, Transform3D>? shared = null, IReadOnlyDictionary<string, Transform3D>? pose = null, CharacterRig? skinRig = null, IReadOnlyDictionary<string, XxVertex[]>? blink = null, IReadOnlyDictionary<string, Transform3D>? closedPose = null, List<MeshInstance3D>? created = null, CharacterFaceAnimation? faceAnimation = null,
        IReadOnlyDictionary<string, MeshInstance3D>? materialSources = null, IReadOnlySet<string>? hiddenMaterials = null, bool skinRigidFrames = false, System.Collections.Generic.Dictionary<XxFrame, PreparedFrame>? preparedMeshes = null, System.Collections.Generic.Dictionary<string, Transform3D>? positionedFrames = null, List<CreatorReplacement>? replacements = null)
    {
        const int batchSize = 32;
        Span<NativeModel.SkinBind> bindings = stackalloc NativeModel.SkinBind[batchSize];
        appearance.CreatorTextureNames?.UnionWith(sourceModel.Textures.Keys);
        System.Collections.Generic.Dictionary<string, Transform3D> frames = positionedFrames ?? FrameTransforms(rootFrame, origin, shared, pose);
        System.Collections.Generic.Dictionary<string, Transform3D>? closedFrames = closedPose is null ? null : FrameTransforms(rootFrame, origin, shared, closedPose);
        using NodePath? skeletonPath = skinRig is null ? null : new NodePath(model is EditorOutfitMeshes ? $"../../{skinRig.Skeleton.Name}" : $"../{skinRig.Skeleton.Name}");

        if (positionedFrames is null)
            skinRig?.AddFrames(rootFrame, frames, origin);

        var materials = new System.Collections.Generic.Dictionary<SurfaceMaterialKey, Material>();
        bool? initialOutlines = null;
        var shadowMaterials = new OrderedCharacterMesh.ShadowMaterials();
        HashSet<XxFrame>? genitalAccessoryFrames = null;
        SurfaceArrays scratch = default;

        foreach (XxFrame frame in Frames(rootFrame))
        {
            // 50D2F0 toggles the accessory subtree from row 2 and looks up S00_O_dan01 separately.
            if (frame.Name is "S00_null_dan" or "A00_null_dan")
                (genitalAccessoryFrames ??= new HashSet<XxFrame>(ReferenceEqualityComparer.Instance)).UnionWith(Frames(frame));

            if (frame.Surfaces.Length == 0 || !visible(frame.Name))
                continue;

            bool encounterStrapOn = appearance.IncludeStrapOn && frame.Name == StrapOnFrame;

            XxVertex[]? closed = blink?.GetValueOrDefault(frame.Name);
            Transform3D openFrame = frames[frame.Name];
            Transform3D closedFrame = closedFrames?.GetValueOrDefault(frame.Name, openFrame) ?? openFrame;
            System.Collections.Generic.Dictionary<int, Transform3D>? bones = null;
            System.Collections.Generic.Dictionary<int, Transform3D>? closedBones = null;
            var slots = new System.Collections.Generic.Dictionary<int, int>(skinRig is null ? 0 : frame.Bones.Length);
            Skin? skin = skinRig is not null && (frame.Bones.Length != 0 || faceAnimation is not null || skinRigidFrames) ? new Skin() : null;

            bool needsPoses = faceAnimation is not null || closedFrames is not null;
            var bindIndex = 0;
            int frameBoneIndex = -1;
            System.Collections.Generic.Dictionary<string, AauSliderTransform>? sliders = frame.Bones.Length == 0 ? null : AauSliderTransform.ForBones(frame.Bones);

            for (var start = 0; start < frame.Bones.Length; start += batchSize)
            {
                int count = Math.Min(batchSize, frame.Bones.Length - start);

                for (var i = 0; i < count; i++)
                {
                    XxBone bone = frame.Bones[start + i];
                    AauSliderTransform? slider = sliders?.GetValueOrDefault(bone.Name);
                    ref NativeModel.SkinBind binding = ref bindings[i];
                    binding.Bind = bone.Bind;
                    binding.Modified = slider is null ? 0 : 1;

                    if (slider is not null)
                        binding.Modifier = slider.Transform;

                    binding.Joint = skin is null ? -1 : skinRig!.Find(bone.Name);
                    binding.HasOpen = 0;
                    binding.HasClosed = 0;

                    // Skinned surfaces use bind slots. Keep CPU poses only while an unskinned fallback is possible.
                    bool resolvePose = needsPoses || (bindIndex == 0 && binding.Joint < 0);

                    if (resolvePose && (frames.TryGetValue(bone.Name, out Transform3D transform) || (shared is not null && shared.TryGetValue(bone.Name, out transform))))
                    {
                        binding.Open = transform;
                        binding.HasOpen = 1;

                        if (closedFrames is not null && closedFrames.TryGetValue(bone.Name, out Transform3D closedTransform) && closedTransform != transform)
                        {
                            binding.Closed = closedTransform;
                            binding.HasClosed = 1;
                        }
                    }

                    if (binding.Joint >= 0)
                    {
                        slots[bone.VertexBoneIndex] = bindIndex;
                        slider?.AddBind(skin!, bindIndex, bone.Bind);
                        bindIndex++;
                    }
                }

                bool appendFrame = start + count == frame.Bones.Length && skin is not null && (bindIndex != 0 || faceAnimation is not null || skinRigidFrames);

                if (appendFrame)
                    frameBoneIndex = skinRig!.Find(frame.Name);

                NativeModel.BindSkin(skin, bindings[..count], appendFrame ? frameBoneIndex : null);

                if (!needsPoses && bindIndex != 0)
                    continue;

                for (var i = 0; i < count; i++)
                {
                    ref readonly NativeModel.SkinBind binding = ref bindings[i];

                    if (binding.HasOpen == 0)
                        continue;

                    int index = frame.Bones[start + i].VertexBoneIndex;
                    (bones ??= new System.Collections.Generic.Dictionary<int, Transform3D>(frame.Bones.Length))[index] = binding.Open;

                    if (binding.HasClosed != 0)
                        (closedBones ??= [])[index] = binding.Closed;
                }
            }

            if (bindIndex == 0 && faceAnimation is null && !skinRigidFrames)
                skin = null;

            if (skin is not null && frame.Bones.Length == 0)
            {
                frameBoneIndex = skinRig!.Find(frame.Name);
                NativeModel.BindRest(skin, [new NativeModel.RestBind(Transform3D.Identity, frameBoneIndex)]);
            }

            Array? faceChannels = null;
            System.Collections.Generic.Dictionary<XxVertex[], SurfaceArrays>? preparedSurfaces = null;
            bool animateBlink = closed is not null || closedBones is not null || closedFrame != openFrame;

            RenderedMeshes? rendered = skin is not null && !animateBlink && materialSources is null ? appearance.EncounterTextures?.Building : null;

            if (rendered is not null && hiddenMaterials is not null)
                foreach (XxSurface candidate in frame.Surfaces)
                {
                    if (!candidate.Disabled && candidate.MaterialIndex >= 0 && hiddenMaterials.Contains(sourceModel.Materials[candidate.MaterialIndex].Name))
                    {
                        rendered = null;

                        break;
                    }
                }

            RenderedFrame? match = faceAnimation is not null && rendered?.ShareGeometry == true ? null : rendered?.Find(frame, slots, bindIndex + 1, skeletonPath!);
            OrderedCharacterMesh? reused = match?.Instance;
            // Only immutable single-surface geometry is directly reusable. Every instance owns its skin and materials.
            CampusResources? campus = rendered is not null && faceAnimation is null && frame.Surfaces.Length == 1 ? appearance.Campus : null;
            ArrayMesh? sharedMesh = campus?.Find(frame.Surfaces[0], slots, bindIndex);
            ArrayMesh mesh = sharedMesh ?? match?.CampusGeometry ?? (reused is null ? new ArrayMesh() : (ArrayMesh)reused.Mesh);
            var materialIndex = 0;
            Material? campusMaterial = null;

            if (animateBlink)
            {
                mesh.BlendShapeMode = Mesh.BlendShapeMode.Normalized;
                mesh.AddBlendShape("Blink");
            }

            if (skin is not null && sharedMesh is null && match is null && preparedMeshes?.TryGetValue(frame, out PreparedFrame? preparedFrame) == true && bindIndex == preparedFrame.Slots.Count && SameSkinSlots(slots, preparedFrame.Slots))
                preparedSurfaces = preparedFrame.Surfaces;

            CharacterDrawPass drawPass = frame.SortedDraw switch
            {
                { DisableDepthTest: true } => CharacterDrawPass.SortWithoutDepthTest,
                not null => CharacterDrawPass.SortByCamera,
                null => CharacterDrawPass.OrderedEarly
            };

            OrderedCharacterMesh CreateInstance() => new()
            {
                Name = frame.Name,
                Mesh = mesh,
                SharedShadows = shadowMaterials,
                SortingUseAabbCenter = false,
                SortedDraw = frame.SortedDraw,
                CreatorRuleModel = appearance.KeepHiddenMeshes ? sourceModel.Name : null,
                DrawPass = drawPass,
                Stencil = frame.Surfaces[0].Stencil,
                CastsNativeShadow = frame.CastsShadow
            };

            // A conversation can borrow campus geometry, but owns its nodes, skin and lighting materials.
            OrderedCharacterMesh? borrowed = null;

            if (sharedMesh is not null || (reused is not null && rendered!.ShareGeometry))
            {
                borrowed = CreateInstance();
                reused = null;
            }

            foreach (XxSurface originalSurfaceData in DrawOrder(frame.Surfaces))
            {
                XxSurface surface = originalSurfaceData;

                if (surface.MaterialIndex < 0 || surface.Disabled || surface.Vertices.Length == 0 || surface.Indices.Length == 0)
                    continue;

                XxMaterial native = sourceModel.Materials[surface.MaterialIndex];

                if (hiddenMaterials?.Contains(native.Name) == true)
                    continue;

                if (!sourceModel.IsReplacement && !frame.IsObjectReplacement && frame.Name == StockFemaleMosaicFrame && IsStockFemaleMosaicMaterial(native))
                    // DEVIATION: original culls the reverse side of the stock female mosaic; now both sides draw. Reason: keep the mosaic visible when its reverse side is exposed.
                    surface = surface with
                    {
                        TwoSided = true
                    };

                XxOutline? outline = native.Color.A == 1 ? surface.Outline : null;

                if (!frame.ShadowReceiver)
                    surface = surface with
                    {
                        ShadowReceiver = false
                    };

                var materialKey = new SurfaceMaterialKey(surface.MaterialIndex, surface.AlphaCutoff, surface.HasShadowOverride, new SurfacePassKey(surface.Flags, surface.TwoSided, surface.Stencil, drawPass))
                {
                    Shading = new SurfaceShadingKey(frame.Toon, surface.Gloss, surface.SphericalGloss, outline),
                    Shadow = new SurfaceShadowMaterialKey(surface.ShadowColor, surface.ShadowFacing, surface.ShadowBlur, surface.ShadowReceiver)
                };

                // Poser edits highlight intensity independently even when both eyes share one source material.
                bool independentHighlight = faceAnimation?.PoserEditing == true && frame.Name.Contains("_O_mehiL", StringComparison.Ordinal);

                Material? isolatedHighlight = null;
                var found = false;
                ref Material? material = ref independentHighlight ? ref isolatedHighlight : ref CollectionsMarshal.GetValueRefOrAddDefault(materials, materialKey, out found);

                if (!found)
                {
                    if (reused is not null && native.Name.EndsWith("_M_kami", StringComparison.Ordinal) && surface.SphericalGloss is null)
                    {
                        material = mesh.SurfaceGetMaterial(materialIndex);
                    }
                    else if (materialSources is not null && materialSources.TryGetValue(frame.Name, out MeshInstance3D? existing) && mesh.GetSurfaceCount() < existing.Mesh.GetSurfaceCount())
                    {
                        int surfaceIndex = mesh.GetSurfaceCount();
                        material = existing.Mesh.SurfaceGetMaterial(surfaceIndex);
                    }
                    else
                    {
                        if (outline.HasValue)
                            initialOutlines ??= ShowOutlines;

                        Transform3D glossFrame = surface.SphericalGloss is { } gloss ? frames.GetValueOrDefault(gloss.ReferenceFrame, origin) : Transform3D.Identity;
                        material = appearance.Material(native, new MaterialSource(sourceModel.Textures, surface), new MaterialOptions(frame.Toon, outline, glossFrame, drawPass), initialOutlines);
                    }

                    if (skinRig is not null && surface.SphericalGloss is { } spherical)
                        appearance.BindHairGlossProjection(material, skinRig, spherical);
                }

                if (borrowed is not null)
                {
                    borrowed.SetSurfaceOverrideMaterial(materialIndex++, material);

                    continue;
                }

                if (reused is not null)
                {
                    if (reused.GetSurfaceOverrideMaterial(materialIndex) is not null)
                        reused.SetSurfaceOverrideMaterial(materialIndex, null);

                    mesh.SurfaceSetMaterial(materialIndex, material);
                    materialIndex++;

                    continue;
                }

                XxSurface sourceSurface = surface;

                if (campus is not null)
                    campusMaterial = material;

                System.Collections.Generic.Dictionary<int, int>? skinBindSlots = skin is null ? null : slots;
                int fallbackBindSlot = skin is null ? 0 : bindIndex;
                bool retainChannels = skin is not null && faceAnimation?.NeedsChannels(frame) == true;
                Material? surfaceMaterial = campus is null ? material : null;
                NativeRendering.Skinning skinning = NativeRendering.Skinning.Skeleton;

                if (rendered is not null && !retainChannels && OrderedCharacterMesh.Outline(material) is not null)
                    skinning = frame.Name.StartsWith("A00_O_kami", StringComparison.Ordinal) ? NativeRendering.Skinning.SharedHair : NativeRendering.Skinning.Shared;

                if (preparedSurfaces?.TryGetValue(sourceSurface.Vertices, out SurfaceArrays arrays) == true)
                {
                    if (animateBlink && arrays.ClosedPositions.Length == 0)
                        arrays = PrepareSkinnedBlink(arrays, closed);
                }
                else
                {
                    SurfacePose? blinkPose = animateBlink ? new SurfacePose(closedBones, closedFrame, closed) : null;
                    var poseForSurface = new SurfacePose(bones, openFrame);
                    var palette = new SkinPalette(skinBindSlots, fallbackBindSlot);

                    if (!retainChannels)
                    {
                        PrepareVertices(sourceSurface, poseForSurface, palette, new SurfaceOutput(default, blinkPose, mesh, surfaceMaterial)
                        {
                            Skinning = skinning
                        });

                        continue;
                    }

                    scratch = PrepareSurface(sourceSurface, poseForSurface, palette, blinkPose, scratch);
                    arrays = scratch;
                }

                if (skinning != NativeRendering.Skinning.Skeleton && arrays.ClosedPositions.Length == 0 && arrays.SkinIndices.Length != 0)
                {
                    InstallPreparedSkin(mesh, sourceSurface, arrays, skinning);
                    BindSurfaceMaterial(mesh, surfaceMaterial);
                }
                else
                {
                    faceChannels = InstallSurface(mesh, sourceSurface, surfaceMaterial, arrays, retainChannels);
                }
            }

            if (mesh.GetSurfaceCount() > 0)
            {
                if (replacements is not null)
                {
                    replacements.Add(new CreatorReplacement(materialSources![frame.Name], mesh, skin));

                    continue;
                }

                if (campus is not null && sharedMesh is null && match is null)
                    mesh = campus.Store(frame.Surfaces[0], slots, bindIndex, mesh);

                OrderedCharacterMesh instance = reused ?? borrowed ?? CreateInstance();

                if (campusMaterial is not null)
                    instance.SetSurfaceOverrideMaterial(0, campusMaterial);

                instance.FrameTransform = openFrame;
                instance.RigFrame = frameBoneIndex;

                if (reused is not null)
                {
                    instance.GetParent().RemoveChild(instance);
                    instance.ResetForTransfer(skin!);

                    if (instance.HasMeta(EncounterAccessoryVisibleMetadata))
                        instance.RemoveMeta(EncounterAccessoryVisibleMetadata);

                    if (instance.HasMeta(CharacterDisplaySettings.GenitalAccessoryMetadata))
                        instance.RemoveMeta(CharacterDisplaySettings.GenitalAccessoryMetadata);
                }

                bool encounterAccessory = encounterStrapOn || frame.Name == WornCondomFrame;
                bool applyAccessorySettings = encounterAccessory || frame.Name == "S00_O_dan01" || genitalAccessoryFrames?.Contains(frame) == true;

                if (applyAccessorySettings)
                {
                    instance.SetMeta(CharacterDisplaySettings.GenitalAccessoryMetadata, true);

                    if (encounterAccessory)
                        instance.SetMeta(EncounterAccessoryVisibleMetadata, false);

                    instance.Visible = GenitalAccessoryVisible(instance, GameSettings.Instance?.GetValue("system", "show_body_detail").AsBool() ?? true);
                }

                if (skin is not null && reused is null)
                {
                    instance.Skin = skin;
                    instance.Skeleton = skeletonPath!;
                }

                instance.SourceFrame = frame.Name;
                model.AddChild(instance);
                created?.Add(instance);
                faceAnimation?.Attach(instance, frame, bones ?? [], openFrame, faceChannels);

                if (rendered is not null && (borrowed is null || sharedMesh is not null) && instance.Mesh == mesh)
                    rendered.Frames.TryAdd(frame, new RenderedFrame(instance, mesh.GetInstanceId(), slots, bindIndex + 1)
                    {
                        CampusGeometry = appearance.Campus is null ? null : mesh
                    });
            }
        }

        return frames;
    }

    private static XxSurface[] DrawOrder(XxSurface[] surfaces)
    {
        for (var i = 1; i < surfaces.Length; ++i)
        {
            if (surfaces[i].DrawPriority < surfaces[i - 1].DrawPriority)
                return surfaces.OrderBy(static surface => surface.DrawPriority).ToArray();
        }

        return surfaces;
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
                                var request = new NativeRendering.SurfaceInput
                                {
                                    Open = new NativeRendering.Geometry
                                    {
                                        Vertices = source,
                                        Positions = positions,
                                        Normals = normals,
                                        Frame = pose.Frame
                                    },
                                    Closed = new NativeRendering.Geometry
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
                                        NativeRendering.Skinning skin = palette.Slots is null ? NativeRendering.Skinning.None : output.Skinning;
                                        NativeRendering.Runtime->AddSurface(request, new NativeRendering.MeshTarget(mesh.GetInstanceId(), (nint)triangles, surface.Indices.Length, skin));
                                    }
                                else
                                    NativeRendering.Runtime->PrepareSurface(request);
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

        NativeRendering.CopyGeometry(vertices, positions, normals);

        return surface with
        {
            ClosedPositions = positions,
            ClosedNormals = normals
        };
    }

    private static unsafe void InstallPreparedSkin(ArrayMesh mesh, XxSurface source, SurfaceArrays surface, NativeRendering.Skinning skinning)
    {
        fixed (Vector3* positions = surface.Positions, normals = surface.Normals)
        {
            fixed (Vector2* uvs = surface.Uvs)
            {
                fixed (int* joints = surface.SkinIndices, indices = source.Indices)
                {
                    fixed (float* weights = surface.SkinWeights)
                    {
                        var input = new NativeRendering.SurfaceInput
                        {
                            Open = new NativeRendering.Geometry
                            {
                                Positions = positions,
                                Normals = normals
                            },
                            Uvs = uvs,
                            Joints = joints,
                            Weights = weights,
                            Count = source.Vertices.Length
                        };

                        NativeRendering.Runtime->AddSurface(input, new NativeRendering.MeshTarget(mesh.GetInstanceId(), (nint)indices, source.Indices.Length, skinning));
                    }
                }
            }
        }
    }

    private readonly record struct SurfaceOutput(SurfaceArrays Arrays, SurfacePose? Closed, ArrayMesh? Mesh = null, Material? Material = null)
    {
        internal NativeRendering.Skinning Skinning { get; init; } = NativeRendering.Skinning.Skeleton;
    }

    internal readonly record struct SurfaceArrays(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, int[] SkinIndices, float[] SkinWeights, Vector3[] ClosedPositions, Vector3[] ClosedNormals);
    internal readonly record struct SurfacePose(System.Collections.Generic.Dictionary<int, Transform3D>? Bones, Transform3D Frame, XxVertex[]? Vertices = null);
    internal readonly record struct SkinPalette(System.Collections.Generic.Dictionary<int, int>? Slots, int Fallback);

    // Long ValueTuple hashes omit the leading fields, including the material index.
    private readonly record struct SurfaceMaterialKey(int MaterialIndex, byte AlphaCutoff, bool HasShadowOverride, SurfacePassKey Pass)
    {
        internal required SurfaceShadingKey Shading { get; init; }
        internal required SurfaceShadowMaterialKey Shadow { get; init; }
    }

    private readonly record struct SurfacePassKey(byte Flags, bool TwoSided, XxMeshStencil Stencil, CharacterDrawPass DrawPass);
    private readonly record struct SurfaceShadingKey(bool Toon, bool Gloss, XxHairGloss? SphericalGloss, XxOutline? Outline);
    private readonly record struct SurfaceShadowMaterialKey(Color Color, float Facing, float Blur, bool Receiver);
}