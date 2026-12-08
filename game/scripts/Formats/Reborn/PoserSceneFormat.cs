using System.Collections.Immutable;
using System.Text;
using AAReborn.Characters.Appearance;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Formats.Reborn;

internal static class PoserSceneFormat
{
    internal readonly record struct Directories(string Scene, string Installation, IReadOnlySet<string>? EmbeddedFiles = null);

    private enum SourceLocation : byte
    {
        None = 0,
        Installation = 1,
        Scene = 2,
        Absolute = 3,
        Document = 4
    }

    private enum FocusPointState : byte
    {
        Default = 0,
        Offset = 1,
        Excluded = 2
    }

    [Flags]
    private enum PerformanceFlags : byte
    {
        None = 0,
        AvoidObstructions = 1 << 1, // Bit zero was used by the experimental character physics toggle.
        CharacterRelativeCamera = 1 << 2,
        HasFocusReferences = 1 << 3
    }

    internal const int MaximumSceneBytes = 64 * 1024 * 1024;
    private const int MaximumItems = 65536;
    private const int HasPerformance = 1 << 28;
    private const int HasEnvironment = 1 << 30;
    private const int HasSkyControls = 1 << 29;
    private const int MaximumJoints = 4096;
    private const int EyeExpressionCount = 8;
    private const int BrowExpressionCount = 7;
    private const int MouthExpressionCount = 19;
    private const int GuidBytes = 16;
    private const byte HasParent = 0x80;
    private const byte HasShear = 0x40;
    private const byte Hidden = 0x20;
    private const byte HasItemSettings = 0x10;
    private const byte LightShadowsDisabled = 0x80;
    private const int OutfitShift = 4;
    private const int ClothingMask = (1 << OutfitShift) - 1;
    private const byte HasBuildupSettings = 0x80;
    private const byte HasReflectionResolution = 0x80;
    private const byte SkyHasScreenSpaceReflections = 0x80;
    internal static ReadOnlySpan<byte> Signature => "AARPOSER"u8;
    private static readonly UTF8Encoding Encoding = new(false, true);

