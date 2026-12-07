using AAReborn.Characters.Rendering.Shared;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Formats.Mmd;
using Godot;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed class MmdFaceMotion
{
    private enum Pose
    {
        OpenA, SpreadI, RoundedU, OpenE, RoundedO, RaisedCorners, LoweredCorners,
        Blink, SmilingEyes, LeftWink, RightWink, HalfClosedEyes, TenseEyes,
        RaisedBrows, LoweredBrows, SeriousBrows, WorriedBrows, SmilingBrows, AngryBrows
    }

    // Native XA stores ten openness coordinates per expression. Mouth and brow shapes vary with the loaded face.
    private static readonly CharacterFaceAnimation.Shape[] NativeShapes =
    [
        new(CharacterMorphChannel.Mouth, 5, 8), new(CharacterMorphChannel.Mouth, 14, 3),
        new(CharacterMorphChannel.Mouth, 9, 3), new(CharacterMorphChannel.Mouth, 1, 5),
        new(CharacterMorphChannel.Mouth, 9, 8), new(CharacterMorphChannel.Mouth, 1, 0),
        new(CharacterMorphChannel.Mouth, 2, 0),
        new(CharacterMorphChannel.Eyes, 0, 0), new(CharacterMorphChannel.Eyes, 2, 0),
        new(CharacterMorphChannel.Eyes, 4, 9), new(CharacterMorphChannel.Eyes, 5, 9),
        new(CharacterMorphChannel.Eyes, 3, 5), new(CharacterMorphChannel.Eyes, 3, 7),
        new(CharacterMorphChannel.Brows, 2, 9), new(CharacterMorphChannel.Brows, 1, 9),
        new(CharacterMorphChannel.Brows, 4, 9), new(CharacterMorphChannel.Brows, 6, 9),
        new(CharacterMorphChannel.Brows, 5, 9), new(CharacterMorphChannel.Brows, 3, 9)
    ];

    internal static CharacterFaceAnimation.Shape[] Palette(PhotoFaceSettings face)
    {
        return [.. NativeShapes, new(CharacterMorphChannel.Mouth, face.Expression.Mouth, face.Mouth),
            new(CharacterMorphChannel.Eyes, face.Expression.Eyes, face.LeftEye, face.RightEye), new(CharacterMorphChannel.Brows, face.Expression.Brow, face.LeftEye)];
    }

    private readonly record struct Mapping(string Name, Pose Pose, string? Alias = null);
    private readonly record struct BoundMorph(VmdMotion.MorphTrack Track, Pose Pose);

    private static readonly Mapping[] LipMappings =
    [
        new("あ", Pose.OpenA), new("い", Pose.SpreadI), new("う", Pose.RoundedU), new("え", Pose.OpenE), new("お", Pose.RoundedO)
    ];

    private static readonly Mapping[] ExpressionMappings =
    [
        new("まばたき", Pose.Blink), new("笑い", Pose.SmilingEyes), new("ウィンク", Pose.LeftWink, "ウインク"),
        new("ウィンク右", Pose.RightWink, "ウインク右"), new("なごみ", Pose.SmilingEyes), new("じと目", Pose.HalfClosedEyes),
        new("ｷﾘｯ", Pose.TenseEyes, "キリッ"), new("にっこり", Pose.SmilingEyes),
        new("口角上げ", Pose.RaisedCorners), new("口角下げ", Pose.LoweredCorners),
        new("真面目", Pose.SeriousBrows), new("困る", Pose.WorriedBrows), new("にこり", Pose.SmilingBrows),
        new("怒り", Pose.AngryBrows), new("上", Pose.RaisedBrows), new("下", Pose.LoweredBrows)
    ];

    private const float MaximumNativeOpenness = 9;
    private const float SurprisedIrisContraction = 0.2f;
    private readonly CharacterFaceAnimation? _animation;
    private readonly Skeleton3D _rig;
    private readonly int _brow;
    private readonly EyeJoint[] _eyes;
    private readonly int[] _irises;
    private BoundMorph[] _lips = [], _expressions = [];
    private VmdMotion.MorphTrack? _closedMouth, _surprise;
    private VmdMotion.Track? _bothEyes, _leftEye, _rightEye;
    private readonly PhotoFaceSettings _baseFace;
    private bool _hasLip, _hasEyeExpression, _hasBrows, _hasMouthExpression;
    private bool _irisContracted;

    internal int LipLastFrame { get; private set; }
    internal int ExpressionLastFrame { get; private set; }
    internal int GazeLastFrame { get; private set; }

    private readonly record struct EyeJoint(int Bone, bool Left, Transform3D Rest, Basis ParentAxes);

    internal MmdFaceMotion(Skeleton3D rig, CharacterFaceAnimation? animation, PhotoFaceSettings baseFace)
    {
        _baseFace = baseFace;
        _rig = rig;
        _animation = animation;
        animation?.FinishPalette();
        _brow = rig.FindBone(CharacterAppearanceMotion.BrowBone);
        var eyes = new List<EyeJoint>(4);
        var irises = new List<int>();
        for (int bone = 0, count = rig.GetBoneCount(); bone < count; bone++)
        {
            string name = rig.GetBoneName(bone);
            bool left = name.EndsWith("_N_kansokuL", StringComparison.Ordinal) || name.EndsWith("_N_sisenL", StringComparison.Ordinal);
            if (left || name.EndsWith("_N_kansokuR", StringComparison.Ordinal) || name.EndsWith("_N_sisenR", StringComparison.Ordinal))
            {
                int parent = rig.GetBoneParent(bone);
                var axes = parent < 0 ? Basis.Identity : rig.GetBoneGlobalRest(parent).Basis.Orthonormalized();
                eyes.Add(new(bone, left, rig.GetBoneRest(bone), axes));
            }
            else if (name.AsSpan() is [.., '_', 'O', '_', 'm', 'e', 'L' or 'R', >= '0' and <= '3'])
            {
                irises.Add(bone);
            }
        }
        _eyes = [.. eyes];
        _irises = [.. irises];
    }

    private BoundMorph[] Bind(VmdMotion motion, Mapping[] mappings)
    {
        if (_animation is null)
            return [];

        var bound = new List<BoundMorph>(mappings.Length);
        foreach (var mapping in mappings)
        {
            if (!_animation.HasShape((int)mapping.Pose))
                continue;

            var track = motion.Morphs.GetValueOrDefault(mapping.Name) ?? (mapping.Alias is null ? null : motion.Morphs.GetValueOrDefault(mapping.Alias));
            if (track is not null)
                bound.Add(new(track, mapping.Pose));
        }

        return [.. bound];
    }

    internal bool BindLip(VmdMotion motion)
    {
        var lips = Bind(motion, LipMappings);
        var closedMouth = motion.Morphs.GetValueOrDefault("ん");
        if (lips.Length == 0 && (closedMouth is null || _animation is null || !LipMappings.Any(HasLipShape)))
            return false;

        _hasLip = true;
        _lips = lips;
        _closedMouth = closedMouth;
        LipLastFrame = LastFrame(lips, closedMouth);

        return true;

        bool HasLipShape(Mapping mapping)
        {
            return _animation!.HasShape((int)mapping.Pose);
        }
    }

    internal bool BindExpression(VmdMotion motion)
    {
        var expressions = Bind(motion, ExpressionMappings);
        var surprise = motion.Morphs.GetValueOrDefault("びっくり");
        if (_irises.Length == 0 && _animation?.HasShape((int)Pose.RaisedBrows) != true)
            surprise = null;

        if (expressions.Length == 0 && surprise is null)
            return false;

        _hasEyeExpression = surprise is not null || expressions.Any(static morph => morph.Pose is >= Pose.Blink and <= Pose.TenseEyes);
        _hasBrows = surprise is not null || expressions.Any(static morph => morph.Pose >= Pose.RaisedBrows);
        _hasMouthExpression = expressions.Any(static morph => morph.Pose is Pose.RaisedCorners or Pose.LoweredCorners);
        _expressions = expressions;
        _surprise = surprise;
        ExpressionLastFrame = LastFrame(expressions, surprise);

        return true;
    }

    internal bool BindGaze(VmdMotion motion)
    {
        if (_eyes.Length == 0)
            return false;

        var both = motion.Bones.GetValueOrDefault("両目");
        var left = motion.Bones.GetValueOrDefault("左目");
        var right = motion.Bones.GetValueOrDefault("右目");
        if (both is null && left is null && right is null)
            return false;

        _bothEyes = both;
        _leftEye = left;
        _rightEye = right;
        GazeLastFrame = Math.Max(_bothEyes?.LastFrame ?? 0, Math.Max(_leftEye?.LastFrame ?? 0, _rightEye?.LastFrame ?? 0));

        return true;
    }

    internal void Release()
    {
        if (_irisContracted)
            foreach (int iris in _irises)
                _rig.SetBonePose(iris, _rig.GetBoneRest(iris));
    }

    private static int LastFrame(BoundMorph[] tracks, VmdMotion.MorphTrack? additional)
    {
        int last = additional?.LastFrame ?? 0;
        foreach (var track in tracks)
            last = Math.Max(last, track.Track.LastFrame);

        return last;
    }

    internal void Apply(float frame)
    {
        Span<float> weights = stackalloc float[NativeShapes.Length + 3];
        weights.Clear();
        Accumulate(_lips, weights, frame);
        Accumulate(_expressions, weights, frame);
        float surprise = Mathf.Clamp(_surprise?.Sample(frame) ?? 0, 0, 1);
        weights[(int)Pose.RaisedBrows] += surprise;
        Normalize(weights[(int)Pose.OpenA..((int)Pose.RoundedO + 1)], 1 - Mathf.Clamp(_closedMouth?.Sample(frame) ?? 0, 0, 1));
        Normalize(weights[(int)Pose.RaisedCorners..((int)Pose.LoweredCorners + 1)], 1);
        Normalize(weights[(int)Pose.Blink..((int)Pose.TenseEyes + 1)], 1 - surprise);
        Normalize(weights[(int)Pose.RaisedBrows..NativeShapes.Length], 1);
        weights[^3] = _hasLip || _hasMouthExpression ? 0 : 1;
        weights[^2] = _hasEyeExpression ? 0 : 1;
        weights[^1] = _hasBrows ? 0 : 1;
        _animation?.ApplyPalette(weights);
        if (_brow >= 0 && _animation is not null)
        {
            float closed = weights[(int)Pose.Blink] + weights[(int)Pose.SmilingEyes];
            _rig.SetBonePose(_brow, _animation.GetBrowPose(_hasEyeExpression ? (1 - closed) * MaximumNativeOpenness : _baseFace.LeftEye, _rig.GetBoneRest(_brow)));
        }

        if (surprise > 0 || _irisContracted)
        {
            float scale = 1 - surprise * SurprisedIrisContraction;
            foreach (int iris in _irises)
            {
                var pose = _rig.GetBoneRest(iris);
                pose.Basis *= Basis.FromScale(new(scale, 1, scale));
                _rig.SetBonePose(iris, pose);
            }
            _irisContracted = surprise > 0;
        }

        if (_bothEyes is null && _leftEye is null && _rightEye is null)
        {
            var degrees = _baseFace.Expression.PhotoGazeDegrees;
            var gaze = Basis.FromEuler(new(-Mathf.DegToRad(degrees.Y), Mathf.DegToRad(degrees.X), 0));
            foreach (var eye in _eyes)
            {
                var pose = eye.Rest;
                pose.Basis = gaze * pose.Basis;
                _rig.SetBonePose(eye.Bone, pose);
            }
            return;
        }

        var both = _bothEyes?.Sample(frame).Rotation ?? Quaternion.Identity;
        var left = new Basis(MmdBodyMotion.ToSceneRotation(both * (_leftEye?.Sample(frame).Rotation ?? Quaternion.Identity)));
        var right = new Basis(MmdBodyMotion.ToSceneRotation(both * (_rightEye?.Sample(frame).Rotation ?? Quaternion.Identity)));
        foreach (var eye in _eyes)
        {
            var pose = eye.Rest;
            pose.Basis = eye.ParentAxes.Transposed() * (eye.Left ? left : right) * eye.ParentAxes * pose.Basis;
            _rig.SetBonePose(eye.Bone, pose);
        }
    }

    private static void Accumulate(BoundMorph[] tracks, Span<float> weights, float frame)
    {
        foreach (var morph in tracks)
            weights[(int)morph.Pose] += Mathf.Clamp(morph.Track.Sample(frame), 0, 1);
    }

    private static void Normalize(Span<float> weights, float strength)
    {
        float sum = 0;
        foreach (float weight in weights)
            sum += weight;

        float scale = strength / Math.Max(1, sum);
        if (scale != 1)
            for (int slot = 0; slot < weights.Length; slot++)
                weights[slot] *= scale;
    }
}
