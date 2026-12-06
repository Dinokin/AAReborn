using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;
using Vector3 = Godot.Vector3;

namespace AAReborn.Formats.Original.Cards;

public static partial class RosterCard
{
    private const int MaximumAppearanceBytes = 64 * 1024 * 1024;
    private const int MaximumAppearanceRows = 65_536;
    private const int AppearanceVersion = 8;
    private const int ChecksumTableEntries = 256;
    private const int ChecksumByteMask = ChecksumTableEntries - 1;
    private static readonly uint[] AppearanceChecksumTable = BuildAppearanceChecksumTable();
    private static readonly Encoding AppearanceEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    internal sealed record SavedAppearance(CharacterAppearanceSettings? Settings, int? ExtendedPersonalityId, ImmutableDictionary<int, ExtendedHairSlots>? ExtendedHair)
    {
        internal ImmutableDictionary<int, ImmutableDictionary<HairPieceIndex, int>>? ExtendedHairPieces { get; init; }
        internal ImmutableDictionary<int, ImmutableArray<CharacterAccessory>>? AccessoriesByLook { get; init; }
        internal string AuthorName { get; init; } = "";
    }

    private enum AppearanceRecord : uint
    {
        Version = 0x73726556,
        MeshVisibility = 0x7369564D,
        AdditionalOutfits = 0x7374664F,
        ExtendedPersonality = 0x73726550,
        ExtendedHair = 0x72696148,
        ExtendedHairPieces = 0x73635048,
        HairDyes = 0x73657944,
        SkinDecals = 0x6C636544,
        FaceThroughHair = 0x6B734D46,
        Accessories = 0x73636341,
        AuthorName = 0x68747541
    }

    private enum HairPart : byte
    {
        Front = 1,
        Sides = 2,
        Back = 3,
        Extra = 4
    }

    private static SavedAppearance? ReadAppearance(ReadOnlyMemory<byte> source)
    {
        var preview = source.Span;
        for (int chunkOffset = PngSignatureBytes; chunkOffset <= preview.Length - PngChunkOverheadBytes;)
        {
            int chunkPayloadBytes = BinaryPrimitives.ReadInt32BigEndian(preview[chunkOffset..]);
            int typeOffset = chunkOffset + sizeof(int);
            int payloadOffset = typeOffset + PngChunkTypeBytes;
            if (preview.Slice(typeOffset, PngChunkTypeBytes).SequenceEqual("arAp"u8))
            {
                if (chunkPayloadBytes > MaximumAppearanceBytes)
                    throw new InvalidDataException("Character appearance data is too large.");

                var chunk = preview.Slice(typeOffset, PngChunkTypeBytes + chunkPayloadBytes);
                uint checksum = BinaryPrimitives.ReadUInt32BigEndian(preview[(payloadOffset + chunkPayloadBytes)..]);
                if (AppearanceChecksum(chunk) != checksum)
                    throw new InvalidDataException("Character appearance checksum failed.");

                try
                {
                    return ReadAppearancePayload(source.Slice(payloadOffset, chunkPayloadBytes));
                }
                catch (Exception error) when (error is EndOfStreamException or FormatException or DecoderFallbackException)
                {
                    throw new InvalidDataException("Invalid character appearance data.", error);
                }
            }
            chunkOffset += chunkPayloadBytes + PngChunkOverheadBytes;
        }

        return null;
    }

