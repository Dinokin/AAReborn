using System.Buffers.Binary;

internal sealed partial class CreatorDocument
{
    private const byte MaleLegacyPersonality = 22;
    private const byte FemaleLegacyPersonality = 11;

    internal static CreatorDocument Import(byte[] cardBytes, string name)
    {
        var member = RosterCard.ReadNative(cardBytes, name).Member;
        int header = RosterCard.PreviewLength(cardBytes);
        var document = new CreatorDocument
        {
            Family = member.Family,
            Given = member.Given,
            Gender = member.Gender,
            Appearance = member.Appearance,
            ImportedCard = cardBytes.ToArray(),
            EmbedCharacterAssets = CharacterCardAssets.HasEmbeddedAssets(cardBytes),
            Cover = cardBytes[..header],
            Portrait = member.Portrait.Length == 0 ? [] : Convert.FromBase64String(member.Portrait),
            Wardrobe = WardrobeFile.Read(member).ToArray()
        };
        int descriptionOffset = header + NativeDescriptionOffset;
        var description = cardBytes.AsSpan(descriptionOffset, DescriptionBufferBytes);
        document.Description = ReadText(description);
        if (member.EyeTextureEdited)
        {
            document.EyeTextureFile = ReadNativeEyeTexture(cardBytes, header, false);
        }
        if (member.EyeHighlightEdited)
        {
            document.EyeHighlightFile = ReadNativeEyeTexture(cardBytes, header, true);
        }
        foreach (var field in Fields)
        {
            var editedValues = document.Values;
            string fieldKey = field.Key;
            if (fieldKey == PersonalityField)
            {
                editedValues[fieldKey] = (uint)member.Personality;
            }
            else if (field.Width == sizeof(uint))
            {
                int fieldOffset = header + field.Offset;
                var fieldBytes = cardBytes.AsSpan(fieldOffset);
                editedValues[fieldKey] = BinaryPrimitives.ReadUInt32LittleEndian(fieldBytes);
            }
            else
            {
                editedValues[fieldKey] = cardBytes[header + field.Offset];
            }
        }

        return document;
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
        int personality = Personality;
        // DEVIATION: original stores one byte; AAReborn also stores extended IDs in arAp. Reason: larger IDs round-trip while AA2 receives a valid fallback.
        payload[RosterCard.NativePersonalityOffset] = personality <= byte.MaxValue ? (byte)personality : Gender == 0 ? MaleLegacyPersonality : FemaleLegacyPersonality;
        foreach (var field in Fields)
        {
            if (field.Key == PersonalityField)
                continue;

            uint fieldValue = Get(field.Key);
            if (field.Width == sizeof(uint))
            {
                var fieldBytes = payload.AsSpan(field.Offset);
                BinaryPrimitives.WriteUInt32LittleEndian(fieldBytes, fieldValue);
            }
            else if (fieldValue <= byte.MaxValue)
            {
                payload[field.Offset] = (byte)fieldValue;
            }
            else
            {
                string invalidFieldMessage = $"Invalid {field.Label}.";
                throw new InvalidDataException(invalidFieldMessage);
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
            if (EditedItem(item.Item) is null)
            {
                continue;
            }

            int itemOffset = CreatorPersonality.ItemOffset(item.Item);
            var itemTextBytes = payload.AsSpan(itemOffset, CreatorPersonality.ItemBufferLength);
            string itemText = GetItem(item.Item);
            WriteText(itemTextBytes, itemText);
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

        string familyName = Family;
        string givenName = Given;
        int gender = Gender;
        int clubId = payload[NativeClubOffset];
        string portraitBase64 = Convert.ToBase64String(Portrait);

        return new(
            familyName,
            givenName,
            gender,
            clubId,
            portraitBase64,
            filename)
        {
            NativeCard = stream.ToArray(),
            Wardrobe = Wardrobe.ToArray(),
            AauStyleIndex = AauStyleIndex,
            EditedAauSliders = EditedAauSliders,
            Personality = personality,
            EyeTextureEdited = EyeTextureFile is not null,
            EyeHighlightEdited = EyeHighlightFile is not null,
            Appearance = Appearance,
            EmbeddedAssets = EmbeddedAssets,
            ImportedCardData = ImportedCard.Length > 0 &&
                ImportedCard[RosterCard.PreviewLength(ImportedCard) + NativeGenderOffset] == Gender ? ImportedCard : null
        };
    }
}
