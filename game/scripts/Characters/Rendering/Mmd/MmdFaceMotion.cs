using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using Godot;
using static AAReborn.Characters.Rendering.Shared.CharacterFaceAnimation.Side;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed unsafe class MmdFaceMotion
{
    private const float MaximumNativeOpenness = 9;
    private const float WideEyeExpansion = -.12f;
    private const string KawakazeModel = "江風";
    private const string TsumidangoMikuModel = "つみ式ミクさん";

    private const string BothEyes = "両目";
    private const string LeftEye = "左目";
    private const string RightEye = "右目";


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
    private readonly float[] _sampledWeights = new float[(int)Pose.ClosedMouth];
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
    private bool _sequenceMouth;
    private CharacterFaceEffects.MotionEffects.Weights _sampledEffects;
    private NativeMorph[] _lipTracks = [], _expressionTracks = [];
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
        _lipTracks = Array.ConvertAll(_lips, NativeTrack);

        return _lips.Length != 0;
    }

    internal bool BindExpression(MmdTrackLookup lookup)
    {
        _expressions = Bind(lookup, ExpressionMappings);
        _hasTongueCue = Array.Exists(_expressions, HasTongueCue);
        ExpressionLastFrame = LastFrame(_expressions);
        _expressionTracks = Array.ConvertAll(_expressions, NativeTrack);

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
        if (_lastIrisScale != 1)
        {
            _lastIrisScale = 1;

            foreach (IrisJoint iris in _irises)
                _rig.SetBonePose(iris.Bone, iris.Rest);
        }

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

    private static NativeMorph NativeTrack(BoundMorph morph) => new(morph.Track.View, morph.Pose, morph.Side);

    internal readonly record struct Frames(float Lips, float Expression, float Gaze);

    private static void SampleMorphs(BoundMorph[] tracks, float frame, NativeMorph* result, VmdMotion.Key<float>* keys)
    {
        for (int index = 0; index < tracks.Length; index++)
        {
            BoundMorph morph = tracks[index];
            keys[index] = new VmdMotion.Key<float>(0, 0, morph.Track.Sample(frame));
            result[index] = new NativeMorph(new VmdMotion.TrackView((nint)(keys + index), 1), morph.Pose, morph.Side);
        }
    }

    internal void Apply(Frames frames, bool reset = false, bool previewDefault = false)
    {
        // The native face pass has one clock. Supply single-key tracks only for morphs on a different clock.
        bool useLips = !previewDefault && frames.Lips >= 0;
        bool useExpression = !previewDefault && frames.Expression >= 0;
        bool useGaze = !previewDefault && frames.Gaze >= 0;
        bool hasGaze = useGaze && (_bothEyes is not null || _leftEye is not null || _rightEye is not null || _tongueBone is not null);
        float frame = hasGaze ? frames.Gaze : useExpression && _expressionTracks.Length > 0 ? frames.Expression : frames.Lips;
        int lipSamples = useLips && frames.Lips != frame ? _lipTracks.Length : 0;
        int expressionSamples = useExpression && frames.Expression != frame ? _expressionTracks.Length : 0;
        NativeMorph* sampled = stackalloc NativeMorph[lipSamples + expressionSamples];
        VmdMotion.Key<float>* keys = stackalloc VmdMotion.Key<float>[lipSamples + expressionSamples];

        if (lipSamples > 0)
            SampleMorphs(_lips, frames.Lips, sampled, keys);

        if (expressionSamples > 0)
            SampleMorphs(_expressions, frames.Expression, sampled + lipSamples, keys + lipSamples);

        float* samples = stackalloc float[(int)Pose.Count];
        var weights = new Span<float>(samples, (int)Pose.Count);
        Face face;

        fixed (NativeMorph* lips = _lipTracks, expressions = _expressionTracks)
        {
            fixed (EyeJoint* eyes = _eyes)
            {
                fixed (IrisJoint* irises = _irises)
                {
                    face = new Face
                    {
                        Rig = _rig.Handle,
                        Weights = samples,
                        Lips = lipSamples > 0 ? sampled : lips,
                        Expressions = expressionSamples > 0 ? sampled + lipSamples : expressions,
                        Eyes = eyes,
                        Irises = irises,
                        LipCount = useLips ? _lipTracks.Length : 0,
                        ExpressionCount = useExpression ? _expressionTracks.Length : 0,
                        EyeCount = _eyes.Length,
                        IrisCount = _irises.Length,
                        Both = !useGaze ? default : _bothEyes?.View ?? default,
                        Left = !useGaze ? default : _leftEye?.View ?? default,
                        Right = !useGaze ? default : _rightEye?.View ?? default,
                        TongueBone = !useGaze ? default : _tongueBone?.View ?? default,
                        Gaze = _baseGaze,
                        Scale = _translationScale,
                        IrisScale = _lastIrisScale,
                        BaseMouth = _baseFace.Expression.PhotoTongueSample ?? Math.Min(_baseFace.Mouth, MaximumNativeOpenness),
                        BaseTongue = _baseFace.Tongue,
                        BaseEye = _baseFace.LeftEye,
                        AuthoredTongue = (useExpression && _hasTongueCue) || (useGaze && _tongueBone is not null),
                        Reset = reset
                    };

                    VmdMotion.Native->Face(&face, frame);
                    GC.KeepAlive(this);
                }
            }
        }

        _lastIrisScale = face.IrisScale;

        if (_sequenceMouth)
        {
            _sequenceMouth = false;
            _tongue?.Select(_baseFace.Expression);
            _lastTongue = null;
        }

        if (_tongue is not null && (face.AuthoredTongue || face.KeyedMouth || _lastTongue.HasValue))
        {
            var vowel = new CharacterTongue.VowelPose(face.VowelWeight, face.TongueDrop, face.KeyedMouth);
            var state = new MouthState(face.Openness, face.Tongue, face.TongueBone.Count == 0 ? null : face.TongueMotion, vowel);

            if (_lastTongue != state)
            {
                _lastTongue = state;
                _tongue.Apply(state.Openness, state.Tongue, state.TongueMotion, state.Vowel);
            }
        }

        weights[..(int)Pose.ClosedMouth].CopyTo(_sampledWeights);
        _animation?.ApplyPalette(_sampledWeights);

        if (_brow >= 0 && _animation is not null)
            _rig.SetBonePose(_brow, _animation.GetBrowPose(face.EyeOpenness, _rig.GetBoneRest(_brow)));

        _sampledEffects = new CharacterFaceEffects.MotionEffects.Weights(weights[(int)Pose.Blush], weights[(int)Pose.BlushLines], weights[(int)Pose.Tears], weights[(int)Pose.HideHighlights]);
        _effects?.Apply(_baseFace.Expression, _sampledEffects);
    }

    internal readonly record struct Overrides(bool Gaze, bool Blush, bool Lines, bool Tears);

    internal void ApplySequence(PhotoFaceSettings face, CharacterFaceAnimation.SequenceChannels channels, Overrides keyed)
    {
        Span<float> weights = stackalloc float[(int)Pose.ClosedMouth];
        _sampledWeights.CopyTo(weights);

        if (keyed.Gaze)
        {
            Vector2 degrees = face.Expression.PhotoGazeDegrees;
            Basis gaze = Basis.FromEuler(new Vector3(-Mathf.DegToRad(degrees.Y), Mathf.DegToRad(degrees.X), 0));

            foreach (EyeJoint eye in _eyes)
                _rig.SetBonePose(eye.Bone, new Transform3D(gaze * eye.Rest.Basis, eye.Rest.Origin));
        }

        if (keyed.Blush || keyed.Lines || keyed.Tears)
        {
            var effects = _sampledEffects with
            {
                Blush = keyed.Blush ? 0 : _sampledEffects.Blush,
                BlushLines = keyed.Lines ? 0 : _sampledEffects.BlushLines,
                Tears = keyed.Tears ? 0 : _sampledEffects.Tears
            };
            _effects?.Apply(face.Expression, effects);
        }

        if (channels.Mouth)
        {
            _sequenceMouth = true;
            _tongue?.Select(face.Expression);
            _tongue?.Apply(face.Expression.PhotoTongueSample ?? Math.Min(face.Mouth, MaximumNativeOpenness), face.Tongue / MaximumNativeOpenness);
            weights[..(int)Pose.BlinkLeft].Clear();
            weights[(int)Pose.AuthoredLeftMouth] = 0;
            weights[(int)Pose.AuthoredRightMouth] = 0;
        }

        if (channels.LeftEye)
            ClearEye(weights, Pose.BlinkLeft);

        if (channels.RightEye)
            ClearEye(weights, Pose.BlinkRight);

        if (channels.Brows)
        {
            weights[(int)Pose.RaisedLeftBrow..(int)Pose.AuthoredLeftMouth].Clear();
            weights[(int)Pose.AuthoredLeftBrow..].Clear();
        }

        _animation?.ApplySequencePalette(weights, face, channels);

        static void ClearEye(Span<float> palette, Pose blink)
        {
            for (int pose = (int)blink; pose < (int)Pose.RaisedLeftBrow; pose += 2)
                palette[pose] = 0;

            palette[(int)(blink == Pose.BlinkLeft ? Pose.AuthoredLeftEye : Pose.AuthoredRightEye)] = 0;
        }
    }

    private readonly record struct NativeMorph(VmdMotion.TrackView Track, Pose Pose, CharacterFaceAnimation.Side Side);

    private struct Face
    {
        internal ulong Rig;
        internal float* Weights;
        internal NativeMorph* Lips;
        internal NativeMorph* Expressions;
        internal EyeJoint* Eyes;
        internal IrisJoint* Irises;
        internal int LipCount, ExpressionCount, EyeCount, IrisCount;
        internal VmdMotion.TrackView Both, Left, Right, TongueBone;
        internal Basis Gaze;
        internal float Scale, IrisScale, BaseMouth, BaseTongue, BaseEye;
        internal float VowelWeight, TongueDrop, Openness, Tongue, EyeOpenness;
        internal Transform3D TongueMotion;
        internal bool AuthoredTongue, Reset, KeyedMouth;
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
}