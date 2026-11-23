using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Audio.Encounter;

namespace AAReborn.Content.Original;

internal enum EncounterEyeTiming
{
    Slow = (int)EncounterVoiceSpeed.Slow,
    Medium = (int)EncounterVoiceSpeed.Medium,
    Fast = (int)EncounterVoiceSpeed.Fast,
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

    internal readonly record struct EyeChoices(int Primary, int Partner)
    {
        internal int ForRole(bool primary)
        {
            return primary ? Primary : Partner;
        }
    }

    internal readonly record struct PositionTiming(string Motion, EncounterEyeTiming Timing);
    internal readonly Dictionary<int, EyeChoices> Intro = [];
    internal readonly Dictionary<PositionTiming, EyeChoices> Positions = [];
    internal readonly int[][] Weights;

    internal OriginalEncounterEyes()
    {
        foreach (var row in OriginalEncounterCatalog.ReadRows("H_EyeNeck_Intro.lst", Assets.Instance.ReadMember))
        {
            if (row.Length > PartnerEyeColumn && row[0] == IntroMotion)
                Intro.TryAdd(ReadInteger(row[TimingColumn]), ReadEyeChoices(row));
        }

        foreach (var row in OriginalEncounterCatalog.ReadRows("H_EyeNeck_Act.lst", Assets.Instance.ReadMember).Concat(OriginalEncounterCatalog.ReadRows("H_EyeNeck_Xtc.lst", Assets.Instance.ReadMember)))
        {
            if (row.Length <= PartnerEyeColumn)
                continue;

            var timing = row[TimingColumn] switch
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
            Positions.TryAdd(new(row[0], timing), ReadEyeChoices(row));
        }

        Weights = OriginalEncounterCatalog.ReadRows("H_EyeOpenRatio.lst", Assets.Instance.ReadMember)
            .Where(row => row.Length >= WeightColumns)
            .Select(ReadWeights)
            .ToArray();
    }

    private static EyeChoices ReadEyeChoices(string[] row)
    {
        return new(ReadInteger(row[PrimaryEyeColumn]), ReadInteger(row[PartnerEyeColumn]));
    }

    private static int[] ReadWeights(string[] row)
    {
        return row.Take(WeightColumns).Select(ReadInteger).ToArray();
    }

    private static int ReadInteger(string field)
    {
        return int.Parse(field, CultureInfo.InvariantCulture);
    }
}