    private static SavedAppearance ReadAppearancePayload(ReadOnlyMemory<byte> payload)
    {
        using var stream = BinaryFormat.Open(payload);
        using var reader = new BinaryReader(stream, AppearanceEncoding);
        if ((AppearanceRecord)reader.ReadUInt32() != AppearanceRecord.Version)
            throw new InvalidDataException("Unsupported character appearance version.");

        if (reader.ReadInt32() != AppearanceVersion)
            throw new InvalidDataException("Unsupported character appearance version.");

        CharacterMeshVisibilityOverride[]? meshVisibility = null;
        var outfits = ImmutableDictionary<WardrobeSlot, ImmutableArray<AdditionalOutfit>>.Empty;
        var dyes = ImmutableDictionary<int, HairDye>.Empty;
        ImmutableArray<SkinDecal> decals = [];
        var visibleThroughHair = FaceThroughHair.None;
        int? extendedPersonality = null;
        string? authorName = null;
        ImmutableDictionary<int, ExtendedHairSlots>? extendedHair = null;
        ImmutableDictionary<int, ImmutableDictionary<HairPieceIndex, int>>? extendedHairPieces = null;
        ImmutableDictionary<int, ImmutableArray<CharacterAccessory>>? accessories = null;
        while (stream.Position < stream.Length)
        {
            switch ((AppearanceRecord)reader.ReadUInt32())
            {
                case AppearanceRecord.AuthorName when authorName is null:
                    authorName = reader.ReadString();
                    break;
                case AppearanceRecord.MeshVisibility:
                    meshVisibility = ReadMeshVisibility(reader);
                    break;
                case AppearanceRecord.AdditionalOutfits when outfits.IsEmpty:
                    outfits = ReadAdditionalOutfits(reader);
                    break;
                case AppearanceRecord.ExtendedPersonality:
                    int personality = reader.ReadInt32();
                    if (personality <= byte.MaxValue)
                        throw new InvalidDataException("Invalid extended personality.");
                    extendedPersonality = personality;
                    break;
                case AppearanceRecord.ExtendedHair when extendedHair is null:
                    extendedHair = ReadExtendedHair(reader);
                    break;
                case AppearanceRecord.ExtendedHairPieces when extendedHairPieces is null:
                    extendedHairPieces = ReadExtendedHairPieces(reader);
                    break;
                case AppearanceRecord.Accessories when accessories is null:
                    accessories = ReadAccessories(reader);
                    break;
                case AppearanceRecord.HairDyes when dyes.IsEmpty:
                    dyes = ReadHairDyes(reader);
                    break;
                case AppearanceRecord.SkinDecals when decals.IsEmpty:
                    decals = ReadSkinDecals(reader);
                    break;
                case AppearanceRecord.FaceThroughHair when visibleThroughHair == FaceThroughHair.None:
                    visibleThroughHair = (FaceThroughHair)reader.ReadByte();
                    if (visibleThroughHair == FaceThroughHair.None || (visibleThroughHair & ~(FaceThroughHair.Eyes | FaceThroughHair.Eyebrows)) != 0)
                        throw new InvalidDataException("Invalid face visibility through hair.");
                    break;
                case AppearanceRecord.Version:
                default:
                    throw new InvalidDataException("Invalid character appearance record.");
            }
        }

        CharacterAppearanceSettings? settings = meshVisibility is null && outfits.IsEmpty && dyes.IsEmpty && decals.IsEmpty && visibleThroughHair == FaceThroughHair.None
            ? null
            : new()
            {
                MeshVisibility = meshVisibility,
                HairDyes = dyes,
                Decals = decals,
                VisibleThroughHair = visibleThroughHair,
                AdditionalOutfits = outfits
            };
        CharacterMeshVisibility.Validate(settings);

        return new(settings, extendedPersonality, extendedHair) { ExtendedHairPieces = extendedHairPieces, AccessoriesByLook = accessories, AuthorName = authorName ?? "" };
    }

    private static ImmutableArray<SkinDecal> ReadSkinDecals(BinaryReader reader)
    {
        int count = ReadAppearanceCount(reader);
        const int minimumDecalBytes = sizeof(byte) * 3 + 8 * sizeof(float);
        if (count == 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / minimumDecalBytes)
            throw new InvalidDataException("Invalid skin decal count.");

        var decals = ImmutableArray.CreateBuilder<SkinDecal>(count);
        for (int index = 0; index < count; index++)
        {
            string source = reader.ReadString();
            var region = (SkinDecalRegion)reader.ReadByte();
            var center = new Godot.Vector2(reader.ReadSingle(), reader.ReadSingle());
            float size = reader.ReadSingle();
            float rotation = reader.ReadSingle();
            var tint = new Godot.Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            bool useTint = reader.ReadByte() switch
            {
                0 => false,
                1 => true,
                _ => throw new InvalidDataException("Invalid skin decal tint flag.")
            };
            var decal = new SkinDecal(source, region, center, size, rotation, tint) { UseTint = useTint };
            ValidateSkinDecal(decal);
            decals.Add(decal);
        }

        return decals.MoveToImmutable();
    }

