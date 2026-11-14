using System.Buffers.Binary;
using System.Text;
using Godot;
using FileAccess = Godot.FileAccess;

internal sealed record CharacterCard(RosterMember Member, string Path, ulong Modified);

public static class RosterCard
{
    private const int MaxCardBytes = 32 * 1024 * 1024;
    private const int MaxPortraitBytes = 48 * 1024;
    private const int V103HeaderSize = 0xbc7;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
    private static readonly byte[] NativeMarker = Convert.FromHexString("817983478366834283628367817a0000");
    private static readonly byte[] PngHeader = Convert.FromHexString("89504e470d0a1a0a0000000d49484452");

    private static string SaveDirectory
    {
        get
        {
            return Path.Combine(Assets.DataDirectory, "save");
        }
    }

    internal static List<CharacterCard> Catalog()
    {
        var cards = new List<CharacterCard>();
        using var save = DirAccess.Open(SaveDirectory);
        if (save is null)
        {
            return cards;
        }

        foreach (var directory in new[]
        {
            "Male",
            "Female"
        })
        {
            if (save.IsLink(directory))
            {
                continue;
            }

            var path = Path.Combine(SaveDirectory, directory);
            using var folder = DirAccess.Open(path);
            if (folder is null)
            {
                continue;
            }

            foreach (var name in folder.GetFiles())
            {
                if (!name.GetExtension().Equals("png", StringComparison.OrdinalIgnoreCase) || folder.IsLink(name))
                {
                    continue;
                }

                if (Read(path.PathJoin(name)) is { } card)
                {
                    cards.Add(card);
                }
            }
        }

        return cards;
    }

