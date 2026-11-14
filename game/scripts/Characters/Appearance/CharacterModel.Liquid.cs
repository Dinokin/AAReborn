using Godot;

internal static partial class CharacterModel
{
    private const int LiquidNoMipmapsFlag = 2;
    private static void AddLiquidCollisions(Node3D model, CharacterRig rig, BpsModel? source)
    {
        if (source is null)
        {
            return;
        }

        // The encounter motion owns this rig; its collision shapes must follow
        // the animation without writing another physics pose over it.
        var bodies = source.Bodies.Select(
            body => body with
            {
                Mass = 0,
                Writeback = false,
            }).ToArray();
        var data = source with
        {
            Bodies = bodies,
            Joints = [],
        };
        var physics = new CharacterPhysics
        {
            Name = "LiquidCollisions",
        };
        physics.AddCarrier(rig, data);
        model.AddChild(physics);
    }

    internal static CharacterRig BuildLiquid(Node3D root, XxModel source, CharacterLightingBinding lighting)
    {
        var transforms = FrameTransforms(source.Root, Transform3D.Identity);
        var rig = new CharacterRig(root, "LiquidRig");
        rig.AddFrames(source.Root, transforms);
        var geometry = new CampusRoomGeometry(
            source,
            null,
            (
                frame,
                surface,
                native,
                texture) =>
            {
                if (texture is not null && (surface.Flags & LiquidNoMipmapsFlag) != 0)
                {
                    using var image = texture.GetImage();
                    image.ClearMipmaps();
                    texture = ImageTexture.CreateFromImage(image);
                }

                return EncounterPropMaterial.Create(
                    frame,
                    surface,
                    native,
                    texture,
                    lighting);
            }).Build();
        var materials = geometry.FindChildren("*", "MeshInstance3D", owned: false)
            .Cast<MeshInstance3D>()
            .ToDictionary(
                mesh => mesh.Name.ToString(),
                StringComparer.Ordinal);
        if (geometry is MeshInstance3D rootMesh)
        {
            materials[rootMesh.Name] = rootMesh;
        }
        foreach (var frame in Frames(source.Root))
        {
            if (frame.Surfaces.Length == 0)
            {
                continue;
            }

            var skin = new Skin();
            var slots = new Dictionary<int, int>();
            foreach (var bone in frame.Bones)
            {
                int index = rig.Find(bone.Name);
                slots[bone.Index] = skin.GetBindCount();
                skin.AddBind(index, bone.Bind);
            }
            int fallback = skin.GetBindCount();
            int frameBone = rig.Find(frame.Name);
            skin.AddBind(frameBone, Transform3D.Identity);
            var mesh = new ArrayMesh();
            var bones = new Dictionary<int, Transform3D>();
            for (int index = 0; index < frame.Surfaces.Length; index++)
            {
                var material = materials[frame.Name].Mesh.SurfaceGetMaterial(index);
                var surface = frame.Surfaces[index];
                var pose = transforms[frame.Name];
                AddSurface(
                    mesh,
                    surface,
                    bones,
                    pose,
                    material,
                    slots,
                    fallback,
                    null,
                    null,
                    pose);
            }
            var instance = new MeshInstance3D
            {
                Name = frame.Name,
                Mesh = mesh,
                Skin = skin,
                Skeleton = new NodePath("../LiquidRig"),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            root.AddChild(instance);
        }
        geometry.Free();

        return rig;
    }
}
