using System.Collections.Immutable;
using System.Text;
using AAReborn.Characters.Appearance;
using AAReborn.Poser;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Mmd;
using AAReborn.Rendering.Characters.Shared.Face;
using Godot;
using CharacterFaceAnimation = AAReborn.Rendering.Characters.Shared.Face.CharacterFaceAnimation;

namespace AAReborn.Formats.Reborn;

internal static partial class PoserSceneFormat
{
    internal const int MaximumSceneBytes = 64 * 1024 * 1024;
    private const int MaximumItems = 65536;
    private const int HasPerformance = 1 << 28;
    private const int HasEnvironment = 1 << 30;
    private const int HasSkyControls = 1 << 29;
    private const int MaximumJoints = 4096;

    private const int HasRightGaze = int.MinValue;
    private const int HasFaceSample = 1 << 30;

    // The unused bits below HasFaceSample identify the nonzero facial offsets that follow the sample.
    private const int HiddenHighlights = 1 << 13;
    private const int FaceAdjustmentShift = 14;
    private const int FaceAdjustmentMask = ushort.MaxValue << FaceAdjustmentShift;
    private const int MaximumFaceJoints = 256;
    private const int GuidBytes = 16;
    private const byte HasParent = 0x80;
    private const byte HasShear = 0x40;
    private const byte Hidden = 0x20;
    private const byte HasItemSettings = 0x10;
    private const byte LightShadowsDisabled = 0x80;
    private const int OutfitShift = 4;

    private const int ClothingMask = 0b0000_0011;
    private const int OutfitMask = 0b0011_0000;
    private const int BloodMask = 1 << 3;

    private const int MouthLiquidMask = 1 << 6;

    private const int CoverageLow = 1 << 7;
    private const int CoverageHigh = 1 << 2;
    internal static readonly UTF8Encoding Encoding = new(false, true);
    internal static ReadOnlySpan<byte> Signature => "AARPOSER"u8;

    internal static void ValidateSignature(ReadOnlySpan<byte> signature)
    {
        if (!signature.SequenceEqual(Signature))
            throw new InvalidDataException("Unrecognized Poser scene file.");
    }

    internal static void Write(Stream stream, PoserScene scene, IReadOnlySet<string> embeddedFiles)
    {
        long metadataStart = stream.Position;
        using var writer = new BinaryWriter(stream, Encoding, true);
        writer.Write(Signature);
        WriteStage(writer, scene, embeddedFiles, metadataStart);
        WriteOutfits(writer, scene.Outfits);
        WriteSession(writer, scene);
        writer.Write(CheckCount(scene.Album.Count, MaximumItems));

        foreach (PoserPage page in scene.Album)
        {
            writer.Write(page.Chapter);
            writer.Write(page.Number);
            writer.Write(page.Delay);
            writer.Write(page.Still.Preview.Length);
            writer.Write(page.Still.Preview);
            WriteStage(writer, page.Still, embeddedFiles, metadataStart);
            WriteSession(writer, page.Still);
        }

        if (stream.Position - metadataStart > MaximumSceneBytes)
            throw new InvalidDataException("Poser scene is too large.");
    }

    private static void WriteStage(BinaryWriter writer, PoserScene scene, IReadOnlySet<string> embeddedFiles, long metadataStart)
    {
        Stream stream = writer.BaseStream;
        bool hasEnvironment = scene.Environment != PoserEnvironment.Default;
        writer.Write(CheckCount(scene.Items.Count, MaximumItems) | (scene.Performance is null ? 0 : HasPerformance) | (hasEnvironment ? HasEnvironment | HasSkyControls : 0));
        var identities = new HashSet<Guid>(scene.Items.Count);
        Span<byte> id = stackalloc byte[GuidBytes];

        foreach (PoserItem item in scene.Items)
        {
            ValidateIdentity(identities, item.Id, item.ParentId);
            ValidateItem(item);
            item.Id.TryWriteBytes(id);
            writer.Write(id);
            var kind = (byte)item.Kind;

            if (item.ParentId != Guid.Empty)
                kind |= HasParent;

            if (item.Shear != Vector3.Zero)
                kind |= HasShear;

            if (item.Hidden)
                kind |= Hidden;

            if (item.AnimatedCollision || (item.Kind == PoserItemKind.Character && (item.BodyEffects != default || item.StyleIndex != 0 || item.Outfit != WardrobeSlot.Uniform || item.Clothing != ClothingPreviewState.Dressed)) || (item.Kind == PoserItemKind.Camera && (item.FocusDistance != PoserItem.DefaultFocusDistance || item.BlurStrength != 0)) || (item.Kind == PoserItemKind.Light && item.LightKind is PoserLightKind.Point or PoserLightKind.Spot && item.LightRange != PoserItem.DefaultLightRange))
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
                        writer.Write(WardrobeByte(item));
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
                case PoserItemKind.Group:
                    break;
                default:
                    throw new InvalidDataException("Unknown Poser item type.");
            }

            if (stream.Position - metadataStart > MaximumSceneBytes)
                throw new InvalidDataException("Poser scene is too large.");
        }