    private static CharacterCard? Read(string path)
    {
        try
        {
            var document = CreatorCardFile.Read(path, out bool original);
            var member = original ? ReadNative(document.ImportedCard, path.GetFile(), out _)
                : document.ToMember(path.GetFile());

            return new(member, path, FileAccess.GetModifiedTime(path));
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    internal static CharacterCard PreviewMember(RosterMember member)
    {
        string filename = member.CardFilename;
        if (filename.Length == 0 || filename.IndexOfAny(['/', '\\', ':', '\0']) >= 0)
        {
            return new(member, "", 0);
        }

        string directory = member.Gender == 0 ? "Male" : "Female";
        using var save = DirAccess.Open(SaveDirectory);
        if (save is null || save.IsLink(directory))
        {
            return new(member, "", 0);
        }

        var path = Path.Combine(SaveDirectory, directory);
        using var folder = DirAccess.Open(path);
        if (folder is null || folder.IsLink(filename))
        {
            return new(member, "", 0);
        }

        return new(member, Path.Combine(path, filename), 0);
    }

    internal static CardModelOverrides? ModelOverrides(CharacterCard selected)
    {
        byte[]? bytes = selected.Member.ImportedCardData;
        if (bytes is null && selected.Path.Length > 0)
        {
            try
            {
                if (selected.Path.EndsWith(CreatorCardFile.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    bytes = CreatorCardFile.Read(selected.Path).ImportedCard;
                }
                else if (selected.Member.NativeCard is { } native && native.AsSpan(0, PreviewLength(native)).IndexOf("aaUd"u8) >= 0)
                {
                    bytes = CardBytes(selected.Path);
                }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                GD.PushWarning($"Could not load character overrides: {error.Message}");
            }
        }

        return bytes is { Length: > 0 } ? CardModelOverrides.Read(bytes, PreviewLength(bytes)) : null;
    }

    internal static int PreviewLength(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith(PngHeader))
        {
            throw new InvalidDataException("Missing card preview PNG.");
        }

        int offset = 8;
        while (bytes.Length - offset >= 12)
        {
            uint size = BinaryPrimitives.ReadUInt32BigEndian(bytes[offset..]);
            if (size > bytes.Length - offset - 12)
            {
                break;
            }

            bool end = bytes.Slice(offset + 4, 4).SequenceEqual("IEND"u8);
            offset += (int)size + 12;
            if (end && size == 0)
            {
                return offset;
            }
        }
        throw new InvalidDataException("Truncated card preview PNG.");
    }

    internal static RosterMember ReadNative(ReadOnlySpan<byte> bytes, string filename, out int size)
    {
        int header = PreviewLength(bytes);
        var data = bytes[header..];
        if (data.Length < V103HeaderSize + 4 || !data.StartsWith(NativeMarker) ||
            BinaryPrimitives.ReadUInt32LittleEndian(data[0x10..]) != 103)
        {
            throw new InvalidDataException("Expected a version 103 character card.");
        }

        var gender = data[0x14];
        if (gender > 1)
        {
            throw new InvalidDataException("Invalid character card gender.");
        }

        if (filename.Length == 0)
        {
            filename = ReadFilename(bytes[..header]);
        }

        var family = ReadName(data[0x15..]);
        var given = ReadName(data[0x119..]);
        if (family.Length == 0 && given.Length == 0)
        {
            family = filename.Length == 0 ? "Unnamed" :
                LimitFallbackName(filename.GetBaseName()
                    .Replace('\n', ' ')
                    .Replace('\r', ' '));
        }

        var portrait = "";
        var portraitLength = BinaryPrimitives.ReadUInt32LittleEndian(data[0xbc3..]);
        if (portraitLength > data.Length - V103HeaderSize - 4)
        {
            throw new InvalidDataException("Truncated character card portrait.");
        }

        int nativeSize = V103HeaderSize + (int)portraitLength + 4;
        if (BinaryPrimitives.ReadUInt32LittleEndian(data[(nativeSize - 4)..]) != nativeSize)
        {
            throw new InvalidDataException("Invalid character card length.");
        }

        size = header + nativeSize;
        if (portraitLength <= MaxPortraitBytes)
        {
            var png = data.Slice(V103HeaderSize, (int)portraitLength);
            if (IsBoundedPng(png, 512))
            {
                portrait = Convert.ToBase64String(png);
            }
        }

        return new RosterMember(
            family,
            given,
            gender,
            Math.Min((int)data[0x428], 7),
            portrait,
            filename)
        {
            NativeCard = bytes[..size].ToArray(),
            Personality = data[0x41d],
        };
    }

    private static ReadOnlySpan<byte> FilenameTag
    {
        get
        {
            return "AAReborn Card Filename\0\0\0\0\0"u8;
        }
    }

    private static string ReadFilename(ReadOnlySpan<byte> preview)
    {
        for (int offset = 8; offset < preview.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(preview[offset..]);
            var chunk = preview.Slice(offset + 4, length + 4);
            if (chunk.StartsWith("iTXt"u8) && chunk[4..].StartsWith(FilenameTag) && length <= 1024)
            {
                string name = Encoding.UTF8.GetString(chunk[(4 + FilenameTag.Length)..]);
                if (name.Length > 0 && name.IndexOfAny(['/', '\\', '\0', '\r', '\n']) < 0 &&
                    Path.GetExtension(name).Equals(".png", StringComparison.OrdinalIgnoreCase))
                {
                    return name;
                }
            }
            offset += length + 12;
        }

        return "";
    }

    internal static void WriteNative(BinaryWriter writer, RosterMember member)
    {
        var bytes = member.NativeCard ?? throw new InvalidDataException("A roster member has no native card.");
        int header = PreviewLength(bytes);
        if (member.CardFilename.Length > 0 && ReadFilename(bytes.AsSpan(0, header)) != member.CardFilename)
        {
            // Original readers can ignore this optional PNG text chunk. AAReborn uses it for random roster deduplication.
            int end = header - 12;
            writer.Write(bytes.AsSpan(0, end));
            WriteFilename(writer, member.CardFilename);
            writer.Write(bytes.AsSpan(end, 12));
        }
        else
        {
            writer.Write(bytes.AsSpan(0, header));
        }

        int clubOffset = header + 0x428;
        writer.Write(bytes.AsSpan(header, clubOffset - header));
        writer.Write((byte)member.Club);
        int afterClub = clubOffset + 1;
        if (member.Wardrobe is { } wardrobe)
        {
            int outfitOffset = header + WardrobeFile.Offset;
            writer.Write(bytes.AsSpan(afterClub, outfitOffset - afterClub));
            writer.Write(wardrobe);
            afterClub = outfitOffset + WardrobeFile.Size;
        }
        writer.Write(bytes.AsSpan(afterClub));
    }

    private static void WriteFilename(BinaryWriter writer, string filename)
    {
        byte[] name = Encoding.UTF8.GetBytes(filename);
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, FilenameTag.Length + name.Length);
        writer.Write(word);
        var chunk = new byte[4 + FilenameTag.Length + name.Length];
        "iTXt"u8.CopyTo(chunk);
        FilenameTag.CopyTo(chunk.AsSpan(4));
        name.CopyTo(chunk.AsSpan(4 + FilenameTag.Length));
        writer.Write(chunk);
        uint crc = uint.MaxValue;
        foreach (byte value in chunk)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xedb88320u);
            }
        }
        BinaryPrimitives.WriteUInt32BigEndian(word, ~crc);
        writer.Write(word);
    }

    private static string ReadName(ReadOnlySpan<byte> data)
    {
        Span<byte> name = stackalloc byte[260];
        var length = 0;
        foreach (var encoded in data[..260])
        {
            var character = encoded ^ 0xff;
            if (character == 0)
            {
                break;
            }

            if (character < 0x20 || character == 0x7f)
            {
                return "";
            }

            name[length++] = (byte)character;
        }

        return LimitFallbackName(ShiftJis.GetString(name[..length]).Trim());
    }

    private static string LimitFallbackName(string name)
    {
        var length = 0;
        foreach (var rune in name.EnumerateRunes().Take(64))
        {
            length += rune.Utf16SequenceLength;
        }

        return name[..length];
    }

    internal static byte[] CardBytes(string path)
    {
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file is null)
        {
            return [];
        }

        var length = file.GetLength();

        return length <= MaxCardBytes ? file.GetBuffer((long)length) : [];
    }

    internal static Texture2D? CoverTexture(RosterMember member)
    {
        return member.NativeCard is { } bytes ? PngTexture(bytes, 1024) : null;
    }

    internal static Texture2D? PortraitTexture(string encoded)
    {
        if (encoded.Length == 0)
        {
            return null;
        }

        return PngTexture(Marshalls.Base64ToRaw(encoded), 512);
    }

    private static Texture2D? PngTexture(byte[] bytes, int maxDimension)
    {
        if (!IsBoundedPng(bytes, maxDimension))
        {
            return null;
        }

        using var image = new Image();

        return image.LoadPngFromBuffer(bytes) == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
    }

    private static bool IsBoundedPng(ReadOnlySpan<byte> bytes, int maxDimension)
    {
        if (bytes.Length < 33 || !bytes.StartsWith(PngHeader))
        {
            return false;
        }

        var width = BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]);
        var height = BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]);

        return width > 0 && width <= maxDimension && height > 0 && height <= maxDimension;
    }
}
