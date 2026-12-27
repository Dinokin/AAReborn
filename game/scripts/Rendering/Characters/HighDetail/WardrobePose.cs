using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;
using CharacterPhysics = AAReborn.Rendering.Characters.Shared.Physics.CharacterPhysics;

namespace AAReborn.Rendering.Characters.HighDetail;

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

    internal static Action<bool> Create(Node3D model, CharacterPhysics physics, Func<int, Dictionary<string, Transform3D>> readRig, Clips clips)
    {
        var poses = new Dictionary<int, Dictionary<string, Transform3D>>();
        int activeClip = clips.Initial;

        return ChangeClip;

        void ChangeClip(bool underwear)
        {
            int nextClip = EditClip(clips.Male, model.GetMeta("preview_clip").AsInt32(), clips.Editing, underwear);

            if (nextClip == activeClip)
                return;

            if (!poses.TryGetValue(nextClip, out Dictionary<string, Transform3D>? frames))
            {
                frames = readRig(nextClip);
                poses.Add(nextClip, frames);
            }

            physics.RebuildForPose(() => Apply(physics, frames));
            activeClip = nextClip;
            model.SetMeta("preview_clip", nextClip);
        }
    }

    private static void Apply(CharacterPhysics physics, Dictionary<string, Transform3D> frames)
    {
        physics.Hair.Body.ApplyModelPose(frames);

        NativeAnimation.PlaceHead(physics.Head.Pieces, frames["a01_J_Neck_03"], true, new NativeAnimation.HeadOrigin(physics.Head.Binding.InverseNeck, Inverted: 1));
    }

    internal readonly record struct Clips(bool Male, int Initial, int Editing);
}