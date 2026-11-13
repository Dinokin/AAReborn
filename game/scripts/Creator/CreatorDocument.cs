using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Godot;

// Named editor values are authoritative. The imported card retains fields and
// AAU metadata that the editor does not yet expose; it is never overwritten.
internal sealed partial class CreatorDocument
{
    public string Format
    {
        get;
        set;
    } = "AAReborn.Character";
    public int Version
    {
        get;
        set;
    } = 1;
    public string Id
    {
        get;
        set;
    } = Guid.NewGuid().ToString("N");
    public string Family
    {
        get;
        set;
    } = "";
    public string Given
    {
        get;
        set;
    } = "";
    public string Description
    {
        get;
        set;
    } = "";
    public int Gender
    {
        get;
        set;
    } = 1;
    public byte[] ImportedCard
    {
        get;
        set;
    } = [];
    public byte[] Cover
    {
        get;
        set;
    } = [];
    public byte[] Portrait
    {
        get;
        set;
    } = [];
    public byte[] Wardrobe
    {
        get;
        set;
    } = [];
    public Dictionary<string, uint> Values
    {
        get;
        set;
    } = new(StringComparer.Ordinal);

    internal sealed record Field(
        string Key,
        string Label,
        int Offset,
        int Maximum = 100,
        int Width = 1);
    internal static readonly (int Index, string Label)[] Traits =
    [
        (0,"Easygoing"),(1,"Affable"),(2,"Bad with guys"),(3,"Bad with girls"),(4,"Charming"),(5,"Tsundere"),
        (6,"Chivalrous"),(7,"Trendy"),(8,"Obedient"),(9,"Positive"),(10,"Shy"),(11,"Jealous"),(12,"Melancholic"),
        (14,"Serious"),(15,"Calm"),(16,"Impulsive"),(17,"Absentminded"),(18,"Violent"),(19,"Passive"),
        (20,"Meddlesome"),(21,"Class president"),(22,"Chatty"),(23,"Always hungry"),(24,"Romantic"),
        (25,"Singleminded"),(26,"Indecisive"),(27,"Competitive"),(28,"Scheming"),(29,"Diligent"),
        (30,"Wild"),(32,"Sweaty"),(33,"Evil"),(34,"Deaf"),(37,"Lucky")
    ];
    // Disk offsets verified against card-v103-layout.csv and CharacterData.h.
    internal static readonly Field[] Fields =
    [
        new(
            "personality",
            "Personality",
            0x41d,
            255),
        new(
            "maleHeight",
            "Body type",
            0x429,
            3), new(
                "height",
                "Height",
                0x42a,
                2),
        new(
            "figure",
            "Build",
            0x42b,
            2), new("headSize", "Head size", 0x42c),
        new("headLength", "Head length", 0x42d), new("waist", "Waist", 0x42e),
        new("chestSize", "Chest size", 0x42f), new("areolaSize", "Areola size", 0x430), new(
            "chestShape",
            "Chest shape",
            0x431,
            3),
        new("chestRoundness", "Chest roundness", 0x432), new("chestDirection", "Chest direction", 0x433),
        new("chestHeight", "Chest height", 0x434), new("chestSpacing", "Chest spacing", 0x435),
        new("chestDepth", "Chest depth", 0x436), new(
            "chestSoftness",
            "Chest softness",
            0x437,
            2),
        new(
            "skinColor",
            "Skin color",
            0x438,
            int.MaxValue,
            4),
        new(
            "pubicShape",
            "Pubic hair shape",
            0x43c,
            3), new("pubicOpacity", "Pubic hair opacity", 0x43d),
        new(
            "pubicColor",
            "Pubic hair color",
            0x43e,
            int.MaxValue,
            4),
        new(
            "nippleType",
            "Nipple type",
            0x442,
            3), new(
                "nippleColor",
                "Nipple color",
                0x443,
                7),
        new("nippleOpacity", "Nipple opacity", 0x444), new(
            "mosaic",
            "Mosaic texture",
            0x447,
            5),
        new(
            "face",
            "Face",
            0x448,
            255), new("eyeWidth", "Eye width", 0x449),
        new("eyeHeight", "Eye height", 0x44a), new("eyePosition", "Eye position", 0x44b),
        new("eyeSpacing", "Eye spacing", 0x44c), new("eyeAngle", "Eye angle", 0x44d),
        new(
            "irisShape",
            "Iris shape",
            0x44e,
            255), new("irisWidth", "Iris width", 0x44f),
        new("irisHeight", "Iris height", 0x450), new("irisPosition", "Iris position", 0x451),
        new(
            "eyeTexture",
            "Eye texture",
            0x452,
            255), new(
                "eyeHighlight",
                "Eye highlight",
                0x453,
                255),
        new(
            "eyebrow",
            "Eyebrows",
            0x65e,
            255), new("eyebrowAngle", "Eyebrow angle", 0x65f),
        new(
            "eyebrowColor",
            "Eyebrow color",
            0x660,
            int.MaxValue,
            4),
        new(
            "leftEyeColor",
            "Left eye color",
            0x664,
            int.MaxValue,
            4),
        new(
            "rightEyeColor",
            "Right eye color",
            0x668,
            int.MaxValue,
            4),
        new(
            "eyelid",
            "Eyelids",
            0x66c,
            7), new(
                "upperLash",
                "Upper lashes",
                0x66d,
                7),
        new(
            "lowerLash",
            "Lower lashes",
            0x66e,
            7),
        new(
            "mole0",
            "Upper left mole",
            0x670,
            1), new(
                "mole1",
                "Upper right mole",
                0x671,
                1),
        new(
            "mole2",
            "Lower left mole",
            0x672,
            1), new(
                "mole3",
                "Lower right mole",
                0x673,
                1),
        new(
            "lipColor",
            "Lip color",
            0x674,
            7), new("lipOpacity", "Lip opacity", 0x675),
        new(
            "glasses",
            "Glasses",
            0x66f,
            255), new(
                "glassesColor",
                "Glasses color",
                0x676,
                int.MaxValue,
                4),
        new(
            "hair0",
            "Front",
            0x67a,
            255), new(
                "hair1",
                "Sides",
                0x67b,
                255),
        new(
            "hair2",
            "Back",
            0x67c,
            255), new(
                "hair3",
                "Extensions",
                0x67d,
                255),
        new("hairAdjust0", "Adjustment", 0x67e), new("hairAdjust1", "Adjustment", 0x67f),
        new("hairAdjust2", "Adjustment", 0x680), new("hairAdjust3", "Adjustment", 0x681),
        new(
            "hairFlip0",
            "Flip",
            0x682,
            1), new(
                "hairFlip1",
                "Flip",
                0x683,
                1),
        new(
            "hairFlip2",
            "Flip",
            0x684,
            1), new(
                "hairFlip3",
                "Flip",
                0x685,
                1),
        new(
            "hairColor",
            "Hair color",
            0x686,
            int.MaxValue,
            4),
        new(
            "sociability",
            "Sociability",
            0x69b,
            4),
        new(
            "virtue",
            "Virtue",
            0x69d,
            4), new(
                "orientation",
                "Orientation",
                0x69e,
                4),
        new(
            "fightingStyle",
            "Fighting style",
            0x69c,
            2), new(
                "voicePitch",
                "Voice pitch",
                0x6a1,
                4),
        new(
            "intelligence",
            "Intelligence",
            0x68a,
            4), new(
                "intelligenceRank",
                "Intelligence rank",
                0x68b,
                8),
        new(
            "intelligenceValue",
            "Intelligence value",
            0x68c,
            999,
            4),
        new(
            "strength",
            "Strength",
            0x690,
            5), new(
                "strengthRank",
                "Strength rank",
                0x691,
                8),
        new(
            "strengthValue",
            "Strength value",
            0x692,
            999,
            4),
        new(
            "rainbowCard",
            "Rainbow card",
            0x6c8,
            1),
        .. CreatorPersonality.Preferences.Select(CreatePreferenceField),
        .. Traits.Select(
            t => new Field(
                $"trait{t.Index}",
                t.Label,
                0x6a2 + t.Index,
                1))
    ];

