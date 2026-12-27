using System.Globalization;
using System.Text;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Characters.Personalities;

internal readonly record struct OriginalCampusClips(int Standing, int Walking, int Running);

internal readonly struct OriginalCampusMovement(OriginalPersonalityCatalog personalities, Func<string, string, byte[]?>? read)
{
    private const int DefaultStanding = 59;
    internal const int DefaultGaitOffset = 0;
    private const int MaleRestrainedGaitOffset = 1;
    private const int MaleHeavyGaitOffset = 2;
    private const int MaleHeavyBodyVariant = 3;
    private const int WalkBase = 1;
    private const int RunBase = 6;
    private const int FirstMaleRunRow = RunBase - 1;
    private const int LastMaleRunRow = FirstMaleRunRow + MaleHeavyGaitOffset;
    private const int MaleRunRowShift = 2;
    private const float DefaultCampusMovementCoefficient = 1;

    internal static readonly OriginalCampusClips DefaultClips = new(DefaultStanding, WalkBase, RunBase);
    private readonly Dictionary<MovementCoefficientKey, float> _movementCoefficients = [];

    internal OriginalCampusClips Clips(int personality, bool female, int bodyVariant)
    {
        OriginalPersonality? definition = personalities.Find(personality);
        int gait = CampusGaitOffset(definition?.GaitGroup ?? DefaultGaitOffset, female, bodyVariant);

        return new OriginalCampusClips(definition?.StandingClip ?? DefaultStanding, WalkBase + gait, RunBase + gait);
    }

    internal float Coefficient(int personality, bool female, int bodyVariant, bool running)
    {
        int gait = CampusGaitOffset(personalities.MotionGroup(personality), female, bodyVariant);
        int movementRow = (running ? RunBase : WalkBase) + gait - 1;

        if (!female && movementRow is >= FirstMaleRunRow and <= LastMaleRunRow)
            movementRow -= MaleRunRowShift;

        var key = new MovementCoefficientKey(female, bodyVariant, movementRow);

        if (_movementCoefficients.TryGetValue(key, out float cached))
            return cached;

        // 56C460 loads female then male tables; 56CAA0 selects the height column after the ID.
        string name = female ? "jg2_00_00_00.lst" : "jg2_00_00_01.lst";
        byte[]? movementTableBytes = read?.Invoke(OriginalTableFiles.Play, name);

        if (movementTableBytes is null)
            throw new InvalidDataException($"Missing campus movement table '{name}'.");

        float coefficient = DefaultCampusMovementCoefficient;

        if (OriginalTableFormat.FindRow(movementTableBytes, movementRow) is { } range)
        {
            ReadOnlySpan<byte> row = ((ReadOnlySpan<byte>)movementTableBytes)[range].TrimEnd("\r\0"u8);
            ReadOnlySpan<byte> field = OriginalTableFormat.Column(row, bodyVariant + 1);

            if (!field.IsEmpty && float.TryParse(Encoding.ASCII.GetString(field), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                coefficient = parsed;
        }

        _movementCoefficients[key] = coefficient;

        return coefficient;
    }

    private static int CampusGaitOffset(int group, bool female, int bodyVariant)
    {
        // Native selectors 0x56CBF0 and 0x56CC50 give the explicit male gait priority over height.
        if (female || group is MaleRestrainedGaitOffset or MaleHeavyGaitOffset)
            return group;

        return bodyVariant == MaleHeavyBodyVariant ? MaleHeavyGaitOffset : DefaultGaitOffset;
    }

    private readonly record struct MovementCoefficientKey(bool Female, int BodyVariant, int Row);
}