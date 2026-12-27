using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Poser.Actors;

internal sealed partial class PoserCharacter
{
    private NativeFace.EyePreview _gazeRestore;
    private bool _previewingGaze;

    internal bool TrackingGaze { get; private set; }

    internal Vector3? EyeCenter()
    {
        CharacterSkeleton face = SequenceRig.Face;
        int center = face.FindBone("A00_J_meC");

        if (center < 0)
            center = face.FindBone("S00_J_meC");

        return center < 0 ? null : face.GetBoneWorldPose(center).Origin;
    }

    internal unsafe void TrackGaze(Vector3? target, NativeFace.EyeAngles manual)
    {
        if (SequenceRig.Controller is not { } controller || _previewingGaze)
            return;

        NativeFace.Eyes eyes = controller.Eyes;
        CharacterSkeleton face = SequenceRig.Face;

        if (target is { } point && eyes.Left >= 0 && eyes.Right >= 0)
        {
            NativeFace.Runtime->AimEyes(face.Handle, eyes, new NativeFace.EyeTarget(point, PhotoFaceSettings.GazeLimitDegrees, manual));
            TrackingGaze = true;
        }
        else if (TrackingGaze)
        {
            NativeFace.Runtime->ApplyEyes(face.Handle, eyes, &manual, null);
            TrackingGaze = false;
        }
    }

    internal unsafe void PreviewGaze(NativeFace.EyeAngles before, NativeFace.EyeAngles after)
    {
        if (before == after)
        {
            EndGazePreview();

            return;
        }

        if (SequenceRig.Controller is not { } controller)
            return;

        NativeFace.Eyes eyes = controller.Eyes;
        bool left = before.Left != after.Left;

        NativeFace.Eyes selected = left
            ? eyes with
            {
                Right = -1
            }
            : eyes with
            {
                Left = -1
            };

        fixed (NativeFace.EyePreview* restore = &_gazeRestore)
        {
            NativeFace.Runtime->ApplyEyes(SequenceRig.Face.Handle, selected, &after, _previewingGaze ? null : restore);
        }

        _previewingGaze = true;
    }

    internal unsafe void EndGazePreview()
    {
        if (!_previewingGaze)
            return;

        fixed (NativeFace.EyePreview* restore = &_gazeRestore)
        {
            NativeFace.Runtime->ApplyEyes(SequenceRig.Face.Handle, default, null, restore);
        }

        _previewingGaze = false;
    }
}