using System.Buffers.Binary;
using System.Globalization;
using AAReborn.Poser;

namespace AAReborn.Formats.Reborn;

internal static partial class PoserSceneFormat
{
    private const int MaximumFiles = 1_000_000;
    private const int MaximumPathBytes = 4096;
    private const int PngImageHeaderLength = 13;
    private static ReadOnlySpan<byte> PngHeader => [137, 80, 78, 71, 13, 10, 26, 10];
    private static ReadOnlySpan<byte> SceneTag => "AARSTAGE"u8;

    internal static long WritePackageHeader(BinaryWriter writer, byte[] preview)
    {
        if (!preview.AsSpan().StartsWith(PngHeader))
            throw new InvalidDataException("The scene preview is missing.");

        writer.Write(preview);
        writer.Write(SceneTag);
        long countOffset = writer.BaseStream.Position;
        writer.Write(0);

        return countOffset;
    }

    internal static void WritePackageMetadata(BinaryWriter writer, long countOffset, PoserScene scene, IReadOnlySet<string> paths)
    {
        if (paths.Count > MaximumFiles)
            throw new InvalidDataException("Too many embedded scene assets.");

        Stream stream = writer.BaseStream;
        long metadataOffset = stream.Position;
        stream.Position = countOffset;
        writer.Write(paths.Count);
        stream.Position = metadataOffset;
        Write(stream, scene, paths);
    }

    internal static void WriteEmbeddedAsset(BinaryWriter writer, HashSet<string> paths, string path, byte[] bytes)
    {
        WriteEmbeddedPath(writer, paths, path);
        writer.Write(bytes.LongLength);
        writer.Write(bytes);
    }

    internal static void WriteEmbeddedAsset(BinaryWriter writer, HashSet<string> paths, string path, Stream input)
    {
        WriteEmbeddedPath(writer, paths, path);
        Stream output = writer.BaseStream;
        long header = output.Position;
        writer.Write(0L);
        input.CopyTo(output);
        long end = output.Position;
        output.Position = header;
        writer.Write(end - header - sizeof(long));
        output.Position = end;
    }

    private static void WriteEmbeddedPath(BinaryWriter writer, HashSet<string> paths, string path)
    {
        ValidateEmbeddedPath(path);

        if (!paths.Add(path))
            throw new InvalidDataException($"Conflicting embedded asset names at '{path}'.");

        writer.Write(path);
    }

    internal static bool ReadStageHeader(Stream stream)
    {
        try
        {
            Span<byte> header = stackalloc byte[PngHeader.Length];
            stream.ReadExactly(header);

            if (!header.SequenceEqual(PngHeader))
                throw new InvalidDataException("Choose a Poser scene PNG.");

            var first = true;
            long fileLength = stream.Length;

            while (true)
            {
                stream.ReadExactly(header);
                uint length = BinaryPrimitives.ReadUInt32BigEndian(header);

                if (length > fileLength - stream.Position - sizeof(uint) || (first && (length != PngImageHeaderLength || !header[sizeof(uint)..].SequenceEqual("IHDR"u8))))
                    throw new InvalidDataException("Invalid PNG preview.");

                first = false;
                stream.Seek((long)length + sizeof(uint), SeekOrigin.Current);

                if (length == 0 && header[sizeof(uint)..].SequenceEqual("IEND"u8))
                    break;
            }

            if (fileLength - stream.Position < header.Length)
                throw new InvalidDataException("This image has no editable Poser scene.");

            stream.ReadExactly(header);

            if (header.SequenceEqual(SceneTag))
                return true;

            stream.Position -= header.Length;

            return false;
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("The stage preview is incomplete.", error);
        }
    }

    internal static int ReadEmbeddedCount(BinaryReader reader)
    {
        int count = reader.ReadInt32();

        if (count is < 0 or > MaximumFiles)
            throw new InvalidDataException("Invalid embedded file count.");

        return count;
    }

    internal static EmbeddedAssetHeader ReadEmbeddedHeader(BinaryReader reader, long fileLength, byte[] buffer, HashSet<string> paths)
    {
        int nameBytes = reader.Read7BitEncodedInt();

        if (nameBytes is <= 0 or > MaximumPathBytes)
            throw new InvalidDataException("Invalid embedded asset filename length.");

        Stream input = reader.BaseStream;
        input.ReadExactly(buffer, 0, nameBytes);
        string relative = Encoding.GetString(buffer, 0, nameBytes);
        ValidateEmbeddedPath(relative);
        long length = reader.ReadInt64();

        if (length < 0 || length > fileLength - input.Position || !paths.Add(relative))
            throw new InvalidDataException($"Invalid embedded asset '{relative}'.");

        return new EmbeddedAssetHeader(relative, length);
    }

    private static void ValidateEmbeddedPath(string relative)
    {
        if (Encoding.GetByteCount(relative) > MaximumPathBytes || !relative.StartsWith("assets/", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid embedded asset path.");

        string[] parts = relative.Split('/');

        if (parts.Length < 3 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            throw new InvalidDataException("Invalid embedded asset directory.");

        foreach (string part in parts)
        {
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') || part.AsSpan().ContainsAny("<>:\"\\|?*") || part.Any(char.IsControl))
                throw new InvalidDataException($"Invalid embedded asset name '{part}'.");
        }
    }

    internal readonly record struct EmbeddedAssetHeader(string Path, long Length);
}