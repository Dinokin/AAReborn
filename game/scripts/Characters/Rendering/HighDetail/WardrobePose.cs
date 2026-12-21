using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal static class WardrobePose
{
    private const int DefaultEditClip = 1;
    private const int FirstStandingClip = 4;
    private const int LastStandingClip = 8;

    internal static int NeutralClip(bool male) => male ? DefaultEditClip : FirstStandingClip;

    internal static int EditClip(bool male, int currentClip, int editing, bool underwear = false)
    {
        if (male || underwear)
            return DefaultEditClip;

        return currentClip is >= FirstStandingClip and <= LastStandingClip ? currentClip : editing;
    }

    internal static Action<bool> Create(Node3D model, CharacterSkeleton rig, CharacterPhysics physics, Node3D[] headAttachments, Transform3D initialNeck, Func<int, Dictionary<string, Transform3D>> readRig, bool male, int initialClip, int editingClip)
    {
        Action<int> apply = CreateClipChange(model, rig, physics, headAttachments, initialNeck, readRig, initialClip);

        return underwear =>
        {
            int currentClip = model.GetMeta("preview_clip").AsInt32();
            int clip = EditClip(male, currentClip, editingClip, underwear);
            apply(clip);
        };
    }

    internal static Action<int> CreateClipChange(Node3D model, CharacterSkeleton rig, CharacterPhysics physics, Node3D[] headAttachments, Transform3D initialNeck, Func<int, Dictionary<string, Transform3D>> readRig, int initialClip)
    {
        var poses = new Dictionary<int, Dictionary<string, Transform3D>>();
        Transform3D initialNeckInverse = NativeAnimation.Inverse(initialNeck);
        int activeClip = initialClip;
        NativeAnimation.HeadPiece[] pieces = CharacterModel.BindHead(headAttachments);

        return nextClip =>
        {
            if (nextClip == activeClip)
                return;

            if (!poses.TryGetValue(nextClip, out Dictionary<string, Transform3D>? frames))
            {
                frames = readRig(nextClip);
                poses.Add(nextClip, frames);
            }

            physics.RebuildForPose(() => Apply(rig, frames, pieces, initialNeckInverse));
            activeClip = nextClip;
            model.SetMeta("preview_clip", nextClip);
        };
    }

    private static void Apply(CharacterSkeleton rig, Dictionary<string, Transform3D> frames, NativeAnimation.HeadPiece[] attachments, Transform3D initialNeckInverse)
    {
        rig.ApplyModelPose(frames);

        NativeAnimation.PlaceHead(attachments, frames["a01_J_Neck_03"], true, new NativeAnimation.HeadOrigin(initialNeckInverse, Inverted: 1));
    }
}