    private static Field CreatePreferenceField((CreatorPreference Value, string Label) preference)
    {
        string key = CreatorPersonality.PreferenceKey(preference.Value);
        int offset = CreatorPersonality.PreferenceOffset + (int)preference.Value;

        return new Field(
            key,
            preference.Label,
            offset,
            1);
    }

    internal uint Get(string key)
    {
        if (Values.TryGetValue(key, out var value))
        {
            return value;
        }

        var field = Fields.First(
            f => f.Key == key);
        if (ImportedCard.Length > 0)
        {
            int at = RosterCard.PreviewLength(ImportedCard) + field.Offset;

            return field.Width == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(ImportedCard.AsSpan(at)) : ImportedCard[at];
        }

        return DefaultValue(field);
    }

    private static uint DefaultValue(Field field)
    {
        return field.Key switch
        {
            // Preserve version-1 documents that omitted values before native defaults were verified.
            "chestShape" or "chestSoftness" or "mosaic" => 1,
            "pubicColor" => 0xff704735,
            "chestRoundness" or "lipOpacity" => 0,
            _ => field.Maximum == 100 ? 50u : 0u
        };
    }

    internal int TraitCount()
    {
        int count = 0, start = ImportedCard.Length == 0 ? 0 : RosterCard.PreviewLength(ImportedCard);
        for (int i = 0; i < 38; i++)
        {
            uint value = Values.TryGetValue($"trait{i}", out var edited) ? edited :
                ImportedCard.Length > 0 ? ImportedCard[start + 0x6a2 + i] : 0u;
            if (value != 0)
            {
                count++;
            }
        }

        return count;
    }

