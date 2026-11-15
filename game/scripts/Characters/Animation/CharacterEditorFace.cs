internal sealed record CharacterEditorFace(int Eyes = 0, int Mouth = 0, int Brow = 0, bool Animated = false)
{
    private const float MaximumOpenness = 9;
    private const double MouthCycleSeconds = 1.5;
    private const double HalfCycle = 0.5;

    internal float MouthOpenness(double seconds)
    {
        if (!Animated)
        {
            return Mouth == 0 ? 0 : MaximumOpenness;
        }

        double phase = seconds % MouthCycleSeconds / MouthCycleSeconds;
        double openness = phase < HalfCycle ? phase / HalfCycle : (1 - phase) / HalfCycle;

        return (float)openness * MaximumOpenness;
    }
}

internal sealed record CharacterEditorFaceOptions(IReadOnlyList<int> Eyes, IReadOnlyList<int> Mouth, IReadOnlyList<int> Brows)
{
    internal static CharacterEditorFaceOptions Read(byte[]? bytes, int browStyle)
    {
        var expression = new CharacterFaceExpression(
            0,
            0,
            0,
            0,
            false);
        var animation = CharacterAppearanceMotion.ReadFaceAnimation(
            [],
            bytes,
            browStyle,
            expression);

        return animation?.EditorOptions() ?? new([], [], []);
    }
}
