using System.Text;
using AAReborn.Characters.Appearance;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Formats.Reborn.Poser;

internal static partial class PoserSceneFormat
{
    internal const int MaximumSceneBytes = 64 * 1024 * 1024;
    private const int MaximumItems = 65536;
    private const int HasPerformance = 1 << 28;
    private const int HasEnvironment = 1 << 30;
    private const int HasSkyControls = 1 << 29;
    private const int MaximumJoints = 4096;
    private const int GuidBytes = 16;
    private const byte HasParent = 0x80;
    private const byte HasShear = 0x40;
    private const byte Hidden = 0x20;
    private const byte HasItemSettings = 0x10;
    private const byte LightShadowsDisabled = 0x80;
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
            WritePerformance(writer, performance, embeddedFiles, id);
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
            performance = ReadPerformance(reader, directories, items, id);

        return new PoserScene(items, environment, performance);
    }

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

    private static void WriteTransform(BinaryWriter writer, Transform3D transform)
    {
        WriteVector(writer, transform.Basis.X);
        WriteVector(writer, transform.Basis.Y);
        WriteVector(writer, transform.Basis.Z);
        WriteVector(writer, transform.Origin);
    }

    private static Transform3D ReadTransform(BinaryReader reader) => new(new Basis(ReadVector(reader), ReadVector(reader), ReadVector(reader)), ReadVector(reader));

    private static int CheckCount(int count, int maximum) => count >= 0 && count <= maximum ? count : throw new InvalidDataException("Invalid Poser scene entry count.");

    private static void WriteVector(BinaryWriter writer, Vector3 vector)
    {
        writer.Write(vector.X);
        writer.Write(vector.Y);
        writer.Write(vector.Z);
    }

    private static Vector3 ReadVector(BinaryReader reader) => new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
}