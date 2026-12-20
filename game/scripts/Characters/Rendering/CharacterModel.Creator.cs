using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private static void ReplaceCreatorMeshes(Node3D generatedModel, IReadOnlyDictionary<string, MeshInstance3D> targets)
    {
        foreach (MeshInstance3D generated in generatedModel.GetChildren().OfType<MeshInstance3D>())
        {
            var generatedName = generated.Name.ToString();

            if (targets.TryGetValue(generatedName, out MeshInstance3D? destinationMesh))
            {
                destinationMesh.Mesh = generated.Mesh;

                if (generated.Skin is not null)
                    CharacterSurface.Rebind(destinationMesh, generated.Skin);
            }
        }
    }

    private static void UpdateCreatorRest(CharacterSkeleton rig, IReadOnlyDictionary<string, Transform3D> frames)
    {
        rig.ApplyModelPose(frames, true);
    }

    private readonly record struct CreatorHairLayer(AauExtraHair Selection, CreatorHairPart? Part);

    private sealed record CreatorHairPart(List<MeshInstance3D> Meshes, CharacterRig Rig, Action<byte, Transform3D> Update)
    {
        internal CreatorModelTargets? RuleTargets { get; set; }
    }
}