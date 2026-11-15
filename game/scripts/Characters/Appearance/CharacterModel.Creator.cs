using Godot;

internal static partial class CharacterModel
{
    private sealed record CreatorHairPart(List<MeshInstance3D> Meshes, CharacterRig? Rig, BpsModel? Physics, Action<byte, Transform3D> Update);
    private sealed record CreatorFaceVariant(Dictionary<StringName, Mesh> Meshes, FaceBuild Face);

    private static void ReplaceCreatorMeshes(Node3D source, IReadOnlyDictionary<string, MeshInstance3D> targets)
    {
        foreach (var generated in source.GetChildren().OfType<MeshInstance3D>())
        {
            string generatedName = generated.Name.ToString();
            if (targets.TryGetValue(generatedName, out var target))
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
            string boneName = rig.GetBoneName(bone);
            if (!frames.TryGetValue(boneName, out var target))
            {
                continue;
            }

            int parent = rig.GetBoneParent(bone);
            if (parent >= 0)
            {
                string parentName = rig.GetBoneName(parent);
                var parentPose = rig.GetBoneGlobalPose(parent);
                target = frames.GetValueOrDefault(parentName, parentPose).AffineInverse() * target;
            }

            rig.SetBonePose(bone, target);
        }
    }

    private static void UpdateCreatorRest(Skeleton3D rig, IReadOnlyDictionary<string, Transform3D> frames)
    {
        for (int bone = 0; bone < rig.GetBoneCount(); bone++)
        {
            string name = rig.GetBoneName(bone);
            if (!frames.TryGetValue(name, out var rest))
            {
                continue;
            }
            int parent = rig.GetBoneParent(bone);
            if (parent >= 0)
            {
                string parentName = rig.GetBoneName(parent);
                rest = frames[parentName].AffineInverse() * rest;
            }
            rig.SetBoneRest(bone, rest);
            rig.SetBonePose(bone, rest);
        }
    }
}
