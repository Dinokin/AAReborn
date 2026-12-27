using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal enum EncounterEyeTiming
{
    Slow = EncounterSpeedBand.Slow,
    Medium = EncounterSpeedBand.Medium,
    Fast = EncounterSpeedBand.Fast,
    BeforeClimax,
    Climax,
    Completion,
    Recovery
}

internal sealed class OriginalEncounterEyes
{
    private const int WeightColumns = 10;
    private const int TimingColumn = 1;
    private const int PrimaryEyeColumn = 2;
    private const int PartnerEyeColumn = 4;
    private const string IntroMotion = "hIntro_";
    internal readonly Dictionary<int, EyeChoices> Intro = [];
    internal readonly Dictionary<PositionTiming, EyeChoices> Positions = [];
    internal readonly int[][] Weights;

    internal OriginalEncounterEyes()
    {
        foreach (string[] row in OriginalEncounterTables.ReadRows("H_EyeNeck_Intro.lst", Assets.Instance.ReadMember))
        {
            if (row.Length > PartnerEyeColumn && row[0] == IntroMotion)
                Intro.TryAdd(ReadInteger(row[TimingColumn]), ReadEyeChoices(row));
        }

        foreach (string[] row in OriginalEncounterTables.ReadRows("H_EyeNeck_Act.lst", Assets.Instance.ReadMember).Concat(OriginalEncounterTables.ReadRows("H_EyeNeck_Xtc.lst", Assets.Instance.ReadMember)))
        {
            if (row.Length <= PartnerEyeColumn)
                continue;

            EncounterEyeTiming timing = row[TimingColumn] switch
            {
                "低速" => EncounterEyeTiming.Slow,
                "中速" => EncounterEyeTiming.Medium,
                "高速" => EncounterEyeTiming.Fast,
                "SP" => EncounterEyeTiming.BeforeClimax,
                "絶頂" => EncounterEyeTiming.Climax,
                "ビクン" => EncounterEyeTiming.Completion,
                "脱力" => EncounterEyeTiming.Recovery,
                _ => throw new InvalidDataException($"Unknown original encounter eye timing '{row[TimingColumn]}'.")
            };

            Positions.TryAdd(new PositionTiming(row[0], timing), ReadEyeChoices(row));
        }

        Weights = OriginalEncounterTables.ReadRows("H_EyeOpenRatio.lst", Assets.Instance.ReadMember).Where(row => row.Length >= WeightColumns).Select(ReadWeights).ToArray();
    }

    private static EyeChoices ReadEyeChoices(string[] row) => new(ReadInteger(row[PrimaryEyeColumn]), ReadInteger(row[PartnerEyeColumn]));

    private static int[] ReadWeights(string[] row) => row.Take(WeightColumns).Select(ReadInteger).ToArray();

    private static int ReadInteger(string field) => int.Parse(field, CultureInfo.InvariantCulture);

    internal readonly record struct EyeChoices(int Primary, int Partner)
    {
        internal int ForRole(bool primary) => primary ? Primary : Partner;
    }

    internal readonly record struct PositionTiming(string Motion, EncounterEyeTiming Timing);
}