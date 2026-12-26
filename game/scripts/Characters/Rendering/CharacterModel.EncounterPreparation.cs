using System.Runtime.InteropServices;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Formats.Original.Textures;
using AAReborn.Storage;
using Godot;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private static XxModel ReadSkeleton(string prefix, int height, CampusResources? resources, CardModelOverrides? overrides)
    {
        string name = FormattableString.Invariant($"{prefix}_00_{height:D2}_00h.xx");

        return resources is not null && overrides is null ? resources.StockSkeleton(name) : ReadModel(name, overrides);
    }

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

    private static PreparedBody ReadFittedBody(BodyModelKey key, BodyFit fit, CardModelOverrides? overrides)
    {
        BodyAsset asset = ReadBodyAsset(key, overrides);

        XxModel fitted = FitBodyModel(ParseModelAsset(asset.Name, asset.File, overrides), key with
        {
            Slot = asset.Slot
        }, fit, overrides);

        return new PreparedBody(key, asset with
        {
            File = null
        }, fitted);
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

    private static Dictionary<XxFrame, PreparedFrame> PrepareSkinnedSurfaces(XxFrame root, HashSet<string> bones, CancellationToken cancellation, SurfaceSources sources)
    {
        var prepared = new Dictionary<XxFrame, PreparedFrame>(ReferenceEqualityComparer.Instance);

        foreach (XxFrame frame in Frames(root))
        {
            if (frame.Surfaces.Length == 0 || (frame.Bones.Length == 0 && sources.Blink is null) || sources.Rendered?.Frames.ContainsKey(frame) == true)
                continue;

            if (sources.Selected is { } selected && !selected.Contains(frame.Name))
                continue;

            if (sources.Visibility is { } visibility && visibility.Hidden.Contains(frame.Name) && visibility.Accessories?.Contains(frame.Name) != true && frame.Name != StrapOnFrame)
                continue;

            var slots = new Dictionary<int, int>(frame.Bones.Length);
            var fallback = 0;

            foreach (XxBone bone in frame.Bones)
            {
                if (bones.Contains(bone.Name))
                    slots[bone.VertexBoneIndex] = fallback++;
            }

            if (fallback == 0 && sources.Blink is null)
                continue;

            cancellation.ThrowIfCancellationRequested();
            var surfaces = new Dictionary<XxVertex[], SurfaceArrays>(frame.Surfaces.Length, ReferenceEqualityComparer.Instance);
            XxVertex[]? closed = sources.Blink?.GetValueOrDefault(frame.Name);

            foreach (XxSurface surface in frame.Surfaces)
            {
                if (surface.Disabled || surface.MaterialIndex < 0 || surface.Vertices.Length == 0 || surface.Indices.Length == 0)
                    continue;

                if (sources.Visibility is { } selection && selection.Transparent.Contains(selection.Body.Materials[surface.MaterialIndex].Name))
                    continue;

                ref SurfaceArrays arrays = ref CollectionsMarshal.GetValueRefOrAddDefault(surfaces, surface.Vertices, out bool preparedAlready);

                if (preparedAlready)
                    continue;

                arrays = PrepareSurface(surface, default, new SkinPalette(slots, fallback));

                if (closed is not null && closed.Length >= arrays.Positions.Length)
                    arrays = PrepareSkinnedBlink(arrays, closed);
            }

            if (surfaces.Count != 0)
                prepared.Add(frame, new PreparedFrame(slots, surfaces));
        }

        return prepared;
    }

    private static PreparedGaze ReadGaze(string faceName, bool male, CardModelOverrides? overrides)
    {
        string eyeDescriptorName = Path.ChangeExtension(faceName, ".eyes");
        byte[]? eyeData = ReadModelBytes(Maker, eyeDescriptorName, "jg2e01_", overrides);
        string neckDescriptorName = male ? "s00_00_00_00.neck" : "a00_00_00_00.neck";
        byte[]? neckData = ReadModelBytes(Maker, neckDescriptorName, null, overrides);
        CharacterConversationGaze? gaze = null;

        if (eyeData is not null && neckData is not null)
        {
            CharacterGazeFormat.Descriptor eyeDescriptor = CharacterGazeFormat.ReadEyes(eyeData);
            CharacterGazeFormat.Descriptor neckDescriptor = CharacterGazeFormat.ReadNeck(neckData);
            gaze = new CharacterConversationGaze(eyeDescriptor, neckDescriptor);
        }

        var gazeRouting = OriginalGazeRouting.Load(Assets.Instance.ReadMember);
        string eyeTargetsName = Path.ChangeExtension(faceName, ".dat");
        byte[]? eyeTargetsBytes = ReadModelBytes(Maker, eyeTargetsName, "jg2e01_", overrides);
        CharacterGazeFormat.LookTargets eyeLookTargets = CharacterConversationGaze.ReadLookTargets(eyeTargetsBytes);
        byte[]? neckTargetsBytes = ReadModelBytes(Maker, "LookTarget_00.dat", null, overrides);
        CharacterGazeFormat.LookTargets neckLookTargets = CharacterConversationGaze.ReadLookTargets(neckTargetsBytes);

        return new PreparedGaze(gaze, gazeRouting, eyeLookTargets, neckLookTargets);
    }

    private static bool SameSkinSlots(Dictionary<int, int> slots, Dictionary<int, int> previous)
    {
        if (slots.Count != previous.Count)
            return false;

        foreach ((int bone, int slot) in slots)
        {
            if (!previous.TryGetValue(bone, out int prior) || prior != slot)
                return false;
        }

        return true;
    }

    private static BloodOverlay ReadBloodOverlay(int height, CardModelOverrides? overrides)
    {
        XxModel model = ReadModel(FormattableString.Invariant($"A00_00_{height:D2}_00.xx"), overrides);

        return new BloodOverlay(model, CharacterBodyVisibility.BloodFrames(model.Root));
    }

    internal sealed record PreparedGaze(CharacterConversationGaze? Controller, OriginalGazeRouting? Routing, CharacterGazeFormat.LookTargets EyeTargets, CharacterGazeFormat.LookTargets NeckTargets);

    private readonly record struct SurfaceSources(Dictionary<string, XxVertex[]>? Blink, RenderedMeshes? Rendered, PreviewVisibility? Visibility, HashSet<string>? Selected = null);

    internal sealed record RenderedFrame(OrderedCharacterMesh Instance, ulong Geometry, Dictionary<int, int> Slots, int BindCount)
    {
        internal ArrayMesh? CampusGeometry { get; init; }
    }

    internal sealed record RenderedOutfit(PreparedBody Body, XxModel? Skirt, RenderedMeshes Meshes);

    internal sealed class RenderedMeshes
    {
        internal Dictionary<XxFrame, RenderedFrame> Frames { get; set; } = new(ReferenceEqualityComparer.Instance);
        internal required Node3D Model { get; init; }
        internal RenderedMeshes? Previous { get; set; }
        internal bool ShareGeometry { get; init; }

        internal CharacterShadows? Shadows { get; set; }

        internal void ReleaseCasters()
        {
            // Contact shadow casters are children of the live meshes but belong to the outgoing viewport.
            Shadows?.ReleaseCasters();
            Shadows = null;
        }

        internal Node Park()
        {
            ReleaseCasters();
            var storage = new Node();

            Model.Reparent(storage, false);

            return storage;
        }

        internal RenderedFrame? Find(XxFrame frame, Dictionary<int, int> slots, int bindCount, NodePath skeleton)
        {
            if (Previous is null || !Previous.Frames.TryGetValue(frame, out RenderedFrame? prior) || prior.BindCount != bindCount || Frames.ContainsKey(frame) || !SameSkinSlots(slots, prior.Slots))
                return null;

            // A detached preview can read the immutable mesh without touching the campus scene tree.
            if (ShareGeometry && prior.CampusGeometry is not null)
                return prior;

            OrderedCharacterMesh mesh = prior.Instance;

            if (!GodotObject.IsInstanceValid(mesh) || mesh.Mesh.GetInstanceId() != prior.Geometry || mesh.Skeleton != skeleton)
                return null;

            return prior;
        }
    }

    internal sealed class PreparedEncounterModels(EncounterModelRequest request, XxModel skeleton, XxModel legs, XxModel face)
    {
        private readonly Dictionary<XxModel, Dictionary<XxFrame, PreparedFrame>> _meshes = new(ReferenceEqualityComparer.Instance);
        private readonly List<XxModel> _textureSources = [];
        private Dictionary<HairKey, HairPart?>? _hair;
        internal XxModel Skeleton { get; } = skeleton;
        internal XxModel Legs { get; } = legs;
        internal CharacterLegSelection? LegSelection { get; set; }
        internal PreviewVisibility? Visibility { get; private set; }
        internal XxModel Face { get; } = face;
        internal BpsModel? Colliders { get; init; }
        internal byte[]? ChestPreset { get; private set; }
        internal Func<ConversationClothing, bool>? ChangeConversationClothing { get; set; }
        internal Action? Suspend { get; set; }
        internal Func<SceneChange, BuildResult>? Resume { get; set; }
        internal RenderedMeshes? Rendered { get; set; }
        internal EncounterTextures? SharedTextures { get; init; }
        internal PreparedBody? Body { get; set; }
        internal XxModel? Skirt { get; set; }
        internal XxModel? Glasses { get; set; }
        internal BloodOverlay? Blood { get; private set; }
        internal XxModel? Tongue { get; set; }
        internal PreparedGaze? Gaze { get; private set; }
        internal PreparedFace? MorphedFace { get; set; }
        internal Dictionary<HairKey, HairPart?> Hair => _hair ??= [];
        internal PreparedTextures Textures { get; } = new();

        internal bool Matches(RosterMember currentMember, AauMemberAppearance? currentStyle) => ReferenceEquals(request.Member, currentMember) && ReferenceEquals(request.Style, currentStyle) && (SharedTextures is null || SharedTextures.Matches(currentStyle?.NativeCard ?? currentMember.NativeCard, currentStyle));

        internal PreparedEncounterModels SnapshotCampus(bool forWardrobe = false)
        {
            var snapshot = new PreparedEncounterModels(request, Skeleton, Legs, Face)
            {
                Body = Body,
                Skirt = Skirt,
                Glasses = Glasses,
                Tongue = Tongue,
                Colliders = Colliders,
                MorphedFace = MorphedFace,
                LegSelection = LegSelection,
                Rendered = forWardrobe ? null : Rendered,
                SharedTextures = new EncounterTextures(SharedTextures!, forWardrobe)
            };

            snapshot.Hair.EnsureCapacity(Hair.Count);

            foreach (KeyValuePair<HairKey, HairPart?> pair in Hair)
                snapshot.Hair.Add(pair.Key, pair.Value);

            return snapshot;
        }

        internal void AdoptOutfit(RenderedOutfit outfit)
        {
            Visibility = null;
            Body = outfit.Body;
            Skirt = outfit.Skirt;
            Rendered!.Frames = outfit.Meshes.Frames;
        }

        private static PreparedEncounterModels Read(EncounterModelRequest request, CancellationToken cancellation, PreparingCharacter? preparation, bool prepareGarments)
        {
            (RosterMember member, AauMemberAppearance? style, WardrobeSlot wardrobe, int bodyVariant) = request;
            using var assetContext = new Assets.CharacterAssetContext(member);
            byte[] card = style?.NativeCard ?? member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
            ReadOnlySpan<byte> fields = RosterCard.NativeFields(card);
            bool male = (style is null ? member.Gender : RosterCard.CardGender(card)) == 0;
            string sex = male ? "S" : "A";
            string prefix = sex + "00";
            int height = RosterCard.ReadCampusBodyVariantField(fields, !male);
            CardModelOverrides? overrides = request.Campus is { } context ? context.Overrides : CardModelOverrides.FromMember(member, style);
            PreparedEncounterModels? previous = request.Partner;
            CampusResources? campus = request.Campus?.Resources;
            int generation = DiskCache.Generation;
            string? baseKey = generation >= 0 && previous is null && !request.BodyOnly ? BaseCacheKey(member, fields, male, overrides) : null;
            CacheEntry? baseEntry = baseKey is null ? null : new CacheEntry(baseKey, generation);
            CharacterSnapshot? savedBase = baseEntry?.Load(null, campus, cancellation);
            CachedBase? cached = savedBase?.Appearance;

            Assets.CharacterDependencies.Track(baseEntry?.Dependencies);
            XxModel skeleton = previous?.Skeleton ?? cached?.Skeleton ?? ReadSkeleton(prefix, height, campus, overrides);
            cancellation.ThrowIfCancellationRequested();
            XxModel legs = previous?.Legs ?? cached?.Legs ?? ReadModel(FormattableString.Invariant($"{sex}01_00_{height:D2}_00.xx"), overrides);
            string faceName = FormattableString.Invariant($"{prefix}_10_{fields[CardFaceSlotOffset]:D2}_00.xx");
            XxModel face = previous?.Face ?? cached?.Face ?? ParseFaceModelAsset(faceName, ReadModelAsset(Maker, faceName, "jg2e01_", overrides), overrides);
            cancellation.ThrowIfCancellationRequested();

            // The actual intro can change the second actor's clothing. Unmatched variants use the live build.
            var buildAppearance = new CharacterAppearanceState(wardrobe, ClothingPreviewState.Dressed, style)
            {
                UseStoredStyle = true
            };

            WardrobeOutfit? outfit = request.Campus?.Outfit ?? (bodyVariant == 0 ? null : buildAppearance.ReadOutfit(member));
            BodyModelKey bodyKey = request.Campus?.Key ?? new BodyModelKey(prefix, height, outfit?.Style ?? 0, bodyVariant);
            int figure = RosterCard.ReadCampusFigureField(fields);

            if (previous is null && cached is null)
            {
                if (!male && figure < FigureCount)
                    legs = FitLegs(legs, BodyFigureSuffix(figure), overrides);

                campus?.Share(legs);
            }

            Assets.CharacterDependencies.Track(null);
            PreparedBody? body = request.BodyOnly ? null : previous?.Body;
            CacheEntry? outfitEntry = null;

            if (generation >= 0 && body?.Key != bodyKey)
            {
                baseKey ??= BaseCacheKey(member, fields, male, overrides);
                outfitEntry = new CacheEntry(OutfitCacheKey(baseKey, bodyKey, outfit), generation);
            }

            CharacterSnapshot? savedOutfit = outfitEntry?.Load(bodyKey, campus, cancellation);
            body = savedOutfit?.Body ?? body;
            Assets.CharacterDependencies.Track(outfitEntry?.Dependencies);

            if (body is null || body.Key != bodyKey)
            {
                var fit = new BodyFit(figure, fields[OriginalCardFields.ChestSize], fields[OriginalCardFields.AreolaSize]);
                body = ReadFittedBody(bodyKey, fit, overrides);
                campus?.Share(body.Model);
            }

            cancellation.ThrowIfCancellationRequested();
            Assets.CharacterDependencies.Track(baseEntry?.Dependencies);

            // A replacement borrows immutable sources while the live actor still owns its textures and nodes.
            PreparedEncounterModels? transfer = request.BodyOnly ? null : previous;
            BpsModel? colliders = previous?.Colliders ?? cached?.Colliders;

            if (cached is null && colliders is null && !request.BodyOnly && (male || figure < FigureCount))
                colliders = ReadPhysics(Maker, FormattableString.Invariant($"{prefix}_00_{(male ? height : figure):D2}_00.bps"), campus, overrides);

            var result = new PreparedEncounterModels(request with
            {
                Partner = null
            }, skeleton, legs, face)
            {
                Body = body,
                _hair = cached?.Hair,
                Colliders = colliders,
                LegSelection = previous?.LegSelection,
                SharedTextures = transfer?.SharedTextures,
                Rendered = transfer?.Rendered,
                Resume = transfer?.Resume
            };

            result.Restore(savedBase);
            result.Restore(savedOutfit);

            if (!male && figure < FigureCount)
                result.ChestPreset = cached is not null ? cached.Chest : ReadModelBytes(Maker, FormattableString.Invariant($"A00_00_00_{fields[OriginalCardFields.ChestSoftness]:D2}.tty"), null, overrides);

            if (request.Conversation)
                result.Visibility = PreviewVisibility.Read(body.Model, male, body.Source.Slot, bodyVariant);

            Assets.CharacterDependencies.Track(outfitEntry?.Dependencies);

            // During a swap the live texture cache already owns the archive layers it has used.
            if (savedOutfit is null && !request.BodyOnly && !male && bodyVariant is (int)EncounterMotion.BodyVariant.ReducedDressed or (int)EncounterMotion.BodyVariant.ReducedUnderwear)
                result.Textures.PrepareBody(body.Model, fields, overrides, cancellation);

            if (!male && bodyKey.Variant != 0)
            {
                if (savedOutfit is not null)
                {
                    result.Skirt = savedOutfit.Skirt;
                }
                else if (transfer is not null && ReferenceEquals(body, transfer.Body))
                {
                    result.Skirt = transfer.Skirt;
                }
                else
                {
                    XxModel? reusable = request.BodyOnly && outfitEntry?.Dependencies is null ? previous?.Skirt : null;
                    result.Skirt = ReadSkirtModel(body.Source.Slot, figure, overrides, reusable);

                    if (result.Skirt is not null && !ReferenceEquals(result.Skirt, reusable))
                        campus?.Share(result.Skirt);
                }
            }

            Assets.CharacterDependencies.Track(null);

            if (!male && !request.Conversation)
            {
                cancellation.ThrowIfCancellationRequested();
                result.Blood = request.Blood ?? ReadBloodOverlay(height, overrides);
            }

            bool prepareSkirt = result.Skirt is not null && request.Replacement?.HideSkirt != true && savedOutfit?.Meshes.ContainsKey(result.Skirt) != true;

            if (savedBase is null || savedOutfit is null || result.Blood is not null || prepareSkirt)
            {
                var bodyBones = new HashSet<string>(StringComparer.Ordinal);
                AddBoneNames(skeleton.Root, bodyBones);
                result.PrepareModel(body.Model, bodyBones, cancellation);

                if (result.Blood is { } blood)
                {
                    if (request.BodyOnly)
                        result.PrepareSelection(blood.Model, bodyBones, blood.Frames, cancellation);
                    else
                        result.PrepareModel(blood.Model, bodyBones, cancellation);
                }

                if (request.Replacement is { } replacement)
                {
                    result.LegSelection ??= new CharacterLegSelection(legs.Root, male);
                    var choice = LegChoice.Resolve(outfit ?? buildAppearance.ReadOutfit(member), request.Outdoor, replacement);
                    HashSet<string>? selected = result.LegSelection.Frames(choice.Socks, choice.Shoes) ?? result.LegSelection.Frames(0, 0);
                    result.PrepareSelection(legs, bodyBones, selected, cancellation);
                }
                else if (savedBase is null || prepareSkirt)
                {
                    result.PrepareModel(legs, bodyBones, cancellation);
                }

                if (prepareSkirt)
                    result.PrepareModel(result.Skirt!, bodyBones, cancellation);
            }

            Assets.CharacterDependencies.Track(baseEntry?.Dependencies);

            if (previous?.Resume is null && !request.BodyOnly)
            {
                if ((previous?.MorphedFace ?? cached?.Morph) is { } morphed)
                {
                    result.MorphedFace = morphed;
                }
                else
                {
                    XxFrame faceRoot = CloneFace(Attachment(face, prefix + "_N_kao"));
                    byte[]? faceMotion = ReadModelBytes(Maker, Path.ChangeExtension(faceName, ".xa"), "jg2e01_", overrides);
                    byte[]? faceEdit = Assets.Instance.ReadMember(Maker, male ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa");
                    CharacterAppearanceMotion.FacePose facePose = CharacterAppearanceMotion.ApplyFace(Frames(faceRoot), faceMotion, faceEdit, fields, null, prepareAnimation: true);
                    result.MorphedFace = new PreparedFace(faceRoot, facePose, faceMotion, facePose.Motion);
                }

                if (campus is null)
                {
                    Assets.CharacterDependencies.Track(null);
                    result.Gaze = ReadGaze(faceName, male, overrides);
                    Assets.CharacterDependencies.Track(baseEntry?.Dependencies);
                }

                if (cached is null)
                    result.PrepareModel(face, new HashSet<string>(StringComparer.Ordinal), cancellation, result.MorphedFace.Root);

                result.Tongue = previous?.Tongue ?? cached?.Tongue;

                if (previous is null && cached is null)
                {
                    string tongueName = TongueModelName(prefix, fields[CardFaceSlotOffset]);

                    if (ReadModelAsset(Maker, tongueName, "jg2e01_", overrides) is { } tongueFile)
                        result.Tongue = ParseModelAsset(tongueName, tongueFile, overrides);
                }

                if (result.Tongue is not null && cached is null)
                    result.PrepareModel(result.Tongue, new HashSet<string>(StringComparer.Ordinal), cancellation, Attachment(result.Tongue, prefix + "_N_sita"));

                if (cached is null)
                    for (var part = 0; part < HairPartCount; part++)
                    {
                        result.ReadHairPart(HairKey.FromCard(fields, part), overrides, previous, cancellation);

                        if (overrides is not null)
                            foreach (AauExtraHair extra in overrides.ExtraHair(part))
                                result.ReadHairPart(HairKey.FromPiece(part, extra), overrides, previous, cancellation);
                    }

                result.Glasses = previous?.Glasses ?? cached?.Glasses;

                if (previous is null && cached is null && fields[OriginalCardFields.Glasses] is var glassesSlot && glassesSlot != 0)
                {
                    string glassesName = FormattableString.Invariant($"AS00_3{glassesSlot - 1}_00_00.xx");

                    if (ReadModelAsset(Maker, glassesName, "jg2e01_", overrides) is { } glassesFile)
                        result.Glasses = ParseModelAsset(glassesName, glassesFile, overrides);
                }

                if (result.Glasses is not null && cached is null)
                    result._textureSources.Add(result.Glasses);
            }

            cancellation.ThrowIfCancellationRequested();

            if (request.Conversation)
            {
                result.LegSelection ??= new CharacterLegSelection(legs.Root, male);
                cancellation.ThrowIfCancellationRequested();
            }

            bool capture = baseEntry?.Dependencies is not null || outfitEntry?.Dependencies is not null;

            if (!capture)
                preparation?.Publish(result);

            try
            {
                if (prepareGarments && previous is null && savedBase is null)
                {
                    var source = new SkinSource(ReadAppearanceColor(fields, OriginalCardFields.SkinColor), fields[OriginalCardFields.TanType], fields[OriginalCardFields.TanOpacity] * PercentReciprocal, OriginalSkinTextures.Read(male, overrides), overrides);
                    result.Textures.PrepareSkin(result, source, fields[CardFaceSlotOffset], cancellation);
                }

                Assets.CharacterDependencies.Track(outfitEntry?.Dependencies);

                if (prepareGarments && outfit is not null && savedOutfit is null)
                    result.Textures.PrepareGarments(result, outfit, overrides, cancellation);

                Assets.CharacterDependencies.Track(null);

                foreach (XxModel model in result._textureSources)
                    result.Textures.Prepare(model, cancellation);

                if (capture)
                {
                    cancellation.ThrowIfCancellationRequested();
                    baseEntry?.Schedule(result, false);
                    outfitEntry?.Schedule(result, true);
                    preparation?.Publish(result);
                }
            }
            catch
            {
                result.Textures.Clear();

                throw;
            }
            finally
            {
                result._textureSources.Clear();
            }

            return result;
        }

        private void Restore(CharacterSnapshot? snapshot)
        {
            if (snapshot is null)
                return;

            foreach (KeyValuePair<XxModel, Dictionary<XxFrame, PreparedFrame>> pair in snapshot.Meshes)
                _meshes.Add(pair.Key, pair.Value);

            snapshot.Textures.Apply(Textures);
        }

        internal static XxFrame CloneFace(XxFrame frame)
        {
            var surfaces = (XxSurface[])frame.Surfaces.Clone();

            if (surfaces.Length > 0)
                surfaces[0] = surfaces[0] with
                {
                    Vertices = (XxVertex[])surfaces[0].Vertices.Clone()
                };

            XxFrame clone = frame with
            {
                Surfaces = surfaces,
                Children = Array.ConvertAll(frame.Children, CloneFace)
            };

            if (AauSliderTransform.ForFrame(frame) is { } slider)
                AauSliderTransform.BindFrame(clone, slider);

            return clone;
        }

        private void ReadHairPart(HairKey key, CardModelOverrides? overrides, PreparedEncounterModels? previous, CancellationToken cancellation)
        {
            if (Hair.ContainsKey(key))
                return;

            cancellation.ThrowIfCancellationRequested();
            HairPart? loaded = previous?.Hair.TryGetValue(key, out HairPart? existing) == true ? existing : ReadHair(key, overrides, resources: request.Campus?.Resources);
            Hair.Add(key, loaded);

            if (loaded is not { } hair)
                return;

            if (previous is null)
                request.Campus?.Resources.Share(hair.Model);

            PrepareModel(hair.Model, new HashSet<string>(StringComparer.Ordinal), cancellation, Attachment(hair.Model, "AS00_N_kami"));
        }

        private void PrepareSelection(XxModel model, HashSet<string> bones, HashSet<string>? selected, CancellationToken cancellation)
        {
            AddBoneNames(model.Root, bones);

            if (_meshes.ContainsKey(model))
                return;

            _meshes.Add(model, PrepareSkinnedSurfaces(model.Root, bones, cancellation, new SurfaceSources(null, null, null, selected)));
        }

        private void PrepareModel(XxModel model, HashSet<string> bones, CancellationToken cancellation, XxFrame? root = null)
        {
            root ??= model.Root;
            AddBoneNames(root, bones);

            if (_meshes.ContainsKey(model))
                return;

            Dictionary<string, XxVertex[]>? blink = ReferenceEquals(root, MorphedFace?.Root) ? MorphedFace?.Pose.Blink : null;
            PreviewVisibility? visibility = ReferenceEquals(Visibility?.Body, model) ? Visibility : null;
            _meshes.Add(model, PrepareSkinnedSurfaces(root, bones, cancellation, new SurfaceSources(blink, Rendered, visibility)));
            _textureSources.Add(model);
        }

        internal Dictionary<XxFrame, PreparedFrame>? Meshes(XxModel model) => _meshes.GetValueOrDefault(model);

        internal static PreparedEncounterModels? TryRead(EncounterModelRequest request, CancellationToken cancellation, PreparingCharacter? preparation, bool prepareGarments)
        {
            try
            {
                return Read(request, cancellation, preparation, prepareGarments);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException or UnauthorizedAccessException)
            {
                return null;
            }
            finally
            {
                Assets.CharacterDependencies.Track(null);
            }
        }

        internal void ReleasePreparedBuffers()
        {
            _meshes.Clear();
            Textures.Clear();
        }
    }

    internal sealed class PreparingCharacter
    {
        private volatile PreparedEncounterModels? _readyModels;

        internal PreparingCharacter(PreparedEncounterModels models)
        {
            _readyModels = models;
            Completion = Task.CompletedTask;
        }

        internal PreparingCharacter(Assets assets, EncounterModelRequest request, CancellationToken cancellation, bool prepareGarments = false)
        {
            _readyModels = request.BodyOnly ? null : request.Partner;
            Completion = assets.PrepareInBackground(Read, cancellation);

            PreparedEncounterModels? Read(CancellationToken stop) => PreparedEncounterModels.TryRead(request, stop, this, prepareGarments);
        }

        internal PreparedEncounterModels? ReadyModels => _readyModels;
        internal Task Completion { get; }

        internal void Publish(PreparedEncounterModels models)
        {
            _readyModels = models;
        }
    }

    internal sealed record CampusPreparation(CampusResources Resources, WardrobeOutfit Outfit, BodyModelKey Key, CardModelOverrides? Overrides);

    internal readonly record struct EncounterModelRequest(RosterMember Member, AauMemberAppearance? Style, WardrobeSlot Wardrobe, int BodyVariant)
    {
        internal CampusPreparation? Campus { get; init; }
        internal bool Conversation { get; init; }
        internal EncounterOutfit? Replacement { get; init; }
        internal BloodOverlay? Blood { get; init; }
        internal bool Outdoor { get; init; }
        internal bool BodyOnly => Replacement.HasValue;
        internal PreparedEncounterModels? Partner { get; init; }

        internal EncounterModelRequest WithPartner(PreparedEncounterModels? partner)
        {
            if (partner is null || !partner.Matches(Member, Style))
                return this;

            return this with
            {
                Partner = partner
            };
        }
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
    internal sealed record BloodOverlay(XxModel Model, HashSet<string> Frames);

    internal sealed record PreparedBody(BodyModelKey Key, BodyAsset Source, XxModel Model);
    internal sealed record PreparedFace(XxFrame Root, CharacterAppearanceMotion.FacePose Pose, byte[]? Expression, CharacterFaceAnimation.Motion? Animation);

    internal readonly record struct PatternKey(int Slot, bool Skirt, WardrobePattern Style);

    internal sealed partial class PreparedTextures
    {
        private const int SharedLimit = 4096;
        private const int MaximumBytes = 16 * 1024 * 1024;
        private static readonly Lock SharedGate = new();
        private static readonly Dictionary<EmbeddedTexture, WeakReference<TextureData>> Shared = [];
        private readonly Lock _gate = new();
        private readonly Dictionary<byte[], TextureData> _textures = new(ReferenceEqualityComparer.Instance);
        private Dictionary<string, TextureData>? _bodyTextures;
        private int _bytes;
        private bool _closed;
        private Dictionary<ArchiveTextureKey, TextureData>? _garments;
        private Dictionary<PatternKey, TextureData>? _patterns;
        private Dictionary<string, PreparedSkin>? _skin;

        internal void PrepareSkin(PreparedEncounterModels models, SkinSource source, int faceSlot, CancellationToken cancellation)
        {
            PreparedBody body = models.Body!;
            int height = body.Key.Male ? body.Key.Height : 0;
            Prepare(body.Model);
            Prepare(models.Face);
            Prepare(models.Legs);

            void Prepare(XxModel model)
            {
                foreach (XxMaterial material in model.Materials)
                {
                    if (_bytes >= MaximumBytes)
                        return;

                    cancellation.ThrowIfCancellationRequested();
                    int separator = material.Name.IndexOf("_M_", StringComparison.Ordinal);
                    string part = separator >= 0 ? material.Name[(separator + 3)..] : material.Name;

                    if (part is "tikubi_00" or "Kmoza_00" || _skin?.ContainsKey(part) == true)
                        continue;

                    if (source.Table.Texture(part, part == "kao" ? faceSlot : height, 0, 0) is not { } name)
                        continue;

                    if (Appearance.ComposeSkinTexture(name, part, source) is not { } image)
                        continue;

                    long size = image.GetDataSize();

                    lock (_gate)
                    {
                        if (_closed || size > MaximumBytes - _bytes)
                        {
                            image.Dispose();

                            if (_closed)
                                return;

                            continue;
                        }

                        (_skin ??= new Dictionary<string, PreparedSkin>(StringComparer.OrdinalIgnoreCase)).Add(part, new PreparedSkin(name, image, (int)size));
                        _bytes += (int)size;
                    }
                }
            }
        }

        internal PreparedSkin? FindSkin(string part, string name)
        {
            lock (_gate)
            {
                return _skin?.TryGetValue(part, out PreparedSkin? skin) == true && skin.Name == name ? skin : null;
            }
        }

        internal Image? OpenSkin(PreparedSkin skin)
        {
            if (skin.Pixels is { } pixels)
                lock (_gate)
                {
                    // Clear may dispose the original between lookup and upload.
                    if (!_closed)
                        return (Image)pixels.Duplicate();
                }

            return skin.Cached?.Open();
        }

        internal void PrepareGarments(PreparedEncounterModels models, WardrobeOutfit outfit, CardModelOverrides? overrides, CancellationToken cancellation)
        {
            PreparedBody body = models.Body!;
            string prefix = body.Key.Male ? "s00" : "a00";
            var channels = 0;
            Prepare(body.Model);
            Prepare(models.Legs);

            if (models.Skirt is not null)
                Prepare(models.Skirt);

            void Prepare(XxModel model)
            {
                foreach (XxMaterial material in model.Materials)
                {
                    if (_bytes >= MaximumBytes)
                        return;

                    cancellation.ThrowIfCancellationRequested();
                    int separator = material.Name.IndexOf("_M_", StringComparison.Ordinal);
                    ReadOnlySpan<char> part = material.Name.AsSpan(separator < 0 ? 0 : separator + 3);
                    int channel = OutfitColor(part);

                    if (channel < 0 || channel >= (int)GarmentPart.IndoorShoes || (channels & (1 << channel)) != 0)
                        continue;

                    channels |= 1 << channel;

                    if (!body.Key.Male && part is "Lo_00" or "sitagi_00")
                    {
                        bool skirt = part.SequenceEqual("Lo_00");

                        if (PreparePattern(new PatternKey(body.Source.Slot, skirt, skirt ? outfit.SkirtPattern : outfit.UnderwearPattern)))
                            continue;
                    }

                    string decal = Appearance.GarmentDecal(channel, body.Source.Slot, body.Key.Male ? null : outfit.Socks, outfit.IndoorShoes);

                    if (decal.Length == 0)
                        continue;

                    var key = new ArchiveTextureKey(ClothingTextures, $"{prefix}_{decal}.tga", Palette.Garment, ReadWardrobeColor(outfit.Palette[channel]));

                    if (Appearance.ReadTextureFile(key.Pack, key.Name, overrides) is not { } file)
                        continue;

                    using Image? image = CharacterTextureFormat.DecodeImage(file);

                    if (image is null || image.IsEmpty() || image.GetDataSize() > MaximumBytes - _bytes)
                        continue;

                    Appearance.Compose(image, key.Palette, key.Tint);
                    image.GenerateMipmaps();

                    if (image.GetDataSize() > MaximumBytes - _bytes)
                        continue;

                    var texture = new TextureData(key.Name, image.GetSize(), image.GetFormat(), image.HasMipmaps(), image.GetData());

                    lock (_gate)
                    {
                        if (_closed)
                            return;

                        (_garments ??= []).Add(key, texture);
                        _bytes += texture.Pixels.Length;
                    }
                }
            }
        }

        private bool PreparePattern(PatternKey key)
        {
            WardrobePattern style = key.Style;

            if (style.Id is <= 0 or > Appearance.MaximumPatternId || Assets.Instance.ReadClothingPattern(key.Slot, style.Id, key.Skirt) is not { } file)
                return false;

            using Image? image = CharacterTextureFormat.DecodeImage(file);

            if (image is null || image.HasMipmaps() || (long)image.GetWidth() * image.GetHeight() * RgbaBytes > MaximumBytes - _bytes)
                return false;

            byte[] pixels = Appearance.PatternPixels(image, style.Hue, style.Lightness, false);
            var texture = new TextureData(file.Name, image.GetSize(), Image.Format.Rgba8, false, pixels);

            lock (_gate)
            {
                if (_closed)
                    return false;

                (_patterns ??= []).Add(key, texture);
                _bytes += pixels.Length;
            }

            return true;
        }

        internal Image? OpenPattern(PatternKey key)
        {
            TextureData? texture;

            lock (_gate)
            {
                texture = _patterns?.GetValueOrDefault(key);
            }

            return texture?.Open();
        }

        internal TextureData? Garment(string name, Color tint)
        {
            lock (_gate)
            {
                return _garments?.GetValueOrDefault(new ArchiveTextureKey(ClothingTextures, name, Palette.Garment, tint));
            }
        }

        internal void PrepareBody(XxModel model, ReadOnlySpan<byte> fields, CardModelOverrides? overrides, CancellationToken cancellation)
        {
            // Only resolve the archive layers used by the incoming model. Tinted layers need the live palette.
            foreach (XxMaterial material in model.Materials)
            {
                if (_bytes >= MaximumBytes)
                    return;

                cancellation.ThrowIfCancellationRequested();
                int separator = material.Name.IndexOf("_M_", StringComparison.Ordinal);
                ReadOnlySpan<char> part = material.Name.AsSpan(separator < 0 ? 0 : separator + 3);

                string? name = part switch
                {
                    "tikubi_00" => OriginalSkinTextures.Read(false, overrides).Texture("tikubi_00", 0, fields[OriginalCardFields.NippleType], fields[OriginalCardFields.NippleColor]),
                    "Kmoza_00" => BodyHairName("a00", fields[OriginalCardFields.PubicShape]),
                    "Smoza_00" when material.Texture.StartsWith("AS00_03_00_", StringComparison.OrdinalIgnoreCase) => MosaicStem(fields[CardMosaicOffset]) + "_00.tga",
                    _ => null
                };

                if (string.IsNullOrEmpty(name) || _bodyTextures?.ContainsKey(name) == true || Appearance.ReadTextureFile(MakerTextures, name, overrides) is not { } file)
                    continue;

                if (Decode(file.Name, file.Bytes, MaximumBytes - _bytes) is not { } texture)
                    continue;

                _bodyTextures ??= new Dictionary<string, TextureData>(StringComparer.Ordinal);
                _bodyTextures.Add(name, texture);
                _bytes += texture.Pixels.Length;
            }
        }

        internal TextureData? BodyTexture(string name) => _bodyTextures?.GetValueOrDefault(name);

        internal void Prepare(XxModel model, CancellationToken cancellation)
        {
            foreach (XxMaterial material in model.Materials)
            {
                cancellation.ThrowIfCancellationRequested();
                string name = material.Texture;

                if (string.IsNullOrEmpty(name) || !model.Textures.TryGetValue(name, out byte[]? bytes))
                    continue;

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
            var key = EmbeddedTexture.Identify(name, bytes, true);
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
                    return ready.Pixels.Length <= remaining ? ready : null;

                using Image? image = CharacterTextureFormat.DecodeImage(name, bytes, true);

                if (image is null || image.IsEmpty() || image.GetDataSize() > remaining)
                    return null;

                image.FixAlphaEdges();
                image.GenerateMipmaps();

                if (image.GetDataSize() > remaining)
                    return null;

                var texture = new TextureData(name, image.GetSize(), image.GetFormat(), image.HasMipmaps(), image.GetData())
                {
                    Identity = key
                };

                slot.SetTarget(texture);

                return texture;
            }
        }

        internal EmbeddedTexture? Identity(string name, byte[] source)
        {
            lock (_gate)
            {
                if (_textures.TryGetValue(source, out TextureData? texture) && name.Equals(texture.Name, StringComparison.OrdinalIgnoreCase))
                    return texture.Identity with
                    {
                        NormalizeDds = false
                    };

                return null;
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

            return texture.Open();
        }

        internal void Clear()
        {
            lock (_gate)
            {
                _closed = true;
                _bodyTextures = null;

                if (_skin is not null)
                {
                    foreach (PreparedSkin skin in _skin.Values)
                        skin.Pixels?.Dispose();

                    _skin = null;
                }

                _garments = null;
                _patterns = null;
                _textures.Clear();
            }
        }

        internal sealed record PreparedSkin(string Name, Image? Pixels, int ByteCount)
        {
            internal TextureData? Cached { get; set; }
        }

        internal sealed record TextureData(string Name, Vector2I Size, Image.Format Format, bool Mipmaps, byte[] Pixels)
        {
            internal EmbeddedTexture Identity { get; set; }

            internal void PrepareIdentity()
            {
                if (Identity.Name is null)
                    Identity = EmbeddedTexture.Identify($"{Size.X}/{Size.Y}/{(int)Format}/{Mipmaps}", Pixels, false);
            }

            internal CampusResources.TextureSource CampusKey(Palette palette, Color tint)
            {
                PrepareIdentity();

                return new CampusResources.TextureSource(Name, Identity, palette, tint);
            }

            internal Image Open() => Image.CreateFromData(Size.X, Size.Y, Mipmaps, Format, Pixels);
        }
    }
}