    internal void SetTrait(int index, bool enabled)
    {
        string key = $"trait{index}";
        if ((uint)index >= 38)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        Set(key, enabled ? 1u : 0u);
    }

    internal void SetStatistic(string key, int tier)
    {
        if (key is not ("intelligence" or "strength") || tier is < 0 or > 4)
        {
            throw new ArgumentOutOfRangeException(nameof(tier));
        }
        // AA2Play 0x539F30 / 0x53A090. Choose once when edited, never during preview/render.
        int[] low = [100, 200, 400, 600, 800], high = [199, 399, 599, 799, 899];
        uint value = (uint)Random.Shared.Next(low[tier], high[tier] + 1);
        Set(key, (uint)tier);
        Set(key + "Value", value);
        Set(key + "Rank", value / 100 - 1);
    }

    internal void ChangeGender(int gender)
    {
        if (gender == Gender)
        {
            return;
        }

        var defaults = New(gender);
        Gender = gender;
        Wardrobe = defaults.Wardrobe;
        if (gender == 0)
        {
            Set("maleHeight", Get("maleHeight") <= 3 ? Get("maleHeight") : 1);
        }

        Set("face", defaults.Get("face"));
        Set("personality", defaults.Get("personality"));
    }

    internal void Set(string key, uint value)
    {
        var field = Fields.First(
            f => f.Key == key);
        if (field.Width == 1 && value > field.Maximum)
        {
            throw new InvalidDataException($"Invalid {field.Label} value.");
        }

        Values[key] = value;
        if (key == "maleHeight" && Gender == 0)
        {
            Values["height"] = ((value >> 1) & 1) + 1;
            Values["figure"] = value == 3 ? 2u : value == 0 ? 0u : 1u;
        }
    }

    internal CreatorDocument Clone()
    {
        return new()
        {
            Format = Format,
            Version = Version,
            Id = Id,
            Family = Family,
            Given = Given,
            Description = Description,
            LoverItem = LoverItem,
            FriendItem = FriendItem,
            SexualItem = SexualItem,
            Gender = Gender,
            ImportedCard = ImportedCard,
            Cover = Cover,
            Portrait = Portrait,
            Wardrobe = Wardrobe.ToArray(),
            Values = new(Values, StringComparer.Ordinal)
        };
    }

    internal static CreatorDocument Import(byte[] bytes, string name)
    {
        var member = RosterCard.ReadNative(bytes, name, out _);
        int header = RosterCard.PreviewLength(bytes);
        var result = new CreatorDocument
        {
            Family = member.Family,
            Given = member.Given,
            Gender = member.Gender,
            ImportedCard = bytes.ToArray(),
            Cover = bytes[..header],
            Portrait = member.Portrait.Length == 0 ? [] : Convert.FromBase64String(member.Portrait),
            Wardrobe = WardrobeFile.Read(member).ToArray(),
            Description = ReadText(bytes.AsSpan(header + 0x21d, 512))
        };
        foreach (var f in Fields)
        {
            result.Values[f.Key] = f.Width == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(header + f.Offset)) : bytes[header + f.Offset];
        }

