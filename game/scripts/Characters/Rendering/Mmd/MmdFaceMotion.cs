using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Mmd;
using Godot;
using static AAReborn.Characters.Rendering.Shared.CharacterFaceAnimation.Side;

namespace AAReborn.Characters.Rendering.Mmd;

internal sealed unsafe class MmdFaceMotion
{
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
        new("まばたき左", Pose.BlinkLeft, "左まばたき")
        {
            Side = Left
        },
        new("まばたき右", Pose.BlinkLeft, "右まばたき")
        {
            Side = Right
        },
        new("笑い", Pose.SmileLeft),
        new("なごみ", Pose.SmileLeft),
        new("にっこり", Pose.SmileLeft),
        new("ウィンク", Pose.SmileLeft, "ウインク", "ウィンク左")
        {
            Side = Left
        },
        new("ウィンク右", Pose.SmileLeft, "ウインク右")
        {
            Side = Right
        },
        new("ウィンク2", Pose.WinkLeft, "ウインク2", "ウィンク2左")
        {
            Side = Left
        },
        new("ウィンク2右", Pose.WinkLeft, "ウィンク右2", "ウインク右2")
        {
            Side = Right
        },
        new("じと目", Pose.HalfClosedLeft, "ジト目"),
        new("半目", Pose.HalfClosedLeft),
        new("半目左", Pose.HalfClosedLeft, "左半目")
        {
            Side = Left
        },
        new("半目右", Pose.HalfClosedLeft, "右半目")
        {
            Side = Right
        },
        new("キリッ", Pose.TenseLeft),
        new("こらっ", Pose.SquintLeft),
        new("はぅ", Pose.SmileLeft),
        new("見開き", Pose.WideLeft, "目見開き"),
        new("驚き", Pose.WideLeft),
        new("びっくり", Pose.Surprise),
        new("見開き左", Pose.WideLeft, "左目見開き")
        {
            Side = Left
        },
        new("見開き右", Pose.WideLeft, "右目見開き")
        {
            Side = Right
        },
        new("口角上げ", Pose.RaisedLeftCorner),
        new("口角下げ", Pose.LoweredLeftCorner),
        new("口角上げ左", Pose.RaisedLeftCorner, "左口角上げ")
        {
            Side = Left
        },
        new("口角上げ右", Pose.RaisedLeftCorner, "右口角上げ")
        {
            Side = Right
        },
        new("口角下げ左", Pose.LoweredLeftCorner, "左口角下げ")
        {
            Side = Left
        },
        new("口角下げ右", Pose.LoweredLeftCorner, "右口角下げ")
        {
            Side = Right
        },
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
        new("真面目左", Pose.SeriousLeftBrow, "左眉真面目")
        {
            Side = Left
        },
        new("真面目右", Pose.SeriousLeftBrow, "右眉真面目")
        {
            Side = Right
        },
        new("困る", Pose.WorriedLeftBrow),
        new("困る左", Pose.WorriedLeftBrow, "左眉困り")
        {
            Side = Left
        },
        new("困る右", Pose.WorriedLeftBrow, "右眉困り")
        {
            Side = Right
        },
        new("にこり", Pose.SmilingLeftBrow),
        new("にこり左", Pose.SmilingLeftBrow, "左眉にこり")
        {
            Side = Left
        },
        new("にこり右", Pose.SmilingLeftBrow, "右眉にこり")
        {
            Side = Right
        },
        new("怒り", Pose.AngryLeftBrow),
        new("怒り左", Pose.AngryLeftBrow, "左眉怒り")
        {
            Side = Left
        },
        new("怒り右", Pose.AngryLeftBrow, "右眉怒り")
        {
            Side = Right
        },
        new("上", Pose.RaisedLeftBrow, "眉上げ"),
        new("上左", Pose.RaisedLeftBrow, "左眉上げ")
        {
            Side = Left
        },
        new("上右", Pose.RaisedLeftBrow, "右眉上げ")
        {
            Side = Right
        },
        new("下", Pose.LoweredLeftBrow, "眉下げ"),
        new("下左", Pose.LoweredLeftBrow, "左眉下げ")
        {
            Side = Left
        },
        new("下右", Pose.LoweredLeftBrow, "右眉下げ")
        {
            Side = Right
        },
        new("瞳小", Pose.SmallPupils),
        new("照れ", Pose.Blush, "赤面", "頬染め"),
        new("照れ2", Pose.BlushLines),
        new("涙", Pose.Tears),
        new("ハイライト消し", Pose.HideHighlights, "ﾊｲﾗｲﾄ消し")
    ];

    private readonly CharacterFaceAnimation? _animation;
    private readonly PhotoFaceSettings _baseFace;
    private readonly NativeFace.EyeRotations _baseGaze;
    private readonly NativeFace.PhotoMouth _baseMouth;
    private readonly CharacterSkeleton _body;
    private readonly int _brow;
    private readonly CharacterFaceEffects.MotionEffects? _effects;
    private readonly EyeJoint[] _eyes;
    private readonly IrisJoint[] _irises;
    private readonly CharacterSkeleton _rig;
    private readonly CharacterTongue? _tongue;
    private VmdMotion.Track? _bothEyes, _leftEye, _rightEye, _tongueBone;
    private bool _hasTongueCue;
    private NativeMorph[] _lipTracks = [], _expressionTracks = [];
    private BoundMorph[] _lips = [], _expressions = [];

    private FacePlayback _playback = new()
    {
        IrisScale = 1
    };

    private float _translationScale;
    private MorphWeights _weights;

    internal MmdFaceMotion(CharacterSkeleton rig, CharacterFaceAnimation? animation, PhotoFaceSettings baseFace, CharacterModel.MotionRig motionRig)
    {
        _baseFace = baseFace;
        _rig = rig;
        _animation = animation;
        _body = motionRig.Body;
        _tongue = motionRig.Tongue;
        _effects = motionRig.FaceEffects;
        _brow = rig.FindBone(CharacterAppearanceMotion.BrowBone);
        _baseMouth = NativeFace.ResolveMouth(baseFace.Mouth, baseFace.Tongue, baseFace.Expression.PhotoTongueSample);
        var eyes = new List<EyeJoint>(4);
        var irises = new List<IrisJoint>(8);

        for (int bone = 0, count = rig.GetBoneCount(); bone < count; bone++)
        {
            string name = rig.GetBoneName(bone);

            if (GazeSide(name) is { } side)
                eyes.Add(new EyeJoint
                {
                    Bone = bone,
                    Left = side == Left
                });
            else if (CharacterConversationFace.ExpressionKind(name) == CharacterConversationFace.ExpressionBoneKind.Eye)
                irises.Add(new IrisJoint(bone, default));
        }

        _eyes = [.. eyes];
        _irises = [.. irises];
        NativeFace.EyeRotations gaze;

        fixed (EyeJoint* joints = _eyes)
        {
            fixed (IrisJoint* pupils = _irises)
            {
                var binding = new VmdMotion.EyeBinding(rig.Handle, (nint)joints, (nint)pupils, _eyes.Length, _irises.Length);
                VmdMotion.Native->BindEyes(binding, baseFace.Expression.PhotoGaze, &gaze);
            }
        }

        _baseGaze = gaze;
    }

    internal int LipLastFrame { get; private set; }
    internal int ExpressionLastFrame { get; private set; }
    internal int GazeLastFrame { get; private set; }

    internal bool UsesPalette => _lipTracks.Length != 0 || _expressionTracks.Length != 0;

    internal static CharacterFaceAnimation.Side? GazeSide(string name)
    {
        if (name.EndsWith("_N_kansokuL", StringComparison.Ordinal) || name.EndsWith("_N_sisenL", StringComparison.Ordinal))
            return Left;

        if (name.EndsWith("_N_kansokuR", StringComparison.Ordinal) || name.EndsWith("_N_sisenR", StringComparison.Ordinal))
            return Right;

        return null;
    }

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

    internal static CharacterFaceAnimation.Shape[] Palette(AuthoredShapes face)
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
            CharacterFaceAnimation.OpenVowel,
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
            CharacterFaceAnimation.Smile with
            {
                Side = Left
            },
            CharacterFaceAnimation.Smile with
            {
                Side = Right
            },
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
            CharacterFaceAnimation.Squint with
            {
                Side = Left
            },
            CharacterFaceAnimation.Squint with
            {
                Side = Right
            },
            new CharacterFaceAnimation.Shape(eyes, 0, 0, Left)
            {
                Amount = WideEyeExpansion
            },
            new CharacterFaceAnimation.Shape(eyes, 0, 0, Right)
            {
                Amount = WideEyeExpansion
            },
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
            new CharacterFaceAnimation.Shape(mouth, face.Mouth, face.Opening, Left),
            new CharacterFaceAnimation.Shape(mouth, face.Mouth, face.Opening, Right),
            new CharacterFaceAnimation.Shape(eyes, face.Eyes, face.LeftEye, Left),
            new CharacterFaceAnimation.Shape(eyes, face.Eyes, face.RightEye, Right),
            new CharacterFaceAnimation.Shape(brows, face.Brow, face.BrowOpening, Left),
            new CharacterFaceAnimation.Shape(brows, face.Brow, face.BrowOpening, Right)
        ];
    }

    private BoundMorph[] Bind(MmdTrackLookup lookup, Mapping[] mappings)
    {
        if (!lookup.HasMorphs)
            return [];

        _animation?.PreparePalette(new AuthoredShapes(_baseFace));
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

    internal void Release(bool restorePhoto = true)
    {
        int restore;

        fixed (IrisJoint* irises = _irises)
        {
            fixed (FacePlayback* playback = &_playback)
            {
                restore = VmdMotion.Native->ReleaseFace(_rig.Handle, irises, _irises.Length, playback);
            }
        }

        if (restorePhoto)
        {
            _animation?.UsePalette(false);
            _effects?.Apply(_baseFace.Expression, default);
        }

        if (restore != 0 && _tongue is not null)
        {
            _tongue.Select(_baseFace.Expression);
            _tongue.Apply(_baseMouth.Openness, _baseMouth.Extension);
        }
    }

    private static int LastFrame(BoundMorph[] tracks)
    {
        var last = 0;

        foreach (BoundMorph track in tracks)
            last = Math.Max(last, track.Track.LastFrame);

        return last;
    }

    private static NativeMorph NativeTrack(BoundMorph morph) => new(morph.Track.View, morph.Pose, morph.Side);

    internal Blend CaptureBlend()
    {
        ReadOnlySpan<float> weights = _weights;

        return new Blend(new AuthoredShapes(_baseFace), weights.ToArray());
    }

    internal PhotoFaceSettings InspectorFace(PhotoFaceSettings face)
    {
        ReadOnlySpan<float> weights = _weights;
        CharacterFaceExpression expression = face.Expression;

        if (_eyes.Length > 0 && (_bothEyes is not null || _leftEye is not null || _rightEye is not null))
        {
            Vector2 left = Vector2.Zero;
            Vector2 right = Vector2.Zero;
            var leftCount = 0;

            foreach (ref readonly EyeJoint eye in _eyes.AsSpan())
            {
                Vector3 angles = (_rig.GetBonePose(eye.Bone).Basis * eye.Rest.Basis.Inverse()).GetEuler();
                var direction = new Vector2(angles.Y, -angles.X);

                if (eye.Left)
                {
                    left += direction;
                    leftCount++;
                }
                else
                {
                    right += direction;
                }
            }

            var limit = (Vector2)PhotoExpression.GazeLimitDegrees;
            int rightCount = _eyes.Length - leftCount;
            left = leftCount == 0 ? expression.PhotoGaze.Left : (left * (180f / Mathf.Pi / leftCount)).Clamp(-limit, limit);
            right = rightCount == 0 ? expression.PhotoGaze.Right : (right * (180f / Mathf.Pi / rightCount)).Clamp(-limit, limit);

            expression = expression with
            {
                PhotoGazeDegrees = left,
                PhotoRightGazeDegrees = right == left ? null : right
            };
        }

        if (!UsesPalette)
            return face with
            {
                Expression = expression
            };

        // The single-choice controls summarize the mix. Rendering uses the original weights.
        CharacterFaceAnimation.Shape[] shapes = Palette(new AuthoredShapes(face));
        int mouth = Strongest(weights, Pose.OpenA, Pose.RaisedLeftCorner);
        int eyes = Strongest(weights, Pose.SmileLeft, Pose.WideLeft);
        int brow = Strongest(weights, Pose.RaisedLeftBrow, Pose.AuthoredLeftMouth);
        float openness = mouth < 0 ? face.Mouth * (1 - weights[(int)Pose.ClosedMouth]) : shapes[mouth].Openness * weights[mouth];
        float tongue = weights[(int)Pose.TongueOut];

        return face with
        {
            Expression = expression with
            {
                Mouth = mouth < 0 ? expression.Mouth : shapes[mouth].Expression,
                Eyes = eyes < 0 ? expression.Eyes : shapes[eyes].Expression,
                Brow = brow < 0 ? expression.Brow : shapes[brow].Expression,
                Blush = weights[(int)Pose.Blush] > 0 ? weights[(int)Pose.Blush] : expression.Blush,
                BlushLines = weights[(int)Pose.BlushLines] > 0 ? weights[(int)Pose.BlushLines] : expression.BlushLines,
                TearMode = weights[(int)Pose.Tears] > 0 ? expression.TearMode | (int)CharacterFaceEffects.TearMode.Tears : expression.TearMode
            },
            LeftEye = Eyelid(Pose.BlinkLeft, face.LeftEye),
            RightEye = Eyelid(Pose.BlinkRight, face.RightEye),
            Mouth = openness,
            Tongue = tongue > 0 ? tongue * CharacterFaceAnimation.MaximumOpenness : face.Tongue
        };

        float Eyelid(Pose blink, float initial)
        {
            float amount = initial * (1 - _weights[(int)blink]);

            for (int slot = (int)blink + 2; slot < (int)Pose.WideLeft; slot += 2)
                amount += (shapes[slot].Openness - initial) * _weights[slot];

            return Mathf.Clamp(amount, 0, CharacterFaceAnimation.MaximumOpenness);
        }

        static int Strongest(ReadOnlySpan<float> weights, Pose first, Pose end)
        {
            int selected = -1;
            float strongest = 0;

            for (var slot = (int)first; slot < (int)end; slot++)
            {
                if (weights[slot] <= strongest)
                    continue;

                strongest = weights[slot];
                selected = slot;
            }

            return selected;
        }
    }

    internal void Apply(Frames frames, bool reset = false)
    {
        Span<float> weights = _weights;
        Face face;

        fixed (float* samples = weights)
        {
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
                            Lips = lips,
                            Expressions = expressions,
                            LipFrame = frames.Lips,
                            ExpressionFrame = frames.Expression,
                            Eyes = eyes,
                            Irises = irises,
                            LipCount = _lipTracks.Length,
                            ExpressionCount = _expressionTracks.Length,
                            EyeCount = _eyes.Length,
                            IrisCount = _irises.Length,
                            Both = _bothEyes?.View ?? default,
                            Left = _leftEye?.View ?? default,
                            Right = _rightEye?.View ?? default,
                            TongueBone = _tongueBone?.View ?? default,
                            Gaze = _baseGaze,
                            Scale = _translationScale,
                            BaseMouth = _baseMouth.Openness,
                            BaseTongue = _baseFace.Tongue,
                            BaseEye = _baseFace.LeftEye,
                            HasTongueCue = _hasTongueCue,
                            Reset = reset
                        };

                        fixed (FacePlayback* playback = &_playback)
                        {
                            VmdMotion.Native->Face(&face, frames.Gaze, playback);
                        }

                        GC.KeepAlive(this);
                    }
                }
            }
        }

        if (face.ApplyTongue && _tongue is not null)
        {
            var vowel = new CharacterTongue.VowelPose(face.VowelWeight, face.TongueDrop, face.KeyedMouth);
            _tongue.Apply(face.Openness, face.Tongue, face.TongueBone.Count == 0 ? null : face.TongueMotion, vowel);
        }

        if (UsesPalette)
            _animation?.ApplyPalette(weights[..(int)Pose.ClosedMouth]);

        if (_brow >= 0 && _animation is not null)
            _animation.ApplyBrow(_rig, _brow, face.EyeOpenness);

        _effects?.Apply(_baseFace.Expression, Effects(weights));
    }

    private static CharacterFaceEffects.MotionEffects.Weights Effects(ReadOnlySpan<float> weights) => new(weights[(int)Pose.Blush], weights[(int)Pose.BlushLines], weights[(int)Pose.Tears], weights[(int)Pose.HideHighlights]);

    internal readonly record struct AuthoredShapes
    {
        internal AuthoredShapes(PhotoFaceSettings face)
        {
            Mouth = face.Expression.Mouth;
            Eyes = face.Expression.Eyes;
            Brow = face.Expression.Brow;
            Opening = face.Mouth;
            LeftEye = BrowOpening = face.LeftEye;
            RightEye = face.RightEye;
        }

        internal int Mouth { get; init; }
        internal int Eyes { get; init; }
        internal int Brow { get; init; }
        internal float Opening { get; init; }
        internal float LeftEye { get; init; }
        internal float RightEye { get; init; }
        internal float BrowOpening { get; init; }
    }

    [InlineArray((int)Pose.Count)]
    private struct MorphWeights
    {
        private float _first;
    }

    internal readonly record struct Frames(float Lips, float Expression, float Gaze);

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
        internal NativeFace.EyeRotations Gaze;
        internal float LipFrame, ExpressionFrame;
        internal float Scale, IrisScale, BaseMouth, BaseTongue, BaseEye;
        internal float VowelWeight, TongueDrop, Openness, Tongue, EyeOpenness;
        internal Transform3D TongueMotion;
        internal bool HasTongueCue, Reset, KeyedMouth, ApplyTongue, PreviewDefault;
    }

    internal sealed record Blend(AuthoredShapes Shapes, float[] Weights)
    {
        internal const int WeightCount = (int)Pose.Count;

        internal void Apply(CharacterModel.MotionRig rig, CharacterFaceExpression expression)
        {
            rig.FaceAnimation?.PreparePalette(Shapes);
            rig.FaceAnimation?.ApplyPalette(Weights.AsSpan(0, (int)Pose.ClosedMouth));
            rig.FaceEffects?.Apply(expression, Effects(Weights));
        }

        internal Blend Edit(PhotoFaceSettings before, PhotoFaceSettings after)
        {
            var edits = new AuthoredShapes(after);
            bool eyes = before.Expression.Eyes != edits.Eyes;
            bool left = eyes || before.LeftEye != edits.LeftEye;
            bool right = eyes || before.RightEye != edits.RightEye;
            bool brow = before.Expression.Brow != edits.Brow;
            bool mouth = before.Expression.Mouth != edits.Mouth || before.Mouth != edits.Opening;
            bool blush = before.Expression.Blush != after.Expression.Blush;
            bool lines = before.Expression.BlushLines != after.Expression.BlushLines;
            bool tears = CharacterFaceEffects.TearsVisible(before.Expression.TearMode) != CharacterFaceEffects.TearsVisible(after.Expression.TearMode);

            if (!left && !right && !brow && !mouth && !blush && !lines && !tears)
                return this;

            var weights = (float[])Weights.Clone();
            AuthoredShapes shapes = Shapes;

            if (mouth)
            {
                weights.AsSpan(0, (int)Pose.BlinkLeft).Clear();
                weights[(int)Pose.AuthoredLeftMouth] = 1;
                weights[(int)Pose.AuthoredRightMouth] = 1;

                shapes = shapes with
                {
                    Mouth = edits.Mouth,
                    Opening = edits.Opening
                };
            }

            if (left)
            {
                OverrideSide(Pose.BlinkLeft, Pose.RaisedLeftBrow, Pose.AuthoredLeftEye);

                shapes = shapes with
                {
                    LeftEye = edits.LeftEye
                };
            }

            if (right)
            {
                OverrideSide(Pose.BlinkRight, Pose.RaisedLeftBrow, Pose.AuthoredRightEye);

                shapes = shapes with
                {
                    RightEye = edits.RightEye
                };
            }

            if (eyes)
                shapes = shapes with
                {
                    Eyes = edits.Eyes
                };

            if (brow)
            {
                weights.AsSpan((int)Pose.RaisedLeftBrow, Pose.AuthoredLeftMouth - Pose.RaisedLeftBrow).Clear();
                weights[(int)Pose.AuthoredLeftBrow] = 1;
                weights[(int)Pose.AuthoredRightBrow] = 1;

                shapes = shapes with
                {
                    Brow = edits.Brow,
                    BrowOpening = edits.BrowOpening
                };
            }

            if (blush)
                weights[(int)Pose.Blush] = 0;

            if (lines)
                weights[(int)Pose.BlushLines] = 0;

            if (tears)
                weights[(int)Pose.Tears] = 0;

            return new Blend(shapes, weights);

            void OverrideSide(Pose first, Pose end, Pose authored)
            {
                for (var slot = (int)first; slot < (int)end; slot += 2)
                    weights[slot] = 0;

                weights[(int)authored] = 1;
            }
        }
    }

    private enum Pose
    {
        OpenA = 0,
        SpreadI = 1,
        RoundedU = 2,
        OpenE = 3,
        RoundedO = 4,
        StrongA = 5,
        StrongI = 6,
        StrongU = 7,
        StrongE = 8,
        StrongO = 9,
        OpenSmile = 10,
        Grin = 11,
        MouthWide = 12,
        Pursed = 13,
        Angular = 14,
        Cat = 15,
        OpenCat = 16,
        TongueMouth = 17,
        RaisedLeftCorner = 18,
        RaisedRightCorner = 19,
        LoweredLeftCorner = 20,
        LoweredRightCorner = 21,
        BlinkLeft = 22,
        BlinkRight = 23,
        SmileLeft = 24,
        SmileRight = 25,
        WinkLeft = 26,
        WinkRight = 27,
        HalfClosedLeft = 28,
        HalfClosedRight = 29,
        TenseLeft = 30,
        TenseRight = 31,
        SquintLeft = 32,
        SquintRight = 33,
        WideLeft = 34,
        WideRight = 35,
        RaisedLeftBrow = 36,
        RaisedRightBrow = 37,
        LoweredLeftBrow = 38,
        LoweredRightBrow = 39,
        SeriousLeftBrow = 40,
        SeriousRightBrow = 41,
        WorriedLeftBrow = 42,
        WorriedRightBrow = 43,
        SmilingLeftBrow = 44,
        SmilingRightBrow = 45,
        AngryLeftBrow = 46,
        AngryRightBrow = 47,
        AuthoredLeftMouth = 48,
        AuthoredRightMouth = 49,
        AuthoredLeftEye = 50,
        AuthoredRightEye = 51,
        AuthoredLeftBrow = 52,
        AuthoredRightBrow = 53,
        ClosedMouth = 54,
        TongueOut = 55,
        Surprise = 56,
        SmallPupils = 57,
        Blush = 58,
        BlushLines = 59,
        Tears = 60,
        HideHighlights = 61,
        Count = 62
    }

    private readonly record struct Mapping(string Name, Pose Pose, string? Alias = null, string? Alternate = null)
    {
        internal CharacterFaceAnimation.Side Side { get; init; }
    }

    private readonly record struct BoundMorph(VmdMotion.MorphTrack Track, Pose Pose, CharacterFaceAnimation.Side Side);

    [StructLayout(LayoutKind.Sequential)]
    private struct EyeJoint
    {
        internal int Bone;
        internal bool Left;
        internal Transform3D Rest;
        private Basis _parentAxes, _parentInverse, _translationAxes;
    }

    private readonly record struct IrisJoint(int Bone, Transform3D Rest);

    [StructLayout(LayoutKind.Sequential, Size = 72)]
    private struct FacePlayback
    {
        internal float IrisScale;
    }
}