using System.Text;
using AAReborn.Characters.Appearance;
using AAReborn.Poser;
using Godot;

namespace AAReborn.Formats.Reborn;

internal static class PoserSceneFormat
{
    internal readonly record struct Directories(string Scene, string Installation);

    private enum SourceLocation : byte
    {
        None = 0,
        Installation = 1,
        Scene = 2,
        Absolute = 3,
        Document = 4
    }

    private const int MaximumSceneBytes = 64 * 1024 * 1024;
    private const int MaximumItems = 65536;
    private const int MaximumJoints = 4096;
    private const int EyeExpressionCount = 8;
    private const int BrowExpressionCount = 7;
    private const int MouthExpressionCount = 19;
    private const int GuidBytes = 16;
    private const byte HasParent = 0x80;
    private const byte HasShear = 0x40;
    private const byte Hidden = 0x20;
    private const byte HasCharacterAppearance = 0x10;
    private static ReadOnlySpan<byte> Signature => "AARPOSER"u8;
    private static readonly UTF8Encoding Encoding = new(false, true);

    internal static void Write(Stream stream, IReadOnlyList<PoserItem> items, Directories directories)
    {
        using var writer = new BinaryWriter(stream, Encoding, true);
        writer.Write(Signature);
        writer.Write(CheckCount(items.Count, MaximumItems));
        var identities = new HashSet<Guid>(items.Count);
        Span<byte> id = stackalloc byte[GuidBytes];
        foreach (var item in items)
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
            if (item.Kind == PoserItemKind.Character && (item.StyleIndex != 0 || item.Clothing != ClothingPreviewState.Dressed))
                kind |= HasCharacterAppearance;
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
                    WriteSource(writer, item.Source, directories);
                    WriteSource(writer, item.HostSource, directories);
                    break;
                case PoserItemKind.Character:
                    WriteSource(writer, item.Source, directories);
                    if ((kind & HasCharacterAppearance) != 0)
                    {
                        writer.Write(item.StyleIndex);
                        writer.Write((byte)item.Clothing);
                    }
                    WritePose(writer, item.Pose);
                    break;
                case PoserItemKind.Light:
                    writer.Write((byte)item.LightKind);
                    writer.Write(item.LightColor.R);
                    writer.Write(item.LightColor.G);
                    writer.Write(item.LightColor.B);
                    writer.Write(item.LightColor.A);
                    writer.Write(item.Intensity);
                    if (item.LightKind == PoserLightKind.Spot)
                        writer.Write(item.Fov);
                    break;
                case PoserItemKind.Camera:
                    writer.Write(item.Fov);
                    writer.Write(item.Output.X);
                    writer.Write(item.Output.Y);
                    break;
                default:
                    throw new InvalidDataException("Unknown Poser item type.");
            }

