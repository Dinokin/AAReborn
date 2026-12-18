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
    private static BodyAsset ReadBodyAsset(BodyModelKey key, CardModelOverrides? overrides)
    {
        (string prefix, int height, int slot, int variant) = key;
        string archive = variant == 0 ? Maker : Clothing;
        string name = FormattableString.Invariant($"{prefix}_{slot:D2}_{height:D2}_{variant:D2}.xx");
        AssetFile? file = ReadModelAsset(archive, name, "jg2p01_", overrides);

        if (file is not null)
            return new BodyAsset(slot, name, file);

        name = FormattableString.Invariant($"{prefix}_00_{height:D2}_{variant:D2}.xx");

        return new BodyAsset(0, name, ReadModelAsset(archive, name, "jg2p01_", overrides));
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
        byte[]? carrier = ReadModelBytes("jg2e04_00_00", $"A01_00_O_body{suffix}.sviex", null, overrides);

        return CharacterFigure.Apply(legs, carrier, overrides).Model;
    }

    private static void AddBoneNames(XxFrame root, HashSet<string> bones)
    {
        foreach (XxFrame frame in Frames(root))
            bones.Add(frame.Name);
    }

    private static Dictionary<XxFrame, PreparedFrame> PrepareSkinnedSurfaces(XxFrame root, HashSet<string> bones, CancellationToken cancellation, Dictionary<string, XxVertex[]>? blink)
    {
        var prepared = new Dictionary<XxFrame, PreparedFrame>(ReferenceEqualityComparer.Instance);

        foreach (XxFrame frame in Frames(root))
        {
            if (frame.Surfaces.Length == 0 || (frame.Bones.Length == 0 && blink is null))
                continue;

            var slots = new Dictionary<int, int>(frame.Bones.Length);
            var fallback = 0;

            foreach (XxBone bone in frame.Bones)
            {
                if (bones.Contains(bone.Name))
                    slots[bone.VertexBoneIndex] = fallback++;
            }

            if (fallback == 0 && blink is null)
                continue;

            cancellation.ThrowIfCancellationRequested();
            var surfaces = new Dictionary<XxVertex[], SurfaceArrays>(frame.Surfaces.Length, ReferenceEqualityComparer.Instance);
            XxVertex[]? closed = blink?.GetValueOrDefault(frame.Name);

            foreach (XxSurface surface in frame.Surfaces)
            {
                if (!surface.Disabled && surface.MaterialIndex >= 0 && surface.Vertices.Length != 0 && surface.Indices.Length != 0)
                {
                    SurfaceArrays arrays = PrepareSurface(surface, default, new SkinPalette(slots, fallback));

                    if (closed is not null && closed.Length >= arrays.Positions.Length)
                        arrays = PrepareSkinnedBlink(arrays, closed);

                    surfaces.TryAdd(surface.Vertices, arrays);
                }
            }

            if (surfaces.Count != 0)
                prepared.Add(frame, new PreparedFrame(slots, surfaces));
        }

        return prepared;
    }

    internal sealed class PreparedEncounterModels(EncounterModelRequest request, XxModel skeleton, XxModel legs, XxModel face)
    {
        private readonly Dictionary<XxModel, Dictionary<XxFrame, PreparedFrame>> _meshes = new(ReferenceEqualityComparer.Instance);
        private readonly List<Dictionary<string, byte[]>> _textureSources = [];
        internal XxModel Skeleton { get; } = skeleton;
        internal XxModel Legs { get; } = legs;
        internal XxModel Face { get; } = face;
        internal PreparedBody? Body { get; private set; }
        internal XxModel? Skirt { get; private set; }
        internal XxModel? Glasses { get; private set; }
        internal XxModel? Blood { get; private set; }
        internal XxModel? Tongue { get; private set; }
        internal PreparedFace? MorphedFace { get; private set; }
        internal Dictionary<HairKey, HairPart?> Hair { get; } = [];
        internal PreparedTextures Textures { get; } = new();

        internal bool Matches(RosterMember currentMember, AauMemberAppearance? currentStyle) => ReferenceEquals(request.Member, currentMember) && ReferenceEquals(request.Style, currentStyle);

        private static PreparedEncounterModels Read(EncounterModelRequest request, CancellationToken cancellation)
        {
            (RosterMember member, AauMemberAppearance? style, WardrobeSlot wardrobe, int bodyVariant) = request;
            using var assetContext = new Assets.CharacterAssetContext(member);
            byte[] card = style?.NativeCard ?? member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
            ReadOnlySpan<byte> fields = RosterCard.NativeFields(card);
            bool male = (style is null ? member.Gender : RosterCard.CardGender(card)) == 0;
            string sex = male ? "S" : "A";
            string prefix = sex + "00";
            int height = RosterCard.ReadCampusBodyVariantField(fields, !male);
            var overrides = CardModelOverrides.FromMember(member, style);
            XxModel skeleton = ReadModel(FormattableString.Invariant($"{prefix}_00_{height:D2}_00h.xx"), overrides);
            cancellation.ThrowIfCancellationRequested();
            XxModel legs = ReadModel(FormattableString.Invariant($"{sex}01_00_{height:D2}_00.xx"), overrides);
            string faceName = FormattableString.Invariant($"{prefix}_10_{fields[CardFaceSlotOffset]:D2}_00.xx");
            XxModel face = ParseFaceModelAsset(faceName, ReadModelAsset(Maker, faceName, "jg2e01_", overrides), overrides);
            cancellation.ThrowIfCancellationRequested();

            // The actual intro can change the second actor's clothing. Unmatched variants use the live build.
            var buildAppearance = new CharacterAppearanceState(wardrobe, ClothingPreviewState.Dressed, style) { UseStoredStyle = true };
            var bodyKey = new BodyModelKey(prefix, height, bodyVariant == 0 ? 0 : buildAppearance.ReadOutfit(member).Style, bodyVariant);
            BodyAsset source = ReadBodyAsset(bodyKey, overrides);
            XxModel model = ParseModelAsset(source.Name, source.File, overrides);
            var fit = new BodyFit(RosterCard.ReadCampusFigureField(fields), fields[OriginalCardFields.ChestSize], fields[OriginalCardFields.AreolaSize]);
            BodyModelKey resolvingKey = bodyKey with { Slot = source.Slot };
            model = FitBodyModel(model, resolvingKey, fit, overrides);

            if (!male && fit.Figure < FigureCount)
                legs = FitLegs(legs, BodyFigureSuffix(fit.Figure), overrides);

            var result = new PreparedEncounterModels(request, skeleton, legs, face) { Body = new PreparedBody(bodyKey, source, model) };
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

            XxFrame faceRoot = CloneFace(Attachment(face, prefix + "_N_kao"));
            byte[]? faceMotion = ReadModelBytes(Maker, Path.ChangeExtension(faceName, ".xa"), "jg2e01_", overrides);
            byte[]? faceEdit = Assets.Instance.ReadMember(Maker, male ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa");
            CharacterAppearanceMotion.FacePose facePose = CharacterAppearanceMotion.ApplyFace(Frames(faceRoot), faceMotion, faceEdit, fields, null);
            result.MorphedFace = new PreparedFace(faceRoot, facePose);
            result.PrepareModel(face, new HashSet<string>(StringComparer.Ordinal), cancellation, faceRoot);
            string tongueName = TongueModelName(prefix, fields[CardFaceSlotOffset]);

            if (ReadModelAsset(Maker, tongueName, "jg2e01_", overrides) is { } tongueFile)
            {
                result.Tongue = ParseModelAsset(tongueName, tongueFile, overrides);
                result.PrepareModel(result.Tongue, new HashSet<string>(StringComparer.Ordinal), cancellation, Attachment(result.Tongue, prefix + "_N_sita"));
            }

            for (var part = 0; part < HairPartCount; part++)
            {
                result.ReadHairPart(HairKey.FromCard(fields, part), overrides, cancellation);

                if (overrides is not null)
                    foreach (AauExtraHair extra in overrides.ExtraHair(part))
                        result.ReadHairPart(HairKey.FromPiece(part, extra), overrides, cancellation);
            }

            if (fields[OriginalCardFields.Glasses] is var glassesSlot && glassesSlot != 0)
            {
                string glassesName = FormattableString.Invariant($"AS00_3{glassesSlot - 1}_00_00.xx");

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

            XxFrame clone = frame with { Surfaces = surfaces, Children = Array.ConvertAll(frame.Children, CloneFace) };

            if (AauSliderTransform.ForFrame(frame) is { } slider)
                AauSliderTransform.BindFrame(clone, slider);

            return clone;
        }

        private void ReadHairPart(HairKey key, CardModelOverrides? overrides, CancellationToken cancellation)
        {
            if (Hair.ContainsKey(key))
                return;

            cancellation.ThrowIfCancellationRequested();
            HairPart? loaded = ReadHair(key, overrides);
            Hair.Add(key, loaded);

            if (loaded is not { } hair)
                return;

            PrepareModel(hair.Model, new HashSet<string>(StringComparer.Ordinal), cancellation, Attachment(hair.Model, "AS00_N_kami"));
        }

        private void PrepareModel(XxModel model, HashSet<string> bones, CancellationToken cancellation, XxFrame? root = null)
        {
            root ??= model.Root;
            AddBoneNames(root, bones);
            Dictionary<string, XxVertex[]>? blink = ReferenceEquals(root, MorphedFace?.Root) ? MorphedFace?.Pose.Blink : null;
            _meshes.Add(model, PrepareSkinnedSurfaces(root, bones, cancellation, blink));
            _textureSources.Add(model.Textures);
        }

        internal Dictionary<XxFrame, PreparedFrame>? Meshes(XxModel model) => _meshes.GetValueOrDefault(model);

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

        internal void ReleasePreparedBuffers()
        {
            _meshes.Clear();
            Textures.Clear();
        }

        internal void PrepareTextures(CancellationToken cancellation)
        {
            foreach (Dictionary<string, byte[]> source in _textureSources)
                Textures.Prepare(source, cancellation);
        }
    }

    internal sealed class PreparingCharacter
    {
        private volatile PreparedEncounterModels? _readyModels;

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

        internal PreparedEncounterModels? ReadyModels => _readyModels;
        internal Task Completion { get; }
    }

    internal readonly record struct EncounterModelRequest(RosterMember Member, AauMemberAppearance? Style, WardrobeSlot Wardrobe, int BodyVariant)
    {
        internal bool Conversation { get; init; }
    }

    internal readonly record struct HairKey(int Part, int Slot, byte Flip)
    {
        internal static HairKey FromPiece(int part, AauExtraHair piece) => new(part, piece.Slot, piece.Flip);

        internal static HairKey FromCard(ReadOnlySpan<byte> fields, int part)
        {
            byte nativeSlot = fields[OriginalCardFields.Hair0 + part];

            return new HairKey(part, nativeSlot, fields[OriginalCardFields.HairFlip0 + part]);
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
        private const int SharedLimit = 4096;
        private static readonly Lock SharedGate = new();
        private static readonly Dictionary<EmbeddedTexture, WeakReference<TextureData>> Shared = [];
        private const int MaximumBytes = 16 * 1024 * 1024;
        private readonly Lock _gate = new();
        private readonly Dictionary<byte[], TextureData> _textures = new(ReferenceEqualityComparer.Instance);
        private int _bytes;
        private bool _closed;

        internal void Prepare(Dictionary<string, byte[]> source, CancellationToken cancellation)
        {
            foreach ((string name, byte[] bytes) in source)
            {
                cancellation.ThrowIfCancellationRequested();

                lock (_gate)
                {
                    if (_closed || _bytes >= MaximumBytes)
                        return;

                    if (_textures.ContainsKey(bytes))
                        continue;
                }

                TextureData? texture = Decode(name, bytes, MaximumBytes - _bytes);
                cancellation.ThrowIfCancellationRequested();

                if (texture is null)
                    continue;

                lock (_gate)
                {
                    if (_closed)
                        return;

                    if (texture.Pixels.Length <= MaximumBytes - _bytes && _textures.TryAdd(bytes, texture))
                        _bytes += texture.Pixels.Length;
                }
            }
        }

        private static TextureData? Decode(string name, byte[] bytes, int remaining)
        {
            EmbeddedTexture key = EmbeddedTexture.Identify(name, bytes, true);
            WeakReference<TextureData> slot;

            lock (SharedGate)
            {
                if (!Shared.TryGetValue(key, out slot!))
                {
                    if (Shared.Count >= SharedLimit)
                        Shared.Clear();

                    slot = new WeakReference<TextureData>(null!);
                    Shared.Add(key, slot);
                }
            }

            lock (slot)
            {
                if (slot.TryGetTarget(out TextureData? ready))
                    return ready;

                using Image? image = CharacterTextureFormat.DecodeImage(name, bytes, true);
                if (image is null || image.IsEmpty())
                    return null;

                image.FixAlphaEdges();
                image.GenerateMipmaps();

                if (image.GetDataSize() > remaining)
                    return null;

                var texture = new TextureData(name, image.GetSize(), image.GetFormat(), image.HasMipmaps(), image.GetData());
                slot.SetTarget(texture);

                return texture;
            }
        }

        internal Image? Open(string name, byte[] source)
        {
            TextureData? texture;

            lock (_gate)
            {
                if (!_textures.TryGetValue(source, out texture) || !name.Equals(texture.Name, StringComparison.OrdinalIgnoreCase))
                    return null;
            }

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

        private sealed record TextureData(string Name, Vector2I Size, Image.Format Format, bool Mipmaps, byte[] Pixels);
    }
}