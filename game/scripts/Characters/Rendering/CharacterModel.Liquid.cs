using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering;
using Godot;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private const int LiquidNoMipmapsFlag = 2;

    internal static CharacterRig BuildLiquid(Node3D root, XxModel liquidModel, CharacterLightingBinding? lighting)
    {
        Dictionary<string, Transform3D> transforms = FrameTransforms(liquidModel.Root, Transform3D.Identity);
        var rig = new CharacterRig(root, "LiquidRig");
        rig.AddFrames(liquidModel.Root, transforms);

        Node3D geometry = new CampusRoomGeometry(liquidModel, null, (frame, surface, native, texture) =>
        {
            if (texture is not null && (surface.Flags & LiquidNoMipmapsFlag) != 0)
            {
                using Image image = texture.GetImage();
                image.ClearMipmaps();
                texture = ImageTexture.CreateFromImage(image);
            }

            return lighting is null ? EncounterPropMaterial.Create(surface, native, texture, null) : EncounterPropMaterial.Create(frame, surface, native, texture, lighting);
        }).Build();

        var materials = geometry.FindChildren("*", "MeshInstance3D", owned: false).Cast<MeshInstance3D>().ToDictionary(mesh => mesh.Name.ToString(), StringComparer.Ordinal);

        if (geometry is MeshInstance3D rootMesh)
            materials[rootMesh.Name] = rootMesh;

        const int batchSize = 32;
        Span<NativeAnimation.RestBind> bindings = stackalloc NativeAnimation.RestBind[batchSize];

        foreach (XxFrame frame in Frames(liquidModel.Root))
        {
            if (frame.Surfaces.Length == 0)
                continue;

            var skin = new Skin();
            int fallback = frame.Bones.Length;
            var slots = new Dictionary<int, int>(fallback);
            var count = 0;

            for (var i = 0; i < fallback; i++)
            {
                XxBone bone = frame.Bones[i];
                slots[bone.VertexBoneIndex] = i;
                bindings[count++] = new NativeAnimation.RestBind(bone.Bind, rig.Find(bone.Name));

                if (count == batchSize)
                {
                    NativeAnimation.BindRest(skin, bindings);
                    count = 0;
                }
            }

            bindings[count++] = new NativeAnimation.RestBind(Transform3D.Identity, rig.Find(frame.Name));
            NativeAnimation.BindRest(skin, bindings[..count]);
            var mesh = new ArrayMesh();
            var bones = new Dictionary<int, Transform3D>();

            for (var surfaceIndex = 0; surfaceIndex < frame.Surfaces.Length; surfaceIndex++)
            {
                Material material = materials[frame.Name].Mesh.SurfaceGetMaterial(surfaceIndex);
                XxSurface surface = frame.Surfaces[surfaceIndex];
                Transform3D pose = transforms[frame.Name];
                AddSurface(mesh, surface, bones, pose, material, slots, fallback, null, null, pose);
            }

            var instance = new CharacterSurface
            {
                Name = frame.Name,
                Mesh = mesh,
                Skin = skin,
                Skeleton = new NodePath("../LiquidRig"),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };

            root.AddChild(instance);
        }

        geometry.Free();

        return rig;
    }
}