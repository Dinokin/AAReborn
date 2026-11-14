using Godot;

internal static class WardrobePose
{
    internal static int EditClip(
        bool male,
        int current,
        int editing,
        bool underwear = false)
    {
        if (male || underwear)
        {
            return 1;
        }

        return current is >= 4 and <= 8 ? current : editing;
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

        return underwear => apply(EditClip(
            male,
            model.GetMeta("preview_clip").AsInt32(),
            editingClip,
            underwear));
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
                poses.Add(nextClip, frames = readRig(nextClip));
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
            if (!frames.TryGetValue(rig.GetBoneName(bone), out var target))
            {
                continue;
            }

            int parent = rig.GetBoneParent(bone);
            if (parent >= 0)
            {
                if (!frames.TryGetValue(rig.GetBoneName(parent), out var parentPose))
                {
                    parentPose = rig.GetBoneGlobalPose(parent);
                }

                target = parentPose.AffineInverse() * target;
            }
            rig.SetBonePose(bone, target);
        }

        CharacterModel.MoveHead(attachments, frames["a01_J_Neck_03"] * initialNeckInverse);
    }
}
