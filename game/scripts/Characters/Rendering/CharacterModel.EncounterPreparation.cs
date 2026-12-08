using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.Original.Textures;
using Godot;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    internal sealed class PreparedEncounterModels(EncounterModelRequest request, XxModel skeleton, XxModel legs, XxModel face)
    {
        internal XxModel Skeleton { get; } = skeleton;
        internal XxModel Legs { get; } = legs;
        internal XxModel Face { get; } = face;
        internal PreparedBody? Body { get; private set; }
        internal XxModel? Skirt { get; private set; }
        internal Dictionary<BodyModelKey, OutfitModels?>? AdditionalModels { get; private set; }
        internal XxModel? Glasses { get; private set; }
        internal XxModel? Blood { get; private set; }
        internal XxModel? Tongue { get; private set; }
        internal PreparedFace? MorphedFace { get; private set; }
        internal Dictionary<HairKey, HairPart?> Hair { get; } = [];
        private readonly Dictionary<XxModel, Dictionary<XxFrame, PreparedFrame>> _meshes = new(ReferenceEqualityComparer.Instance);
        private readonly List<Dictionary<string, byte[]>> _textureSources = [];
        internal PreparedTextures Textures { get; } = new();

        internal bool Matches(RosterMember currentMember, AauMemberAppearance? currentStyle)
        {
            return ReferenceEquals(request.Member, currentMember) && ReferenceEquals(request.Style, currentStyle);
        }

        private static PreparedEncounterModels Read(EncounterModelRequest request, CancellationToken cancellation)
        {
            var (member, style, wardrobe, bodyVariant) = request;
            using var assetContext = new Assets.CharacterAssetContext(member);
            var card = style?.NativeCard ?? member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
            var fields = RosterCard.NativeFields(card);
            var hairSlots = member.HairForStyle(style);
            bool male = (style is null ? member.Gender : RosterCard.CardGender(card)) == 0;
            string sex = male ? "S" : "A";
            string prefix = sex + "00";
            int height = RosterCard.ReadCampusBodyVariantField(fields, !male);
            var overrides = CardModelOverrides.FromMember(member, style);
            var skeleton = ReadModel(FormattableString.Invariant($"{prefix}_00_{height:D2}_00h.xx"), overrides);
            cancellation.ThrowIfCancellationRequested();
            var legs = ReadModel(FormattableString.Invariant($"{sex}01_00_{height:D2}_00.xx"), overrides);
            var faceName = FormattableString.Invariant($"{prefix}_10_{fields[CardFaceSlotOffset]:D2}_00.xx");
            var face = ParseFaceModelAsset(faceName, ReadModelAsset(Maker, faceName, "jg2e01_", overrides), overrides);
            cancellation.ThrowIfCancellationRequested();

            // The actual intro can change the second actor's clothing. Unmatched variants use the live build.
            var buildAppearance = new CharacterAppearanceState(wardrobe, ClothingPreviewState.Dressed, style) { UseStoredStyle = true };
            var bodyKey = new BodyModelKey(prefix, height, bodyVariant == 0 ? 0 : buildAppearance.ReadOutfit(member).Style, bodyVariant);
            var source = ReadBodyAsset(bodyKey, overrides);
            var model = ParseModelAsset(source.Name, source.File, overrides);
            var fit = new BodyFit(RosterCard.ReadCampusFigureField(fields), fields[OriginalCardFields.ChestSize], fields[OriginalCardFields.AreolaSize]);
            var resolvingKey = bodyKey with { Slot = source.Slot };
            model = FitBodyModel(model, resolvingKey, fit, overrides);
            if (!male && fit.Figure < FigureCount)
                legs = FitLegs(legs, BodyFigureSuffix(fit.Figure), overrides);

            var result = new PreparedEncounterModels(request, skeleton, legs, face) { Body = new(bodyKey, source, model) };
            var bodyBones = new HashSet<string>(StringComparer.Ordinal);
            AddBoneNames(skeleton.Root, bodyBones);
            result.PrepareModel(model, bodyBones, cancellation);
            if (!male && !request.Conversation)
            {
                result.Blood = ReadModel(FormattableString.Invariant($"A00_00_{height:D2}_00.xx"), overrides);
                result.PrepareModel(result.Blood, bodyBones, cancellation);
            }

            result.PrepareModel(legs, bodyBones, cancellation);
            if (!male && bodyVariant != 0 && ReadSkirtModel(source.Slot, fit.Figure, overrides) is { } skirt)
            {
                result.Skirt = skirt;
                result.PrepareModel(skirt, bodyBones, cancellation);
            }

            if (bodyVariant != (int)ClothingPreviewState.Naked && member.Appearance?.OutfitsFor(wardrobe) is { Length: > 0 } entries)
            {
                result.AdditionalModels = [];
                foreach (var entry in entries)
                {
                    var key = bodyKey with { Slot = entry.Style };
                    if (result.AdditionalModels.ContainsKey(key))
                        continue;

                    cancellation.ThrowIfCancellationRequested();
                    var additional = key == bodyKey && source.Slot == key.Slot
                        ? new OutfitModels(source.Slot, model, result.Skirt)
                        : ReadAdditionalModels(key, fit, overrides);
                    result.AdditionalModels.Add(key, additional);
                    if (additional is null || ReferenceEquals(additional.Body, model))
                        continue;

                    result.PrepareModel(additional.Body, bodyBones, cancellation);
                    if (additional.Skirt is not null)
                        result.PrepareModel(additional.Skirt, bodyBones, cancellation);
                }
            }

            var faceRoot = CloneFace(Attachment(face, prefix + "_N_kao"));
            var faceMotion = ReadModelBytes(Maker, Path.ChangeExtension(faceName, ".xa"), "jg2e01_", overrides);
            var faceEdit = Assets.Instance.ReadMember(Maker, male ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa");
            var facePose = CharacterAppearanceMotion.ApplyFace(Frames(faceRoot), faceMotion, faceEdit, fields, null);
            result.MorphedFace = new(faceRoot, facePose);
            result.PrepareModel(face, new(StringComparer.Ordinal), cancellation, faceRoot);
            var tongueName = TongueModelName(prefix, fields[CardFaceSlotOffset]);
            if (ReadModelAsset(Maker, tongueName, "jg2e01_", overrides) is { } tongueFile)
            {
                result.Tongue = ParseModelAsset(tongueName, tongueFile, overrides);
                result.PrepareModel(result.Tongue, new(StringComparer.Ordinal), cancellation, Attachment(result.Tongue, prefix + "_N_sita"));
            }

            for (int part = 0; part < HairPartCount; part++)
            {
                result.ReadHairPart(HairKey.FromCard(fields, hairSlots, part), overrides, cancellation);
                if (overrides is not null)
                    foreach (var extra in overrides.ExtraHair(part))
                        result.ReadHairPart(HairKey.FromPiece(part, extra), overrides, cancellation);
            }

            if (fields[OriginalCardFields.Glasses] is var glassesSlot && glassesSlot != 0)
            {
                var glassesName = FormattableString.Invariant($"AS00_3{glassesSlot - 1}_00_00.xx");
                if (ReadModelAsset(Maker, glassesName, "jg2e01_", overrides) is { } glassesFile)
                {
                    result.Glasses = ParseModelAsset(glassesName, glassesFile, overrides);
                    result._textureSources.Add(result.Glasses.Textures);
                }
            }

            return result;
        }

        private static XxFrame CloneFace(XxFrame frame)
        {
            var surfaces = (XxSurface[])frame.Surfaces.Clone();
            if (surfaces.Length > 0)
                surfaces[0] = surfaces[0] with { Vertices = (XxVertex[])surfaces[0].Vertices.Clone() };

            var clone = frame with { Surfaces = surfaces, Children = Array.ConvertAll(frame.Children, CloneFace) };
            if (AauSliderTransform.ForFrame(frame) is { } slider)
                AauSliderTransform.BindFrame(clone, slider);

            return clone;
        }

        private void ReadHairPart(HairKey key, CardModelOverrides? overrides, CancellationToken cancellation)
        {
            if (Hair.ContainsKey(key))
                return;

            cancellation.ThrowIfCancellationRequested();
            var loaded = ReadHair(key, overrides);
            Hair.Add(key, loaded);
            if (loaded is not { } hair)
                return;

            if (hair.Physics is not null)
                PrepareModel(hair.Model, new(StringComparer.Ordinal), cancellation, Attachment(hair.Model, "AS00_N_kami"));
            else
                _textureSources.Add(hair.Model.Textures);
        }

        private void PrepareModel(XxModel model, HashSet<string> bones, CancellationToken cancellation, XxFrame? root = null)
        {
            root ??= model.Root;
            AddBoneNames(root, bones);
            var blink = ReferenceEquals(root, MorphedFace?.Root) ? MorphedFace?.Pose.Blink : null;
            _meshes.Add(model, PrepareSkinnedSurfaces(root, bones, cancellation, blink));
            _textureSources.Add(model.Textures);
        }

        internal Dictionary<XxFrame, PreparedFrame>? Meshes(XxModel model)
        {
            return _meshes.GetValueOrDefault(model);
        }

        internal static PreparedEncounterModels? TryRead(EncounterModelRequest request, CancellationToken cancellation)
        {
            try
            {
                return Read(request, cancellation);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        internal void PrepareTextures(CancellationToken cancellation)
        {
            foreach (var source in _textureSources)
                Textures.Prepare(source, cancellation);
        }
    }

    internal sealed class PreparingCharacter
    {
        private volatile PreparedEncounterModels? _readyModels;
        internal PreparedEncounterModels? ReadyModels => _readyModels;
        internal Task Completion { get; }

        internal PreparingCharacter(Assets assets, EncounterModelRequest request, CancellationToken cancellation)
        {
            Completion = assets.PrepareInBackground(Read, cancellation);

            PreparedEncounterModels? Read(CancellationToken stop)
            {
                var models = PreparedEncounterModels.TryRead(request, stop);
                stop.ThrowIfCancellationRequested();
                _readyModels = models;
                models?.PrepareTextures(stop);

                return models;
            }
        }
    }

    internal readonly record struct EncounterModelRequest(RosterMember Member, AauMemberAppearance? Style, WardrobeSlot Wardrobe, int BodyVariant)
    {
        internal bool Conversation { get; init; }
    }

    internal readonly record struct HairKey(int Part, int Slot, byte Flip, byte Fallback = ExtendedHairSlots.LegacyFallback)
    {
        internal static HairKey FromPiece(int part, AauExtraHair piece)
        {
            return new(part, piece.Slot, piece.Flip, piece.NativeFallback);
        }

        internal static HairKey FromCard(ReadOnlySpan<byte> fields, ExtendedHairSlots hair, int part)
        {
            byte nativeSlot = fields[OriginalCardFields.Hair0 + part];
            int slot = hair.Resolve(part, nativeSlot);

            return new(part, slot, fields[OriginalCardFields.HairFlip0 + part], slot > byte.MaxValue ? nativeSlot : ExtendedHairSlots.LegacyFallback);
        }
    }
    internal readonly record struct BodyModelKey(string Prefix, int Height, int Slot, int Variant)
    {
        internal bool Male => Prefix == "S00";
    }
    internal readonly record struct BodyAsset(int Slot, string Name, AssetFile? File);
    private readonly record struct BodyFit(int Figure, int Chest, byte Areola);
    internal sealed record PreparedFrame(Dictionary<int, int> Slots, Dictionary<XxVertex[], SurfaceArrays> Surfaces);
    internal sealed record PreparedBody(BodyModelKey Key, BodyAsset Source, XxModel Model);
    internal sealed record PreparedFace(XxFrame Root, CharacterAppearanceMotion.FacePose Pose);

    internal sealed class PreparedTextures
    {
        private const int MaximumBytes = 16 * 1024 * 1024;
        private readonly record struct TextureData(string Name, Vector2I Size, Image.Format Format, bool Mipmaps, byte[] Pixels);
        private readonly Dictionary<byte[], TextureData> _textures = new(ReferenceEqualityComparer.Instance);
        private readonly Lock _gate = new();
        private int _bytes;
        private bool _closed;

        internal void Prepare(Dictionary<string, byte[]> source, CancellationToken cancellation)
        {
            foreach (var (name, bytes) in source)
            {
                cancellation.ThrowIfCancellationRequested();
                lock (_gate)
                {
                    if (_closed || _bytes >= MaximumBytes)
                        return;

                    if (_textures.ContainsKey(bytes))
                        continue;
                }

                using var image = CharacterTextureFormat.DecodeImage(name, bytes, normalizeDds: true);
                if (image is null || image.IsEmpty())
                    continue;

                image.FixAlphaEdges();
                image.GenerateMipmaps();
                if (image.GetDataSize() > MaximumBytes - _bytes)
                    continue;

                var pixels = image.GetData();
                var texture = new TextureData(name, image.GetSize(), image.GetFormat(), image.HasMipmaps(), pixels);
                lock (_gate)
                {
                    if (_closed)
                        return;

                    _textures.Add(bytes, texture);
                    _bytes += pixels.Length;
                }
            }
        }

        internal Image? Open(string name, byte[] source)
        {
            TextureData texture;
            lock (_gate)
                if (!_textures.TryGetValue(source, out texture) || !name.Equals(texture.Name, StringComparison.OrdinalIgnoreCase))
                    return null;

            return Image.CreateFromData(texture.Size.X, texture.Size.Y, texture.Mipmaps, texture.Format, texture.Pixels);
        }

        internal void Clear()
        {
            lock (_gate)
            {
                _closed = true;
                _textures.Clear();
            }
        }
    }

    private static BodyAsset ReadBodyAsset(BodyModelKey key, CardModelOverrides? overrides)
    {
        var (prefix, height, slot, variant) = key;
        var archive = variant == 0 ? Maker : Clothing;
        var name = FormattableString.Invariant($"{prefix}_{slot:D2}_{height:D2}_{variant:D2}.xx");
        var file = ReadModelAsset(archive, name, "jg2p01_", overrides);
        if (file is not null)
            return new(slot, name, file);

        name = FormattableString.Invariant($"{prefix}_00_{height:D2}_{variant:D2}.xx");

        return new(0, name, ReadModelAsset(archive, name, "jg2p01_", overrides));
    }

    internal sealed record OutfitModels(int Slot, XxModel Body, XxModel? Skirt);

    private static OutfitModels? ReadAdditionalModels(BodyModelKey key, BodyFit fit, CardModelOverrides? overrides)
    {
        var source = ReadBodyAsset(key, overrides);
        if (source.File is null || source.Slot != key.Slot && ReadBodyAsset(key with { Variant = (int)ClothingPreviewState.Dressed }, overrides).Slot != key.Slot)
            return null;

        var model = FitBodyModel(ParseModelAsset(source.Name, source.File, overrides), key with { Slot = source.Slot }, fit, overrides);
        var skirt = key.Male ? null : ReadSkirtModel(source.Slot, fit.Figure, overrides);

        return new(source.Slot, model, skirt);
    }

    private static XxModel FitBodyModel(XxModel model, BodyModelKey key, BodyFit fit, CardModelOverrides? overrides)
    {
        if (key.Male)
            return model;

        if (fit.Figure < FigureCount)
            model = ApplyBodyFigures(model, key, fit, overrides);

        if (key.Slot == 5 || key.Variant is 0 or 2 or 4)
            ApplyBodyDetailUv(model, fit.Areola);

        return model;
    }

    private static XxModel FitLegs(XxModel legs, string suffix, CardModelOverrides? overrides)
    {
        var carrier = ReadModelBytes("jg2e04_00_00", $"A01_00_O_body{suffix}.sviex", null, overrides);

        return CharacterFigure.Apply(legs, carrier, overrides).Model;
    }

    private static void AddBoneNames(XxFrame root, HashSet<string> bones)
    {
        foreach (var frame in Frames(root))
            bones.Add(frame.Name);
    }

    private static Dictionary<XxFrame, PreparedFrame> PrepareSkinnedSurfaces(XxFrame root, HashSet<string> bones, CancellationToken cancellation, Dictionary<string, XxVertex[]>? blink)
    {
        var prepared = new Dictionary<XxFrame, PreparedFrame>(ReferenceEqualityComparer.Instance);
        foreach (var frame in Frames(root))
        {
            if (frame.Surfaces.Length == 0 || frame.Bones.Length == 0 && blink is null)
                continue;

            var slots = new Dictionary<int, int>(frame.Bones.Length);
            int fallback = 0;
            foreach (var bone in frame.Bones)
                if (bones.Contains(bone.Name))
                    slots[bone.VertexBoneIndex] = fallback++;

            if (fallback == 0 && blink is null)
                continue;

            cancellation.ThrowIfCancellationRequested();
            var surfaces = new Dictionary<XxVertex[], SurfaceArrays>(frame.Surfaces.Length, ReferenceEqualityComparer.Instance);
            var closed = blink?.GetValueOrDefault(frame.Name);
            foreach (var surface in frame.Surfaces)
            {
                if (!surface.Disabled && surface.MaterialIndex >= 0 && surface.Vertices.Length != 0 && surface.Indices.Length != 0)
                {
                    var arrays = PrepareSurface(surface, default, new(slots, fallback));
                    if (closed is not null && closed.Length >= arrays.Positions.Length)
                        arrays = PrepareSkinnedBlink(arrays, closed);

                    surfaces.TryAdd(surface.Vertices, arrays);
                }
            }

            if (surfaces.Count != 0)
                prepared.Add(frame, new(slots, surfaces));
        }

        return prepared;
    }
}
