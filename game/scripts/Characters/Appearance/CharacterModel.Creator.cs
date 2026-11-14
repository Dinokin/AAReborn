using Godot;

internal static partial class CharacterModel
{
    private static void ReplaceCreatorMeshes(Node3D source, IReadOnlyDictionary<string, MeshInstance3D> targets)
    {
        foreach (var generated in source.GetChildren().OfType<MeshInstance3D>())
        {
            if (targets.TryGetValue(generated.Name.ToString(), out var target))
            {
                target.Mesh = generated.Mesh;
                if (generated.Skin is not null)
                {
                    target.Skin = generated.Skin;
                }
            }
        }
    }

    private static void ApplyCreatorRig(Skeleton3D rig, IReadOnlyDictionary<string, Transform3D> frames)
    {
        rig.ResetBonePoses();
        for (int bone = 0; bone < rig.GetBoneCount(); bone++)
        {
            if (!frames.TryGetValue(rig.GetBoneName(bone), out var target))
            {
                continue;
            }

            int parent = rig.GetBoneParent(bone);
            if (parent >= 0)
            {
                target = frames.GetValueOrDefault(rig.GetBoneName(parent), rig.GetBoneGlobalPose(parent)).AffineInverse() * target;
            }

            rig.SetBonePose(bone, target);
        }
    }
}
