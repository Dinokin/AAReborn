using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Face;

internal readonly record struct EncounterHighlightMotion(int Revision, bool Enabled);

// Openness fields are the line's limits; blink/voice playback supplies the current 0..9 values.
internal readonly record struct CharacterFaceExpression(int Eyes, float EyeOpenness, int Mouth, float MouthOpenness, bool Tears)
{
    private const float DefaultMouthWidthMaximum = 1.2f;
    private const float DefaultMouthWidthMinimum = 0.8f;

    private const int NoPreviousExpression = -1;

    // The dialogue table stores maximum coordinates, not the current blink/voice values.
    public int Brow { get; init; }

    public float MouthMinimum { get; init; }

    internal float? TimedMouthStart { get; init; }

    public int Gaze { get; init; }

    public bool NarrowEyes { get; init; }

    public float MouthWidthMaximum { get; init; } = DefaultMouthWidthMaximum;

    public float MouthWidthMinimum { get; init; } = DefaultMouthWidthMinimum;

    public float Blush { get; init; }

    public float BlushLines { get; init; }

    internal float? PhotoRightEye { get; init; }
    internal Vector2 PhotoGazeDegrees { get; init; }
    internal Vector2? PhotoRightGazeDegrees { get; init; }
    internal NativeFace.EyeAngles PhotoGaze => new(PhotoGazeDegrees, PhotoRightGazeDegrees ?? PhotoGazeDegrees);
    internal float? PhotoTongueSample { get; init; }

    public int TearMode { get; init; }

    public bool EyeHighlights { get; init; } = true;

    internal EncounterHighlightMotion? EncounterHighlights { get; init; }

    internal int PreviousEyes { get; init; } = NoPreviousExpression;

    internal int PreviousMouth { get; init; } = NoPreviousExpression;

    internal int PreviousBrow { get; init; } = NoPreviousExpression;

    internal bool UseRestoredCardBrow { get; init; }

    internal static CharacterFaceExpression? FromDialogue(in OriginalDialogueFace? expression)
    {
        if (expression is not { } face)
            return null;

        bool tears = face.TearMode is (int)CharacterFaceEffects.TearMode.Tears or (int)CharacterFaceEffects.TearMode.TearsAndShimmer;

        return new CharacterFaceExpression(face.Eyes, face.EyeOpenness, face.Mouth, face.MouthOpenness, tears)
        {
            Gaze = face.Gaze,
            Brow = face.Brow,
            NarrowEyes = face.NarrowEyes,
            MouthMinimum = face.MouthMinimum,
            MouthWidthMaximum = face.MouthWidthMaximum,
            MouthWidthMinimum = face.MouthWidthMinimum,
            BlushLines = face.BlushLines,
            Blush = face.Blush,
            TearMode = face.TearMode,
            EyeHighlights = face.EyeHighlights
        };
    }
}