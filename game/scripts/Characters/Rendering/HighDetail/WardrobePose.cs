using Godot;

internal static class WardrobePose
{
    private const int DefaultEditClip = 1;
    private const int FirstStandingClip = 4;
    private const int LastStandingClip = 8;

    internal static int EditClip(
        bool male,
        int currentClip,
        int editing,
        bool underwear = false)
    {
        if (male || underwear)
        {
            return DefaultEditClip;
        }

        return currentClip is >= FirstStandingClip and <= LastStandingClip ? currentClip : editing;
    }

    internal static Action<bool> Create(
        Node3D model,
        Skeleton3D rig,
        CharacterPhysics physics,
        Node3D[] headAttachments,
        Transform3D initialNeck,
        Func<int, Dictionary<string, Transform3D>> readRig,
        bool male,
        int initialClip,
        int editingClip)
    {
        var apply = CreateClipChange(
            model,
            rig,
            physics,
            headAttachments,
            initialNeck,
            readRig,
            initialClip);

        return underwear =>
        {
            int currentClip = model.GetMeta("preview_clip").AsInt32();
            int clip = EditClip(
                male,
                currentClip,
                editingClip,
                underwear);
            apply(clip);
        };
    }

    internal static Action<int> CreateClipChange(
        Node3D model,
        Skeleton3D rig,
        CharacterPhysics physics,
        Node3D[] headAttachments,
        Transform3D initialNeck,
        Func<int, Dictionary<string, Transform3D>> readRig,
        int initialClip)
    {
        var poses = new Dictionary<int, Dictionary<string, Transform3D>>();
        var initialNeckInverse = initialNeck.AffineInverse();
        int activeClip = initialClip;

        return nextClip =>
        {
            if (nextClip == activeClip)
            {
                return;
            }

            if (!poses.TryGetValue(nextClip, out var frames))
            {
                frames = readRig(nextClip);
                poses.Add(nextClip, frames);
            }

            physics.RebuildForPose(
                () => Apply(
                    rig,
                    frames,
                    headAttachments,
                    initialNeckInverse));
            activeClip = nextClip;
            model.SetMeta("preview_clip", nextClip);
        };
    }

    private static void Apply(
        Skeleton3D rig,
        Dictionary<string, Transform3D> frames,
        Node3D[] attachments,
        Transform3D initialNeckInverse)
    {
        rig.ResetBonePoses();
        int boneCount = rig.GetBoneCount();
        for (int bone = 0; bone < boneCount; bone++)
        {
            string name = rig.GetBoneName(bone);
            if (!frames.TryGetValue(name, out var bonePose))
            {
                continue;
            }

            int parentBoneIndex = rig.GetBoneParent(bone);
            if (parentBoneIndex >= 0)
            {
                string parentName = rig.GetBoneName(parentBoneIndex);
                if (!frames.TryGetValue(parentName, out var parentPose))
                {
                    parentPose = rig.GetBoneGlobalPose(parentBoneIndex);
                }

                bonePose = parentPose.AffineInverse() * bonePose;
            }
            rig.SetBonePose(bone, bonePose);
        }

        var neck = frames["a01_J_Neck_03"] * initialNeckInverse;
        CharacterModel.MoveHead(attachments, neck);
    }
}
