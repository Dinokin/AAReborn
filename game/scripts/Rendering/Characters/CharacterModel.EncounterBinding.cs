using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using EncounterClothing = AAReborn.Rendering.Characters.HighDetail.Encounter.EncounterClothing;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private static EncounterAnatomyAttachment? ReadEncounterAnatomyAttachment(XxFrame root, CharacterRig rig)
    {
        const string anatomyFrame = "a00_N_Dankon_01";
        const string pelvisFrame = "a01_J_Kokan_010";
        int anatomyBone = rig.Find(anatomyFrame);
        int pelvisBone = rig.Find(pelvisFrame);

        if (anatomyBone < 0 || pelvisBone < 0 || FindRestTransform(root, anatomyFrame, true) is not { } anatomy || FindRestTransform(root, pelvisFrame, true) is not { } pelvis)
            return null;

        return new EncounterAnatomyAttachment(anatomyBone, pelvisBone, NativeRig.Compose(pelvis, anatomy, true));

        static Transform3D? FindRestTransform(XxFrame frame, string name, bool isRoot)
        {
            bool ignoreRootTransform = isRoot && !frame.AauTransformParent;

            if (frame.Name == name)
                return ignoreRootTransform ? Transform3D.Identity : LocalTransform(frame, null);

            foreach (XxFrame child in frame.Children)
            {
                if (FindRestTransform(child, name, isRoot && frame.AauTransformParent) is { } childTransform)
                    return ignoreRootTransform ? childTransform : NativeRig.Compose(LocalTransform(frame, null), childTransform);
            }

            return null;
        }
    }

    internal readonly record struct EncounterAnatomyAttachment(int Bone, int Pelvis, Transform3D FromPelvis);

    internal sealed record EncounterBinding(IReadOnlyDictionary<string, Transform3D> Pose, Action<CharacterSkeleton, NativeRig.BoundHead, EncounterAnatomyAttachment?> Bind, EncounterOutfit Outfit, Func<float> RelativeMotionFrame)
    {
        internal required EncounterTextures Textures { get; init; }
        internal bool BodyOnly { get; init; }
        internal bool Refit { get; init; }
        internal EncounterClothing? Replacing { get; set; }
        internal RenderedMeshes? PreviousMeshes { get; set; }
        internal BloodOverlay? Blood { get; set; }
        internal Dictionary<int, AppliedPattern>? Patterns { get; set; }
        internal bool IncludeStrapOn { get; init; }
    }
}