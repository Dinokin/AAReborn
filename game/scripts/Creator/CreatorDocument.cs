using System.Buffers.Binary;
using System.Text;
using Godot;

// Named editor values are authoritative. The imported card retains fields and
// AAU metadata that the editor does not yet expose.
internal sealed partial class CreatorDocument
{
    private const int MaximumStatisticTier = 4;
    private const uint StatisticRankBandSize = 100;
    private const uint MaximumMaleBodyType = 3;
    private const uint DefaultMaleBodyType = 1;
    private const int NativeIndoorShoesOffset = 6;
    private const byte MaleSwimsuitIndoorShoes = 3;
    private const int BlankPreviewDimension = 1;
    private const int NativeVersionOffset = 0x10;
    private const uint NativeVersion = 103;
    private const int NativeGenderOffset = 0x14;
    private const int NativeFamilyOffset = 0x15;
    private const int NativeGivenOffset = 0x119;
    private const int NativeDescriptionOffset = 0x21d;
    private const int NativeClubOffset = 0x428;
    private const int NativeTraitsOffset = 0x6a2;
    private const int NativeFieldBytes = 0xbc3;
    private const int NativeHeaderBytes = NativeFieldBytes + sizeof(uint);
    private const int NameBufferBytes = 260;
    private const int DescriptionBufferBytes = 512;
    private const int TraitSlots = 38;
    private const int WardrobeSlots = 4;
    private const int WardrobeFlagsPerSlot = 3;
    private const int WardrobePatternOffset = 0x30;
    private const int WardrobeFlagsOffset = 0x48;
    private const int WardrobeOptionsOffset = 0x4b;
    private const int DefaultChestStart = 0x42f;
    private const int DefaultChestFields = 9;
    private const int ChestShapeOffset = 0x431;
    private const int ChestRoundnessOffset = 0x432;
    private const int ChestSoftnessOffset = 0x437;
    private const int TanTypeOffset = 0x445;
    private const int TanOpacityOffset = 0x446;
    private const int ExternalEyePathsOffset = 0x456;
    private const int ExternalEyePathCount = 2;
    private const int ItemTextOffset = 0x74b;
    private const int ItemTextCount = 3;
    private const int DefaultTanOpacity = 10;
    private const int SliderMaximum = 100;
    private const uint SliderDefault = 50;
    private const int ShiftJisCodePage = 932;
    internal const int NativeTanChoiceCount = 6;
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
        int Maximum = SliderMaximum,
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
        new("nippleOpacity", "Nipple opacity", 0x444),
        new(
            "tanType",
            "Tan pattern",
            TanTypeOffset,
            byte.MaxValue),
        new("tanOpacity", "Tan strength", TanOpacityOffset),
        new(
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
        .. CreatorPersonality.Preferences.Select(
            CreatePreferenceField),
        .. Traits.Select(
            t =>
            {
                string computedKey10 = $"trait{t.Index}";
                string computedLabel13 = t.Label;
                int computedOffset18 = NativeTraitsOffset + t.Index;

                return new Field(
                    computedKey10,
                    computedLabel13,
                    computedOffset18,
                    1);
            })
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

            if (field.Width == sizeof(uint))
            {
                var bytes = ImportedCard.AsSpan(at);

                return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            }

            return ImportedCard[at];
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
            "tanOpacity" => DefaultTanOpacity,
            _ => field.Maximum == SliderMaximum ? SliderDefault : 0u
        };
    }

    internal int TraitCount()
    {
        int count = 0, start = ImportedCard.Length == 0 ? 0 : RosterCard.PreviewLength(ImportedCard);
        for (int i = 0; i < TraitSlots; i++)
        {
            var values = Values;
            string key = $"trait{i}";
            uint value = values.TryGetValue(key, out var edited) ? edited :
                ImportedCard.Length > 0 ? ImportedCard[start + NativeTraitsOffset + i] : 0u;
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
        if ((uint)index >= TraitSlots)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        string computedKey = key;
        uint computedValue = enabled ? 1u : 0u;
        Set(computedKey, computedValue);
    }

    internal void SetStatistic(string key, int tier)
    {
        if (key is not ("intelligence" or "strength") || tier is < 0 or > MaximumStatisticTier)
        {
            throw new ArgumentOutOfRangeException(nameof(tier));
        }
        // AA2Play 0x539F30 / 0x53A090. Choose once when edited, never during preview/render.
        int[] low = [100, 200, 400, 600, 800], high = [199, 399, 599, 799, 899];
        var random = Random.Shared;
        int minimum = low[tier];
        int maximumExclusive = high[tier] + 1;
        uint value = (uint)random.Next(minimum, maximumExclusive);
        string computedKey2 = key;
        uint computedValue2 = (uint)tier;
        Set(computedKey2, computedValue2);
        string computedKey3 = key + "Value";
        Set(computedKey3, value);
        string computedKey4 = key + "Rank";
        uint computedValue3 = value / StatisticRankBandSize - 1;
        Set(computedKey4, computedValue3);
    }

    internal void ChangeGender(int gender)
    {
        if (gender == Gender)
        {
            return;
        }

        var defaults = New(gender);
        Gender = gender;
        if (Appearance is { } appearance)
        {
            Appearance = appearance with
            {
                SkinTable = string.IsNullOrEmpty(appearance.SkinTable) ? appearance.SkinTable : ""
            };
        }
        Wardrobe = defaults.Wardrobe;
        if (gender == 0)
        {
            uint computedMaleHeight = Get("maleHeight") <= MaximumMaleBodyType ? Get("maleHeight") : DefaultMaleBodyType;
            Set("maleHeight", computedMaleHeight);
        }

        uint computedFace = defaults.Get("face");
        Set("face", computedFace);
        uint computedPersonality = defaults.Get("personality");
        Set("personality", computedPersonality);
    }

    internal void Set(string key, uint value)
    {
        var field = Fields.First(
            f => f.Key == key);
        if (field.Width == sizeof(byte) && value > field.Maximum)
        {
            string computedMessage4 = $"Invalid {field.Label} value.";
            throw new InvalidDataException(computedMessage4);
        }

        Values[key] = value;
        if (key == "maleHeight" && Gender == 0)
        {
            Values["height"] = ((value >> 1) & 1) + 1;
            Values["figure"] = value switch
            {
                MaximumMaleBodyType => 2u,
                0 => 0u,
                _ => 1u,
            };
        }
    }

    internal CreatorDocument Clone()
    {
        return new()
        {
            Id = Id,
            Family = Family,
            Given = Given,
            Description = Description,
            LoverItem = LoverItem,
            FriendItem = FriendItem,
            SexualItem = SexualItem,
            EyeTextureFile = EyeTextureFile,
            EyeHighlightFile = EyeHighlightFile,
            Appearance = Appearance,
            EmbedCharacterAssets = EmbedCharacterAssets,
            EmbeddedAssets = EmbeddedAssets,
            Gender = Gender,
            AauStyleIndex = AauStyleIndex,
            AauAssetReferencesEdited = AauAssetReferencesEdited,
            _aauStyles = _aauStyles,
            _aauStyleEdits = _aauStyleEdits,
            _defaultAauStyleData = _defaultAauStyleData,
            _aauEyeEdits = _aauEyeEdits,
            ImportedCard = ImportedCard,
            Cover = Cover,
            Portrait = Portrait,
            Wardrobe = Wardrobe.ToArray(),
            Values = new(Values, StringComparer.Ordinal)
        };
    }

    internal static CreatorDocument Import(byte[] bytes, string name)
    {
        var member = RosterCard.ReadNative(bytes, name).Member;
        int header = RosterCard.PreviewLength(bytes);
        var result = new CreatorDocument
        {
            Family = member.Family,
            Given = member.Given,
            Gender = member.Gender,
            Appearance = member.Appearance,
            ImportedCard = bytes.ToArray(),
            EmbedCharacterAssets = CharacterCardAssets.HasEmbeddedAssets(bytes),
            Cover = bytes[..header],
            Portrait = member.Portrait.Length == 0 ? [] : Convert.FromBase64String(member.Portrait),
            Wardrobe = WardrobeFile.Read(member).ToArray()
        };
        int descriptionOffset = header + NativeDescriptionOffset;
        var description = bytes.AsSpan(descriptionOffset, DescriptionBufferBytes);
        result.Description = ReadText(description);
        if (member.EyeTextureEdited)
        {
            result.EyeTextureFile = ReadNativeEyeTexture(bytes, header, false);
        }
        if (member.EyeHighlightEdited)
        {
            result.EyeHighlightFile = ReadNativeEyeTexture(bytes, header, true);
        }
        foreach (var f in Fields)
        {
            var values = result.Values;
            string key = f.Key;
            if (f.Width == sizeof(uint))
            {
                int offset = header + f.Offset;
                var fieldBytes = bytes.AsSpan(offset);
                values[key] = BinaryPrimitives.ReadUInt32LittleEndian(fieldBytes);
            }
            else
            {
                values[key] = bytes[header + f.Offset];
            }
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
        byte[] computedBytes = CreatorNativePreset.Upgrade(packed);
        var result = Import(computedBytes, "");
        if (result.Gender != gender)
        {
            string computedMessage5 = $"The original creator preset {name} has the wrong gender.";
            throw new InvalidDataException(computedMessage5);
        }

        result.Cover = [];
        result.Portrait = [];
        // 0x41caf0 clears garment patterns and installs the native garment flags.
        byte[] flags = gender == 0 ? new byte[WardrobeSlots * WardrobeFlagsPerSlot] : [0, 1, 1, 0, 1, 0, 1, 0, 0, 0, 1, 0];
        for (int i = 0; i < WardrobeSlots; i++)
        {
            byte[] wardrobe = result.Wardrobe;
            int recordOffset = i * WardrobeFile.RecordSize;
            var record = wardrobe.AsSpan(recordOffset, WardrobeFile.RecordSize);
            record[WardrobePatternOffset..WardrobeFlagsOffset].Clear();
            record[WardrobeOptionsOffset..].Clear();
            int flagsOffset = i * WardrobeFlagsPerSlot;
            var slotFlags = flags.AsSpan(flagsOffset, WardrobeFlagsPerSlot);
            var targetFlags = record[WardrobeFlagsOffset..];
            slotFlags.CopyTo(targetFlags);
            if (gender == 0 && i == (int)WardrobeSlot.Swimsuit)
            {
                record[NativeIndoorShoesOffset] = MaleSwimsuitIndoorShoes;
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
            RosterCard.ReadNative(ImportedCard, "");
            int previewLength = RosterCard.PreviewLength(ImportedCard);
            payload = ImportedCard.AsSpan(previewLength, NativeFieldBytes).ToArray();
            ApplySelectedAauStyle(payload);
        }
        else
        {
            payload = new byte[NativeFieldBytes];
            Convert.FromHexString("817983478366834283628367817a0000").CopyTo(payload, 0);
            var versionBytes = payload.AsSpan(NativeVersionOffset);
            BinaryPrimitives.WriteUInt32LittleEndian(versionBytes, NativeVersion);
            // AA2Edit 0x529080: defaults for fields not yet exposed.
            payload.AsSpan(DefaultChestStart, DefaultChestFields).Fill((byte)SliderDefault);
            payload[ChestShapeOffset] = 1;
            payload[ChestRoundnessOffset] = 0;
            payload[ChestSoftnessOffset] = 1;
            payload[TanOpacityOffset] = DefaultTanOpacity;
            int externalPathsBytes = NameBufferBytes * ExternalEyePathCount;
            payload.AsSpan(ExternalEyePathsOffset, externalPathsBytes).Fill(byte.MaxValue);
            int itemTextBytes = NameBufferBytes * ItemTextCount;
            payload.AsSpan(ItemTextOffset, itemTextBytes).Fill(byte.MaxValue);
        }
        payload[NativeGenderOffset] = (byte)Gender;
        foreach (var field in Fields)
        {
            uint value = Get(field.Key);
            if (field.Width == sizeof(uint))
            {
                var fieldBytes = payload.AsSpan(field.Offset);
                BinaryPrimitives.WriteUInt32LittleEndian(fieldBytes, value);
            }
            else if (value <= byte.MaxValue)
            {
                payload[field.Offset] = (byte)value;
            }
            else
            {
                string computedMessage6 = $"Invalid {field.Label}.";
                throw new InvalidDataException(computedMessage6);
            }
        }
        var familyBytes = payload.AsSpan(NativeFamilyOffset, NameBufferBytes);
        WriteText(familyBytes, Family);
        var givenBytes = payload.AsSpan(NativeGivenOffset, NameBufferBytes);
        WriteText(givenBytes, Given);
        var descriptionBytes = payload.AsSpan(NativeDescriptionOffset, DescriptionBufferBytes);
        WriteText(descriptionBytes, Description);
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

        WriteEyeTextureFiles(payload);
        Wardrobe.CopyTo(payload, WardrobeFile.Offset);
        byte[] cover = Cover.Length > 0 ? Cover : BlankPreview();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(cover);
        writer.Write(payload);
        uint portraitLength = (uint)Portrait.Length;
        writer.Write(portraitLength);
        writer.Write(Portrait);
        uint nativeSize = (uint)(NativeHeaderBytes + Portrait.Length + sizeof(uint));
        writer.Write(nativeSize);

        string computedFamily = Family;
        string computedGiven = Given;
        int computedGender = Gender;
        int computedClub = payload[NativeClubOffset];
        string computedPortrait = Convert.ToBase64String(Portrait);

        return new(
            computedFamily,
            computedGiven,
            computedGender,
            computedClub,
            computedPortrait,
            filename)
        {
            NativeCard = stream.ToArray(),
            Wardrobe = Wardrobe.ToArray(),
            AauStyleIndex = AauStyleIndex,
            Personality = (int)Get("personality"),
            EyeTextureEdited = EyeTextureFile is not null,
            EyeHighlightEdited = EyeHighlightFile is not null,
            Appearance = Appearance,
            EmbeddedAssets = EmbeddedAssets,
            ImportedCardData = ImportedCard.Length > 0 &&
                ImportedCard[RosterCard.PreviewLength(ImportedCard) + NativeGenderOffset] == Gender ? ImportedCard : null
        };
    }

    private static byte[] BlankPreview()
    {
        using var image = Image.CreateEmpty(
            BlankPreviewDimension,
            BlankPreviewDimension,
            false,
            Image.Format.Rgba8);
        var background = new Color(0.2f, 0.23f, 0.28f);
        image.Fill(background);

        return image.SavePngToBuffer();
    }

    private static void WriteText(Span<byte> target, string value)
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
        target.Fill(byte.MaxValue);
        // Unicode lives losslessly in the editor document; this is only the legacy runtime adapter.
        int count = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            global::System.Text.Encoding receiverEncoding = encoding;
            string computedS = rune.ToString();
            byte[] bytes = receiverEncoding.GetBytes(computedS);
            if (count + bytes.Length >= target.Length)
            {
                break;
            }

            foreach (byte b in bytes)
            {
                target[count++] = (byte)(b ^ byte.MaxValue);
            }
        }
    }

    private static string ReadText(ReadOnlySpan<byte> bytes)
    {
        var decoded = bytes.ToArray()
            .Select(
                b => (byte)(b ^ byte.MaxValue))
            .TakeWhile(
                b => b != 0)
            .ToArray();

        return CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!.GetString(decoded);
    }
}