    internal static void Write(Stream stream, PoserScene scene, IReadOnlySet<string> embeddedFiles)
    {
        ValidateWeatherTargets(scene.Items);
        using var writer = new BinaryWriter(stream, Encoding, true);
        writer.Write(Signature);
        bool hasEnvironment = scene.Environment != PoserEnvironment.Default;
        writer.Write(CheckCount(scene.Items.Count, MaximumItems) | (scene.Performance is null ? 0 : HasPerformance) | (hasEnvironment ? HasEnvironment | HasSkyControls : 0));
        var identities = new HashSet<Guid>(scene.Items.Count);
        Span<byte> id = stackalloc byte[GuidBytes];
        foreach (var item in scene.Items)
        {
            ValidateIdentity(identities, item.Id, item.ParentId);
            ValidateItem(item);
            item.Id.TryWriteBytes(id);
            writer.Write(id);
            byte kind = (byte)item.Kind;
            if (item.ParentId != Guid.Empty)
                kind |= HasParent;
            if (item.Shear != Vector3.Zero)
                kind |= HasShear;
            if (item.Hidden)
                kind |= Hidden;
            if (item.Kind == PoserItemKind.Object && item.Movable || item.Kind == PoserItemKind.Character && (item.StyleIndex != 0 || item.Outfit != WardrobeSlot.Uniform || item.Clothing != ClothingPreviewState.Dressed) ||
                item.Kind == PoserItemKind.Camera && (item.FocusDistance != PoserItem.DefaultFocusDistance || item.BlurStrength != 0) ||
                item.Kind == PoserItemKind.Light && item.LightKind is PoserLightKind.Point or PoserLightKind.Spot && item.LightRange != PoserItem.DefaultLightRange)
                kind |= HasItemSettings;
            writer.Write(kind);
            if (item.ParentId != Guid.Empty)
            {
                item.ParentId.TryWriteBytes(id);
                writer.Write(id);
            }
            if (item.Shear != Vector3.Zero)
                WriteVector(writer, item.Shear);
            writer.Write(item.Name);
            WriteVector(writer, item.Position);
            WriteVector(writer, item.Rotation);
            WriteVector(writer, item.Scale);
            switch (item.Kind)
            {
                case PoserItemKind.Object:
                    WriteSource(writer, item.Source, embeddedFiles);
                    WriteSource(writer, item.HostSource, embeddedFiles);
                    break;
                case PoserItemKind.Character:
                    WriteSource(writer, item.Source, embeddedFiles);
                    if ((kind & HasItemSettings) != 0)
                    {
                        writer.Write(item.StyleIndex);
                        writer.Write((byte)(((int)item.Outfit << OutfitShift) | (int)item.Clothing));
                    }
                    WritePose(writer, item.Pose);
                    break;
                case PoserItemKind.Light:
                    writer.Write((byte)((byte)item.LightKind | (item.CastShadows ? 0 : LightShadowsDisabled)));
                    writer.Write(item.LightColor.R);
                    writer.Write(item.LightColor.G);
                    writer.Write(item.LightColor.B);
                    writer.Write(item.LightColor.A);
                    writer.Write(item.Intensity);
                    if (item.LightKind == PoserLightKind.Spot)
                        writer.Write(item.Fov);
                    if ((kind & HasItemSettings) != 0)
                        writer.Write(item.LightRange);
                    break;
                case PoserItemKind.Camera:
                    writer.Write(item.Fov);
                    writer.Write(item.Output.X);
                    writer.Write(item.Output.Y);
                    if ((kind & HasItemSettings) != 0)
                    {
                        writer.Write(item.FocusDistance);
                        writer.Write(item.BlurStrength);
                    }
                    break;
                case PoserItemKind.Effect:
                    WriteEffect(writer, item.Effect!);
                    break;
                case PoserItemKind.Surface:
                    WriteSurface(writer, item.Surface!);
                    break;
                case PoserItemKind.Haze:
                    writer.Write(item.HazeDensity);
                    break;
                case PoserItemKind.Group:
                    break;
                default:
                    throw new InvalidDataException("Unknown Poser item type.");
            }

            if (stream.Position > MaximumSceneBytes)
                throw new InvalidDataException("Poser scene is too large.");
        }

        if (hasEnvironment)
        {
            ValidateEnvironment(scene.Environment);
            writer.Write((byte)((byte)scene.Environment.Sky | (scene.Environment.ScreenSpaceReflections ? SkyHasScreenSpaceReflections : 0)));
            writer.Write(scene.Environment.RotationDegrees);
            writer.Write(scene.Environment.Brightness);
            if (scene.Environment.Sky == PoserSkyKind.Panorama)
                WriteSource(writer, scene.Environment.PanoramaSource, embeddedFiles);
            if (scene.Environment.CubeSources is { } sources)
            {
                foreach (var face in PoserCubeSources.Faces)
                    WriteSource(writer, sources[face], embeddedFiles);
            }
            WriteCelestial(writer, scene.Environment.Sun);
            WriteCelestial(writer, scene.Environment.Moon);
            writer.Write(scene.Environment.StarTwinkle);
            writer.Write(scene.Environment.Bloom);
            writer.Write(scene.Environment.LensFlare);
            if (stream.Position > MaximumSceneBytes)
                throw new InvalidDataException("Poser scene is too large.");
        }
        if (scene.Performance is { } performance)
        {
            ValidatePerformance(performance, scene.Items);
            var flags = PerformanceFlags.HasFocusReferences;
            if (performance.AvoidObstructions)
                flags |= PerformanceFlags.AvoidObstructions;
            if (performance.CharacterRelativeCamera)
                flags |= PerformanceFlags.CharacterRelativeCamera;
            writer.Write((byte)flags);
            writer.Write(performance.CameraScale);
            WriteSource(writer, performance.CameraMotion, embeddedFiles);
            WriteSource(writer, performance.Audio, embeddedFiles);
            writer.Write(CheckCount(performance.Performers.Count, MaximumItems));
            foreach (var (actor, tracks) in performance.Performers)
            {
                actor.TryWriteBytes(id);
                writer.Write(id);
                foreach (var layer in PoserPerformerTracks.Layers)
                    WriteSource(writer, tracks.Source(layer), embeddedFiles);
                var focus = tracks.ExcludeFromFocus ? FocusPointState.Excluded : tracks.FocusOffset.HasValue ? FocusPointState.Offset : FocusPointState.Default;
                writer.Write((byte)focus);
                if (tracks.FocusOffset is { } offset)
                    WriteVector(writer, offset);
                writer.Write(tracks.FocusReferencePosition.HasValue);
                if (tracks.FocusReferencePosition is { } reference)
                    WriteVector(writer, reference);
            }
            if (stream.Position > MaximumSceneBytes)
                throw new InvalidDataException("Poser scene is too large.");
        }
    }

    private static void ValidatePerformance(PoserPerformance performance, IReadOnlyList<PoserItem> items)
    {
        if (!float.IsFinite(performance.CameraScale) || performance.CameraScale < 0 || performance.CameraMotion.Length != 0 && performance.CameraScale == 0)
            throw new InvalidDataException("Invalid VMD camera scale.");

        var characters = new HashSet<Guid>();
        foreach (var item in items)
            if (item.Kind == PoserItemKind.Character)
                characters.Add(item.Id);
        foreach (var (actor, tracks) in performance.Performers)
            if (!characters.Contains(actor) || !tracks.HasTracks || tracks.FocusOffset is { } offset && !offset.IsFinite() || tracks.FocusReferencePosition is { } reference && !reference.IsFinite())
                throw new InvalidDataException("Invalid MMD performer or focus point.");
    }

