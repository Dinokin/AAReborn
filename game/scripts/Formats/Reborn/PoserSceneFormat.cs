using System.Text;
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
                    WritePose(writer, item.Pose);
                    break;
                case PoserItemKind.Light:
                    writer.Write((byte)item.LightKind);
                    writer.Write(item.LightColor.R);
                    writer.Write(item.LightColor.G);
                    writer.Write(item.LightColor.B);
                    writer.Write(item.LightColor.A);
                    writer.Write(item.Intensity);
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
                Kind = (PoserItemKind)(kind & ~(HasParent | HasShear | Hidden)),
                Hidden = (kind & Hidden) != 0,
                Shear = (kind & HasShear) != 0 ? ReadVector(reader) : Vector3.Zero,
                Name = reader.ReadString(),
                Position = ReadVector(reader),
                Rotation = ReadVector(reader),
                Scale = ReadVector(reader)
            };
            items[index] = item.Kind switch
            {
                PoserItemKind.Object => item with { Source = ReadSource(reader, directories), HostSource = ReadSource(reader, directories) },
                PoserItemKind.Character => item with { Source = ReadSource(reader, directories), Pose = ReadPose(reader) },
                PoserItemKind.Light => item with { LightKind = (PoserLightKind)reader.ReadByte(), LightColor = new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()), Intensity = reader.ReadSingle() },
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
        if (item.Kind == PoserItemKind.Camera && (!float.IsFinite(item.Fov) || item.Fov is <= 0 or >= 180 || item.Output.X is < PoserItem.MinimumOutputDimension or > PoserItem.MaximumOutputDimension || item.Output.Y is < PoserItem.MinimumOutputDimension or > PoserItem.MaximumOutputDimension))
            throw new InvalidDataException("Invalid Poser camera lens or output dimensions.");
        if (item.Kind == PoserItemKind.Light && (!Enum.IsDefined(item.LightKind) || !float.IsFinite(item.Intensity) || item.Intensity < 0 || !new Vector4(item.LightColor.R, item.LightColor.G, item.LightColor.B, item.LightColor.A).IsFinite()))
            throw new InvalidDataException("Invalid Poser light settings.");
        if (item.Kind == PoserItemKind.Character && (item.Pose.Clip < 0 || !float.IsFinite(item.Pose.Frame) || item.Pose.Frame < 0 || !item.Pose.GazeDegrees.IsFinite() || item.Pose.Eyes is < 0 or >= EyeExpressionCount || item.Pose.Brow is < 0 or >= BrowExpressionCount || item.Pose.Mouth is < 0 or >= MouthExpressionCount))
            throw new InvalidDataException("Invalid Poser character pose or expression.");
    }

    private static void WritePose(BinaryWriter writer, PoserPose pose)
    {
        writer.Write(pose.Clip);
        writer.Write(pose.Frame);
        writer.Write(pose.Eyes);
        writer.Write(pose.Brow);
        writer.Write(pose.Mouth);
        writer.Write(pose.GazeDegrees.X);
        writer.Write(pose.GazeDegrees.Y);
        writer.Write(CheckCount(pose.JointDegrees.Count, MaximumJoints));
        foreach (var (joint, rotation) in pose.JointDegrees)
        {
            if (!rotation.IsFinite())
                throw new InvalidDataException("Invalid Poser joint rotation.");

            writer.Write(joint);
            WriteVector(writer, rotation);
        }
    }

    private static PoserPose ReadPose(BinaryReader reader)
    {
        var pose = new PoserPose
        {
            Clip = reader.ReadInt32(),
            Frame = reader.ReadSingle(),
            Eyes = reader.ReadInt32(),
            Brow = reader.ReadInt32(),
            Mouth = reader.ReadInt32(),
            GazeDegrees = new(reader.ReadSingle(), reader.ReadSingle())
        };
        int jointCount = CheckCount(reader.ReadInt32(), MaximumJoints);
        if (jointCount == 0)
            return pose;

        var joints = new Dictionary<string, Vector3>(jointCount, StringComparer.Ordinal);
        for (int index = 0; index < jointCount; index++)
        {
            string joint = reader.ReadString();
            var rotation = ReadVector(reader);
            if (!rotation.IsFinite() || !joints.TryAdd(joint, rotation))
                throw new InvalidDataException("Invalid or duplicate Poser joint rotation.");
        }

        return pose with { JointDegrees = joints };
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
