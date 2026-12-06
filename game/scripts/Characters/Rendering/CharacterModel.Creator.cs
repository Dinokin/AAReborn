using Godot;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Models;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private readonly record struct CreatorHairLayer(AauExtraHair Selection, CreatorHairPart? Part);

    private sealed record CreatorHairPart(List<MeshInstance3D> Meshes, CharacterRig? Rig, BpsModel? Physics, Action<byte, Transform3D> Update)
    {
        internal CreatorModelTargets? RuleTargets { get; set; }
    }

    private static void ReplaceCreatorMeshes(Node3D generatedModel, IReadOnlyDictionary<string, MeshInstance3D> targets)
    {
        foreach (var generated in generatedModel.GetChildren().OfType<MeshInstance3D>())
        {
            string generatedName = generated.Name.ToString();
            if (targets.TryGetValue(generatedName, out var destinationMesh))
            {
                destinationMesh.Mesh = generated.Mesh;
                if (generated.Skin is not null)
                {
                    destinationMesh.Skin = generated.Skin;
                }
            }
        }
    }

    private static void UpdateCreatorRest(Skeleton3D rig, IReadOnlyDictionary<string, Transform3D> frames)
    {
        for (int bone = 0, boneCount = rig.GetBoneCount(); bone < boneCount; bone++)
        {
            string name = rig.GetBoneName(bone);
            if (!frames.TryGetValue(name, out var rest))
            {
                continue;
            }
            int parentBoneIndex = rig.GetBoneParent(bone);
            if (parentBoneIndex >= 0)
            {
                string parentName = rig.GetBoneName(parentBoneIndex);
                rest = frames[parentName].AffineInverse() * rest;
            }
            rig.SetBoneRest(bone, rest);
            rig.SetBonePose(bone, rest);
        }
    }
}
