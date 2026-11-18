using System.Buffers.Binary;
using System.Text;
using Godot;
using FileAccess = Godot.FileAccess;

internal sealed record CharacterCard(RosterMember Member, string Path, ulong Modified);

public static partial class RosterCard
{
    internal readonly record struct NativeCardRead(RosterMember Member, int ConsumedBytes);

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
            byte[] bytes = CreatorCardFile.ReadBytes(path);
            string filename = path.GetFile();
            var member = ReadNative(bytes, filename).Member;

            global::RosterMember rosterMember = member;
            string cardPath = path;
            ulong modifiedAt = FileAccess.GetModifiedTime(path);

            return new(rosterMember, cardPath, modifiedAt);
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

        global::RosterMember previewMember = member;
        string cardPath = Path.Combine(path, filename);

        return new(previewMember, cardPath, 0);
    }

    internal static CardModelOverrides? ModelOverrides(CharacterCard selected)
    {
        bool eyeTextureEdited = selected.Member.EyeTextureEdited;
        bool eyeHighlightEdited = selected.Member.EyeHighlightEdited;
        CharacterAppearanceSettings? appearance = selected.Member.Appearance;
        byte[]? overrideCardBytes = selected.Member.ImportedCardData ?? selected.Member.NativeCard;
        CardModelOverrides? overrides = null;
        if (overrideCardBytes is { Length: > 0 })
        {
            int previewByteCount = PreviewLength(overrideCardBytes);
            overrides = CardModelOverrides.ReadStyle(overrideCardBytes, previewByteCount, selected.Member.AauStyleIndex);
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

        int chunkOffset = PngSignatureBytes;
        while (bytes.Length - chunkOffset >= PngChunkOverheadBytes)
        {
            var sizeField = bytes[chunkOffset..];
            uint chunkPayloadBytes = BinaryPrimitives.ReadUInt32BigEndian(sizeField);
            if (chunkPayloadBytes > bytes.Length - chunkOffset - PngChunkOverheadBytes)
            {
                break;
            }

            int typeOffset = chunkOffset + sizeof(uint);
            bool isEndChunk = bytes.Slice(typeOffset, PngChunkTypeBytes).SequenceEqual("IEND"u8);
            chunkOffset += (int)chunkPayloadBytes + PngChunkOverheadBytes;
            if (isEndChunk && chunkPayloadBytes == 0)
            {
                return chunkOffset;
            }
        }
        throw new InvalidDataException("Truncated card preview PNG.");
    }

    internal static NativeCardRead ReadNative(ReadOnlySpan<byte> bytes, string filename)
    {
        int header = PreviewLength(bytes);
        var nativeFields = bytes[header..];
        bool invalidVersion = nativeFields.Length < V103HeaderSize + NativeLengthBytes || !nativeFields.StartsWith(NativeMarker);
        if (!invalidVersion)
        {
            var versionField = nativeFields[NativeVersionOffset..];
            invalidVersion = BinaryPrimitives.ReadUInt32LittleEndian(versionField) != NativeCardVersion;
        }
        if (invalidVersion)
        {
            throw new InvalidDataException("Expected a version 103 character card.");
        }

        var gender = nativeFields[NativeGenderOffset];
        if (gender > 1)
        {
            throw new InvalidDataException("Invalid character card gender.");
        }

        if (filename.Length == 0)
        {
            var preview = bytes[..header];
            filename = ReadFilename(preview);
        }

        var familyField = nativeFields[NativeFamilyNameOffset..];
        var family = ReadName(familyField);
        var givenField = nativeFields[NativeGivenNameOffset..];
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
        var portraitLengthField = nativeFields[NativePortraitLengthOffset..];
        var portraitLength = BinaryPrimitives.ReadUInt32LittleEndian(portraitLengthField);
        if (portraitLength > nativeFields.Length - V103HeaderSize - NativeLengthBytes)
        {
            throw new InvalidDataException("Truncated character card portrait.");
        }

        int nativeSize = V103HeaderSize + (int)portraitLength + NativeLengthBytes;
        var nativeLengthField = nativeFields[(nativeSize - NativeLengthBytes)..];
        if (BinaryPrimitives.ReadUInt32LittleEndian(nativeLengthField) != nativeSize)
        {
            throw new InvalidDataException("Invalid character card length.");
        }

        int consumedBytes = header + nativeSize;
        if (portraitLength <= MaxPortraitBytes)
        {
            int portraitBytes = (int)portraitLength;
            var png = nativeFields.Slice(V103HeaderSize, portraitBytes);
            if (IsBoundedPng(png, MaximumPortraitDimension))
            {
                portrait = Convert.ToBase64String(png);
            }
        }

        int storedClub = (int)nativeFields[NativeClubOffset];
        int club = Math.Min(storedClub, MaximumClub);
        var savedAppearance = ReadAppearance(bytes[..header]);
        byte[]? imported = null;
        if (bytes.Length >= consumedBytes + CardFooterBytes && bytes.Slice(bytes.Length - CardFooterBytes, CardFooterMarkerBytes).SequenceEqual("MODCARD3"u8))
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
            NativeCard = bytes[..consumedBytes].ToArray(),
            ImportedCardData = imported,
            Appearance = savedAppearance?.Settings,
            EyeTextureEdited = savedAppearance?.EyeTextureEdited == true,
            EyeHighlightEdited = savedAppearance?.EyeHighlightEdited == true,
            Personality = nativeFields[NativePersonalityOffset],
        };

        return new NativeCardRead(member, consumedBytes);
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
        for (int chunkLengthOffset = PngSignatureBytes; chunkLengthOffset < preview.Length;)
        {
            var lengthField = preview[chunkLengthOffset..];
            int chunkPayloadBytes = BinaryPrimitives.ReadInt32BigEndian(lengthField);
            int chunkOffset = chunkLengthOffset + sizeof(int);
            int chunkBytes = chunkPayloadBytes + PngChunkTypeBytes;
            var chunk = preview.Slice(chunkOffset, chunkBytes);
            if (chunk.StartsWith("iTXt"u8) && chunk[PngChunkTypeBytes..].StartsWith(FilenameTag) && chunkPayloadBytes <= MaximumFilenameChunkBytes)
            {
                var nameField = chunk[(PngChunkTypeBytes + FilenameTag.Length)..];
                string name = Encoding.UTF8.GetString(nameField);
                if (name.Length > 0 && name.IndexOfAny(['/', '\\', '\0', '\r', '\n']) < 0 &&
                    Path.GetExtension(name).Equals(".png", StringComparison.OrdinalIgnoreCase))
                {
                    return name;
                }
            }
            chunkLengthOffset += chunkPayloadBytes + PngChunkOverheadBytes;
        }

        return "";
    }

    internal static void WriteNative(BinaryWriter writer, RosterMember member)
    {
        var bytes = member.NativeCard ?? throw new InvalidDataException("A roster member has no native card.");
        int header = PreviewLength(bytes);
        var preview = bytes.AsSpan(0, header);
        var aauChunk = AauChunk(preview);
        if (member.ImportedCardData is { Length: > 0 } source)
        {
            int sourcePreview = PreviewLength(source);
            var originalChunk = AauChunk(source.AsSpan(0, sourcePreview));
            if (!originalChunk.IsEmpty)
            {
                aauChunk = originalChunk;
            }
        }
        WriteAppearancePreview(
            writer,
            member,
            preview,
            aauChunk);

        int clubOffset = header + NativeClubOffset;
        int beforeClubBytes = clubOffset - header;
        var beforeClub = bytes.AsSpan(header, beforeClubBytes);
        writer.Write(beforeClub);
        global::System.IO.BinaryWriter clubWriter = writer;
        byte clubByte = (byte)member.Club;
        clubWriter.Write(clubByte);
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
        foreach (byte chunkByte in chunk)
        {
            crc ^= chunkByte;
            for (int bit = 0; bit < BitsPerByte; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : CrcPolynomial);
            }
        }
        uint checksum = ~crc;
        BinaryPrimitives.WriteUInt32BigEndian(word, checksum);
        writer.Write(word);
    }

    internal static string AauStorageKey(RosterMember member, int seat)
    {
        byte[] native = member.NativeCard!;
        int preview = PreviewLength(native);
        string family = ReadStorageName(native.AsSpan(preview + NativeFamilyNameOffset, NativeNameBytes));
        string given = ReadStorageName(native.AsSpan(preview + NativeGivenNameOffset, NativeNameBytes));

        return FormattableString.Invariant($"{seat} {family} {given}");
    }

    private static string ReadStorageName(ReadOnlySpan<byte> field)
    {
        Span<byte> name = stackalloc byte[NativeNameBytes];
        int length = 0;
        foreach (byte encoded in field)
        {
            if (encoded == byte.MaxValue)
                break;

            name[length++] = (byte)(encoded ^ byte.MaxValue);
        }

        return Encoding.Latin1.GetString(name[..length]);
    }

    private static string ReadName(ReadOnlySpan<byte> encodedNameSpan)
    {
        Span<byte> name = stackalloc byte[NativeNameBytes];
        var decodedByteCount = 0;
        foreach (var encoded in encodedNameSpan[..NativeNameBytes])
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

            name[decodedByteCount++] = (byte)character;
        }

        var nameField = name[..decodedByteCount];
        string decodedName = ShiftJis.GetString(nameField).Trim();

        return LimitFallbackName(decodedName);
    }

    private static string LimitFallbackName(string name)
    {
        var utf16Length = 0;
        foreach (var rune in name.EnumerateRunes().Take(MaximumNameRunes))
        {
            utf16Length += rune.Utf16SequenceLength;
        }

        return name[..utf16Length];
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

        byte[] portraitBytes = Marshalls.Base64ToRaw(encoded);

        return PngTexture(portraitBytes, MaximumPortraitDimension);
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
