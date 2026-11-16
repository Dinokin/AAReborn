using System.Buffers.Binary;
using System.Text;
using Godot;
using FileAccess = Godot.FileAccess;

internal sealed record CharacterCard(RosterMember Member, string Path, ulong Modified);

public static partial class RosterCard
{
    internal readonly record struct NativeCardRead(RosterMember Member, int Size);

    private const int MaxCardBytes = 32 * 1024 * 1024;
    private const int MaxPortraitBytes = 48 * 1024;
    private const int V103HeaderSize = 0xbc7;
    private const uint NativeCardVersion = 103;
    private const int NativeVersionOffset = 0x10;
    private const int NativeGenderOffset = 0x14;
    private const int NativeFamilyNameOffset = 0x15;
    private const int NativeGivenNameOffset = 0x119;
    private const int NativePersonalityOffset = 0x41d;
    private const int NativeClubOffset = 0x428;
    private const int NativePortraitLengthOffset = 0xbc3;
    private const int NativeLengthBytes = sizeof(uint);
    private const int MaximumPortraitDimension = 512;
    private const int MaximumClub = 7;
    private const int ShiftJisCodePage = 932;
    private const int PngSignatureBytes = 8;
    private const int PngChunkOverheadBytes = 12;
    private const int PngChunkTypeBytes = 4;
    private const int MinimumPngBytes = 33;
    private const int PngWidthOffset = 16;
    private const int PngHeightOffset = 20;
    private const int MaximumFilenameChunkBytes = 1024;
    private const int NativeNameBytes = 260;
    private const int MaximumNameRunes = 64;
    private const int MaximumCoverDimension = 1024;
    private const int FirstPrintableAscii = 0x20;
    private const int AsciiDelete = 0x7f;
    private const int BitsPerByte = 8;
    private const uint CrcPolynomial = 0xedb88320u;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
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

                string cardPath = path.PathJoin(name);
                if (Read(cardPath) is { } card)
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
            var card = CreatorCardFile.ReadCard(path);
            var document = card.Document;
            bool original = card.Original;
            string filename = path.GetFile();
            var member = original ? ReadNative(document.ImportedCard, filename).Member
                : document.ToMember(filename);

            global::RosterMember computedMember = member;
            string computedPath = path;
            ulong computedModified = FileAccess.GetModifiedTime(path);

            return new(computedMember, computedPath, computedModified);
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

        global::RosterMember computedMember2 = member;
        string computedPath2 = Path.Combine(path, filename);

