using System.Globalization;
using System.Text;
using Godot;

namespace AAReborn.Content.Original;

internal static partial class OriginalEncounterCatalog
{
    internal const string LiquidModelArchive = "jg2p01_00_00";
    private const double MillisecondsPerSecond = 1000;

    internal enum LiquidTailMode
    {
        Uniform = 0,
        Slow = 1,
        Graduated = 2,
    }

    internal readonly record struct LiquidAssetReference(string Name)
    {
        internal string ModelMember => Name + ".xx";
        internal string PhysicsMember => Name + ".bps";
    }

    internal readonly record struct LiquidShot(double Time, float Elevation, float Speed);

    internal sealed record LiquidEmitterDefinition
    {
        internal List<LiquidShot> Shots { get; } = [];
        internal LiquidAssetReference[] Assets { get; set; } = [];
        internal Vector3 Origin { get; set; }
        internal float Yaw { get; set; }
        internal float Elevation { get; set; }
        internal float YawRandom { get; set; }
        internal float ElevationRandom { get; set; }
        internal float MinimumSpeed { get; set; }
        internal float MaximumSpeed { get; set; }
        internal float Gravity { get; set; }
        internal float RollRandom { get; set; }
        internal float YawSpread { get; set; }
        internal float PitchSpread { get; set; }
        internal bool AttractStart { get; set; }
        internal LiquidTailMode Tail { get; set; }
        internal int LaunchesPerShot { get; set; }
    }

    internal static LiquidEmitterDefinition LoadLiquidEmitter(bool condom, Func<string, string, byte[]?> readMember)
    {
        string member = condom ? "H_GomShotParam.lst" : "H_EjaParam.lst";
        var parameterBytes = readMember(Archive, member) ??
            throw new FileNotFoundException("The original outside-finish parameters are missing.");
        var emitter = new LiquidEmitterDefinition();
        foreach (string line in Encoding.ASCII.GetString(parameterBytes).Split('\n'))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2)
                continue;

            switch (fields[0])
            {
                case "Name":
                    emitter.Assets = Array.ConvertAll(fields[1].Split(','), name => new LiquidAssetReference(name));
                    break;
                case "Pos":
                    emitter.Origin = new(ReadParameterFloat(1), ReadParameterFloat(2), ReadParameterFloat(3));
                    break;
                case "DefDir":
                    emitter.Yaw = ReadParameterFloat(1);
                    break;
                case "DefEle":
                    emitter.Elevation = ReadParameterFloat(1);
                    break;
                case "YawRand":
                    emitter.YawRandom = ReadParameterFloat(1);
                    break;
                case "PitchRand":
                    emitter.ElevationRandom = ReadParameterFloat(1);
                    break;
                case "SpeedMin":
                    emitter.MinimumSpeed = ReadParameterFloat(1);
                    break;
                case "SpeedMax":
                    emitter.MaximumSpeed = ReadParameterFloat(1);
                    break;
                case "Gravity":
                    emitter.Gravity = ReadParameterFloat(1);
                    break;
                case "Type":
                    if (fields[1] != "Cam")
                        throw new NotSupportedException("The outside-finish effect requires the original camera emitter.");
                    break;
                case "Num":
                    emitter.LaunchesPerShot = int.Parse(fields[1], CultureInfo.InvariantCulture);
                    break;
                case "RollRand":
                    emitter.RollRandom = ReadParameterFloat(1);
                    break;
                case "DirRand":
                    emitter.YawSpread = ReadParameterFloat(1);
                    break;
                case "EleRand":
                    emitter.PitchSpread = ReadParameterFloat(1);
                    break;
                case "Spread":
                case "ShotScale":
                case "HitScale":
                    break;
                case "AttractStart":
                    emitter.AttractStart = ReadParameterFloat(1) != 0;
                    break;
                case "SlowTail":
                    emitter.Tail = (LiquidTailMode)int.Parse(fields[1], CultureInfo.InvariantCulture);
                    break;
                case "TEP":
                    int startMilliseconds = int.Parse(fields[1], CultureInfo.InvariantCulture);
                    int shotCount = int.Parse(fields[2], CultureInfo.InvariantCulture);
                    int interval = int.Parse(fields[3], CultureInfo.InvariantCulture);
                    float elevation = -ReadParameterFloat(4);
                    float speed = ReadParameterFloat(5);
                    for (int shotIndex = 0; shotIndex < shotCount; shotIndex++)
                    {
                        double time = (startMilliseconds + shotIndex * interval) / MillisecondsPerSecond;
                        emitter.Shots.Add(new(time, elevation, speed));
                    }
                    break;
                default:
                    throw new NotSupportedException($"Unknown original liquid parameter '{fields[0]}'.");
            }

            float ReadParameterFloat(int fieldIndex)
            {
                return float.Parse(fields[fieldIndex], CultureInfo.InvariantCulture);
            }
        }

        return emitter;
    }
}