    internal static PoserScene Read(Stream stream, Directories directories)
    {
        if (stream.Length > MaximumSceneBytes)
            throw new InvalidDataException("Poser scene is too large.");

        using var reader = new BinaryReader(stream, Encoding, true);
        Span<byte> signature = stackalloc byte[Signature.Length];
        stream.ReadExactly(signature);
        if (!signature.SequenceEqual(Signature))
            throw new InvalidDataException("Unrecognized Poser scene file.");

        int countAndFlags = reader.ReadInt32();
        if ((countAndFlags & HasSkyControls) != 0 && (countAndFlags & HasEnvironment) == 0)
            throw new InvalidDataException("Sky controls require an environment.");
        var items = new PoserItem[CheckCount(countAndFlags & ~(HasEnvironment | HasSkyControls | HasPerformance), MaximumItems)];
        var identities = new HashSet<Guid>(items.Length);
        Span<byte> id = stackalloc byte[GuidBytes];
        for (int index = 0; index < items.Length; index++)
        {
            stream.ReadExactly(id);
            var identity = new Guid(id);
            byte kind = reader.ReadByte();
            Guid parent = Guid.Empty;
            if ((kind & HasParent) != 0)
            {
                stream.ReadExactly(id);
                parent = new Guid(id);
                if (parent == Guid.Empty)
                    throw new InvalidDataException("Invalid Poser parent ID.");
            }
            ValidateIdentity(identities, identity, parent);
            var item = new PoserItem
            {
                Id = identity,
                ParentId = parent,
                Kind = (PoserItemKind)(kind & ~(HasParent | HasShear | Hidden | HasItemSettings)),
                Hidden = (kind & Hidden) != 0,
                Shear = (kind & HasShear) != 0 ? ReadVector(reader) : Vector3.Zero,
                Name = reader.ReadString(),
                Position = ReadVector(reader),
                Rotation = ReadVector(reader),
                Scale = ReadVector(reader)
            };
            bool hasSettings = (kind & HasItemSettings) != 0;
            if (hasSettings && item.Kind is not (PoserItemKind.Object or PoserItemKind.Character or PoserItemKind.Camera or PoserItemKind.Light))
                throw new InvalidDataException("Unexpected settings for this Poser item type.");
            items[index] = item.Kind switch
            {
                PoserItemKind.Object => item with { Source = ReadSource(reader, directories), HostSource = ReadSource(reader, directories), Movable = hasSettings },
                PoserItemKind.Character => ReadCharacter(item, reader, directories, hasSettings),
                PoserItemKind.Light => ReadLight(item, reader, hasSettings),
                PoserItemKind.Camera => item with
                {
                    Fov = reader.ReadSingle(),
                    Output = new(reader.ReadInt32(), reader.ReadInt32()),
                    FocusDistance = hasSettings ? reader.ReadSingle() : PoserItem.DefaultFocusDistance,
                    BlurStrength = hasSettings ? reader.ReadSingle() : 0
                },
                PoserItemKind.Effect => item with { Effect = ReadEffect(reader) },
                PoserItemKind.Surface => item with { Surface = ReadSurface(reader) },
                PoserItemKind.Group => item,
                PoserItemKind.Haze => item with { HazeDensity = reader.ReadSingle() },
                _ => throw new InvalidDataException("Unknown Poser item type.")
            };
            ValidateItem(items[index]);
        }

        ValidateWeatherTargets(items);
        var environment = PoserEnvironment.Default;
        if ((countAndFlags & HasEnvironment) != 0)
        {
            byte skyFlags = reader.ReadByte();
            var sky = (PoserSkyKind)(skyFlags & ~SkyHasScreenSpaceReflections);
            environment = new()
            {
                Sky = sky,
                ScreenSpaceReflections = (skyFlags & SkyHasScreenSpaceReflections) != 0,
                RotationDegrees = reader.ReadSingle(),
                Brightness = reader.ReadSingle(),
                PanoramaSource = sky == PoserSkyKind.Panorama ? ReadSource(reader, directories) : "",
                CubeSources = sky == PoserSkyKind.Cubemap ? ReadCubeSources(reader, directories) : null
            };
            if ((countAndFlags & HasSkyControls) != 0)
                environment = environment with { Sun = ReadCelestial(reader), Moon = ReadCelestial(reader), StarTwinkle = reader.ReadSingle(), Bloom = reader.ReadSingle(), LensFlare = reader.ReadSingle() };
            ValidateEnvironment(environment);
        }
        PoserPerformance? performance = null;
        if ((countAndFlags & HasPerformance) != 0)
        {
            var flags = (PerformanceFlags)reader.ReadByte();
            float scale = reader.ReadSingle();
            string camera = ReadSource(reader, directories);
            string audio = ReadSource(reader, directories);
            int count = CheckCount(reader.ReadInt32(), items.Length);
            var performers = ImmutableDictionary.CreateBuilder<Guid, PoserPerformerTracks>();
            for (int index = 0; index < count; index++)
            {
                stream.ReadExactly(id);
                PoserPerformerTracks tracks = new()
                {
                    Body = ReadSource(reader, directories),
                    Lips = ReadSource(reader, directories),
                    Expression = ReadSource(reader, directories),
                    Gaze = ReadSource(reader, directories)
                };
                tracks = (FocusPointState)reader.ReadByte() switch
                {
                    FocusPointState.Default => tracks,
                    FocusPointState.Offset => tracks with { FocusOffset = ReadVector(reader) },
                    FocusPointState.Excluded => tracks with { ExcludeFromFocus = true },
                    _ => throw new InvalidDataException("Invalid MMD focus point state.")
                };
                if ((flags & PerformanceFlags.HasFocusReferences) != 0 && reader.ReadBoolean())
                    tracks = tracks with { FocusReferencePosition = ReadVector(reader) };
                if (!performers.TryAdd(new Guid(id), tracks))
                    throw new InvalidDataException("Duplicate MMD performer.");
            }
            performance = new()
            {
                Performers = performers.ToImmutable(),
                AvoidObstructions = (flags & PerformanceFlags.AvoidObstructions) != 0,
                CharacterRelativeCamera = (flags & PerformanceFlags.CharacterRelativeCamera) != 0,
                CameraScale = scale,
                CameraMotion = camera,
                Audio = audio
            };
            ValidatePerformance(performance, items);
        }
        if (stream.Position != stream.Length)
            throw new InvalidDataException("Unexpected data at the end of the Poser scene.");

        return new(items, environment, performance);
    }

