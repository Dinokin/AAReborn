using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;

namespace AAReborn.Rendering.Poser.Actors;

internal sealed partial class PoserCharacter
{
    private Action<float, float, double> _animateFace = null!;
    private bool _capturedFace;
    private PoserFaceAdjustments _committedFace;
    private PoserFaceAdjustments _displayedFace;
    private PoserFaceJoints? _faceJoints;
    private Action<CharacterFaceExpression, float?> _setFace = null!;

    private PoserFaceJoints FaceJoints => _faceJoints ??= new PoserFaceJoints(SequenceRig);

    public override void _Process(double delta)
    {
        SequenceRig.Controller?.AdvanceShimmer(delta);
    }

    internal void ClearFaceSample()
    {
        SetProcess(false);
        SequenceRig.Controller?.SampleShimmer(false, 0);
        _committedFace = default;
        PreviewFace(default);
        _capturedFace = false;

        if (_applied?.FaceSample is not { } sample)
            return;

        PoserFaceJoints.ApplyJoints(SequenceRig, sample.Joints, true);
        SequenceRig.Controller?.ApplyEditorGaze();

        if (sample.Blend is not null)
        {
            SequenceRig.FaceAnimation?.UsePalette(false);
            SequenceRig.FaceEffects?.Apply(_applied.Face.Expression, default);
        }
    }

    private void ApplyStillFace(PoserPose pose)
    {
        PhotoFaceSettings face = pose.Face;
        SetProcess(CharacterFaceEffects.HighlightShimmer(face.Expression.TearMode));

        if (pose.FaceSample?.Position is { } sample)
        {
            CharacterFaceExpression expression = face.Expression with
            {
                Eyes = sample.Eyes,
                Brow = sample.Brow,
                Mouth = sample.Mouth,
                EyeOpenness = sample.SplitEyes ? CharacterFaceAnimation.MaximumOpenness : sample.EyeLimit,
                MouthOpenness = sample.MouthLimit,
                MouthMinimum = sample.MouthMinimum,
                TimedMouthStart = sample.Timed ? CharacterFaceAnimation.TimedMouthStart(sample.Mouth) : null,
                PhotoRightEye = sample.SplitEyes ? face.RightEye : null
            };

            SelectEncounterFace(expression);
            _animateFace(sample.SplitEyes ? face.LeftEye : sample.Blink, sample.MouthSample, 0);

            return;
        }

        ApplySequenceFace(face);
        pose.FaceSample?.Blend?.Apply(SequenceRig, face.Expression);
    }

    private void SelectFace(PhotoFaceSettings face)
    {
        _setFace(face.Expression with
        {
            PhotoRightEye = face.RightEye
        }, face.Tongue);
    }

    internal void SelectEncounterFace(CharacterFaceExpression expression)
    {
        _setFace(expression, null);
        SequenceRig.FaceEffects?.Apply(expression, default);
    }

    internal void ApplySequenceFace(PhotoFaceSettings face)
    {
        SelectFace(face);
        SequenceRig.FaceEffects?.Apply(face.Expression, default);
        _animateFace(face.LeftEye, face.Mouth, 0);
    }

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
            PoserFaceJoints joints = FaceJoints;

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

    internal void EndFacePreview()
    {
        PreviewFace(_committedFace);

        if (_committedFace.IsNeutral)
            _capturedFace = false;
    }
}