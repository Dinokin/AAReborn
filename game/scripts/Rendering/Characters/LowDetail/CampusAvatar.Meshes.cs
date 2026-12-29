using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using CharacterSurface = AAReborn.Rendering.Characters.Shared.Materials.CharacterSurface;

namespace AAReborn.Rendering.Characters.LowDetail;

public partial class CampusAvatar
{
    private const int SharedMeshLimit = 2048;
    private const int BindingBatchSize = 32;
    private static readonly Dictionary<StaticGeometry, WeakReference<ArrayMesh>> SharedMeshes = [];

    private static void AddBones(CharacterSkeleton rig, Prepared prepared)
    {
        string heightRoot = prepared.RigPrefix + "_N_zentai";
        Span<NativeCampus.Bone> frames = stackalloc NativeCampus.Bone[BindingBatchSize];
        var pending = 0;
        AddFrame(prepared.Body.Source.Model.Root, -1, true, frames);

        if (pending != 0)
            NativeCampus.AddFrames(rig.Handle, frames[..pending]);

        void AddFrame(XxFrame frame, int parent, bool modelRoot, Span<NativeCampus.Bone> batch)
        {
            int bone = rig.GetBoneCount();
            rig.RegisterName(frame.Name);

            batch[pending++] = new NativeCampus.Bone
            {
                Local = frame.Transform,
                Parent = parent,
                Identity = modelRoot && !frame.AauTransformParent ? 1 : 0,
                ScaleHeight = frame.Name == heightRoot ? 1 : 0,
                Height = prepared.HeightScale
            };

            if (pending == batch.Length)
            {
                NativeCampus.AddFrames(rig.Handle, batch);
                pending = 0;
            }

            foreach (XxFrame child in frame.Children)
                AddFrame(child, bone, modelRoot && frame.AauTransformParent, batch);
        }
    }

    private void AddBody(CharacterSkeleton rig, PreparedBody body)
    {
        if (UsesOriginal)
            _outfitFootwear = new OutfitFootwear(body.Source.SupportedShoeModes);

        Span<NativeModel.RestBind> bindings = stackalloc NativeModel.RestBind[BindingBatchSize];
        MeshInstance3D? outdoorFoot = null;

        foreach (BodyMesh mesh in body.Source.Meshes)
        {
            XxFrame frame = mesh.Frame;
            FootwearVisibility visibility = mesh.Visibility;
            CampusAvatarMaterials palette = visibility.OutdoorShoePalette == true ? body.OutdoorPalette! : body.Palette;
            string suffix = visibility.OutdoorShoePalette == true ? "Outdoor" : "";
            int frameBone = rig.FindBone(frame.Name);
            Node3D instance;

            if (frame.Bones.Length == 0)
            {
                var mount = new CharacterMount
                {
                    Name = frame.Name + suffix + "Mount",
                    BoneName = rig.GetBoneName(frameBone)
                };

                rig.AddChild(mount);
                MeshInstance3D rigid = outdoorFoot is null ? Mesh(body.Source.Model, frame, palette) : IndoorFoot(frame, outdoorFoot);
                mount.AddChild(rigid);
                outdoorFoot = visibility.OutdoorShoePalette == true ? rigid : null;
                instance = mount;
            }
            else if (outdoorFoot is not null)
            {
                MeshInstance3D indoor = IndoorFoot(frame, outdoorFoot);
                indoor.Skin = outdoorFoot.Skin;
                indoor.Skeleton = outdoorFoot.Skeleton;
                rig.AddChild(indoor);
                instance = indoor;
                outdoorFoot = null;
            }
            else
            {
                var skin = new Skin();
                var slots = new Dictionary<int, int>(frame.Bones.Length);

                var fallback = 0;
                var count = 0;

                foreach (XxBone bone in frame.Bones)
                {
                    int skeletonBone = rig.FindBone(bone.Name);

                    if (skeletonBone < 0)
                        continue;

                    slots[bone.VertexBoneIndex] = fallback++;
                    bindings[count++] = new NativeModel.RestBind(bone.Bind, skeletonBone);

                    if (count == BindingBatchSize)
                    {
                        NativeModel.BindRest(skin, bindings);
                        count = 0;
                    }
                }

                bindings[count++] = new NativeModel.RestBind(Transform3D.Identity, frameBone);
                NativeModel.BindRest(skin, bindings[..count]);
                MeshInstance3D skinned = Mesh(body.Source.Model, frame, palette, new MeshBones(slots, fallback));
                skinned.Name = frame.Name + suffix;
                skinned.Skin = skin;
                skinned.Skeleton = new NodePath("..");
                rig.AddChild(skinned);
                instance = skinned;
                outdoorFoot = visibility.OutdoorShoePalette == true ? skinned : null;
            }

            CampusRing ring = Ring(frame.Name);

            if (frame.Name == BagFrame)
            {
                _bagMeshes.Add(instance);
                instance.Visible = _bagVisible;
            }
            else if (ring != CampusRing.None)
            {
                _rings[ring] = instance;
                instance.Visible = _ring == ring;
            }
            else
            {
                _originalMeshes.Add(instance);

                if (visibility.RoomModes != AllFootwearModesMask || visibility.ShoeModes != AllFootwearModesMask || visibility.OutdoorShoePalette is not null)
                    _outfitFootwear.Meshes.Add(new FootwearMesh(instance, visibility));
            }
        }

        MeshInstance3D IndoorFoot(XxFrame frame, MeshInstance3D outdoor)
        {
            var indoor = new CharacterSurface
            {
                Name = frame.Name,
                Mesh = outdoor.Mesh
            };

            var index = 0;

            foreach (XxSurface surface in frame.Surfaces)
            {
                if (surface.MaterialIndex < 0 || surface.Vertices.Length == 0 || surface.Indices.Length == 0)
                    continue;

                Material material = body.Palette.Get(body.Source.Model, frame, surface);
                indoor.SetSurfaceOverrideMaterial(index++, material);
            }

            return indoor;
        }
    }