    private static void ValidateSkinDecal(SkinDecal decal)
    {
        if (!SkinDecal.IsSource(decal.Source) || !Enum.IsDefined(decal.Region) ||
            !IsNormalized(decal.Center.X) || !IsNormalized(decal.Center.Y) || !float.IsFinite(decal.Size) || decal.Size <= 0 || !float.IsFinite(decal.Rotation) ||
            !IsNormalized(decal.Tint.R) || !IsNormalized(decal.Tint.G) || !IsNormalized(decal.Tint.B) || !IsNormalized(decal.Tint.A))
            throw new InvalidDataException("Invalid skin decal.");

        static bool IsNormalized(float channel)
        {
            return channel is >= 0 and <= 1;
        }
    }

    private static ImmutableDictionary<int, HairDye> ReadHairDyes(BinaryReader reader)
    {
        int count = ReadAppearanceCount(reader);
        if (count is < 1 or > ExtendedHairSlots.Count)
            throw new InvalidDataException("Invalid number of dyed hair parts.");

        var dyes = ImmutableDictionary.CreateBuilder<int, HairDye>();
        for (int index = 0; index < count; index++)
        {
            int part = reader.ReadByte();
            byte direction = reader.ReadByte();
            int length = reader.ReadByte();
            if (part >= ExtendedHairSlots.Count || dyes.ContainsKey(part) || direction > 1 || length is 0 or > HairDye.End + 1)
                throw new InvalidDataException("Invalid hair dye.");

            var stops = ImmutableArray.CreateBuilder<HairColorStop>(length);
            for (int stop = 0; stop < length; stop++)
            {
                byte position = reader.ReadByte();
                if (position > HairDye.End || (length == 1 && position != 0) || (stop > 0 && position <= stops[stop - 1].Position))
                    throw new InvalidDataException("Invalid hair dye stop.");
                stops.Add(new(position, reader.ReadUInt32()));
            }
            dyes.Add(part, new(direction != 0, stops.MoveToImmutable()));
        }

        return dyes.ToImmutable();
    }

    private static ImmutableDictionary<int, ImmutableArray<CharacterAccessory>> ReadAccessories(BinaryReader reader)
    {
        int lookCount = ReadAppearanceCount(reader);
        if (lookCount == 0)
            throw new InvalidDataException("Empty accessory record.");

        var looks = ImmutableDictionary.CreateBuilder<int, ImmutableArray<CharacterAccessory>>();
        const int minimumAccessoryBytes = 2 + 9 * sizeof(float) + sizeof(bool);
        for (int index = 0; index < lookCount; index++)
        {
            int look = ReadAppearanceCount(reader);
            int count = ReadAppearanceCount(reader);
            if (looks.ContainsKey(look) || count == 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / minimumAccessoryBytes)
                throw new InvalidDataException("Invalid accessory list.");

            var accessories = ImmutableArray.CreateBuilder<CharacterAccessory>(count);
            for (int entry = 0; entry < count; entry++)
            {
                string source = reader.ReadString();
                string bone = reader.ReadString();
                var position = ReadAccessoryVector(reader);
                var rotation = ReadAccessoryVector(reader);
                var scale = ReadAccessoryVector(reader);
                byte physics = reader.ReadByte();
                if (physics > 1)
                    throw new InvalidDataException("Invalid accessory physics flag.");

                var accessory = new CharacterAccessory(source, bone, position, rotation, scale, physics != 0);
                int colorCount = reader.ReadByte();
                var colors = accessory.Colors;
                for (int color = 0; color < colorCount; color++)
                {
                    var slot = (AccessoryDyeSlot)reader.ReadByte();
                    if (!Enum.IsDefined(slot) || colors.ContainsKey(slot))
                        throw new InvalidDataException("Invalid accessory dye slot.");
                    colors = colors.Add(slot, reader.ReadUInt32());
                }
                accessory = accessory with { Colors = colors };
                ValidateAccessory(accessory);
                accessories.Add(accessory);
            }
            looks.Add(look, accessories.MoveToImmutable());
        }

        return looks.ToImmutable();
    }

