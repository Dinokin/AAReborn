using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using static AAReborn.Rendering.Characters.Shared.Face.CharacterFaceAnimation.Side;

namespace AAReborn.Rendering.Characters.Mmd;

internal sealed partial class MmdFaceMotion
{
    private const float WideEyeExpansion = -.12f;
    private const string KawakazeModel = "江風";
    private const string TsumidangoMikuModel = "つみ式ミクさん";

    private const string BothEyes = "両目";
    private const string LeftEye = "左目";
    private const string RightEye = "右目";

    private static readonly Shared.Face.CharacterFaceAnimation.Shape[] FixedShapes = BuildFixedShapes();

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

    internal static bool IsKnownLip(string name) => ContainsMapping(LipMappings, MmdTrackNames.Normalize(name));

    internal static bool IsKnownExpression(string name)
    {
        string normalized = MmdTrackNames.Normalize(name);

        return ContainsMapping(ExpressionMappings, normalized) || normalized is "前" or "後" or "眉頭左" or "眉頭右" or "口横" or "口左" or "口右" or "歯無し上" or "歯無し下" or "歯消し" or "星目" or "しいたけ" or "はぁと" or "ハート目" or "グルグル目" or "青ざめ" or "がーん" or "顔影消し";
    }

    internal static bool IsKnownGaze(string name) => MmdTrackNames.Normalize(name) is BothEyes or LeftEye or RightEye or "eyes" or "eye_L" or "eye_R" or "eye.L" or "eye.R" or "あご" or "顎" or "jaw" or "舌" or "舌1" or "tongue" or "tongue1";

    private static bool ContainsMapping(Mapping[] mappings, string name)
    {
        foreach (Mapping mapping in mappings)
        {
            if (name == mapping.Name || name == mapping.Alias || name == mapping.Alternate)
                return true;
        }

        return false;
    }

    private static Shared.Face.CharacterFaceAnimation.Shape[] BuildFixedShapes()
    {
        const int openMouth = 5;
        const int spreadMouth = 14;
        const int pursedMouth = 10;
        const int smileMouth = 1;
        const int roundedMouth = 9;

        return
        [
            Shared.Face.CharacterFaceAnimation.OpenVowel,
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, spreadMouth, 5),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, pursedMouth, 3),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, smileMouth, 6),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, roundedMouth, 7.5f),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, openMouth, 9),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, spreadMouth, 7),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, pursedMouth, 5),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, smileMouth, 7),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, roundedMouth, 9),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, 11, 8),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, 1, 2),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, 14, 0),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, 10, 2),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, 8, 4),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, 4, 0),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, 4, 5),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, 5, 4),
            Shared.Face.CharacterFaceAnimation.Smile with
            {
                Side = Left
            },
            Shared.Face.CharacterFaceAnimation.Smile with
            {
                Side = Right
            },
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, 2, 0, Left),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, 2, 0, Right),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, 0, 0, Left),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, 0, 0, Right),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, 2, 0, Left),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, 2, 0, Right),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, 4, 9, Left),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, 5, 9, Right),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, 3, 5, Left),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, 3, 5, Right),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, 3, 7, Left),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, 3, 7, Right),
            Shared.Face.CharacterFaceAnimation.Squint with
            {
                Side = Left
            },
            Shared.Face.CharacterFaceAnimation.Squint with
            {
                Side = Right
            },
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, 0, 0, Left)
            {
                Amount = WideEyeExpansion
            },
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, 0, 0, Right)
            {
                Amount = WideEyeExpansion
            },
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, 2, 9, Left),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, 2, 9, Right),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, 1, 9, Left),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, 1, 9, Right),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, 4, 9, Left),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, 4, 9, Right),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, 6, 9, Left),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, 6, 9, Right),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, 5, 9, Left),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, 5, 9, Right),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, 3, 9, Left),
            new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, 3, 9, Right)
        ];
    }

    internal static Shared.Face.CharacterFaceAnimation.Shape[] Palette(AuthoredShapes face) =>
    [
        .. FixedShapes,
        new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, face.Mouth, face.Opening, Left),
        new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Mouth, face.Mouth, face.Opening, Right),
        new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, face.Eyes, face.LeftEye, Left),
        new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Eyes, face.Eyes, face.RightEye, Right),
        new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, face.Brow, face.BrowOpening, Left),
        new Shared.Face.CharacterFaceAnimation.Shape(CharacterMorphChannel.Brows, face.Brow, face.BrowOpening, Right)
    ];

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
        internal Shared.Face.CharacterFaceAnimation.Side Side { get; init; }
    }
}