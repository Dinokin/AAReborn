using AAReborn.Characters.Rendering.Shared;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Rendering.Poser;

internal sealed partial class PoserCharacter
{
    private bool _capturedFace;
    private PoserFaceAdjustments _committedFace;
    private PoserFaceAdjustments _displayedFace;
    private NativeFace.JointAdjustments? _faceJoints;
    private CharacterSkeleton.JointPose[]? _gazeRestore;
    private int _gazeCount;

    private NativeFace.JointAdjustments FaceJoints => _faceJoints ??= new NativeFace.JointAdjustments(SequenceRig);

    internal Vector2 FaceRange(FaceAdjustment field)
    {
        switch (field)
        {
            case FaceAdjustment.Tears:
            case FaceAdjustment.HighlightLeft:
            case FaceAdjustment.HighlightRight:
                return SequenceRig.FaceEffects?.Range(field) ?? default;
            case FaceAdjustment.SquintLeft:
            case FaceAdjustment.SquintRight:
            case FaceAdjustment.MouthOpening:
            case FaceAdjustment.CornerLeft:
            case FaceAdjustment.CornerRight:
                return SequenceRig.FaceAnimation?.Supports(field) == true ? new Vector2(-1, 1) : default;
            case FaceAdjustment.BrowHeightLeft:
            case FaceAdjustment.BrowHeightRight:
            case FaceAdjustment.BrowTiltLeft:
            case FaceAdjustment.BrowTiltRight:
            case FaceAdjustment.IrisLeft:
            case FaceAdjustment.IrisRight:
            case FaceAdjustment.MouthWidth:
            case FaceAdjustment.Tongue:
                return FaceJoints.Supports(field) ? new Vector2(-1, 1) : default;
            default:
                throw new ArgumentOutOfRangeException(nameof(field));
        }
    }

    internal void PreviewFace(in PoserFaceAdjustments adjustments)
    {
        if (_displayedFace == adjustments)
            return;

        ReadOnlySpan<float> before = PoserFaceAdjustments.AsSpan(_displayedFace);
        ReadOnlySpan<float> after = PoserFaceAdjustments.AsSpan(adjustments);

        bool openingChanged = _displayedFace[FaceAdjustment.MouthOpening] != adjustments[FaceAdjustment.MouthOpening];
        bool tongueChanged = openingChanged || _displayedFace[FaceAdjustment.Tongue] != adjustments[FaceAdjustment.Tongue];
        bool faceChanged = !before[..(int)FaceAdjustment.SquintLeft].SequenceEqual(after[..(int)FaceAdjustment.SquintLeft]) || !before[(int)FaceAdjustment.IrisLeft..(int)FaceAdjustment.MouthOpening].SequenceEqual(after[(int)FaceAdjustment.IrisLeft..(int)FaceAdjustment.MouthOpening]) || _displayedFace[FaceAdjustment.MouthWidth] != adjustments[FaceAdjustment.MouthWidth];

        if (faceChanged || tongueChanged)
        {
            NativeFace.JointAdjustments joints = FaceJoints;

            if (!_capturedFace)
            {
                joints.Recapture();
                _capturedFace = true;
            }

            joints.Apply(after, faceChanged, tongueChanged);
        }

        if (_displayedFace[FaceAdjustment.SquintLeft] != adjustments[FaceAdjustment.SquintLeft] || _displayedFace[FaceAdjustment.SquintRight] != adjustments[FaceAdjustment.SquintRight] || openingChanged || _displayedFace[FaceAdjustment.CornerLeft] != adjustments[FaceAdjustment.CornerLeft] || _displayedFace[FaceAdjustment.CornerRight] != adjustments[FaceAdjustment.CornerRight])
            SequenceRig.FaceAnimation?.AdjustShapes(before, after);

        if (!before[(int)FaceAdjustment.Tears..].SequenceEqual(after[(int)FaceAdjustment.Tears..]))
            SequenceRig.FaceEffects?.Adjust(adjustments[FaceAdjustment.Tears], adjustments[FaceAdjustment.HighlightLeft], adjustments[FaceAdjustment.HighlightRight]);

        _displayedFace = adjustments;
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
        CharacterSkeleton rig = SequenceRig.Face;
        bool left = before.Left != after.Left;
        var selected = left ? eyes with { Right = -1 } : eyes with { Left = -1 };

        if (_gazeCount == 0)
        {
            _gazeRestore ??= new CharacterSkeleton.JointPose[2];
            Capture(left ? eyes.Left : eyes.Right);
            Capture(left ? eyes.LeftIris : eyes.RightIris);
        }

        NativeFace.Runtime->ApplyEyes(rig.Handle, selected, after);

        void Capture(int index)
        {
            if (index >= 0)
                _gazeRestore![_gazeCount++] = new CharacterSkeleton.JointPose(index, rig.GetBoneRest(index).AffineInverse() * rig.GetBonePose(index));
        }
    }

    internal void EndGazePreview()
    {
        if (_gazeCount == 0)
            return;

        SequenceRig.Face.ApplyOffsets(_gazeRestore.AsSpan(0, _gazeCount));
        _gazeCount = 0;
    }

    internal void EndFacePreview()
    {
        PreviewFace(_committedFace);

        if (_committedFace.IsNeutral)
            _capturedFace = false;
    }
}