    private static Node3D StaticBranch(HeadPart part, CampusAvatarMaterials palette, Func<XxFrame, MeshInstance3D>? buildMesh = null)
    {
        return BuildFrame(part.Frame, true);

        Node3D BuildFrame(XxFrame frame, bool isAttachment)
        {
            Node3D frameNode = frame.Surfaces.Length == 0 ? new Node3D() : buildMesh?.Invoke(frame) ?? Mesh(part.Model, frame, palette);
            frameNode.Name = frame.Name;
            frameNode.Transform = isAttachment ? Transform3D.Identity : frame.Transform;

            foreach (XxFrame childFrame in frame.Children)
                frameNode.AddChild(BuildFrame(childFrame, false));

            return frameNode;
        }
    }

    private static MeshInstance3D Mesh(XxModel model, XxFrame frame, CampusAvatarMaterials palette, MeshBones bones = default)
    {
        var instance = new CharacterSurface
        {
            Name = frame.Name
        };

        if (bones.Slots is null && frame.Surfaces is [{ MaterialIndex: >= 0, Vertices.Length: > 0, Indices.Length: > 0 } surface])
        {
            instance.Mesh = StaticMesh(surface);
            instance.MaterialOverride = palette.Get(model, frame, surface);
        }
        else
        {
            instance.Mesh = BuildStaticMesh(model, frame, palette, bones);
        }

        if (frame.Name.StartsWith("LP_O_circle_", StringComparison.Ordinal))
            instance.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;

        return instance;
    }

    private static ArrayMesh StaticMesh(XxSurface surface)
    {
        var key = new StaticGeometry(Digest(MemoryMarshal.AsBytes(surface.Vertices.AsSpan())), Digest(MemoryMarshal.AsBytes(surface.Indices.AsSpan())));

        lock (SharedMeshes)
        {
            if (SharedMeshes.TryGetValue(key, out WeakReference<ArrayMesh>? entry) && entry.TryGetTarget(out ArrayMesh? cached) && IsInstanceValid(cached))
                return cached;
        }

        var mesh = new ArrayMesh();
        CharacterModel.AddSurface(mesh, surface, null, Transform3D.Identity, null, null, 0, null, null, Transform3D.Identity);

        lock (SharedMeshes)
        {
            if (SharedMeshes.Count >= SharedMeshLimit)
                SharedMeshes.Clear();

            SharedMeshes[key] = new WeakReference<ArrayMesh>(mesh);
        }

        return mesh;

        static Vector256<byte> Digest(ReadOnlySpan<byte> bytes)
        {
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(bytes, digest);

            return MemoryMarshal.Read<Vector256<byte>>(digest);
        }
    }

    private static ArrayMesh BuildStaticMesh(XxModel model, XxFrame frame, CampusAvatarMaterials palette, MeshBones bones = default)
    {
        var mesh = new ArrayMesh();

        foreach (XxSurface surface in frame.Surfaces)
        {
            if (surface.MaterialIndex < 0)
                continue;

            Material material = palette.Get(model, frame, surface);
            CharacterModel.AddSurface(mesh, surface, null, Transform3D.Identity, material, bones.Slots, bones.Fallback, null, null, Transform3D.Identity);
        }

        return mesh;
    }

    private readonly record struct StaticGeometry(Vector256<byte> Vertices, Vector256<byte> Indices);

    private readonly record struct MeshBones(Dictionary<int, int>? Slots, int Fallback);
}