        if (hasEnvironment)
        {
            WriteSky(writer, scene.Environment, embeddedFiles);

            if (stream.Position - metadataStart > MaximumSceneBytes)
                throw new InvalidDataException("Poser scene is too large.");
        }

        if (scene.Performance is { } performance)
        {
            ValidatePerformance(performance, scene.Items);
            PerformanceFlags flags = PerformanceFlags.Playlists;

            if (performance.AvoidObstructions)
                flags |= PerformanceFlags.AvoidObstructions;

            if (performance.CharacterRelativeCamera)
                flags |= PerformanceFlags.CharacterRelativeCamera;

            writer.Write((byte)flags);
            writer.Write(performance.CameraScale);
            WriteSource(writer, performance.CameraMotion, embeddedFiles);
            WriteSource(writer, performance.Audio, embeddedFiles);
            WriteTiming(writer, performance.CameraTiming);
            WriteTiming(writer, performance.AudioTiming);
            writer.Write(CheckCount(performance.Performers.Count, MaximumItems));

            foreach ((Guid actor, PoserPerformerTracks tracks) in performance.Performers)
            {
                actor.TryWriteBytes(id);
                writer.Write(id);

                WritePerformer(writer, tracks, embeddedFiles);
            }

            WriteSequence(writer, performance.Sequence);
        }
    }

    private static void WriteTiming(BinaryWriter writer, AssignmentTiming? timing)
    {
        writer.Write(timing is not null);

        if (timing is null)
            return;

        ValidateTiming(timing);
        writer.Write(timing.Start);
        writer.Write(timing.Length);
        writer.Write(timing.In);
        writer.Write(timing.Out);
        writer.Write(timing.Speed);
        writer.Write(timing.Repeat);
    }

    private static AssignmentTiming? ReadTiming(BinaryReader reader)
    {
        if (!reader.ReadBoolean())
            return null;

        var timing = new AssignmentTiming(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble(), reader.ReadBoolean());
        ValidateTiming(timing);

        return timing;
    }

    private static void ValidateTiming(AssignmentTiming timing)
    {
        if (!double.IsFinite(timing.End + timing.Out) || timing.Start < 0 || timing.Length <= 0 || !(timing.In >= 0 && timing.Out > timing.In) || timing.Speed is not (>= .1 and <= 4))
            throw new InvalidDataException("Invalid track timing.");
    }

    private static void WritePerformer(BinaryWriter writer, PoserPerformerTracks tracks, IReadOnlySet<string> embeddedFiles)
    {
        WritePlaylist(writer, tracks, embeddedFiles);

        foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
            WriteSource(writer, tracks.Source(layer), embeddedFiles);

        FocusPointState focus = tracks.ExcludeFromFocus ? FocusPointState.Excluded : tracks.FocusOffset.HasValue ? FocusPointState.Offset : FocusPointState.Default;
        writer.Write((byte)focus);

        if (tracks.FocusOffset is { } offset)
            WriteVector(writer, offset);

        writer.Write(tracks.FocusReferencePosition.HasValue);

        if (tracks.FocusReferencePosition is { } reference)
            WriteVector(writer, reference);

        foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
            WriteTiming(writer, tracks.Timing(layer));
    }

    private static PoserPerformerTracks ReadPerformer(BinaryReader reader, Directories directories, PerformanceFlags flags)
    {
        bool playlists = (flags & PerformanceFlags.Playlists) != 0;
        string body = playlists ? "" : ReadSource(reader, directories);
        PoserPerformerTracks tracks = playlists ? ReadPlaylist(reader, directories) : new PoserPerformerTracks();

        tracks = tracks with
        {
            Lips = ReadSource(reader, directories),
            Expression = ReadSource(reader, directories),
            Gaze = ReadSource(reader, directories)
        };

        tracks = (FocusPointState)reader.ReadByte() switch
        {
            FocusPointState.Default => tracks,
            FocusPointState.Offset => tracks with
            {
                FocusOffset = ReadVector(reader)
            },
            FocusPointState.Excluded => tracks with
            {
                ExcludeFromFocus = true
            },
            _ => throw new InvalidDataException("Invalid MMD focus point state.")
        };

        if ((flags & (PerformanceFlags.Playlists | PerformanceFlags.HasFocusReferences)) != 0 && reader.ReadBoolean())
            tracks = tracks with
            {
                FocusReferencePosition = ReadVector(reader)
            };

        bool timed = (flags & (PerformanceFlags.Playlists | PerformanceFlags.Sequence)) != 0;

        if (!playlists)
        {
            AssignmentTiming? timing = timed ? ReadTiming(reader) : null;

            if (body.Length > 0)
                tracks = ImportBody(tracks, body, timing);
            else if (timing is not null)
                throw new InvalidDataException("Missing timed body motion.");
        }

        if (!timed)
            return tracks;

        foreach (PerformanceTrack layer in PoserPerformerTracks.Layers)
        {
            if (ReadTiming(reader) is not { } timing)
                continue;

            if (tracks.Source(layer).Length == 0)
                throw new InvalidDataException("Missing timed performer track source.");

            tracks = tracks.WithTiming(layer, timing);
        }

        return tracks;
    }

    private static void ValidatePerformance(PoserPerformance performance, IReadOnlyList<PoserItem> items)
    {
        if ((performance.CameraTiming is not null && performance.CameraMotion.Length == 0) || (performance.AudioTiming is not null && performance.Audio.Length == 0))
            throw new InvalidDataException("Missing timed track source.");

        if (!float.IsFinite(performance.CameraScale) || performance.CameraScale < 0 || (performance.CameraMotion.Length != 0 && performance.CameraScale == 0))
            throw new InvalidDataException("Invalid VMD camera scale.");

        var targets = new Dictionary<Guid, PoserItemKind>(items.Count);

        foreach (PoserItem item in items)
            targets.Add(item.Id, item.Kind);

        try
        {
            _ = new PlaylistSchedule(performance);
        }
        catch (PlaylistConflict error)
        {
            throw new InvalidDataException("Circular playlist links.", error);
        }

        foreach ((Guid actor, PoserPerformerTracks tracks) in performance.Performers)
        {
            if (!targets.TryGetValue(actor, out PoserItemKind kind) || kind is not (PoserItemKind.Character or PoserItemKind.Object) || !tracks.HasTracks || (tracks.FocusOffset is { } offset && !offset.IsFinite()) || (tracks.FocusReferencePosition is { } reference && !reference.IsFinite()))
                throw new InvalidDataException("Invalid performer or focus point.");

            tracks.ValidateSources();

            if (kind == PoserItemKind.Object && (tracks.HasFaceFiles || tracks.Clips.Any(static clip => clip.Kind != SequenceSource.Gltf || clip.IsAvatar || clip.HasVmd)))
                throw new InvalidDataException("Invalid object animation.");
        }
    }

    internal static PoserScene Read(Stream stream, Directories directories)
    {
        if (stream.Length - stream.Position > MaximumSceneBytes)
            throw new InvalidDataException("Poser scene is too large.");

        using var reader = new BinaryReader(stream, Encoding, true);
        Span<byte> signature = stackalloc byte[Signature.Length];
        stream.ReadExactly(signature);

        ValidateSignature(signature);
        PoserScene scene = ReadStage(reader, directories);
        PoserOutfit[] outfits = ReadOutfits(reader);
        PoserSession? session = ReadSession(reader, (PoserItem[])scene.Items, outfits.Length);
        var pages = new PoserPage[CheckCount(reader.ReadInt32(), MaximumItems)];

        for (var index = 0; index < pages.Length; index++)
        {
            int chapter = reader.ReadInt32();
            int number = reader.ReadInt32();
            float delay = reader.ReadSingle();

            if (chapter is < 1 or > PoserPage.MaximumNumber || number is < 1 or > PoserPage.MaximumNumber || delay is not (>= PoserPage.MinimumDelay and <= PoserPage.MaximumDelay) || (index > 0 && (pages[index - 1].Chapter > chapter || (pages[index - 1].Chapter == chapter && pages[index - 1].Number >= number))))
                throw new InvalidDataException("Invalid album page.");

            int length = CheckCount(reader.ReadInt32(), MaximumSceneBytes);

            if (length < 24 || length > stream.Length - stream.Position)
                throw new InvalidDataException("Invalid album thumbnail.");

            byte[] thumbnail = reader.ReadBytes(length);
            PoserScene still = ReadStage(reader, directories);
            PoserSession? view = ReadSession(reader, (PoserItem[])still.Items, outfits.Length);

            if (still.Performance is not null || view is not { Previewing: false, Watching: false, Physics.Count: 0 })
                throw new InvalidDataException("An album page must be a still.");

            pages[index] = new PoserPage(chapter, number, delay, still with
            {
                Preview = thumbnail,
                Session = view
            });
        }

        if (stream.Position != stream.Length)
            throw new InvalidDataException("Unexpected data at the end of the Poser scene.");

        return scene with
        {
            Session = session,
            Outfits = outfits,
            Album = pages
        };
    }

    private static PoserScene ReadStage(BinaryReader reader, Directories directories)
    {
        Stream stream = reader.BaseStream;

        int countAndFlags = reader.ReadInt32();

        if ((countAndFlags & HasSkyControls) != 0 && (countAndFlags & HasEnvironment) == 0)
            throw new InvalidDataException("Sky controls require an environment.");

        var items = new PoserItem[CheckCount(countAndFlags & ~(HasEnvironment | HasSkyControls | HasPerformance), MaximumItems)];
        var identities = new HashSet<Guid>(items.Length);
        Span<byte> id = stackalloc byte[GuidBytes];

        for (var index = 0; index < items.Length; index++)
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
                PoserItemKind.Object => item with
                {
                    Source = ReadSource(reader, directories),
                    HostSource = ReadSource(reader, directories),
                    AnimatedCollision = hasSettings
                },
                PoserItemKind.Character => ReadCharacter(item, reader, directories, hasSettings),
                PoserItemKind.Light => ReadLight(item, reader, hasSettings),
                PoserItemKind.Camera => item with
                {
                    Fov = reader.ReadSingle(),
                    Output = new Vector2I(reader.ReadInt32(), reader.ReadInt32()),
                    FocusDistance = hasSettings ? reader.ReadSingle() : PoserItem.DefaultFocusDistance,
                    BlurStrength = hasSettings ? reader.ReadSingle() : 0
                },
                PoserItemKind.Group => item,
                _ => throw new InvalidDataException("Unknown Poser item type.")
            };

            ValidateItem(items[index]);
        }

        PoserEnvironment environment = PoserEnvironment.Default;

        if ((countAndFlags & HasEnvironment) != 0)
            environment = ReadSky(reader, directories, (countAndFlags & HasSkyControls) != 0);

        PoserPerformance? performance = null;

        if ((countAndFlags & HasPerformance) != 0)
        {
            var flags = (PerformanceFlags)reader.ReadByte();
            bool timed = (flags & (PerformanceFlags.Playlists | PerformanceFlags.Sequence)) != 0;
            float scale = reader.ReadSingle();
            string camera = ReadSource(reader, directories);
            string audio = ReadSource(reader, directories);
            AssignmentTiming? cameraTiming = timed ? ReadTiming(reader) : null;
            AssignmentTiming? audioTiming = timed ? ReadTiming(reader) : null;
            int count = CheckCount(reader.ReadInt32(), items.Length);
            ImmutableDictionary<Guid, PoserPerformerTracks>.Builder performers = ImmutableDictionary.CreateBuilder<Guid, PoserPerformerTracks>();

            for (var index = 0; index < count; index++)
            {
                stream.ReadExactly(id);
                PoserPerformerTracks tracks = ReadPerformer(reader, directories, flags);

                if (!performers.TryAdd(new Guid(id), tracks))
                    throw new InvalidDataException("Duplicate MMD performer.");
            }

            PoserSequence sequence = timed ? ReadSequence(reader) : PoserSequence.Empty;

            if ((flags & PerformanceFlags.Playlists) == 0 && (flags & PerformanceFlags.Sequence) != 0)
                ImportTimelineMotions(reader, directories, performers);

            performance = new PoserPerformance
            {
                Sequence = sequence,
                Performers = performers.ToImmutable(),
                AvoidObstructions = (flags & PerformanceFlags.AvoidObstructions) != 0,
                CharacterRelativeCamera = (flags & PerformanceFlags.CharacterRelativeCamera) != 0,
                CameraScale = scale,
                CameraMotion = camera,
                Audio = audio,
                CameraTiming = cameraTiming,
                AudioTiming = audioTiming
            };

            ValidatePerformance(performance, items);
        }

        return new PoserScene(items, environment, performance);
    }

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

    private static void ValidateIdentity(HashSet<Guid> identities, Guid id, Guid parent)
    {
        if (parent != Guid.Empty && !identities.Contains(parent))
            throw new InvalidDataException("A scene item's parent must precede it in the scene.");

        if (id == Guid.Empty || !identities.Add(id))
            throw new InvalidDataException("Invalid or duplicate Poser item ID.");
    }

    private static void ValidateItem(PoserItem item)
    {
        if (!item.Position.IsFinite() || !item.Rotation.IsFinite() || !item.Scale.IsFinite() || !item.Shear.IsFinite() || item.Scale.X == 0 || item.Scale.Y == 0 || item.Scale.Z == 0)
            throw new InvalidDataException("Invalid Poser item transform.");

        if (item.Kind == PoserItemKind.Camera && (!(item.Fov is >= PoserItem.MinimumFov and <= PoserItem.MaximumFov) || item.Output.X is < PoserItem.MinimumOutputDimension or > PoserItem.MaximumOutputDimension || item.Output.Y is < PoserItem.MinimumOutputDimension or > PoserItem.MaximumOutputDimension))
            throw new InvalidDataException("Invalid Poser camera lens or output dimensions.");

        if (item.Kind == PoserItemKind.Camera && (item.FocusDistance is not (>= PoserItem.MinimumFocusDistance and <= PoserItem.CameraFarDistance) || item.BlurStrength is not (>= 0 and <= 1)))
            throw new InvalidDataException("Invalid Poser camera focus settings.");

        if (item.Kind == PoserItemKind.Light && (!Enum.IsDefined(item.LightKind) || !float.IsFinite(item.Intensity) || !float.IsFinite(item.LightRange) || item.LightRange <= 0 || !new Vector4(item.LightColor.R, item.LightColor.G, item.LightColor.B, item.LightColor.A).IsFinite() || (item.LightKind == PoserLightKind.Spot && !(item.Fov is >= PoserItem.MinimumFov and <= PoserItem.MaximumFov))))
            throw new InvalidDataException("Invalid Poser light settings.");

        if (item.Kind == PoserItemKind.Character && (item.Pose.Clip < 0 || !float.IsFinite(item.Pose.Frame) || item.Pose.Frame < 0))
            throw new InvalidDataException("Invalid Poser character pose or expression.");

        if (item.Kind == PoserItemKind.Character && (item.StyleIndex < 0 || !Enum.IsDefined(item.Outfit) || item.Clothing is not (ClothingPreviewState.Dressed or ClothingPreviewState.PartlyUndressed or ClothingPreviewState.Underwear or ClothingPreviewState.Naked)))
            throw new InvalidDataException("Invalid Poser character style, outfit, or clothing state.");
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
            LightColor = new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            Intensity = reader.ReadSingle(),
            Fov = kind == PoserLightKind.Spot ? reader.ReadSingle() : item.Fov,
            LightRange = hasRange ? reader.ReadSingle() : PoserItem.DefaultLightRange
        };
    }

    private static byte WardrobeByte(PoserItem item)
    {
        int wardrobe = ((int)item.Outfit << OutfitShift) | (int)item.Clothing;

        if (item.BodyEffects.Blood)
            wardrobe |= BloodMask;

        if (item.BodyEffects.MouthLiquid)
            wardrobe |= MouthLiquidMask;

        int coverage = item.BodyEffects.Coverage switch
        {
            PoserLiquidCoverage.Off => 0,
            PoserLiquidCoverage.Light => CoverageLow,
            PoserLiquidCoverage.Medium => CoverageHigh,
            PoserLiquidCoverage.Heavy => CoverageLow | CoverageHigh,
            _ => throw new InvalidDataException("Invalid body liquid coverage.")
        };

        return (byte)(wardrobe | coverage);
    }

    private static PoserItem ReadCharacter(PoserItem item, BinaryReader reader, Directories directories, bool hasAppearance)
    {
        string source = ReadSource(reader, directories);
        int styleIndex = hasAppearance ? reader.ReadInt32() : 0;
        byte wardrobe = hasAppearance ? reader.ReadByte() : (byte)ClothingPreviewState.Dressed;

        PoserLiquidCoverage coverage = (wardrobe & (CoverageLow | CoverageHigh)) switch
        {
            0 => PoserLiquidCoverage.Off,
            CoverageLow => PoserLiquidCoverage.Light,
            CoverageHigh => PoserLiquidCoverage.Medium,
            _ => PoserLiquidCoverage.Heavy
        };

        return item with
        {
            Source = source,
            StyleIndex = styleIndex,
            BodyEffects = new PoserBodyEffects((wardrobe & BloodMask) != 0, (wardrobe & MouthLiquidMask) != 0, coverage),
            Outfit = (WardrobeSlot)((wardrobe & OutfitMask) >> OutfitShift),
            Clothing = (ClothingPreviewState)(wardrobe & ClothingMask),
            Pose = ReadPose(reader)
        };
    }

    internal static byte[] EncodePoseFace(PoserPose pose)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        WritePose(writer, new PoserPose
        {
            Face = pose.Face,
            FaceSample = pose.FaceSample,
            Adjustments = pose.Adjustments
        });

        return stream.ToArray();
    }

    internal static PoserPose DecodePoseFace(byte[] encoded)
    {
        using var reader = new BinaryReader(new MemoryStream(encoded, false));

        return ReadPose(reader);
    }

    private static void WritePose(BinaryWriter writer, PoserPose pose)
    {
        writer.Write(pose.Clip);
        writer.Write(pose.Frame);
        PhotoFaceSettings face = pose.Face;
        writer.Write(face.Expression.Eyes);
        writer.Write(face.Expression.Brow);
        writer.Write(face.Expression.Mouth);
        writer.Write(face.Expression.PhotoGazeDegrees.X);
        writer.Write(face.Expression.PhotoGazeDegrees.Y);
        PoserFaceAdjustments adjustments = pose.Adjustments;
        ReadOnlySpan<float> offsets = PoserFaceAdjustments.AsSpan(adjustments);
        int jointsAndFlags = CheckCount(pose.Joints.Count, MaximumJoints);

        if (face.Expression.PhotoGaze.Right != face.Expression.PhotoGazeDegrees)
            jointsAndFlags |= HasRightGaze;

        if (!face.Expression.EyeHighlights)
            jointsAndFlags |= HiddenHighlights;

        if (pose.FaceSample is not null)
            jointsAndFlags |= HasFaceSample;

        for (var index = 0; index < offsets.Length; index++)
        {
            if (offsets[index] != 0)
                jointsAndFlags |= 1 << (FaceAdjustmentShift + index);
        }

        writer.Write(jointsAndFlags);

        if ((jointsAndFlags & HasRightGaze) != 0)
        {
            writer.Write(face.Expression.PhotoGaze.Right.X);
            writer.Write(face.Expression.PhotoGaze.Right.Y);
        }

        if (face.LeftEye is not (>= 0 and <= PhotoFaceSettings.MaximumEyeOpening) || face.RightEye is not (>= 0 and <= PhotoFaceSettings.MaximumEyeOpening))
            throw new InvalidDataException("Invalid eye openness.");

        writer.Write(face.LeftEye);
        writer.Write(face.RightEye);
        writer.Write(face.Mouth);
        writer.Write(face.Tongue);
        writer.Write(face.Expression.Blush);
        writer.Write(face.Expression.BlushLines);
        writer.Write(face.Expression.TearMode);
        writer.Write(face.Expression.PhotoTongueSample ?? -1);
        writer.Write(pose.PhysicsPaused);

        if (pose.FaceSample is { } sample)
            WriteFaceSample(writer, sample);

        if ((jointsAndFlags & FaceAdjustmentMask) != 0)
            foreach (float offset in offsets)
            {
                if (offset != 0)
                    writer.Write(CheckFaceAdjustment(offset));
            }

        foreach ((string joint, Transform3D transform) in pose.Joints)
        {
            if (!transform.IsFinite())
                throw new InvalidDataException("Invalid Poser joint transform.");

            writer.Write(joint);
            WriteTransform(writer, transform);
        }
    }

    private static PoserPose ReadPose(BinaryReader reader)
    {
        var pose = new PoserPose
        {
            Clip = reader.ReadInt32(),
            Frame = reader.ReadSingle()
        };

        CharacterFaceExpression expression = pose.Face.Expression with
        {
            Eyes = reader.ReadInt32(),
            Brow = reader.ReadInt32(),
            Mouth = reader.ReadInt32(),
            PhotoGazeDegrees = new Vector2(reader.ReadSingle(), reader.ReadSingle())
        };

        if ((uint)expression.Eyes >= PhotoFaceSettings.EyeExpressionCount || (uint)expression.Brow >= PhotoFaceSettings.BrowExpressionCount || (uint)expression.Mouth >= PhotoFaceSettings.MouthExpressionCount || !expression.PhotoGazeDegrees.IsFinite())
            throw new InvalidDataException("Invalid Poser face expression.");

        int jointsAndFlags = reader.ReadInt32();
        int jointCount = CheckCount(jointsAndFlags & ~(HasRightGaze | HasFaceSample | HiddenHighlights | FaceAdjustmentMask), MaximumJoints);

        if ((jointsAndFlags & HasRightGaze) != 0)
        {
            var rightGaze = new Vector2(reader.ReadSingle(), reader.ReadSingle());

            if (!rightGaze.IsFinite())
                throw new InvalidDataException("Invalid Poser right eye gaze.");

            expression = expression with
            {
                PhotoRightGazeDegrees = rightGaze
            };
        }

        float left = ReadAmount(reader, PhotoFaceSettings.MaximumEyeOpening);
        float right = ReadAmount(reader, PhotoFaceSettings.MaximumEyeOpening);
        float mouth = ReadAmount(reader, 18);
        float tongue = ReadAmount(reader, 9);

        expression = expression with
        {
            Blush = ReadAmount(reader, 1),
            BlushLines = ReadAmount(reader, 1),
            EyeHighlights = (jointsAndFlags & HiddenHighlights) == 0,
            TearMode = reader.ReadInt32()
        };

        float sample = reader.ReadSingle();

        if (expression.TearMode is < 0 or > 3 || !(sample == -1 || sample is >= 0 and <= 9))
            throw new InvalidDataException("Invalid Poser face effect.");

        pose = pose with
        {
            Face = new PhotoFaceSettings(expression with
            {
                PhotoTongueSample = sample < 0 ? null : sample
            }, left, right, mouth, tongue),
            PhysicsPaused = reader.ReadBoolean(),
            FaceSample = (jointsAndFlags & HasFaceSample) != 0 ? ReadFaceSample(reader) : null,
            Adjustments = ReadFaceAdjustments(reader, (jointsAndFlags & FaceAdjustmentMask) >> FaceAdjustmentShift)
        };

        if (jointCount == 0)
            return pose;

        var joints = new Dictionary<string, Transform3D>(jointCount, StringComparer.Ordinal);

        for (var index = 0; index < jointCount; index++)
        {
            string joint = reader.ReadString();
            Transform3D transform = ReadTransform(reader);

            if (!transform.IsFinite() || !joints.TryAdd(joint, transform))
                throw new InvalidDataException("Invalid or duplicate Poser joint transform.");
        }

        return pose with
        {
            Joints = joints
        };
    }

    private static PoserFaceAdjustments ReadFaceAdjustments(BinaryReader reader, int mask)
    {
        if (mask == 0)
            return default;

        PoserFaceAdjustments.Offsets offsets = default;

        for (var index = 0; index < PoserFaceAdjustments.Count; index++)
        {
            if ((mask & (1 << index)) != 0)
                offsets[index] = CheckFaceAdjustment(reader.ReadSingle());
        }

        return new PoserFaceAdjustments(offsets);
    }

    private static float CheckFaceAdjustment(float offset) => offset is >= -1 and <= 1 ? offset : throw new InvalidDataException("Invalid Poser facial adjustment.");

    private static void WriteTransform(BinaryWriter writer, Transform3D transform)
    {
        WriteVector(writer, transform.Basis.X);
        WriteVector(writer, transform.Basis.Y);
        WriteVector(writer, transform.Basis.Z);
        WriteVector(writer, transform.Origin);
    }

    private static Transform3D ReadTransform(BinaryReader reader) => new(new Basis(ReadVector(reader), ReadVector(reader), ReadVector(reader)), ReadVector(reader));

    private static void WriteFaceSample(BinaryWriter writer, PoserFaceSample sample)
    {
        if (sample.Blend is { } blend)
        {
            writer.Write((byte)FaceSource.Blend);
            writer.Write((byte)blend.Shapes.Mouth);
            writer.Write((byte)blend.Shapes.Eyes);
            writer.Write((byte)blend.Shapes.Brow);
            writer.Write(blend.Shapes.Opening);
            writer.Write(blend.Shapes.LeftEye);
            writer.Write(blend.Shapes.RightEye);
            writer.Write(blend.Shapes.BrowOpening);

            foreach (float weight in blend.Weights)
                writer.Write(weight);
        }
        else if (sample.Position is { } position)
        {
            writer.Write((byte)FaceSource.Encounter);
            writer.Write((byte)position.Eyes);
            writer.Write((byte)position.Brow);
            writer.Write((byte)position.Mouth);
            writer.Write(position.EyeLimit);
            writer.Write(position.Blink);
            writer.Write(position.MouthLimit);
            writer.Write(position.MouthMinimum);
            writer.Write(position.MouthSample);
            writer.Write(position.Timed);
            writer.Write(position.SplitEyes);
        }
        else
        {
            writer.Write((byte)FaceSource.Joints);
        }

        writer.Write(CheckCount(sample.Joints.Length, MaximumFaceJoints));

        foreach (ref readonly PoserFaceSample.Joint joint in sample.Joints.AsSpan())
        {
            writer.Write((byte)joint.Region);
            writer.Write(joint.Name);
            WriteTransform(writer, joint.Offset);
        }
    }

    private static PoserFaceSample ReadFaceSample(BinaryReader reader)
    {
        MmdFaceMotion.Blend? blend = null;
        PoserFaceSample.Encounter? position = null;

        switch ((FaceSource)reader.ReadByte())
        {
            case FaceSource.Joints:
                break;
            case FaceSource.Blend:
                var shapes = new MmdFaceMotion.AuthoredShapes
                {
                    Mouth = CheckCount(reader.ReadByte(), PhotoFaceSettings.MouthExpressionCount - 1),
                    Eyes = CheckCount(reader.ReadByte(), PhotoFaceSettings.EyeExpressionCount - 1),
                    Brow = CheckCount(reader.ReadByte(), PhotoFaceSettings.BrowExpressionCount - 1),
                    Opening = ReadAmount(reader, 18),
                    LeftEye = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness),
                    RightEye = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness),
                    BrowOpening = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness)
                };

                var weights = new float[MmdFaceMotion.Blend.WeightCount];

                for (var index = 0; index < weights.Length; index++)
                    weights[index] = ReadAmount(reader, 1);

                blend = new MmdFaceMotion.Blend(shapes, weights);

                break;
            case FaceSource.Encounter:
                position = new PoserFaceSample.Encounter
                {
                    Eyes = reader.ReadByte(),
                    Brow = reader.ReadByte(),
                    Mouth = reader.ReadByte(),
                    EyeLimit = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness),
                    Blink = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness),
                    MouthLimit = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness),
                    MouthMinimum = ReadAmount(reader, CharacterFaceAnimation.MaximumOpenness),
                    MouthSample = reader.ReadSingle(),
                    Timed = reader.ReadBoolean(),
                    SplitEyes = reader.ReadBoolean()
                };

                PoserFaceSample.Encounter sample = position.Value;
                float start = sample.Timed ? CharacterFaceAnimation.TimedMouthStart(sample.Mouth) ?? throw new InvalidDataException("Unknown timed mouth.") : 0;
                float end = sample.Timed ? start + CharacterFaceAnimation.TimedMouthCycleFrames : 18;

                if (!(sample.MouthSample >= start && sample.MouthSample <= end))
                    throw new InvalidDataException("Invalid mouth frame.");

                break;
            default:
                throw new InvalidDataException("Invalid Poser face source.");
        }

        var joints = new PoserFaceSample.Joint[CheckCount(reader.ReadInt32(), MaximumFaceJoints)];

        for (var index = 0; index < joints.Length; index++)
        {
            var region = (PoserFaceSample.Region)reader.ReadByte();
            string name = reader.ReadString();
            Transform3D offset = ReadTransform(reader);

            if (!Enum.IsDefined(region) || !offset.IsFinite())
                throw new InvalidDataException("Invalid Poser face joint.");

            joints[index] = new PoserFaceSample.Joint(region, name, offset);
        }

        return new PoserFaceSample
        {
            Blend = blend,
            Position = position,
            Joints = joints
        };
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
            SourceLocation.Document when source.StartsWith("content://", StringComparison.Ordinal) => source,
            _ => throw new InvalidDataException("Invalid Poser source reference.")
        };
    }

    private static string ResolveInstallationPath(string source, string installation)
    {
        string basePath = Path.GetFullPath(installation);
        string relative = Path.GetRelativePath(basePath, Path.GetFullPath(source, basePath));

        return IsInside(relative) ? Path.Combine(installation, relative) : throw new InvalidDataException("Poser source is outside the AA2 installation.");
    }

    private static bool IsForeignAbsolutePath(string source) => source.StartsWith('/') || (source.Length >= 3 && char.IsAsciiLetter(source[0]) && source[1] == ':' && source[2] == '/');

    private static bool IsInside(string relative) => relative.Length != 0 && !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith("../", StringComparison.Ordinal) && !relative.StartsWith("..\\", StringComparison.Ordinal);

    private static int CheckCount(int count, int maximum) => count >= 0 && count <= maximum ? count : throw new InvalidDataException("Invalid Poser scene entry count.");

    private static void WriteVector(BinaryWriter writer, Vector3 vector)
    {
        writer.Write(vector.X);
        writer.Write(vector.Y);
        writer.Write(vector.Z);
    }

    private static Vector3 ReadVector(BinaryReader reader) => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

    private enum FaceSource : byte
    {
        Joints = 0,
        Blend = 1,
        Encounter = 2
    }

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
        HasFocusReferences = 1 << 3,
        Sequence = 1 << 4,
        Playlists = 1 << 5
    }
}