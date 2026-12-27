using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Rendering.Rooms;
using Godot;
using CharacterSurface = AAReborn.Rendering.Characters.Shared.Materials.CharacterSurface;
using OrderedCharacterMesh = AAReborn.Rendering.Characters.Shared.Materials.OrderedCharacterMesh;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const int LiquidNoMipmapsFlag = 2;
    private const string MouthLiquidFrame = "A00_O_kutisiru";
    private const string TongueLiquidFrame = "A00_O_sitasiru";

    internal static void SetMouthLiquidVisible(Node3D model, bool visible)
    {
        foreach (MeshInstance3D mesh in MouthLiquidMeshes(model))
            mesh.Visible = visible;
    }

    internal static bool HasVisibleMouthLiquid(Node3D model)
    {
        return MouthLiquidMeshes(model).Any(mesh => mesh.Visible);
    }

    private static IEnumerable<MeshInstance3D> MouthLiquidMeshes(Node3D model) => Meshes(model).Where(IsMouthLiquid);

    internal static bool IsMouthLiquid(MeshInstance3D mesh)
    {
        string frame = mesh is OrderedCharacterMesh ordered ? ordered.SourceFrame : mesh.Name.ToString();

        return frame is MouthLiquidFrame or TongueLiquidFrame;
    }

    internal static CharacterRig BuildLiquid(Node3D root, XxModel liquidModel, CharacterLightingBinding? lighting)
    {
        Dictionary<string, Transform3D> transforms = FrameTransforms(liquidModel.Root, Transform3D.Identity);
        var rig = new CharacterRig(root, "LiquidRig");
        rig.AddFrames(liquidModel.Root, transforms);

        var geometry = new CampusRoomGeometry(liquidModel, null, CreateMaterial);

        Material CreateMaterial(XxFrame frame, XxSurface surface, XxMaterial native, Texture2D? texture) => lighting is null ? CharacterPropMaterial.Create(surface, native, texture, null) : CharacterPropMaterial.Create(frame, surface, native, texture, lighting);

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
                XxSurface surface = frame.Surfaces[surfaceIndex];

                if (surface.Vertices.Length == 0 || surface.Indices.Length == 0 || surface.MaterialIndex < 0)
                    continue;

                Material material = geometry.ReadMaterial(frame, surface, (surface.Flags & LiquidNoMipmapsFlag) != 0);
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

        return rig;
    }
}