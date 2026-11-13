using System.Buffers.Binary;
using System.Text;
using Godot;

internal sealed class CardModelOverrides
{
    private const int FooterBytes = 20;
    private const int MaximumDecodedBytes = 64 * 1024 * 1024;
    private readonly record struct Blob(int Offset, int Length);
    private readonly record struct Rule(string Archive, string Member, string Replacement);
    private readonly record struct OutlineRule(
        string Model,
        string Frame,
        string Material,
        Color Color,
        float Rate);
    private readonly List<Rule> _rules = [];
    private readonly List<OutlineRule> _outlines = [];
    private readonly Dictionary<string, string> _textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Blob> _blobs = new(StringComparer.OrdinalIgnoreCase);
    private byte[] _decoded = [];
    private string _hairHighlight = "";

    public static CardModelOverrides? Read(byte[] card, int previewLength)
    {
        if (card.Length < FooterBytes || !card.AsSpan(card.Length - FooterBytes, 8).SequenceEqual("MODCARD3"u8))
        {
            return null;
        }

        int footer = card.Length - FooterBytes;
        long tagStart = card.Length - (long)BinaryPrimitives.ReadUInt32LittleEndian(card.AsSpan(footer + 12));
        long blobStart = card.Length - (long)BinaryPrimitives.ReadUInt32LittleEndian(card.AsSpan(footer + 8));
        if (tagStart < 16 || tagStart > previewLength - 4 ||
            !card.AsSpan((int)tagStart - 4, 4).SequenceEqual("aaUd"u8))
        {
            return null;
        }

        uint tagSize = BinaryPrimitives.ReadUInt32BigEndian(card.AsSpan((int)tagStart - 8, 4));
        if (tagSize > previewLength - tagStart - 4)
        {
            return null;
        }

        try
        {
            var result = new CardModelOverrides();
            using var stream = new MemoryStream(
                card,
                (int)tagStart,
                (int)tagSize,
                writable: false);
            using var reader = new BinaryReader(stream);
            int decodedSize = result.ReadTags(reader);
            if (blobStart >= previewLength && blobStart < footer && decodedSize > 0 &&
                (result._rules.Count != 0 || result._textures.Count != 0 || result._hairHighlight.Length != 0))
            {
                result._decoded = GD.Decompress(card.AsSpan((int)blobStart, footer - (int)blobStart).ToArray(),
                    decodedSize, Godot.FileAccess.CompressionMode.Zstd);
            }

            return result;
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            return null;
        }
    }