    private static void ValidateEnvironment(PoserEnvironment environment)
    {
        ValidateCelestial(environment.Sun);
        ValidateCelestial(environment.Moon);
        if (environment.StarTwinkle is not (>= 0 and <= 1) || environment.Bloom is not (>= 0 and <= 1) || environment.LensFlare is not (>= 0 and <= 1))
            throw new InvalidDataException("Invalid Poser sky effects.");
        if ((environment.Sky == PoserSkyKind.Cubemap) != (environment.CubeSources is not null))
            throw new InvalidDataException("Invalid Poser skybox sources.");
        if (environment.CubeSources is { } sources)
        {
            foreach (var face in PoserCubeSources.Faces)
            {
                if (sources[face].Length == 0)
                    throw new InvalidDataException($"Missing skybox face {PoserCubeSources.Label(face)}.");
            }
        }
        if (!Enum.IsDefined(environment.Sky) || !(environment.RotationDegrees is >= -180 and <= 180) ||
            !(environment.Brightness is >= 0 and <= PoserEnvironment.MaximumBrightness) || (environment.Sky == PoserSkyKind.Panorama) != (environment.PanoramaSource.Length != 0))
            throw new InvalidDataException("Invalid Poser sky settings.");
    }

    private static void ValidateCelestial(PoserCelestialSettings body)
    {
        if (body.Azimuth is not (>= 0 and <= 360) || body.Elevation is not (>= 0 and <= 90) || body.Diameter is not (>= 0.1f and <= PoserCelestialSettings.MaximumDiameter) ||
            body.Cover is not (>= 0 and <= 1) || body.Strength is not (>= 0 and <= PoserCelestialSettings.MaximumStrength))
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

    private static PoserCelestialSettings ReadCelestial(BinaryReader reader)
    {
        return new() { Azimuth = reader.ReadSingle(), Elevation = reader.ReadSingle(), Diameter = reader.ReadSingle(), Cover = reader.ReadSingle(), Strength = reader.ReadSingle() };
    }

    private static PoserCubeSources ReadCubeSources(BinaryReader reader, Directories directories)
    {
        return new()
        {
            PositiveX = ReadSource(reader, directories),
            NegativeX = ReadSource(reader, directories),
            PositiveY = ReadSource(reader, directories),
            NegativeY = ReadSource(reader, directories),
            PositiveZ = ReadSource(reader, directories),
            NegativeZ = ReadSource(reader, directories)
        };
    }

    private static void ValidateIdentity(HashSet<Guid> identities, Guid id, Guid parent)
    {
        if (parent != Guid.Empty && !identities.Contains(parent))
            throw new InvalidDataException("A scene item's parent must precede it in the scene.");
        if (id == Guid.Empty || !identities.Add(id))
            throw new InvalidDataException("Invalid or duplicate Poser item ID.");
    }

    private static void ValidateWeatherTargets(IReadOnlyList<PoserItem> items)
    {
        Dictionary<Guid, PoserSurfaceKind>? patches = null;
        for (int index = 0; index < items.Count; index++)
        {
            if (items[index].Effect is not { } weather || weather.SurfaceTarget == Guid.Empty)
                continue;
            if (patches is null)
            {
                patches = [];
                for (int patch = 0; patch < items.Count; patch++)
                    if (items[patch] is { Kind: PoserItemKind.Surface, Surface: { } surface } item)
                        patches[item.Id] = surface.Kind;
            }
            if (!patches.TryGetValue(weather.SurfaceTarget, out var kind) || !PoserSurfaceSettings.CanAccumulate(weather.Kind, kind))
                throw new InvalidDataException("Invalid Poser weather accumulation target.");
        }
    }

    private static void ValidateItem(PoserItem item)
    {
        if (!item.Position.IsFinite() || !item.Rotation.IsFinite() || !item.Scale.IsFinite() || !item.Shear.IsFinite() || item.Scale.X == 0 || item.Scale.Y == 0 || item.Scale.Z == 0)
            throw new InvalidDataException("Invalid Poser item transform.");
        if (item.Kind == PoserItemKind.Camera && (!(item.Fov is >= PoserItem.MinimumFov and <= PoserItem.MaximumFov) || item.Output.X is < PoserItem.MinimumOutputDimension or > PoserItem.MaximumOutputDimension || item.Output.Y is < PoserItem.MinimumOutputDimension or > PoserItem.MaximumOutputDimension))
            throw new InvalidDataException("Invalid Poser camera lens or output dimensions.");
        if (item.Kind == PoserItemKind.Camera && (item.FocusDistance is not (>= PoserItem.MinimumFocusDistance and <= PoserItem.CameraFarDistance) || item.BlurStrength is not (>= 0 and <= 1)))
            throw new InvalidDataException("Invalid Poser camera focus settings.");
        if (item.Kind == PoserItemKind.Light && (!Enum.IsDefined(item.LightKind) || !float.IsFinite(item.Intensity) || !float.IsFinite(item.LightRange) || item.LightRange <= 0 || !new Vector4(item.LightColor.R, item.LightColor.G, item.LightColor.B, item.LightColor.A).IsFinite() ||
            item.LightKind == PoserLightKind.Spot && !(item.Fov is >= PoserItem.MinimumFov and <= PoserItem.MaximumFov)))
            throw new InvalidDataException("Invalid Poser light settings.");
        if (item.Kind == PoserItemKind.Character && (item.Pose.Clip < 0 || !float.IsFinite(item.Pose.Frame) || item.Pose.Frame < 0))
            throw new InvalidDataException("Invalid Poser character pose or expression.");
        if (item.Kind == PoserItemKind.Character && (item.StyleIndex < 0 || !Enum.IsDefined(item.Outfit) || item.Clothing is not (ClothingPreviewState.Dressed or ClothingPreviewState.PartlyUndressed or ClothingPreviewState.Underwear or ClothingPreviewState.Naked)))
            throw new InvalidDataException("Invalid Poser character style, outfit, or clothing state.");
        if (item.Kind == PoserItemKind.Effect)
            ValidateEffect(item.Effect);
        if (item.Kind == PoserItemKind.Surface)
            ValidateSurface(item.Surface);
        if (item.Kind == PoserItemKind.Haze && item.HazeDensity is not (>= 0 and <= PoserItem.MaximumHazeDensity))
            throw new InvalidDataException("Invalid Poser haze density.");
    }

    private static void ValidateEffect(PoserEffectSettings? effect)
    {
        if (effect is null || !Enum.IsDefined(effect.Kind) || effect.Count < 1 || effect.Count > effect.MaximumCount ||
            effect.BuildupRate is not (>= 0 and <= 1) || (effect.SurfaceTarget != Guid.Empty && effect.Kind is not (PoserEffectKind.Rain or PoserEffectKind.Snow)) ||
            effect.Size is not (>= PoserEffectSettings.MinimumSize and <= PoserEffectSettings.MaximumSize) ||
            !(effect.Spread >= PoserEffectSettings.MinimumExtent && effect.Spread <= effect.MaximumExtent) ||
            !(effect.Height >= PoserEffectSettings.MinimumExtent && effect.Height <= effect.MaximumExtent) ||
            effect.Speed is not (>= 0 and <= PoserEffectSettings.MaximumSpeed) || effect.Wind is not (>= -PoserEffectSettings.MaximumWind and <= PoserEffectSettings.MaximumWind) ||
            effect.Lifetime is not (>= PoserEffectSettings.MinimumLifetime and <= PoserEffectSettings.MaximumLifetime) ||
            effect.Pulse is not (>= 0 and <= PoserEffectSettings.MaximumPulse) || effect.Flicker is not (>= 0 and <= 1) ||
            effect.GlowBrightness is not (>= 0 and <= PoserEffectSettings.MaximumGlowBrightness) ||
            effect.LightEnergy is not (>= 0 and <= PoserEffectSettings.MaximumLightEnergy) || !float.IsFinite(effect.Time) || effect.Time < 0 ||
            !float.IsFinite(effect.MotionTime) || effect.MotionTime < 0 ||
            effect.Tint.R is not (>= 0 and <= 1) || effect.Tint.G is not (>= 0 and <= 1) || effect.Tint.B is not (>= 0 and <= 1) || effect.Tint.A is not (>= 0 and <= 1))
            throw new InvalidDataException("Invalid Poser effect settings.");
    }

    private static void WriteEffect(BinaryWriter writer, PoserEffectSettings effect)
    {
        bool hasBuildup = effect.SurfaceTarget != Guid.Empty || effect.BuildupRate != PoserEffectSettings.DefaultBuildupRate;
        writer.Write((byte)((byte)effect.Kind | (hasBuildup ? HasBuildupSettings : 0)));
        writer.Write(effect.Seed);
        writer.Write(effect.Count);
        writer.Write(effect.Size);
        writer.Write(effect.Spread);
        writer.Write(effect.Height);
        writer.Write(effect.Speed);
        writer.Write(effect.Wind);
        writer.Write(effect.Lifetime);
        writer.Write(effect.Pulse);
        writer.Write(effect.Flicker);
        writer.Write(effect.GlowBrightness);
        writer.Write(effect.LightEnergy);
        writer.Write(effect.Tint.R);
        writer.Write(effect.Tint.G);
        writer.Write(effect.Tint.B);
        writer.Write(effect.Tint.A);
        writer.Write(effect.Frozen);
        writer.Write(effect.Time);
        writer.Write(effect.MotionTime);
        if (hasBuildup)
        {
            Span<byte> target = stackalloc byte[GuidBytes];
            effect.SurfaceTarget.TryWriteBytes(target);
            writer.Write(target);
            writer.Write(effect.BuildupRate);
        }
    }

    private static PoserEffectSettings ReadEffect(BinaryReader reader)
    {
        byte flags = reader.ReadByte();
        var effect = new PoserEffectSettings((PoserEffectKind)(flags & ~HasBuildupSettings), reader.ReadInt32())
        {
            Count = reader.ReadInt32(),
            Size = reader.ReadSingle(),
            Spread = reader.ReadSingle(),
            Height = reader.ReadSingle(),
            Speed = reader.ReadSingle(),
            Wind = reader.ReadSingle(),
            Lifetime = reader.ReadSingle(),
            Pulse = reader.ReadSingle(),
            Flicker = reader.ReadSingle(),
            GlowBrightness = reader.ReadSingle(),
            LightEnergy = reader.ReadSingle(),
            Tint = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            Frozen = reader.ReadBoolean(),
            Time = reader.ReadSingle(),
            MotionTime = reader.ReadSingle()
        };
        if ((flags & HasBuildupSettings) == 0)
            return effect;
        Span<byte> target = stackalloc byte[GuidBytes];
        reader.BaseStream.ReadExactly(target);

        return effect with { SurfaceTarget = new Guid(target), BuildupRate = reader.ReadSingle() };
    }

    private static void ValidateSurface(PoserSurfaceSettings? surface)
    {
        if (surface is null || !Enum.IsDefined(surface.Kind) || !Enum.IsDefined(surface.ReflectionResolution) || (!surface.IsWater && surface.ReflectionResolution != PoserReflectionResolution.Pixels512) ||
            surface.Coverage is not (>= 0 and <= 1) || surface.Reflection is not (>= 0 and <= 1) ||
            surface.RippleStrength is not (>= 0 and <= 1) || surface.RippleScale is not (>= PoserSurfaceSettings.MinimumRippleScale and <= PoserSurfaceSettings.MaximumRippleScale) ||
            surface.RippleSpeed is not (>= 0 and <= PoserSurfaceSettings.MaximumRippleSpeed) || !float.IsFinite(surface.Phase) || surface.Phase < 0 ||
            surface.Deposit.Length is not (0 or PoserSurfaceSettings.MapBytes) || surface.Tint.R is not (>= 0 and <= 1) ||
            surface.Tint.G is not (>= 0 and <= 1) || surface.Tint.B is not (>= 0 and <= 1) || surface.Tint.A is not (>= 0 and <= 1))
            throw new InvalidDataException("Invalid Poser surface settings.");
    }

    private static void WriteSurface(BinaryWriter writer, PoserSurfaceSettings surface)
    {
        bool customResolution = surface.ReflectionResolution != PoserReflectionResolution.Pixels512;
        writer.Write((byte)((int)surface.Kind | (customResolution ? HasReflectionResolution : 0)));
        if (customResolution)
            writer.Write((ushort)surface.ReflectionResolution);
        writer.Write(surface.Tint.R);
        writer.Write(surface.Tint.G);
        writer.Write(surface.Tint.B);
        writer.Write(surface.Tint.A);
        writer.Write(surface.Coverage);
        writer.Write(surface.Reflection);
        writer.Write(surface.RippleStrength);
        writer.Write(surface.RippleScale);
        writer.Write(surface.RippleSpeed);
        writer.Write(surface.Frozen);
        writer.Write(surface.Phase);
        writer.Write(surface.Deposit.Length != 0);
        writer.Write(surface.Deposit);
    }

    private static PoserSurfaceSettings ReadSurface(BinaryReader reader)
    {
        byte kind = reader.ReadByte();
        var surface = new PoserSurfaceSettings((PoserSurfaceKind)(kind & ~HasReflectionResolution))
        {
            ReflectionResolution = (kind & HasReflectionResolution) != 0 ? (PoserReflectionResolution)reader.ReadUInt16() : PoserReflectionResolution.Pixels512,
            Tint = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            Coverage = reader.ReadSingle(),
            Reflection = reader.ReadSingle(),
            RippleStrength = reader.ReadSingle(),
            RippleScale = reader.ReadSingle(),
            RippleSpeed = reader.ReadSingle(),
            Frozen = reader.ReadBoolean(),
            Phase = reader.ReadSingle()
        };
        if (!reader.ReadBoolean())
            return surface;
        var deposit = new byte[PoserSurfaceSettings.MapBytes];
        reader.BaseStream.ReadExactly(deposit);

        return surface with { Deposit = deposit };
    }

    private static PoserItem ReadLight(PoserItem item, BinaryReader reader, bool hasRange)
    {
        byte kindAndFlags = reader.ReadByte();
        var kind = (PoserLightKind)(kindAndFlags & ~LightShadowsDisabled);
        if (hasRange && kind is not (PoserLightKind.Point or PoserLightKind.Spot))
            throw new InvalidDataException("Unexpected range for this Poser light type.");
        return item with
        {
            LightKind = kind,
            CastShadows = (kindAndFlags & LightShadowsDisabled) == 0,
            LightColor = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            Intensity = reader.ReadSingle(),
            Fov = kind == PoserLightKind.Spot ? reader.ReadSingle() : item.Fov,
            LightRange = hasRange ? reader.ReadSingle() : PoserItem.DefaultLightRange
        };
    }

    private static PoserItem ReadCharacter(PoserItem item, BinaryReader reader, Directories directories, bool hasAppearance)
    {
        string source = ReadSource(reader, directories);
        int styleIndex = hasAppearance ? reader.ReadInt32() : 0;
        byte wardrobe = hasAppearance ? reader.ReadByte() : (byte)ClothingPreviewState.Dressed;

        return item with { Source = source, StyleIndex = styleIndex, Outfit = (WardrobeSlot)(wardrobe >> OutfitShift), Clothing = (ClothingPreviewState)(wardrobe & ClothingMask), Pose = ReadPose(reader) };
    }

    private static void WritePose(BinaryWriter writer, PoserPose pose)
    {
        writer.Write(pose.Clip);
        writer.Write(pose.Frame);
        var face = pose.Face;
        writer.Write(face.Expression.Eyes);
        writer.Write(face.Expression.Brow);
        writer.Write(face.Expression.Mouth);
        writer.Write(face.Expression.PhotoGazeDegrees.X);
        writer.Write(face.Expression.PhotoGazeDegrees.Y);
        writer.Write(CheckCount(pose.Joints.Count, MaximumJoints));
        writer.Write(face.LeftEye);
        writer.Write(face.RightEye);
        writer.Write(face.Mouth);
        writer.Write(face.Tongue);
        writer.Write(face.Expression.Blush);
        writer.Write(face.Expression.BlushLines);
        writer.Write(face.Expression.TearMode);
        writer.Write(face.Expression.PhotoTongueSample ?? -1);
        writer.Write(pose.PhysicsPaused);
        foreach (var (joint, transform) in pose.Joints)
        {
            if (!transform.IsFinite())
                throw new InvalidDataException("Invalid Poser joint transform.");

            writer.Write(joint);
            WriteVector(writer, transform.Basis.X);
            WriteVector(writer, transform.Basis.Y);
            WriteVector(writer, transform.Basis.Z);
            WriteVector(writer, transform.Origin);
        }
    }

    private static PoserPose ReadPose(BinaryReader reader)
    {
        var pose = new PoserPose { Clip = reader.ReadInt32(), Frame = reader.ReadSingle() };
        var expression = pose.Face.Expression with { Eyes = reader.ReadInt32(), Brow = reader.ReadInt32(), Mouth = reader.ReadInt32(), PhotoGazeDegrees = new(reader.ReadSingle(), reader.ReadSingle()) };
        if ((uint)expression.Eyes >= EyeExpressionCount || (uint)expression.Brow >= BrowExpressionCount || (uint)expression.Mouth >= MouthExpressionCount || !expression.PhotoGazeDegrees.IsFinite())
            throw new InvalidDataException("Invalid Poser face expression.");
        int jointCount = CheckCount(reader.ReadInt32(), MaximumJoints);
        float left = ReadAmount(reader, 9);
        float right = ReadAmount(reader, 9);
        float mouth = ReadAmount(reader, 18);
        float tongue = ReadAmount(reader, 9);
        expression = expression with { Blush = ReadAmount(reader, 1), BlushLines = ReadAmount(reader, 1), TearMode = reader.ReadInt32() };
        float sample = reader.ReadSingle();
        if (expression.TearMode is < 0 or > 3 || !(sample == -1 || sample is >= 0 and <= 9))
            throw new InvalidDataException("Invalid Poser face effect.");
        pose = pose with { Face = new(expression with { PhotoTongueSample = sample < 0 ? null : sample }, left, right, mouth, tongue), PhysicsPaused = reader.ReadBoolean() };
        if (jointCount == 0)
            return pose;

        var joints = new Dictionary<string, Transform3D>(jointCount, StringComparer.Ordinal);
        for (int index = 0; index < jointCount; index++)
        {
            string joint = reader.ReadString();
            var transform = new Transform3D(new Basis(ReadVector(reader), ReadVector(reader), ReadVector(reader)), ReadVector(reader));
            if (!transform.IsFinite() || !joints.TryAdd(joint, transform))
                throw new InvalidDataException("Invalid or duplicate Poser joint transform.");
        }

        return pose with { Joints = joints };
    }

    private static float ReadAmount(BinaryReader reader, float maximum)
    {
        float amount = reader.ReadSingle();
        return amount >= 0 && amount <= maximum ? amount : throw new InvalidDataException("Invalid Poser face setting.");
    }

    private static void WriteSource(BinaryWriter writer, string source, IReadOnlySet<string> embeddedFiles)
    {
        if (source.Length == 0)
        {
            writer.Write((byte)SourceLocation.None);
            return;
        }
        if (!embeddedFiles.Contains(source))
            throw new InvalidDataException($"Missing embedded scene asset '{source}'.");
        writer.Write((byte)SourceLocation.Scene);
        writer.Write(source);
    }

    private static string ReadSource(BinaryReader reader, Directories directories)
    {
        var location = (SourceLocation)reader.ReadByte();
        if (location == SourceLocation.None)
            return "";

        string source = reader.ReadString();
        if (source.Length == 0)
            throw new InvalidDataException("Empty Poser source reference.");
        if (directories.EmbeddedFiles is { } files)
        {
            if (location != SourceLocation.Scene || !files.Contains(source))
                throw new InvalidDataException($"Unknown embedded scene asset '{source}'.");
            return Path.GetFullPath(source, directories.Scene);
        }

        return location switch
        {
            SourceLocation.Installation when !Path.IsPathRooted(source) => ResolveInstallationPath(source, directories.Installation),
            SourceLocation.Scene when !Path.IsPathRooted(source) => Path.GetFullPath(source, directories.Scene),
            SourceLocation.Absolute when Path.IsPathFullyQualified(source) => Path.GetFullPath(source),
            SourceLocation.Absolute when IsForeignAbsolutePath(source) => source,
            SourceLocation.Document when PoserItem.IsDocumentSource(source) => source,
            _ => throw new InvalidDataException("Invalid Poser source reference.")
        };
    }

    private static string ResolveInstallationPath(string source, string installation)
    {
        string basePath = Path.GetFullPath(installation);
        string relative = Path.GetRelativePath(basePath, Path.GetFullPath(source, basePath));

        return IsInside(relative) ? Path.Combine(installation, relative) : throw new InvalidDataException("Poser source is outside the AA2 installation.");
    }

    private static bool IsForeignAbsolutePath(string source)
    {
        return source.StartsWith('/') || (source.Length >= 3 && char.IsAsciiLetter(source[0]) && source[1] == ':' && source[2] == '/');
    }

    private static bool IsInside(string relative)
    {
        return relative.Length != 0 && !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith("../", StringComparison.Ordinal) && !relative.StartsWith("..\\", StringComparison.Ordinal);
    }

    private static int CheckCount(int count, int maximum)
    {
        return count >= 0 && count <= maximum ? count : throw new InvalidDataException("Invalid Poser scene entry count.");
    }

    private static void WriteVector(BinaryWriter writer, Vector3 vector)
    {
        writer.Write(vector.X);
        writer.Write(vector.Y);
        writer.Write(vector.Z);
    }

    private static Vector3 ReadVector(BinaryReader reader)
    {
        return new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }
}