            if (stream.Position > MaximumSceneBytes)
                throw new InvalidDataException("Poser scene is too large.");
        }
    }

    internal static PoserItem[] Read(Stream stream, Directories directories)
    {
        if (stream.Length > MaximumSceneBytes)
            throw new InvalidDataException("Poser scene is too large.");

        using var reader = new BinaryReader(stream, Encoding, true);
        Span<byte> signature = stackalloc byte[Signature.Length];
        stream.ReadExactly(signature);
        if (!signature.SequenceEqual(Signature))
            throw new InvalidDataException("Unrecognized Poser scene file.");

        var items = new PoserItem[CheckCount(reader.ReadInt32(), MaximumItems)];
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
                Kind = (PoserItemKind)(kind & ~(HasParent | HasShear | Hidden | HasCharacterAppearance)),
                Hidden = (kind & Hidden) != 0,
                Shear = (kind & HasShear) != 0 ? ReadVector(reader) : Vector3.Zero,
                Name = reader.ReadString(),
                Position = ReadVector(reader),
                Rotation = ReadVector(reader),
                Scale = ReadVector(reader)
            };
            bool hasAppearance = (kind & HasCharacterAppearance) != 0;
            if (hasAppearance && item.Kind != PoserItemKind.Character)
                throw new InvalidDataException("Only Poser characters can have a card style and clothing state.");
            items[index] = item.Kind switch
            {
                PoserItemKind.Object => item with { Source = ReadSource(reader, directories), HostSource = ReadSource(reader, directories) },
                PoserItemKind.Character => item with
                {
                    Source = ReadSource(reader, directories),
                    StyleIndex = hasAppearance ? reader.ReadInt32() : 0,
                    Clothing = hasAppearance ? (ClothingPreviewState)reader.ReadByte() : ClothingPreviewState.Dressed,
                    Pose = ReadPose(reader)
                },
                PoserItemKind.Light => ReadLight(item, reader),
                PoserItemKind.Camera => item with { Fov = reader.ReadSingle(), Output = new(reader.ReadInt32(), reader.ReadInt32()) },
                _ => throw new InvalidDataException("Unknown Poser item type.")
            };
            ValidateItem(items[index]);
        }

        if (stream.Position != stream.Length)
            throw new InvalidDataException("Unexpected data at the end of the Poser scene.");

        return items;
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
        if (item.Kind == PoserItemKind.Light && (!Enum.IsDefined(item.LightKind) || !float.IsFinite(item.Intensity) || !new Vector4(item.LightColor.R, item.LightColor.G, item.LightColor.B, item.LightColor.A).IsFinite() ||
            item.LightKind == PoserLightKind.Spot && !(item.Fov is >= PoserItem.MinimumFov and <= PoserItem.MaximumFov)))
            throw new InvalidDataException("Invalid Poser light settings.");
        if (item.Kind == PoserItemKind.Character && (item.Pose.Clip < 0 || !float.IsFinite(item.Pose.Frame) || item.Pose.Frame < 0))
            throw new InvalidDataException("Invalid Poser character pose or expression.");
        if (item.Kind == PoserItemKind.Character && (item.StyleIndex < 0 || item.Clothing is not (ClothingPreviewState.Dressed or ClothingPreviewState.PartlyUndressed or ClothingPreviewState.Underwear or ClothingPreviewState.Naked)))
            throw new InvalidDataException("Invalid Poser character style or clothing state.");
    }

    private static PoserItem ReadLight(PoserItem item, BinaryReader reader)
    {
        var kind = (PoserLightKind)reader.ReadByte();
        return item with
        {
            LightKind = kind,
            LightColor = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            Intensity = reader.ReadSingle(),
            Fov = kind == PoserLightKind.Spot ? reader.ReadSingle() : item.Fov
        };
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

    private static void WriteSource(BinaryWriter writer, string source, Directories directories)
    {
        if (source.Length == 0)
        {
            writer.Write((byte)SourceLocation.None);
            return;
        }

        if (PoserItem.IsDocumentSource(source))
        {
            writer.Write((byte)SourceLocation.Document);
            writer.Write(source);
            return;
        }

        if (!Path.IsPathFullyQualified(source) && IsForeignAbsolutePath(source))
        {
            writer.Write((byte)SourceLocation.Absolute);
            writer.Write(source);
            return;
        }

        if (Path.IsPathFullyQualified(directories.Installation))
        {
            source = Path.GetFullPath(source, directories.Installation);
            string relative = Path.GetRelativePath(directories.Installation, source);
            if (IsInside(relative))
            {
                WritePath(writer, SourceLocation.Installation, relative);
                return;
            }
        }
        else if (!Path.IsPathFullyQualified(source))
        {
            string relative = Path.GetRelativePath(directories.Installation, source);
            if (!IsInside(relative))
                throw new InvalidDataException("Poser source is outside the AA2 installation.");

            WritePath(writer, SourceLocation.Installation, relative);
            return;
        }

        string external = Path.GetRelativePath(directories.Scene, source);
        WritePath(writer, Path.IsPathFullyQualified(external) ? SourceLocation.Absolute : SourceLocation.Scene, external);
    }

    private static void WritePath(BinaryWriter writer, SourceLocation location, string path)
    {
        writer.Write((byte)location);
        writer.Write(path.Replace(Path.DirectorySeparatorChar, '/'));
    }

    private static string ReadSource(BinaryReader reader, Directories directories)
    {
        var location = (SourceLocation)reader.ReadByte();
        if (location == SourceLocation.None)
            return "";

        string source = reader.ReadString();
        if (source.Length == 0)
            throw new InvalidDataException("Empty Poser source reference.");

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
