namespace AAReborn.Audio.Encounter;

internal static class NpcEncounterVoices
{
    private const int FirstInitialSelector = 15;
    private const int LastInitialSelector = 19;
    private const int FirstSharedSelector = 20;
    private const int LastSharedSelector = 22;
    private const int AlternateSecondSelector = 23;
    private const int AdditionalSharedSelector = 24;
    private const int AlternateFirstSelector = 25;

    private static readonly string[] InitialFirst =
    [
        "_h0_000_04_00",
        "_h0_000_05_00",
        "_h0_000_06_00"
    ];

    private static readonly string[] Shared =
    [
        "_h0_002_00_00",
        "_h0_002_01_00",
        "_h0_002_02_00"
    ];

    private static readonly string[] AlternateSecond =
    [
        "_h0_005_03_00",
        "_h0_005_04_00",
        "_h0_005_05_00"
    ];

    private static readonly string[] AlternateFirst =
    [
        "_h0_005_00_00",
        "_h0_005_01_00",
        "_h0_005_02_00"
    ];

    internal static string? SelectSuffix(int selector, bool originalFirst, Func<int> draw)
    {
        string[]? suffixes = selector switch
        {
            >= FirstInitialSelector and <= LastInitialSelector => originalFirst ? InitialFirst : Shared,
            >= FirstSharedSelector and <= LastSharedSelector or AdditionalSharedSelector => Shared,
            AlternateSecondSelector => originalFirst ? InitialFirst : AlternateSecond,
            AlternateFirstSelector => originalFirst ? AlternateFirst : Shared,
            _ => null
        };

        return suffixes?[draw() % suffixes.Length];
    }
}