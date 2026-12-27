using AAReborn.AssetLoading;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private LoadedInterruptionEffect? _interruptionContestRelationships;
    private LoadedInterruptionEffect? _interruptionMoods;

    private LoadedInterruptionEffect? _interruptionNoticeRelationships;
    private LoadedInterruptionEffect? _interruptionTraits;

    private float[][]? ReadInterruptionNoticeRelationships()
    {
        const int rows = 13;
        const int columns = 16;

        return (_interruptionNoticeRelationships ??= new LoadedInterruptionEffect(ReadActivityTable("jg2_01_02_05.lst", rows, columns))).Rows;
    }

    private float[][]? ReadInterruptionContestRelationships()
    {
        const int rows = 34;
        const int columns = 24;

        return (_interruptionContestRelationships ??= new LoadedInterruptionEffect(ReadActivityTable("jg2_01_02_04.lst", rows, columns))).Rows;
    }

    private float[][]? ReadInterruptionMoods()
    {
        const int rows = 34;
        const int columns = 9;

        return (_interruptionMoods ??= new LoadedInterruptionEffect(ReadActivityTable("jg2_01_01_04.lst", rows, columns))).Rows;
    }

    private float[][]? ReadInterruptionTraits() => (_interruptionTraits ??= new LoadedInterruptionEffect(ReadActivityTable("jg2_00_00_04.lst", ReactionMoodTraitRows, ReactionMoodTraitColumns))).Rows;

    private float[][] ReadInterruptionTable(string name, int rows, int columns, bool skipIndex = false)
    {
        try
        {
            return OriginalSocialTables.Read(_read, new OriginalCoefficientTableLayout(name, rows, columns, skipIndex));
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            var loadWarningMessage = $"Could not load the original interruption table. {error.Message}";
            Assets.Log?.Warn(loadWarningMessage);

            return [];
        }
    }

    private readonly record struct LoadedInterruptionEffect(float[][]? Rows);
}