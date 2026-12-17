using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using Godot;
using static AAReborn.Characters.Rendering.Shared.CharacterFaceAnimation.Side;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed class MmdFaceMotion
{
    private const float MaximumNativeOpenness = 9;
    private const float VowelStrengthBoost = 0.5f;
    private const float SpreadVowelWidth = 0.35f;
    private const float OpenSmileTongueDrop = .65f;
    private const float WideEyeExpansion = -.12f;
    private const float IrisContraction = .2f;
    private const string KawakazeModel = "江風";
    private const string TsumidangoMikuModel = "つみ式ミクさん";

    private const string BothEyes = "両目";
    private const string LeftEye = "左目";
    private const string RightEye = "右目";

    private static readonly float[] VowelTongueDrop = [1.33f, .38f, .18f, .65f, 1, 1.33f, .38f, .28f, .65f, 1];

    private static readonly Mapping[] LipMappings = [new("あ", Pose.OpenA), new("い", Pose.SpreadI), new("う", Pose.RoundedU), new("え", Pose.OpenE), new("お", Pose.RoundedO), new("あ2", Pose.StrongA, "ああ"), new("い2", Pose.StrongI, "いー", "いい"), new("う2", Pose.StrongU), new("え2", Pose.StrongE, "えー"), new("お2", Pose.StrongO), new("ん", Pose.ClosedMouth), new("ワ", Pose.OpenSmile)];

    private static readonly Mapping[] ExpressionMappings =
    [
        new("まばたき", Pose.BlinkLeft, "瞬き", "瞬き両"),
        new("まばたき左", Pose.BlinkLeft, "左まばたき") { Side = Left },
        new("まばたき右", Pose.BlinkLeft, "右まばたき") { Side = Right },
        new("笑い", Pose.SmileLeft),
        new("なごみ", Pose.SmileLeft),
        new("にっこり", Pose.SmileLeft),
        new("ウィンク", Pose.SmileLeft, "ウインク", "ウィンク左") { Side = Left },
        new("ウィンク右", Pose.SmileLeft, "ウインク右") { Side = Right },
        new("ウィンク2", Pose.WinkLeft, "ウインク2", "ウィンク2左") { Side = Left },
        new("ウィンク2右", Pose.WinkLeft, "ウィンク右2", "ウインク右2") { Side = Right },
        new("じと目", Pose.HalfClosedLeft, "ジト目"),
        new("半目", Pose.HalfClosedLeft),
        new("半目左", Pose.HalfClosedLeft, "左半目") { Side = Left },
        new("半目右", Pose.HalfClosedLeft, "右半目") { Side = Right },
        new("キリッ", Pose.TenseLeft),
        new("こらっ", Pose.SquintLeft),
        new("はぅ", Pose.SmileLeft),
        new("見開き", Pose.WideLeft, "目見開き"),
        new("驚き", Pose.WideLeft),
        new("びっくり", Pose.Surprise),
        new("見開き左", Pose.WideLeft, "左目見開き") { Side = Left },
        new("見開き右", Pose.WideLeft, "右目見開き") { Side = Right },
        new("口角上げ", Pose.RaisedLeftCorner),
        new("口角下げ", Pose.LoweredLeftCorner),
        new("口角上げ左", Pose.RaisedLeftCorner, "左口角上げ") { Side = Left },
        new("口角上げ右", Pose.RaisedLeftCorner, "右口角上げ") { Side = Right },
        new("口角下げ左", Pose.LoweredLeftCorner, "左口角下げ") { Side = Left },
        new("口角下げ右", Pose.LoweredLeftCorner, "右口角下げ") { Side = Right },
        new("ワ", Pose.OpenSmile),
        new("にやり", Pose.Grin),
        new("にやり2", Pose.RaisedLeftCorner),
        new("口角広げ", Pose.MouthWide, "口広"),
        new("口すぼめ", Pose.Pursed),
        new("△", Pose.Angular, "▲"),
        new("ω", Pose.Cat),
        new("ω□", Pose.OpenCat),
        new("ぺろっ", Pose.TongueOut),
        new("てへぺろ", Pose.TongueOut),
        new("てへぺろ2", Pose.TongueOut),
        new("真面目", Pose.SeriousLeftBrow),
        new("真面目左", Pose.SeriousLeftBrow, "左眉真面目") { Side = Left },
        new("真面目右", Pose.SeriousLeftBrow, "右眉真面目") { Side = Right },
        new("困る", Pose.WorriedLeftBrow),
        new("困る左", Pose.WorriedLeftBrow, "左眉困り") { Side = Left },
        new("困る右", Pose.WorriedLeftBrow, "右眉困り") { Side = Right },
        new("にこり", Pose.SmilingLeftBrow),
        new("にこり左", Pose.SmilingLeftBrow, "左眉にこり") { Side = Left },
        new("にこり右", Pose.SmilingLeftBrow, "右眉にこり") { Side = Right },
        new("怒り", Pose.AngryLeftBrow),
        new("怒り左", Pose.AngryLeftBrow, "左眉怒り") { Side = Left },
        new("怒り右", Pose.AngryLeftBrow, "右眉怒り") { Side = Right },
        new("上", Pose.RaisedLeftBrow, "眉上げ"),
        new("上左", Pose.RaisedLeftBrow, "左眉上げ") { Side = Left },
        new("上右", Pose.RaisedLeftBrow, "右眉上げ") { Side = Right },
        new("下", Pose.LoweredLeftBrow, "眉下げ"),
        new("下左", Pose.LoweredLeftBrow, "左眉下げ") { Side = Left },
        new("下右", Pose.LoweredLeftBrow, "右眉下げ") { Side = Right },
        new("瞳小", Pose.SmallPupils),
        new("照れ", Pose.Blush, "赤面", "頬染め"),
        new("照れ2", Pose.BlushLines),
        new("涙", Pose.Tears),
        new("ハイライト消し", Pose.HideHighlights, "ﾊｲﾗｲﾄ消し")
    ];

    private readonly CharacterFaceAnimation? _animation;
    private readonly PhotoFaceSettings _baseFace;
    private readonly Basis _baseGaze;
    private readonly CharacterSkeleton _body;
    private readonly int _brow;
    private readonly CharacterFaceEffects.MotionEffects? _effects;
    private readonly EyeJoint[] _eyes;
    private readonly IrisJoint[] _irises;
    private readonly CharacterSkeleton _rig;
    private readonly CharacterTongue? _tongue;
    private VmdMotion.Track? _bothEyes, _leftEye, _rightEye, _tongueBone;
    private bool _hasTongueCue;
    private float _lastIrisScale = 1;
    private MouthState? _lastTongue;
    private BoundMorph[] _lips = [], _expressions = [];
    private float _translationScale;

    internal MmdFaceMotion(CharacterSkeleton rig, CharacterFaceAnimation? animation, PhotoFaceSettings baseFace, CharacterModel.MotionRig motionRig)
    {
        _baseFace = baseFace;
        _rig = rig;
        _animation = animation;
        _body = motionRig.Body;
        _tongue = motionRig.Tongue;
        _effects = motionRig.FaceEffects;
        animation?.FinishPalette();
        _brow = rig.FindBone(CharacterAppearanceMotion.BrowBone);
        Vector2 degrees = baseFace.Expression.PhotoGazeDegrees;
        _baseGaze = Basis.FromEuler(new Vector3(-Mathf.DegToRad(degrees.Y), Mathf.DegToRad(degrees.X), 0));
        var eyes = new List<EyeJoint>(4);
        var irises = new List<IrisJoint>(8);

        for (int bone = 0, count = rig.GetBoneCount(); bone < count; bone++)
        {
            string name = rig.GetBoneName(bone);
            bool left = name.EndsWith("_N_kansokuL", StringComparison.Ordinal) || name.EndsWith("_N_sisenL", StringComparison.Ordinal);

            if (left || name.EndsWith("_N_kansokuR", StringComparison.Ordinal) || name.EndsWith("_N_sisenR", StringComparison.Ordinal))
            {
                int parent = rig.GetBoneParent(bone);
                Basis basis = parent < 0 ? Basis.Identity : rig.GetBoneGlobalRest(parent).Basis;
                eyes.Add(new EyeJoint(bone, left, rig.GetBoneRest(bone), basis.Orthonormalized()) { TranslationAxes = basis.Inverse() });
            }
            else if (name.AsSpan() is [.., '_', 'O', '_', 'm', 'e', 'L' or 'R', >= '0' and <= '3'])
            {
                irises.Add(new IrisJoint(bone, rig.GetBoneRest(bone)));
            }
        }

        _eyes = [.. eyes];
        _irises = [.. irises];
    }

    internal int LipLastFrame { get; private set; }
    internal int ExpressionLastFrame { get; private set; }
    internal int GazeLastFrame { get; private set; }

    internal static bool IsKnownLip(string name) => ContainsMapping(LipMappings, MmdTrackLookup.Normalize(name));

    internal static bool IsKnownExpression(string name)
    {
        string normalized = MmdTrackLookup.Normalize(name);

        return ContainsMapping(ExpressionMappings, normalized) || normalized is "前" or "後" or "眉頭左" or "眉頭右" or "口横" or "口左" or "口右" or "歯無し上" or "歯無し下" or "歯消し" or "星目" or "しいたけ" or "はぁと" or "ハート目" or "グルグル目" or "青ざめ" or "がーん" or "顔影消し";
    }

    internal static bool IsKnownGaze(string name) => MmdTrackLookup.Normalize(name) is BothEyes or LeftEye or RightEye or "eyes" or "eye_L" or "eye_R" or "eye.L" or "eye.R" or "あご" or "顎" or "jaw" or "舌" or "舌1" or "tongue" or "tongue1";

    private static bool ContainsMapping(Mapping[] mappings, string name)
    {
        foreach (Mapping mapping in mappings)
        {
            if (name == mapping.Name || name == mapping.Alias || name == mapping.Alternate)
                return true;
        }

        return false;
    }

    internal static CharacterFaceAnimation.Shape[] Palette(PhotoFaceSettings face)
    {
        const CharacterMorphChannel mouth = CharacterMorphChannel.Mouth;
        const CharacterMorphChannel eyes = CharacterMorphChannel.Eyes;
        const CharacterMorphChannel brows = CharacterMorphChannel.Brows;
        const int openMouth = 5;
        const int spreadMouth = 14;
        const int pursedMouth = 10;
        const int smileMouth = 1;
        const int roundedMouth = 9;

        return
        [
            new CharacterFaceAnimation.Shape(mouth, openMouth, 8),
            new CharacterFaceAnimation.Shape(mouth, spreadMouth, 5),
            new CharacterFaceAnimation.Shape(mouth, pursedMouth, 3),
            new CharacterFaceAnimation.Shape(mouth, smileMouth, 6),
            new CharacterFaceAnimation.Shape(mouth, roundedMouth, 7.5f),
            new CharacterFaceAnimation.Shape(mouth, openMouth, 9),
            new CharacterFaceAnimation.Shape(mouth, spreadMouth, 7),
            new CharacterFaceAnimation.Shape(mouth, pursedMouth, 5),
            new CharacterFaceAnimation.Shape(mouth, smileMouth, 7),
            new CharacterFaceAnimation.Shape(mouth, roundedMouth, 9),
            new CharacterFaceAnimation.Shape(mouth, 11, 8),
            new CharacterFaceAnimation.Shape(mouth, 1, 2),
            new CharacterFaceAnimation.Shape(mouth, 14, 0),
            new CharacterFaceAnimation.Shape(mouth, 10, 2),
            new CharacterFaceAnimation.Shape(mouth, 8, 4),
            new CharacterFaceAnimation.Shape(mouth, 4, 0),
            new CharacterFaceAnimation.Shape(mouth, 4, 5),
            new CharacterFaceAnimation.Shape(mouth, 5, 4),
            new CharacterFaceAnimation.Shape(mouth, 1, 0, Left),
            new CharacterFaceAnimation.Shape(mouth, 1, 0, Right),
            new CharacterFaceAnimation.Shape(mouth, 2, 0, Left),
            new CharacterFaceAnimation.Shape(mouth, 2, 0, Right),
            new CharacterFaceAnimation.Shape(eyes, 0, 0, Left),
            new CharacterFaceAnimation.Shape(eyes, 0, 0, Right),
            new CharacterFaceAnimation.Shape(eyes, 2, 0, Left),
            new CharacterFaceAnimation.Shape(eyes, 2, 0, Right),
            new CharacterFaceAnimation.Shape(eyes, 4, 9, Left),
            new CharacterFaceAnimation.Shape(eyes, 5, 9, Right),
            new CharacterFaceAnimation.Shape(eyes, 3, 5, Left),
            new CharacterFaceAnimation.Shape(eyes, 3, 5, Right),
            new CharacterFaceAnimation.Shape(eyes, 3, 7, Left),
            new CharacterFaceAnimation.Shape(eyes, 3, 7, Right),
            new CharacterFaceAnimation.Shape(eyes, 3, 3, Left),
            new CharacterFaceAnimation.Shape(eyes, 3, 3, Right),
            new CharacterFaceAnimation.Shape(eyes, 0, 0, Left) { Amount = WideEyeExpansion },
            new CharacterFaceAnimation.Shape(eyes, 0, 0, Right) { Amount = WideEyeExpansion },
            new CharacterFaceAnimation.Shape(brows, 2, 9, Left),
            new CharacterFaceAnimation.Shape(brows, 2, 9, Right),
            new CharacterFaceAnimation.Shape(brows, 1, 9, Left),
            new CharacterFaceAnimation.Shape(brows, 1, 9, Right),
            new CharacterFaceAnimation.Shape(brows, 4, 9, Left),
            new CharacterFaceAnimation.Shape(brows, 4, 9, Right),
            new CharacterFaceAnimation.Shape(brows, 6, 9, Left),
            new CharacterFaceAnimation.Shape(brows, 6, 9, Right),
            new CharacterFaceAnimation.Shape(brows, 5, 9, Left),
            new CharacterFaceAnimation.Shape(brows, 5, 9, Right),
            new CharacterFaceAnimation.Shape(brows, 3, 9, Left),
            new CharacterFaceAnimation.Shape(brows, 3, 9, Right),
            new CharacterFaceAnimation.Shape(mouth, face.Expression.Mouth, face.Mouth, Left),
            new CharacterFaceAnimation.Shape(mouth, face.Expression.Mouth, face.Mouth, Right),
            new CharacterFaceAnimation.Shape(eyes, face.Expression.Eyes, face.LeftEye, Left),
            new CharacterFaceAnimation.Shape(eyes, face.Expression.Eyes, face.RightEye, Right),
            new CharacterFaceAnimation.Shape(brows, face.Expression.Brow, face.LeftEye, Left),
            new CharacterFaceAnimation.Shape(brows, face.Expression.Brow, face.LeftEye, Right)
        ];
    }

    private BoundMorph[] Bind(MmdTrackLookup lookup, Mapping[] mappings)
    {
        var bound = new List<BoundMorph>(mappings.Length);

        foreach (Mapping mapping in mappings)
        {
            Pose pose = mapping.Pose;
            CharacterFaceAnimation.Side side = mapping.Side;

            // Kawakaze's alternate wink names use the opposite side in the source model.
            if (lookup.ModelName == KawakazeModel && pose == Pose.WinkLeft)
                side = side == Left ? Right : Left;

            if (lookup.ModelName == TsumidangoMikuModel && mapping.Name == "にっこり")
                pose = Pose.Grin;

            if (Supports(pose, side) && lookup.Morph(mapping.Name, mapping.Alias, mapping.Alternate) is { } track)
                bound.Add(new BoundMorph(track, pose, side));
        }

        return [.. bound];
    }

    private bool HasShape(Pose pose) => _animation?.HasShape((int)pose) == true;

    private bool Supports(Pose pose, CharacterFaceAnimation.Side side)
    {
        if (IsPair(pose))
            return (side != Right && HasShape(pose)) || (side != Left && HasShape(pose + 1));

        return pose switch
        {
            Pose.ClosedMouth => HasShape(Pose.OpenA) || HasShape(Pose.SpreadI),
            Pose.TongueOut => _tongue is not null && HasShape(Pose.TongueMouth),
            Pose.Surprise => _irises.Length != 0 || HasShape(Pose.WideLeft) || HasShape(Pose.RaisedLeftBrow),
            Pose.SmallPupils => _irises.Length != 0,
            Pose.Blush => _effects?.HasBlush == true,
            Pose.BlushLines => _effects?.HasBlushLines == true,
            Pose.Tears => _effects?.HasTears == true,
            Pose.HideHighlights => _effects?.HasHighlights == true,
            _ => HasShape(pose)
        };
    }

    private static bool IsPair(Pose pose) => pose is >= Pose.RaisedLeftCorner and <= Pose.AngryLeftBrow;

    internal bool BindLip(MmdTrackLookup lookup)
    {
        _lips = Bind(lookup, LipMappings);
        LipLastFrame = LastFrame(_lips);

        return _lips.Length != 0;
    }

    internal bool BindExpression(MmdTrackLookup lookup)
    {
        _expressions = Bind(lookup, ExpressionMappings);
        _hasTongueCue = Array.Exists(_expressions, HasTongueCue);
        ExpressionLastFrame = LastFrame(_expressions);

        return _expressions.Length != 0;
    }

    private static bool HasTongueCue(BoundMorph morph)
    {
        if (morph.Pose != Pose.TongueOut)
            return false;

        foreach (VmdMotion.Key<float> key in morph.Track.Keys)
        {
            if (key.Sample > 0)
                return true;
        }

        return false;
    }

    internal bool BindGaze(MmdTrackLookup lookup)
    {
        if (_eyes.Length != 0)
            _bothEyes = lookup.Bone(BothEyes, "eyes");

        if (_eyes.Any(static eye => eye.Left))
            _leftEye = lookup.Bone(LeftEye, "eye_L", "eye.L");

        if (_eyes.Any(static eye => !eye.Left))
            _rightEye = lookup.Bone(RightEye, "eye_R", "eye.R");

        if (_tongue?.SupportsMotion == true)
            _tongueBone = lookup.Bone("舌", "tongue");

        if (_bothEyes is null && _leftEye is null && _rightEye is null && _tongueBone is null)
            return false;

        _translationScale = MmdBodyMotion.TranslationScale(_body);
        GazeLastFrame = Math.Max(Math.Max(_bothEyes?.LastFrame ?? 0, _tongueBone?.LastFrame ?? 0), Math.Max(_leftEye?.LastFrame ?? 0, _rightEye?.LastFrame ?? 0));

        return true;
    }

    internal void Release()
    {
        ApplyIris(1);
        _effects?.Apply(_baseFace.Expression, default);

        if (_lastTongue.HasValue)
            _tongue?.Apply(_baseFace.Expression.PhotoTongueSample ?? Math.Min(_baseFace.Mouth, MaximumNativeOpenness), _baseFace.Tongue / MaximumNativeOpenness);
    }

    private static int LastFrame(BoundMorph[] tracks)
    {
        var last = 0;

        foreach (BoundMorph track in tracks)
            last = Math.Max(last, track.Track.LastFrame);

        return last;
    }

    internal void Apply(float frame, bool reset = false, bool previewDefault = false)
    {
        Span<float> weights = stackalloc float[(int)Pose.Count];
        weights.Clear();

        if (!previewDefault)
        {
            Accumulate(_lips, weights, frame);
            Accumulate(_expressions, weights, frame);
        }

        float surprise = weights[(int)Pose.Surprise];

        if (surprise > 0)
        {
            weights[(int)Pose.RaisedLeftBrow] = Math.Max(weights[(int)Pose.RaisedLeftBrow], surprise);
            weights[(int)Pose.RaisedRightBrow] = Math.Max(weights[(int)Pose.RaisedRightBrow], surprise);
            weights[(int)Pose.WideLeft] = Math.Max(weights[(int)Pose.WideLeft], surprise);
            weights[(int)Pose.WideRight] = Math.Max(weights[(int)Pose.WideRight], surprise);
        }

        ApplyMouth(weights, frame, previewDefault);
        float leftClosed = ComposeEyelid(weights, 0);
        float rightClosed = ComposeEyelid(weights, 1);
        ComposeBrow(weights, 0);
        ComposeBrow(weights, 1);
        _animation?.ApplyPalette(weights[..(int)Pose.ClosedMouth]);

        if (_brow >= 0 && _animation is not null)
        {
            float openness = _baseFace.LeftEye * (1 - Math.Min(leftClosed, rightClosed));
            _rig.SetBonePose(_brow, _animation.GetBrowPose(openness, _rig.GetBoneRest(_brow)));
        }

        ApplyIris((1 - surprise * IrisContraction) * (1 - weights[(int)Pose.SmallPupils] * IrisContraction), reset);
        _effects?.Apply(_baseFace.Expression, new CharacterFaceEffects.MotionEffects.Weights(weights[(int)Pose.Blush], weights[(int)Pose.BlushLines], weights[(int)Pose.Tears], weights[(int)Pose.HideHighlights]));
        ApplyGaze(frame, previewDefault);
    }

    private void ApplyMouth(Span<float> weights, float frame, bool previewDefault)
    {
        float closed = weights[(int)Pose.ClosedMouth];
        Span<float> vowels = weights[(int)Pose.OpenA..(int)Pose.OpenSmile];
        float vowelLimit = 1 - closed;
        float vowelStrength = Normalize(vowels, vowelLimit);

        if (vowelStrength > 0f && vowelStrength < vowelLimit)
        {
            // DEVIATION: MMD uses the sampled weights directly; give partial vowel shapes more travel on the AA2 face.
            float scale = 1 + VowelStrengthBoost * (vowelLimit - vowelStrength);

            foreach (ref float vowel in vowels)
                vowel *= scale;

            vowelStrength *= scale;
        }

        float tongue = weights[(int)Pose.TongueOut];
        weights[(int)Pose.TongueMouth] = tongue * (1 - vowelStrength);
        float expression = Normalize(weights[(int)Pose.OpenSmile..(int)Pose.RaisedLeftCorner], 1);
        // The native width shape exposes the upper teeth on spread vowels without widening rounded vowels.
        float spreadVowels = weights[(int)Pose.SpreadI] + weights[(int)Pose.StrongI];
        float addedWidth = Mathf.Min(spreadVowels * SpreadVowelWidth, Mathf.Min(vowelLimit - vowelStrength, 1 - expression));
        weights[(int)Pose.MouthWide] = Mathf.Max(weights[(int)Pose.MouthWide], addedWidth);

        float leftCorners = Normalize(weights[(int)Pose.RaisedLeftCorner..(int)Pose.BlinkLeft], 1, 2);
        float rightCorners = Normalize(weights[(int)Pose.RaisedRightCorner..(int)Pose.BlinkLeft], 1, 2);
        bool keyedMouth = closed > 0 || vowelStrength > 0 || expression > 0 || leftCorners > 0 || rightCorners > 0;
        weights[(int)Pose.AuthoredLeftMouth] = weights[(int)Pose.AuthoredRightMouth] = keyedMouth ? 0 : 1;

        if (_tongue is null)
            return;

        bool authoredTongue = !previewDefault && (_hasTongueCue || _tongueBone is not null);
        float vowelWeight = authoredTongue ? 0 : Math.Max(vowelStrength, weights[(int)Pose.OpenSmile] * vowelLimit);

        if (!authoredTongue && !keyedMouth && !_lastTongue.HasValue)
            return;

        float tongueDrop = 0;

        if (vowelWeight > 0)
        {
            for (var index = 0; index < vowels.Length; index++)
                tongueDrop += vowels[index] * VowelTongueDrop[index];

            tongueDrop = Math.Min(1, Math.Max(tongueDrop, weights[(int)Pose.OpenSmile] * vowelLimit * OpenSmileTongueDrop));
        }

        var vowelPose = new CharacterTongue.VowelPose(vowelWeight, tongueDrop, keyedMouth);
        float authoredMouth = keyedMouth ? 0 : _baseFace.Expression.PhotoTongueSample ?? Math.Min(_baseFace.Mouth, MaximumNativeOpenness);
        float mouth = authoredTongue ? Mathf.Lerp(authoredMouth, MaximumNativeOpenness, vowelStrength) : authoredMouth;
        Transform3D? motion = !previewDefault && _tongueBone?.Sample(frame) is { } authored ? new Transform3D(new Basis(MmdBodyMotion.ToSceneRotation(authored.Rotation)), MmdBodyMotion.ToScenePosition(authored.Position) * _translationScale) : null;
        var state = new MouthState(Mathf.Lerp(mouth, Math.Max(mouth, MaximumNativeOpenness * .5f), tongue), keyedMouth ? tongue : _baseFace.Tongue / MaximumNativeOpenness, motion, vowelPose);

        if (_lastTongue == state)
            return;

        _lastTongue = state;
        _tongue.Apply(state.Openness, state.Tongue, state.TongueMotion, state.Vowel);
    }

    private static float ComposeEyelid(Span<float> weights, int side)
    {
        float blink = weights[(int)Pose.BlinkLeft + side];
        float expression = Normalize(weights[((int)Pose.SmileLeft + side)..(int)Pose.RaisedLeftBrow], 1 - blink, 2);
        weights[(int)Pose.AuthoredLeftEye + side] = blink + expression > 0 ? 0 : 1;

        return blink + weights[(int)Pose.SmileLeft + side] + weights[(int)Pose.WinkLeft + side];
    }

    private static void ComposeBrow(Span<float> weights, int side)
    {
        float expression = Normalize(weights[((int)Pose.RaisedLeftBrow + side)..(int)Pose.AuthoredLeftMouth], 1, 2);
        weights[(int)Pose.AuthoredLeftBrow + side] = expression > 0 ? 0 : 1;
    }

    private void ApplyIris(float scale, bool reset = false)
    {
        if (_lastIrisScale == scale && (!reset || scale == 1))
            return;

        _lastIrisScale = scale;

        foreach (IrisJoint iris in _irises)
        {
            Transform3D pose = iris.Rest;
            pose.Basis *= Basis.FromScale(new Vector3(scale, 1, scale));
            _rig.SetBonePose(iris.Bone, pose);
        }
    }

    private void ApplyGaze(float frame, bool previewDefault)
    {
        if (previewDefault || (_bothEyes is null && _leftEye is null && _rightEye is null))
        {
            foreach (EyeJoint eye in _eyes)
            {
                Transform3D pose = eye.Rest;
                pose.Basis = _baseGaze * pose.Basis;
                _rig.SetBonePose(eye.Bone, pose);
            }

            return;
        }

        VmdMotion.BonePose both = _bothEyes?.Sample(frame) ?? new VmdMotion.BonePose(Vector3.Zero, Quaternion.Identity);
        EyeMotion left = EyePose(both, _leftEye?.Sample(frame));
        EyeMotion right = EyePose(both, _rightEye?.Sample(frame));

        foreach (EyeJoint eye in _eyes)
        {
            Transform3D pose = eye.Rest;
            EyeMotion motion = eye.Left ? left : right;
            pose.Origin += eye.TranslationAxes * motion.Offset;
            pose.Basis = eye.ParentInverse * motion.Rotation * eye.ParentAxes * pose.Basis;
            _rig.SetBonePose(eye.Bone, pose);
        }
    }

    private EyeMotion EyePose(VmdMotion.BonePose both, VmdMotion.BonePose? individual)
    {
        Vector3 position = MmdBodyMotion.ToScenePosition(both.Position + (individual?.Position ?? Vector3.Zero)) * _translationScale;
        Quaternion rotation = MmdBodyMotion.ToSceneRotation(both.Rotation * (individual?.Rotation ?? Quaternion.Identity));

        return new EyeMotion(position, new Basis(rotation));
    }

    private static void Accumulate(BoundMorph[] tracks, Span<float> weights, float frame)
    {
        foreach (BoundMorph morph in tracks)
        {
            float sample = Mathf.Clamp(morph.Track.Sample(frame), 0, 1);
            var slot = (int)morph.Pose;

            if (morph.Side != Right)
                weights[slot] = Math.Max(weights[slot], sample);

            if (morph.Side != Left && IsPair(morph.Pose))
                weights[slot + 1] = Math.Max(weights[slot + 1], sample);
        }
    }

    private static float Normalize(Span<float> weights, float strength, int stride = 1)
    {
        float sum = 0;

        for (var slot = 0; slot < weights.Length; slot += stride)
            sum += weights[slot];

        float scale = strength / Math.Max(1, sum);

        if (scale != 1)
            for (var slot = 0; slot < weights.Length; slot += stride)
                weights[slot] *= scale;

        return sum * scale;
    }

    private enum Pose
    {
        OpenA,
        SpreadI,
        RoundedU,
        OpenE,
        RoundedO,
        StrongA,
        StrongI,
        StrongU,
        StrongE,
        StrongO,
        OpenSmile,
        Grin,
        MouthWide,
        Pursed,
        Angular,
        Cat,
        OpenCat,
        TongueMouth,
        RaisedLeftCorner,
        RaisedRightCorner,
        LoweredLeftCorner,
        LoweredRightCorner,
        BlinkLeft,
        BlinkRight,
        SmileLeft,
        SmileRight,
        WinkLeft,
        WinkRight,
        HalfClosedLeft,
        HalfClosedRight,
        TenseLeft,
        TenseRight,
        SquintLeft,
        SquintRight,
        WideLeft,
        WideRight,
        RaisedLeftBrow,
        RaisedRightBrow,
        LoweredLeftBrow,
        LoweredRightBrow,
        SeriousLeftBrow,
        SeriousRightBrow,
        WorriedLeftBrow,
        WorriedRightBrow,
        SmilingLeftBrow,
        SmilingRightBrow,
        AngryLeftBrow,
        AngryRightBrow,
        AuthoredLeftMouth,
        AuthoredRightMouth,
        AuthoredLeftEye,
        AuthoredRightEye,
        AuthoredLeftBrow,
        AuthoredRightBrow,
        ClosedMouth,
        TongueOut,
        Surprise,
        SmallPupils,
        Blush,
        BlushLines,
        Tears,
        HideHighlights,
        Count
    }

    private readonly record struct Mapping(string Name, Pose Pose, string? Alias = null, string? Alternate = null)
    {
        internal CharacterFaceAnimation.Side Side { get; init; }
    }

    private readonly record struct BoundMorph(VmdMotion.MorphTrack Track, Pose Pose, CharacterFaceAnimation.Side Side);

    private readonly record struct EyeJoint(int Bone, bool Left, Transform3D Rest, Basis ParentAxes)
    {
        internal Basis ParentInverse { get; } = ParentAxes.Transposed();
        internal required Basis TranslationAxes { get; init; }
    }

    private readonly record struct IrisJoint(int Bone, Transform3D Rest);
    private readonly record struct MouthState(float Openness, float Tongue, Transform3D? TongueMotion, CharacterTongue.VowelPose Vowel);
    private readonly record struct EyeMotion(Vector3 Offset, Basis Rotation);
}