    private static void ValidateAccessory(CharacterAccessory accessory)
    {
        if (accessory.Source.Length > AauCardMetadata.MaximumTextCharacters || string.IsNullOrWhiteSpace(accessory.Bone) ||
            accessory.Bone.Length > AauCardMetadata.MaximumTextCharacters || accessory.Bone.Any(char.IsControl) ||
            !accessory.Position.IsFinite() || !accessory.Rotation.IsFinite() || !accessory.Scale.IsFinite())
            throw new InvalidDataException("Invalid accessory attachment.");

        AauCardMetadata.NormalizeAssetPath(accessory.Source);
    }

    private static Vector3 ReadAccessoryVector(BinaryReader reader)
    {
        return new(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }

    private static ImmutableDictionary<int, ExtendedHairSlots> ReadExtendedHair(BinaryReader reader)
    {
        int count = ReadAppearanceCount(reader);
        if (count == 0)
            throw new InvalidDataException("Empty extended hair record.");

        var hair = ImmutableDictionary.CreateBuilder<int, ExtendedHairSlots>();
        for (int index = 0; index < count; index++)
        {
            int look = reader.ReadInt32();
            int part = reader.ReadByte() - (int)HairPart.Front;
            int slot = reader.ReadInt32();
            if ((uint)look > MaximumAppearanceRows || (uint)part >= ExtendedHairSlots.Count || slot <= byte.MaxValue)
                throw new InvalidDataException("Invalid extended hair selection.");

            hair.TryGetValue(look, out var slots);
            if (slots.At(part) != 0)
                throw new InvalidDataException("Duplicate extended hair selection.");

            hair[look] = slots.With(part, slot);
        }

        return hair.ToImmutable();
    }

    private static ImmutableDictionary<int, ImmutableDictionary<HairPieceIndex, int>> ReadExtendedHairPieces(BinaryReader reader)
    {
        int count = ReadAppearanceCount(reader);
        const int rowBytes = 3 * sizeof(int) + sizeof(byte);
        if (count == 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / rowBytes)
            throw new InvalidDataException("Invalid extended hair piece count.");

        var looks = new Dictionary<int, ImmutableDictionary<HairPieceIndex, int>.Builder>();
        for (int row = 0; row < count; row++)
        {
            int look = reader.ReadInt32();
            var piece = new HairPieceIndex(reader.ReadByte(), reader.ReadInt32());
            int slot = reader.ReadInt32();
            ValidateExtendedHairPiece(look, piece, slot);
            if (!looks.TryGetValue(look, out var pieces))
            {
                pieces = ImmutableDictionary.CreateBuilder<HairPieceIndex, int>();
                looks.Add(look, pieces);
            }
            if (!pieces.TryAdd(piece, slot))
                throw new InvalidDataException("Duplicate extended hair piece.");
        }

        return looks.ToImmutableDictionary(
            static look => look.Key,
            static look => look.Value.ToImmutable());
    }

    private static void ValidateExtendedHairPiece(int look, HairPieceIndex piece, int slot)
    {
        if ((uint)look > MaximumAppearanceRows || (uint)piece.Part >= ExtendedHairSlots.Count || (uint)piece.Index >= MaximumAppearanceRows || slot <= byte.MaxValue)
            throw new InvalidDataException("Invalid extended hair piece.");
    }

    private static int ReadAppearanceCount(BinaryReader reader)
    {
        int count = reader.ReadInt32();
        if (count is < 0 or > MaximumAppearanceRows)
            throw new InvalidDataException("Invalid character appearance record count.");

        return count;
    }

    private static ImmutableDictionary<WardrobeSlot, ImmutableArray<AdditionalOutfit>> ReadAdditionalOutfits(BinaryReader reader)
    {
        int slotCount = ReadAppearanceCount(reader);
        if (slotCount is 0 or > CharacterAppearanceState.OutfitSlotCount)
            throw new InvalidDataException("Invalid number of layered wardrobe slots.");

        var slots = ImmutableDictionary.CreateBuilder<WardrobeSlot, ImmutableArray<AdditionalOutfit>>();
        Span<byte> palette = stackalloc byte[WardrobeFile.PaletteSize];
        int minimumEntryBytes = WardrobeFile.PaletteSize + 2 * sizeof(int) + sizeof(byte);
        for (int slotIndex = 0; slotIndex < slotCount; slotIndex++)
        {
            var slot = (WardrobeSlot)reader.ReadByte();
            if (!Enum.IsDefined(slot) || slots.ContainsKey(slot))
                throw new InvalidDataException("Invalid layered wardrobe slot.");

            int count = ReadAppearanceCount(reader);
            if (count == 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / minimumEntryBytes)
                throw new InvalidDataException("Invalid number of outfits in wardrobe slot.");

            var entries = ImmutableArray.CreateBuilder<AdditionalOutfit>(count);
            for (int entry = 0; entry < count; entry++)
            {
                int style = reader.ReadInt32();
                if (style < 0)
                    throw new InvalidDataException("Invalid added clothing style.");
                OutfitGarments? garments = reader.ReadByte() switch
                {
                    0 => null,
                    1 => new(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte()),
                    _ => throw new InvalidDataException("Invalid outfit garment selection.")
                };
                reader.BaseStream.ReadExactly(palette);
                entries.Add(new(style, WardrobeFile.ReadPalette(palette), ReadOutfitMeshes(reader)) { Garments = garments });
            }
            slots.Add(slot, entries.MoveToImmutable());
        }

        return slots.ToImmutable();
    }

    private static ImmutableArray<CharacterMeshVisibilityOverride> ReadOutfitMeshes(BinaryReader reader)
    {
        int models = ReadAppearanceCount(reader);
        if (models == 0)
            return [];

        var overrides = ImmutableArray.CreateBuilder<CharacterMeshVisibilityOverride>();
        for (int modelIndex = 0; modelIndex < models; modelIndex++)
        {
            string model = reader.ReadString();
            int frames = ReadAppearanceCount(reader);
            if (string.IsNullOrWhiteSpace(model) || frames == 0 || frames > MaximumAppearanceRows - overrides.Count)
                throw new InvalidDataException("Invalid outfit mesh group.");

            for (int frameIndex = 0; frameIndex < frames; frameIndex++)
            {
                string path = reader.ReadString();
                if (string.IsNullOrWhiteSpace(path))
                    throw new InvalidDataException("Invalid outfit mesh path.");
                overrides.Add(new(model, path, reader.ReadBoolean()));
            }
        }

        return overrides.DrainToImmutable();
    }

    private static CharacterMeshVisibilityOverride[] ReadMeshVisibility(BinaryReader reader)
    {
        var rules = new CharacterMeshVisibilityOverride[ReadAppearanceCount(reader)];
        for (int index = 0; index < rules.Length; index++)
        {
            rules[index] = new(reader.ReadString(), reader.ReadString(), reader.ReadBoolean())
            {
                UseCase = (WardrobeSlot)reader.ReadByte()
            };
        }

        return rules;
    }

    internal static ReadOnlySpan<byte> AauChunkFromCard(ReadOnlySpan<byte> card)
    {
        return AauChunk(card[..PreviewLength(card)]);
    }

    internal static ReadOnlyMemory<byte> AauChunkMemory(byte[] card, int previewLength)
    {
        return card.AsMemory(FindChunk(card.AsSpan(0, previewLength)));
    }

    internal static ReadOnlySpan<byte> AauChunk(ReadOnlySpan<byte> preview)
    {
        return preview[FindChunk(preview)];
    }

    private static Range FindChunk(ReadOnlySpan<byte> preview)
    {
        int end = preview.Length - PngChunkOverheadBytes;
        for (int offset = PngSignatureBytes; offset < end;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(preview[offset..]);
            int typeOffset = offset + sizeof(int);
            int chunkBytes = length + PngChunkOverheadBytes;
            if (preview.Slice(typeOffset, PngChunkTypeBytes).SequenceEqual("aaUd"u8))
            {
                return offset..(offset + chunkBytes);
            }
            offset += chunkBytes;
        }

        return 0..0;
    }

    internal static void WriteAppearancePreview(
        BinaryWriter writer,
        RosterMember member,
        ReadOnlySpan<byte> preview,
        ReadOnlySpan<byte> aauChunk)
    {
        WritePreviewArtwork(writer, preview);

        if (member.Appearance is { MeshVisibility: not null } or { AdditionalOutfits.IsEmpty: false } or { HairDyes.IsEmpty: false } or { Decals.IsEmpty: false } or { VisibleThroughHair: not FaceThroughHair.None } || member.Personality > byte.MaxValue || member.ExtendedHair is not null || member.ExtendedHairPieces is { IsEmpty: false } || member.AccessoriesByLook is not null || member.AuthorName.Length > 0)
            WriteAppearance(writer, member);

        writer.Write(aauChunk);
        writer.Write(preview[^PngChunkOverheadBytes..]);
    }

    private static void WritePreviewArtwork(BinaryWriter writer, ReadOnlySpan<byte> preview)
    {
        writer.Write(preview[..PngSignatureBytes]);
        int endChunkOffset = preview.Length - PngChunkOverheadBytes;
        for (int chunkOffset = PngSignatureBytes; chunkOffset < endChunkOffset;)
        {
            int chunkPayloadBytes = BinaryPrimitives.ReadInt32BigEndian(preview[chunkOffset..]);
            int typeOffset = chunkOffset + sizeof(int);
            var chunkType = preview.Slice(typeOffset, PngChunkTypeBytes);
            int chunkBytes = chunkPayloadBytes + PngChunkOverheadBytes;
            bool replacedChunk = chunkType.SequenceEqual("arAp"u8) || chunkType.SequenceEqual("aaUd"u8);
            if (!replacedChunk)
                writer.Write(preview.Slice(chunkOffset, chunkBytes));

            chunkOffset += chunkBytes;
        }
    }

    private static void WriteAppearance(BinaryWriter writer, RosterMember member)
    {
        using var stream = new MemoryStream();
        using var payload = new BinaryWriter(stream, AppearanceEncoding);
        payload.Write((uint)AppearanceRecord.Version);
        bool hasOutfits = member.Appearance is { AdditionalOutfits.IsEmpty: false };
        bool hasDyes = member.Appearance is { HairDyes.IsEmpty: false };
        var visibleThroughHair = member.Appearance?.VisibleThroughHair ?? FaceThroughHair.None;
        payload.Write(AppearanceVersion);
        if (member.AuthorName.Length > 0)
        {
            payload.Write((uint)AppearanceRecord.AuthorName);
            payload.Write(member.AuthorName);
        }
        if (member.AccessoriesByLook is { } accessories)
            WriteAccessories(payload, accessories);
        if (visibleThroughHair != FaceThroughHair.None)
        {
            payload.Write((uint)AppearanceRecord.FaceThroughHair);
            payload.Write((byte)visibleThroughHair);
        }
        if (member.Appearance?.MeshVisibility is { } meshVisibility)
        {
            WriteAppearanceHeader(payload, AppearanceRecord.MeshVisibility, meshVisibility.Length);
            foreach (var rule in meshVisibility)
            {
                payload.Write(rule.Model);
                payload.Write(rule.Frame);
                payload.Write(rule.Visible);
                payload.Write((byte)rule.UseCase);
            }
        }
        if (member.Personality > byte.MaxValue)
        {
            payload.Write((uint)AppearanceRecord.ExtendedPersonality);
            payload.Write(member.Personality);
        }
        if (member.ExtendedHair is { } hair)
            WriteExtendedHair(payload, hair);
        if (member.ExtendedHairPieces is { IsEmpty: false } hairPieces)
            WriteExtendedHairPieces(payload, hairPieces);
        if (hasOutfits)
            WriteAdditionalOutfits(payload, member.Appearance!);
        if (member.Appearance?.Decals is { IsEmpty: false } decals)
        {
            WriteAppearanceHeader(payload, AppearanceRecord.SkinDecals, decals.Length);
            foreach (var decal in decals)
            {
                ValidateSkinDecal(decal);
                payload.Write(decal.Source);
                payload.Write((byte)decal.Region);
                payload.Write(decal.Center.X);
                payload.Write(decal.Center.Y);
                payload.Write(decal.Size);
                payload.Write(decal.Rotation);
                payload.Write(decal.Tint.R);
                payload.Write(decal.Tint.G);
                payload.Write(decal.Tint.B);
                payload.Write(decal.Tint.A);
                payload.Write(decal.UseTint);
            }
        }
        if (hasDyes)
        {
            var dyes = member.Appearance!.HairDyes;
            WriteAppearanceHeader(payload, AppearanceRecord.HairDyes, dyes.Count);
            foreach (var (part, dye) in dyes)
            {
                payload.Write((byte)part);
                payload.Write(dye.Horizontal);
                payload.Write((byte)dye.Stops.Length);
                foreach (var stop in dye.Stops)
                {
                    payload.Write(stop.Position);
                    payload.Write(stop.Color);
                }
            }
        }

        if (stream.Length > MaximumAppearanceBytes)
            throw new InvalidDataException("Character appearance data is too large.");

        WriteAppearanceChunk(writer, stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }

    private static void WriteExtendedHair(BinaryWriter writer, ImmutableDictionary<int, ExtendedHairSlots> hair)
    {
        int count = 0;
        foreach (var slots in hair.Values)
            for (int part = 0; part < ExtendedHairSlots.Count; part++)
                if (slots.At(part) != 0)
                    count++;

        WriteAppearanceHeader(writer, AppearanceRecord.ExtendedHair, count);
        foreach (var (look, slots) in hair)
        {
            for (int part = 0; part < ExtendedHairSlots.Count; part++)
            {
                int slot = slots.At(part);
                if (slot == 0)
                    continue;

                writer.Write(look);
                writer.Write((byte)((int)HairPart.Front + part));
                writer.Write(slot);
            }
        }
    }

    private static void WriteExtendedHairPieces(BinaryWriter writer, ImmutableDictionary<int, ImmutableDictionary<HairPieceIndex, int>> looks)
    {
        int count = 0;
        foreach (var pieces in looks.Values)
            count += pieces.Count;
        if (count == 0)
            return;

        WriteAppearanceHeader(writer, AppearanceRecord.ExtendedHairPieces, count);
        foreach (var (look, pieces) in looks)
        {
            foreach (var (piece, slot) in pieces)
            {
                ValidateExtendedHairPiece(look, piece, slot);
                writer.Write(look);
                writer.Write((byte)piece.Part);
                writer.Write(piece.Index);
                writer.Write(slot);
            }
        }
    }

    private static void WriteAccessories(BinaryWriter writer, ImmutableDictionary<int, ImmutableArray<CharacterAccessory>> looks)
    {
        WriteAppearanceHeader(writer, AppearanceRecord.Accessories, looks.Count);
        foreach (var (look, accessories) in looks)
        {
            WriteAppearanceCount(writer, look);
            WriteAppearanceCount(writer, accessories.Length);
            foreach (var accessory in accessories)
            {
                ValidateAccessory(accessory);
                writer.Write(accessory.Source);
                writer.Write(accessory.Bone);
                WriteAccessoryVector(writer, accessory.Position);
                WriteAccessoryVector(writer, accessory.Rotation);
                WriteAccessoryVector(writer, accessory.Scale);
                writer.Write(accessory.Physics);
                writer.Write(checked((byte)accessory.Colors.Count));
                foreach (var (slot, color) in accessory.Colors)
                {
                    writer.Write((byte)slot);
                    writer.Write(color);
                }
            }
        }
    }

    private static void WriteAccessoryVector(BinaryWriter writer, Vector3 vector)
    {
        writer.Write(vector.X);
        writer.Write(vector.Y);
        writer.Write(vector.Z);
    }

    private static void WriteAppearanceHeader(BinaryWriter writer, AppearanceRecord record, int count)
    {
        writer.Write((uint)record);
        WriteAppearanceCount(writer, count);
    }

    private static void WriteAppearanceCount(BinaryWriter writer, int count)
    {
        if (count > MaximumAppearanceRows)
            throw new InvalidDataException("Too many character appearance records.");
        writer.Write(count);
    }

    private static void WriteAdditionalOutfits(BinaryWriter writer, CharacterAppearanceSettings settings)
    {
        WriteAppearanceHeader(writer, AppearanceRecord.AdditionalOutfits, settings.AdditionalOutfits.Count);
        for (int index = 0; index < CharacterAppearanceState.OutfitSlotCount; index++)
        {
            var entries = settings.OutfitsFor((WardrobeSlot)index);
            if (entries.IsEmpty)
                continue;

            writer.Write((byte)index);
            WriteAppearanceCount(writer, entries.Length);
            foreach (var entry in entries)
            {
                writer.Write(entry.Style);
                writer.Write(entry.Garments.HasValue);
                if (entry.Garments is { } garments)
                {
                    writer.Write(garments.Socks);
                    writer.Write(garments.IndoorShoes);
                    writer.Write(garments.OutdoorShoes);
                    writer.Write(garments.SkirtLength);
                }
                foreach (uint color in entry.Palette)
                    writer.Write(color);
                if (entry.MeshVisibility.IsEmpty)
                {
                    writer.Write(0);
                    continue;
                }

                if (entry.MeshVisibility.Length > MaximumAppearanceRows)
                    throw new InvalidDataException("Too many outfit mesh overrides.");
                var models = entry.MeshVisibility.ToLookup(static rule => rule.Model, StringComparer.OrdinalIgnoreCase);
                writer.Write(models.Count);
                foreach (var group in models)
                {
                    writer.Write(group.Key);
                    writer.Write(group.Count());
                    foreach (var rule in group)
                    {
                        writer.Write(rule.Frame);
                        writer.Write(rule.Visible);
                    }
                }
            }
        }
    }

    private static void WriteAppearanceChunk(BinaryWriter writer, ReadOnlySpan<byte> payload)
    {
        Span<byte> word = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteInt32BigEndian(word, payload.Length);
        writer.Write(word);
        var chunk = new byte[PngChunkTypeBytes + payload.Length];
        "arAp"u8.CopyTo(chunk);
        payload.CopyTo(chunk.AsSpan(PngChunkTypeBytes));
        writer.Write(chunk);
        uint checksum = AppearanceChecksum(chunk);
        BinaryPrimitives.WriteUInt32BigEndian(word, checksum);
        writer.Write(word);
    }

    internal static uint AppearanceChecksum(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte chunkByte in bytes)
        {
            uint index = (crc ^ chunkByte) & ChecksumByteMask;
            crc = (crc >> BitsPerByte) ^ AppearanceChecksumTable[index];
        }

        return ~crc;
    }

    private static uint[] BuildAppearanceChecksumTable()
    {
        var table = new uint[ChecksumTableEntries];
        for (uint index = 0; index < table.Length; index++)
        {
            uint crc = index;
            for (int bit = 0; bit < BitsPerByte; bit++)
            {
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : CrcPolynomial);
            }
            table[index] = crc;
        }

        return table;
    }
}