    public byte[]? Find(string archive, string member)
    {
        foreach (var rule in _rules)
        {
            if (!rule.Member.Equals(member, StringComparison.OrdinalIgnoreCase) ||
                (rule.Archive.Length != 0 && !Path.GetFileNameWithoutExtension(rule.Archive)
                    .Equals(Path.GetFileNameWithoutExtension(archive), StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (ReadBlob(rule.Replacement) is { } replacement)
            {
                return replacement;
            }
        }

        return null;
    }

    public byte[]? FindTexture(string name)
    {
        return _textures.TryGetValue(name, out var target) ? ReadBlob(target) : null;
    }

    public byte[]? FindHairHighlight()
    {
        return _hairHighlight.Length == 0 ? null : ReadBlob("hair_highlights\\" + _hairHighlight);
    }

    public XxOutline? Outline(
        string model,
        string frame,
        string material,
        XxOutline? original)
    {
        if (original is not { } value)
        {
            return null;
        }

        foreach (var rule in _outlines)
        {
            if (Matches(rule.Model, model) && Matches(rule.Frame, frame) && Matches(rule.Material, material))
            {
                value = value with
                {
                    Color = rule.Color,
                    Rate = rule.Rate
                };
            }
        }

        return value;

        static bool Matches(string selector, string value)
        {
            return selector.Length == 0 || selector == value;
        }
    }

    private byte[]? ReadBlob(string name)
    {
        return _blobs.TryGetValue(name, out var blob) && blob.Offset + blob.Length <= _decoded.Length
            ? _decoded.AsSpan(blob.Offset, blob.Length).ToArray() : null;
    }

    private int ReadTags(BinaryReader reader)
    {
        var stream = reader.BaseStream;
        int decodedSize = 0;
        bool defaultStyle = true;
        while (stream.Length - stream.Position >= 4)
        {
            // AAUnlimited writes DWORD tags in little-endian byte order.
            var tag = Encoding.ASCII.GetString(reader.ReadBytes(4)
                .Reverse()
                .ToArray());
            switch (tag)
            {
                case "Vers":
                    if (reader.ReadInt32() != 3)
                    {
                        return 0;
                    }

                    break;
                case "AUSS":
                    defaultStyle = Encoding.Unicode.GetString(ReadBytes(reader, 64)).TrimEnd('\0') == "(default)";
                    break;
                case "AUDS":
                    Skip(reader, 982);
                    break;
                case "Blob":
                    foreach (int _ in Rows(reader))
                    {
                        int type = reader.ReadInt32();
                        string name = ReadText(reader);
                        uint length = reader.ReadUInt32();
                        if (length > MaximumDecodedBytes - decodedSize)
                        {
                            throw new InvalidDataException("Invalid card blob extent.");
                        }

                        if (type == 2)
                        {
                            _blobs.TryAdd(name, new(decodedSize, (int)length));
                        }

                        decodedSize += (int)length;
                    }
                    break;
                case "AOvT":
                    foreach (int _ in Rows(reader))
                    {
                        var rule = new Rule(ReadText(reader), ReadText(reader), ReadText(reader));
                        if (defaultStyle && Path.GetExtension(rule.Member).ToLowerInvariant() is ".xx" or ".xa" or ".bps" or ".bmp" or ".tga" or ".png" or ".dds")
                        {
                            _rules.Add(rule);
                        }
                    }
                    break;
                case "HrHl":
                    string highlight = ReadText(reader);
                    if (defaultStyle)
                    {
                        _hairHighlight = highlight;
                    }

                    break;
                case "EtLN":
                case "EtRN":
                case "EhXN":
                case "TnRd":
                    ReadText(reader);
                    break;
                case "TanS":
                    Skip(reader, 1);
                    break;
                case "OlCl":
                    uint outline = reader.ReadUInt32();
                    if (defaultStyle)
                    {
                        _outlines.Add(new(
                            "",
                            "",
                            "",
                            new Color((byte)outline / 255f,
                            (byte)(outline >> 8) / 255f, (byte)(outline >> 16) / 255f),
                            0.5f));
                    }

                    break;
                case "TnCl":
                case "HrRd":
                    Skip(reader, 4);
                    break;
                case "HrA0":
                case "HrA1":
                case "HrA2":
                case "HrA3":
                    Skip(reader, ReadCount(reader) * 4);
                    break;
                case "Slds":
                    Skip(reader, ReadCount(reader) * 12);
                    break;
                case "OvrT":
                case "OOvr":
                    foreach (int _ in Rows(reader))
                    {
                        string source = ReadText(reader);
                        string target = ReadText(reader);
                        if (defaultStyle)
                        {
                            _textures[source] = target;
                        }
                    }
                    break;
                case "ARdr":
                    foreach (int _ in Rows(reader))
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            ReadText(reader);
                        }
                    }

                    break;
                case "BnTr":
                    foreach (int _ in Rows(reader))
                    {
                        ReadText(reader);
                        Skip(reader, 64);
                    }
                    break;
                case "BnT2":
                    foreach (int _ in Rows(reader))
                    {
                        Skip(reader, 4);
                        ReadText(reader);
                        ReadText(reader);
                        Skip(reader, 36);
                    }
                    break;
                case "SMOL":
                    foreach (int _ in Rows(reader))
                    {
                        string model = ReadText(reader);
                        string frame = ReadText(reader);
                        string material = ReadText(reader);
                        int words = ReadCount(reader);
                        if (!defaultStyle || words < 4)
                        {
                            Skip(reader, words * 4);
                            continue;
                        }
                        float r = Mathf.Clamp(reader.ReadUInt32() / 255f, 0, 1);
                        float g = Mathf.Clamp(reader.ReadUInt32() / 255f, 0, 1);
                        float b = Mathf.Clamp(reader.ReadUInt32() / 255f, 0, 1);
                        float rate = reader.ReadSingle();
                        Skip(reader, (words - 4) * 4);
                        if (float.IsFinite(rate))
                        {
                            _outlines.Add(new(
                                model,
                                frame,
                                material,
                                new Color(r, g, b),
                                rate * 0.5f));
                        }
                    }
                    break;
                case "SMSH":
                    foreach (int _ in Rows(reader))
                    {
                        ReadText(reader);
                        ReadText(reader);
                        ReadText(reader);
                        Skip(reader, ReadCount(reader) * 4);
                    }
                    break;
                case "EtLF":
                case "EtRF":
                case "EhXF":
                    Skip(reader, ReadCount(reader, MaximumDecodedBytes));
                    break;
                case "File":
                    foreach (int _ in Rows(reader))
                    {
                        Skip(reader, 4);
                        ReadText(reader);
                        Skip(reader, ReadCount(reader, MaximumDecodedBytes));
                    }
                    break;
                default:
                    return decodedSize;
            }
        }

        return decodedSize;
    }

    private static IEnumerable<int> Rows(BinaryReader reader)
    {
        return Enumerable.Range(0, ReadCount(reader));
    }

    private static int ReadCount(BinaryReader reader, int maximum = 65536)
    {
        int count = reader.ReadInt32();

        return count >= 0 && count <= maximum ? count : throw new InvalidDataException("Invalid card appearance count.");
    }

    private static string ReadText(BinaryReader reader)
    {
        return Encoding.Unicode.GetString(ReadBytes(reader, ReadCount(reader, 8192) * 2)).TrimEnd('\0');
    }

    private static byte[] ReadBytes(BinaryReader reader, int count)
    {
        return reader.ReadBytes(count) is { } bytes && bytes.Length == count ? bytes : throw new EndOfStreamException();
    }

    private static void Skip(BinaryReader reader, int count)
    {
        if (count > reader.BaseStream.Length - reader.BaseStream.Position)
        {
            throw new EndOfStreamException();
        }

        reader.BaseStream.Position += count;
    }
}
