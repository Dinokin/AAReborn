namespace AAReborn.Formats.Reborn.Poser;

internal static partial class PoserSceneFormat
{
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

    internal readonly record struct Directories(string Scene, string Installation, IReadOnlySet<string>? EmbeddedFiles = null);

    private enum SourceLocation : byte
    {
        None = 0,
        Installation = 1,
        Scene = 2,
        Absolute = 3,
        Document = 4
    }
}