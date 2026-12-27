using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using Godot;
using CharacterSurface = AAReborn.Rendering.Characters.Shared.Materials.CharacterSurface;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private static byte[] SnapshotFields(byte[] previous, byte[] fields)
    {
        if (previous.Length != fields.Length)
            return fields.ToArray();

        fields.AsSpan().CopyTo(previous);

        return previous;
    }

    private static void ReplaceCreatorMeshes(List<CreatorReplacement> replacements)
    {
        foreach (CreatorReplacement replacement in replacements)
        {
            replacement.Target.Mesh = replacement.Geometry;

            if (replacement.Skin is not null)
                CharacterSurface.Rebind(replacement.Target, replacement.Skin);
        }
    }

    private static void UpdateCreatorRest(CharacterSkeleton rig, IReadOnlyDictionary<string, Transform3D> frames)
    {
        rig.ApplyModelPose(frames, true);
    }

    private readonly record struct CreatorReplacement(MeshInstance3D Target, ArrayMesh Geometry, Skin? Skin);

    private readonly record struct CreatorHairLayer(AauExtraHair Selection, CreatorHairPart? Part);

    private sealed record CreatorHairPart(List<MeshInstance3D> Meshes, CharacterRig Rig, Action<byte, Transform3D> Update)
    {
        internal CreatorModelTargets? RuleTargets { get; set; }
    }
}