        return result;
    }

    internal static CreatorDocument New(int gender)
    {
        if (gender is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(gender));
        }
        // AA2Edit 0x41bb40 (command 0x2731) loads these bundled presets.
        // Constructor defaults are only a fallback and do not describe this character.
        string name = $"def{gender:00}.png";
        var packed = Assets.Instance.ReadMember("jg2e01_00_00", name)
            ?? throw new InvalidDataException($"The original creator preset {name} is missing.");
        var result = Import(CreatorNativePreset.Upgrade(packed), "");
        if (result.Gender != gender)
        {
            throw new InvalidDataException($"The original creator preset {name} has the wrong gender.");
        }

        result.Cover = [];
        result.Portrait = [];
        // 0x41caf0 clears garment patterns and installs the native garment flags.
        byte[] flags = gender == 0 ? new byte[12] : [0, 1, 1, 0, 1, 0, 1, 0, 0, 0, 1, 0];
        for (int i = 0; i < 4; i++)
        {
            var record = result.Wardrobe.AsSpan(i * WardrobeFile.RecordSize, WardrobeFile.RecordSize);
            record[0x30..0x48].Clear();
            record[0x4b..].Clear();
            flags.AsSpan(i * 3, 3).CopyTo(record[0x48..]);
            if (gender == 0 && i == 2)
            {
                record[6] = 3;
            }
        }

        return result;
    }

    internal RosterMember ToMember(string filename = "")
    {
        if (Gender is not (0 or 1) || Wardrobe.Length != WardrobeFile.Size)
        {
            throw new InvalidDataException("Invalid character data.");
        }

        byte[] payload;
        if (ImportedCard.Length > 0)
        {
            RosterCard.ReadNative(ImportedCard, "", out _);
            payload = ImportedCard.AsSpan(RosterCard.PreviewLength(ImportedCard), 0xbc3).ToArray();
        }
        else
        {
            payload = new byte[0xbc3];
            Convert.FromHexString("817983478366834283628367817a0000").CopyTo(payload, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0x10), 103);
            // AA2Edit 0x529080: defaults for fields not yet exposed.
            payload.AsSpan(0x42f, 9).Fill(50);
            payload[0x431] = 1;
            payload[0x432] = 0;
            payload[0x437] = 1;
            payload[0x446] = 10; // tan opacity
            payload.AsSpan(0x456, 260 * 2).Fill(255); // empty encoded external eye paths
            payload.AsSpan(0x74b, 260 * 3).Fill(255);
        }
        payload[0x14] = (byte)Gender;
        foreach (var field in Fields)
        {
            uint value = Get(field.Key);
            if (field.Width == 4)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(field.Offset), value);
            }
            else if (value <= 255)
            {
                payload[field.Offset] = (byte)value;
            }
            else
            {
                throw new InvalidDataException($"Invalid {field.Label}.");
            }
        }
        WriteText(payload.AsSpan(0x15, 260), Family);
        WriteText(payload.AsSpan(0x119, 260), Given);
        WriteText(payload.AsSpan(0x21d, 512), Description);
        foreach (var item in CreatorPersonality.Items)
        {
            if (EditedItem(item.Value) is null)
            {
                continue;
            }

            int offset = CreatorPersonality.ItemOffset(item.Value);
            var target = payload.AsSpan(offset, CreatorPersonality.ItemBufferLength);
            string value = GetItem(item.Value);
            WriteText(target, value);
        }

        Wardrobe.CopyTo(payload, WardrobeFile.Offset);
        byte[] cover = Cover.Length > 0 ? Cover : BlankPreview();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(cover);
        writer.Write(payload);
        writer.Write((uint)Portrait.Length);
        writer.Write(Portrait);
        writer.Write((uint)(0xbc7 + Portrait.Length + 4));

        return new(
            Family,
            Given,
            Gender,
            payload[0x428],
            Convert.ToBase64String(Portrait),
            filename)
        {
            NativeCard = stream.ToArray(),
            Wardrobe = Wardrobe.ToArray(),
            Personality = (int)Get("personality"),
            ImportedCardData = ImportedCard.Length > 0 &&
                ImportedCard[RosterCard.PreviewLength(ImportedCard) + 0x14] == Gender ? ImportedCard : []
        };
    }

    private static byte[] BlankPreview()
    {
        using var image = Image.CreateEmpty(
            1,
            1,
            false,
            Image.Format.Rgba8);
        image.Fill(new Color(0.2f, 0.23f, 0.28f));

        return image.SavePngToBuffer();
    }

    private static void WriteText(Span<byte> target, string value)
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
        target.Fill(255);
        // Unicode lives losslessly in the editor document; this is only the legacy runtime adapter.
        int count = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            byte[] bytes = encoding.GetBytes(rune.ToString());
            if (count + bytes.Length >= target.Length)
            {
                break;
            }

            foreach (byte b in bytes)
            {
                target[count++] = (byte)(b ^ 255);
            }
        }
    }

    private static string ReadText(ReadOnlySpan<byte> bytes)
    {
        var decoded = bytes.ToArray()
            .Select(
                b => (byte)(b ^ 255))
            .TakeWhile(
                b => b != 0)
            .ToArray();

        return CodePagesEncodingProvider.Instance.GetEncoding(932)!.GetString(decoded);
    }
}
