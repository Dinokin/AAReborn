using AAReborn.Poser;

namespace AAReborn.Formats.Reborn.Poser;

internal static partial class PoserSceneFormat
{
    private static void WriteSky(BinaryWriter writer, PoserEnvironment environment, IReadOnlySet<string> embeddedFiles)
    {
        ValidateEnvironment(environment);
        writer.Write((byte)environment.Sky);
        writer.Write(environment.RotationDegrees);
        writer.Write(environment.Brightness);

        if (environment.Sky == PoserSkyKind.Panorama)
            WriteSource(writer, environment.PanoramaSource, embeddedFiles);

        if (environment.CubeSources is { } sources)
            foreach (PoserCubeFace face in PoserCubeSources.Faces)
                WriteSource(writer, sources[face], embeddedFiles);

        WriteCelestial(writer, environment.Sun);
        WriteCelestial(writer, environment.Moon);
        writer.Write(environment.StarTwinkle);
        writer.Write(0UL); // Keep the sky block at its original size.
    }

    private static PoserEnvironment ReadSky(BinaryReader reader, Directories directories, bool controls)
    {
        var sky = (PoserSkyKind)reader.ReadByte();

        var environment = new PoserEnvironment
        {
            Sky = sky,
            RotationDegrees = reader.ReadSingle(),
            Brightness = reader.ReadSingle(),
            PanoramaSource = sky == PoserSkyKind.Panorama ? ReadSource(reader, directories) : "",
            CubeSources = sky == PoserSkyKind.Cubemap ? ReadCubeSources(reader, directories) : null
        };

        if (controls)
        {
            environment = environment with
            {
                Sun = ReadCelestial(reader),
                Moon = ReadCelestial(reader),
                StarTwinkle = reader.ReadSingle()
            };

            reader.ReadUInt64();
        }

        ValidateEnvironment(environment);

        return environment;
    }

    private static void ValidateEnvironment(PoserEnvironment environment)
    {
        ValidateCelestial(environment.Sun);
        ValidateCelestial(environment.Moon);

        if (environment.StarTwinkle is not (>= 0 and <= 1))
            throw new InvalidDataException("Invalid Poser star twinkle.");

        if (environment.Sky == PoserSkyKind.Cubemap != environment.CubeSources is not null)
            throw new InvalidDataException("Invalid Poser skybox sources.");

        if (environment.CubeSources is { } sources)
            foreach (PoserCubeFace face in PoserCubeSources.Faces)
            {
                if (sources[face].Length == 0)
                    throw new InvalidDataException($"Missing skybox face {PoserCubeSources.Label(face)}.");
            }

        if (!Enum.IsDefined(environment.Sky) || !(environment.RotationDegrees is >= -180 and <= 180) || !(environment.Brightness is >= 0 and <= PoserEnvironment.MaximumBrightness) || environment.Sky == PoserSkyKind.Panorama != (environment.PanoramaSource.Length != 0))
            throw new InvalidDataException("Invalid Poser sky settings.");
    }

    private static void ValidateCelestial(PoserCelestialSettings body)
    {
        if (body.Azimuth is not (>= 0 and <= 360) || body.Elevation is not (>= 0 and <= 90) || body.Diameter is not (>= 0.1f and <= PoserCelestialSettings.MaximumDiameter) || body.Cover is not (>= 0 and <= 1) || body.Strength is not (>= 0 and <= PoserCelestialSettings.MaximumStrength))
            throw new InvalidDataException("Invalid Poser sun or moon settings.");
    }

    private static void WriteCelestial(BinaryWriter writer, PoserCelestialSettings body)
    {
        writer.Write(body.Azimuth);
        writer.Write(body.Elevation);
        writer.Write(body.Diameter);
        writer.Write(body.Cover);
        writer.Write(body.Strength);
    }

    private static PoserCelestialSettings ReadCelestial(BinaryReader reader) => new()
    {
        Azimuth = reader.ReadSingle(),
        Elevation = reader.ReadSingle(),
        Diameter = reader.ReadSingle(),
        Cover = reader.ReadSingle(),
        Strength = reader.ReadSingle()
    };

    private static PoserCubeSources ReadCubeSources(BinaryReader reader, Directories directories) => new()
    {
        PositiveX = ReadSource(reader, directories),
        NegativeX = ReadSource(reader, directories),
        PositiveY = ReadSource(reader, directories),
        NegativeY = ReadSource(reader, directories),
        PositiveZ = ReadSource(reader, directories),
        NegativeZ = ReadSource(reader, directories)
    };
}