        return new(computedMember2, computedPath2, 0);
    }

    internal static CardModelOverrides? ModelOverrides(CharacterCard selected)
    {
        bool eyeTextureEdited = selected.Member.EyeTextureEdited;
        bool eyeHighlightEdited = selected.Member.EyeHighlightEdited;
        CharacterAppearanceSettings? appearance = selected.Member.Appearance;
        byte[]? bytes = selected.Member.ImportedCardData;
        if (appearance?.SourceCardPath is { } sourcePath)
        {
            bytes = CharacterCardAssets.ReadAsset(Assets.DataDirectory, sourcePath) ?? [];
        }
        if (bytes is null && selected.Path.Length > 0)
        {
            try
            {
                if (selected.Path.EndsWith(CreatorCardFile.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    var document = CreatorCardFile.Read(selected.Path);
                    bytes = document.ImportedCard;
                    eyeTextureEdited |= document.EyeTextureFile is not null;
                    eyeHighlightEdited |= document.EyeHighlightFile is not null;
                    appearance ??= document.Appearance;
                }
                else if (selected.Member.NativeCard is { } native)
                {
                    int previewLength = PreviewLength(native);
                    if (native.AsSpan(0, previewLength).IndexOf("aaUd"u8) >= 0)
                    {
                        bytes = CardBytes(selected.Path);
                    }
                }
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                string computedMessage = $"Could not load character overrides: {error.Message}";
                GD.PushWarning(computedMessage);
            }
        }

        bytes ??= selected.Member.NativeCard;
        CardModelOverrides? overrides = null;
        if (bytes is { Length: > 0 })
        {
            bytes = AppearanceSource(bytes);
            if (bytes.Length > 0)
            {
                int length = PreviewLength(bytes);
                overrides = CardModelOverrides.Read(bytes, length);
            }
        }
        if (appearance is not null)
        {
            overrides ??= new CardModelOverrides();
            overrides.WithAppearance(appearance, selected.Member.Gender);
        }
        overrides?.UseNativeEyeTextures(eyeTextureEdited, eyeHighlightEdited);
        if (selected.Member.EmbeddedAssets.Length > 0)
        {
            overrides ??= new CardModelOverrides();
            overrides.WithEmbeddedAssets(selected.Member.EmbeddedAssets);
        }

        return overrides;
    }

    internal static int PreviewLength(ReadOnlySpan<byte> bytes)
    {
        if (!bytes.StartsWith(PngHeader))
        {
            throw new InvalidDataException("Missing card preview PNG.");
        }

        int offset = PngSignatureBytes;
        while (bytes.Length - offset >= PngChunkOverheadBytes)
        {
            var sizeField = bytes[offset..];
            uint size = BinaryPrimitives.ReadUInt32BigEndian(sizeField);
            if (size > bytes.Length - offset - PngChunkOverheadBytes)
            {
                break;
            }

            int typeOffset = offset + sizeof(uint);
            bool end = bytes.Slice(typeOffset, PngChunkTypeBytes).SequenceEqual("IEND"u8);
            offset += (int)size + PngChunkOverheadBytes;
            if (end && size == 0)
            {
                return offset;
            }
        }
        throw new InvalidDataException("Truncated card preview PNG.");
    }

    internal static NativeCardRead ReadNative(ReadOnlySpan<byte> bytes, string filename)
    {
        int header = PreviewLength(bytes);
        var data = bytes[header..];
        bool invalidVersion = data.Length < V103HeaderSize + NativeLengthBytes || !data.StartsWith(NativeMarker);
        if (!invalidVersion)
        {
            var versionField = data[NativeVersionOffset..];
            invalidVersion = BinaryPrimitives.ReadUInt32LittleEndian(versionField) != NativeCardVersion;
        }
        if (invalidVersion)
        {
            throw new InvalidDataException("Expected a version 103 character card.");
        }

        var gender = data[NativeGenderOffset];
        if (gender > 1)
        {
            throw new InvalidDataException("Invalid character card gender.");
        }

        if (filename.Length == 0)
        {
            var preview = bytes[..header];
            filename = ReadFilename(preview);
        }

        var familyField = data[NativeFamilyNameOffset..];
        var family = ReadName(familyField);
        var givenField = data[NativeGivenNameOffset..];
        var given = ReadName(givenField);
        if (family.Length == 0 && given.Length == 0)
        {
            if (filename.Length == 0)
            {
                family = "Unnamed";
            }
            else
            {
                string fallbackName = filename.GetBaseName()
                    .Replace('\n', ' ')
                    .Replace('\r', ' ');
                family = LimitFallbackName(fallbackName);
            }
        }

        var portrait = "";
        var portraitLengthField = data[NativePortraitLengthOffset..];
        var portraitLength = BinaryPrimitives.ReadUInt32LittleEndian(portraitLengthField);
        if (portraitLength > data.Length - V103HeaderSize - NativeLengthBytes)
        {
            throw new InvalidDataException("Truncated character card portrait.");
        }

        int nativeSize = V103HeaderSize + (int)portraitLength + NativeLengthBytes;
        var nativeLengthField = data[(nativeSize - NativeLengthBytes)..];
        if (BinaryPrimitives.ReadUInt32LittleEndian(nativeLengthField) != nativeSize)
        {
            throw new InvalidDataException("Invalid character card length.");
        }

        int size = header + nativeSize;
        if (portraitLength <= MaxPortraitBytes)
        {
            int portraitBytes = (int)portraitLength;
            var png = data.Slice(V103HeaderSize, portraitBytes);
            if (IsBoundedPng(png, MaximumPortraitDimension))
            {
                portrait = Convert.ToBase64String(png);
            }
        }

        int computedVal1 = (int)data[NativeClubOffset];
        int club = Math.Min(computedVal1, MaximumClub);
        var savedAppearance = ReadAppearance(bytes[..header]);
        byte[]? imported = savedAppearance?.ImportedCard;
        if (bytes.Length >= size + CardFooterBytes && bytes.Slice(bytes.Length - CardFooterBytes, CardFooterMarkerBytes).SequenceEqual("MODCARD3"u8))
        {
            imported = bytes.ToArray();
        }
        var member = new RosterMember(
            family,
            given,
            gender,
            club,
            portrait,
            filename)
        {
            NativeCard = bytes[..size].ToArray(),
            ImportedCardData = imported,
            Appearance = savedAppearance?.Settings,
            Personality = data[NativePersonalityOffset],
        };

        return new NativeCardRead(member, size);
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
        for (int offset = PngSignatureBytes; offset < preview.Length;)
        {
            var lengthField = preview[offset..];
            int length = BinaryPrimitives.ReadInt32BigEndian(lengthField);
            int chunkOffset = offset + sizeof(int);
            int chunkBytes = length + PngChunkTypeBytes;
            var chunk = preview.Slice(chunkOffset, chunkBytes);
            if (chunk.StartsWith("iTXt"u8) && chunk[PngChunkTypeBytes..].StartsWith(FilenameTag) && length <= MaximumFilenameChunkBytes)
            {
                var nameField = chunk[(PngChunkTypeBytes + FilenameTag.Length)..];
                string name = Encoding.UTF8.GetString(nameField);
                if (name.Length > 0 && name.IndexOfAny(['/', '\\', '\0', '\r', '\n']) < 0 &&
                    Path.GetExtension(name).Equals(".png", StringComparison.OrdinalIgnoreCase))
                {
                    return name;
                }
            }
            offset += length + PngChunkOverheadBytes;
        }

        return "";
    }

    internal static void WriteNative(BinaryWriter writer, RosterMember member)
    {
        var bytes = member.NativeCard ?? throw new InvalidDataException("A roster member has no native card.");
        int header = PreviewLength(bytes);
        WriteAppearancePreview(writer, member, bytes.AsSpan(0, header));

        int clubOffset = header + NativeClubOffset;
        int beforeClubBytes = clubOffset - header;
        var beforeClub = bytes.AsSpan(header, beforeClubBytes);
        writer.Write(beforeClub);
        global::System.IO.BinaryWriter receiverWriter = writer;
        byte computedValue = (byte)member.Club;
        receiverWriter.Write(computedValue);
        int afterClub = clubOffset + 1;
        if (member.Wardrobe is { } wardrobe)
        {
            int outfitOffset = header + WardrobeFile.Offset;
            int beforeOutfitBytes = outfitOffset - afterClub;
            var beforeOutfit = bytes.AsSpan(afterClub, beforeOutfitBytes);
            writer.Write(beforeOutfit);
            writer.Write(wardrobe);
            afterClub = outfitOffset + WardrobeFile.Size;
        }
        var remaining = bytes.AsSpan(afterClub);
        writer.Write(remaining);
    }

    private static void WriteFilename(BinaryWriter writer, string filename)
    {
        byte[] name = Encoding.UTF8.GetBytes(filename);
        Span<byte> word = stackalloc byte[sizeof(uint)];
        int payloadBytes = FilenameTag.Length + name.Length;
        BinaryPrimitives.WriteInt32BigEndian(word, payloadBytes);
        writer.Write(word);
        var chunk = new byte[PngChunkTypeBytes + FilenameTag.Length + name.Length];
        "iTXt"u8.CopyTo(chunk);
        var tagDestination = chunk.AsSpan(PngChunkTypeBytes);
        FilenameTag.CopyTo(tagDestination);
        int nameOffset = PngChunkTypeBytes + FilenameTag.Length;
        var nameDestination = chunk.AsSpan(nameOffset);
        name.CopyTo(nameDestination);
        writer.Write(chunk);
        uint crc = uint.MaxValue;
        foreach (byte value in chunk)
        {
            crc ^= value;
            for (int bit = 0; bit < BitsPerByte; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : CrcPolynomial);
            }
        }
        uint checksum = ~crc;
        BinaryPrimitives.WriteUInt32BigEndian(word, checksum);
        writer.Write(word);
    }

    private static string ReadName(ReadOnlySpan<byte> data)
    {
        Span<byte> name = stackalloc byte[NativeNameBytes];
        var length = 0;
        foreach (var encoded in data[..NativeNameBytes])
        {
            var character = encoded ^ byte.MaxValue;
            if (character == 0)
            {
                break;
            }

            if (character < FirstPrintableAscii || character == AsciiDelete)
            {
                return "";
            }

            name[length++] = (byte)character;
        }

        var nameField = name[..length];
        string computedName = ShiftJis.GetString(nameField).Trim();

        return LimitFallbackName(computedName);
    }

    private static string LimitFallbackName(string name)
    {
        var length = 0;
        foreach (var rune in name.EnumerateRunes().Take(MaximumNameRunes))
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

        if (length > MaxCardBytes)
        {
            return [];
        }
        long bufferLength = (long)length;

        return file.GetBuffer(bufferLength);
    }

    internal static Texture2D? CoverTexture(RosterMember member)
    {
        return member.NativeCard is { } bytes ? PngTexture(bytes, MaximumCoverDimension) : null;
    }

    internal static Texture2D? PortraitTexture(string encoded)
    {
        if (encoded.Length == 0)
        {
            return null;
        }

        byte[] computedBytes = Marshalls.Base64ToRaw(encoded);

        return PngTexture(computedBytes, MaximumPortraitDimension);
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
        if (bytes.Length < MinimumPngBytes || !bytes.StartsWith(PngHeader))
        {
            return false;
        }

        var widthField = bytes[PngWidthOffset..];
        var width = BinaryPrimitives.ReadUInt32BigEndian(widthField);
        var heightField = bytes[PngHeightOffset..];
        var height = BinaryPrimitives.ReadUInt32BigEndian(heightField);

        return width > 0 && width <= maxDimension && height > 0 && height <= maxDimension;
    }
}
