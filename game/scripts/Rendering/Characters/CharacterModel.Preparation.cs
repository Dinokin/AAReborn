using System.Runtime.InteropServices;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Storage.Cache;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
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

    private static BloodOverlay ReadBloodOverlay(int height, CardModelOverrides? overrides)
    {
        XxModel model = ReadModel(FormattableString.Invariant($"A00_00_{height:D2}_00.xx"), overrides);

        return new BloodOverlay(model, CharacterBodyVisibility.BloodFrames(model.Root));
    }

    internal sealed record PreparedGaze(CharacterConversationGaze? Controller, OriginalGazeRouting? Routing, CharacterGazeFormat.LookTargets EyeTargets, CharacterGazeFormat.LookTargets NeckTargets);

    private readonly record struct SurfaceSources(Dictionary<string, XxVertex[]>? Blink, RenderedMeshes? Rendered, PreviewVisibility? Visibility, HashSet<string>? Selected = null);

    internal sealed class PreparedEncounterModels(EncounterModelRequest request, XxModel skeleton, XxModel legs, XxModel face)
    {
        private readonly Dictionary<XxModel, Dictionary<XxFrame, PreparedFrame>> _meshes = new(ReferenceEqualityComparer.Instance);
        private readonly List<XxModel> _textureSources = [];
        internal Assets.CharacterFiles? LooseFiles;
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
        internal HashSet<string>? ActiveSkinParts => request.ActiveSkinParts;

        internal bool IsFor(RosterMember member) => ReferenceEquals(request.Member, member);

        internal bool Matches(RosterMember currentMember, AauMemberAppearance? currentStyle) => IsFor(currentMember) && ReferenceEquals(request.Style, currentStyle) && (SharedTextures is null || SharedTextures.Matches(currentStyle?.NativeCard ?? currentMember.NativeCard, currentStyle));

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
            XxModel face = previous?.Face ?? cached?.Face ?? ParseModelAsset(faceName, ReadModelAsset(Maker, faceName, "jg2e01_", overrides), overrides);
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

            // A replacement can expose archive layers the dressed actor never loaded.
            if (savedOutfit is null && !male && bodyVariant is (int)ClothingPreviewState.PartlyUndressed or (int)ClothingPreviewState.ReducedUnderwear)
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
                // A cached base can lack skin parts exposed by a different outfit.
                if (prepareGarments && (request.ActiveSkinParts is not null || (previous is null && (savedBase is null || savedOutfit is null))))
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

                cancellation.ThrowIfCancellationRequested();
            }
            catch (Exception error)
            {
                // The encounter cancels remaining work after taking the published buffers. Build releases them.
                if (error is not OperationCanceledException || !ReferenceEquals(preparation?.ClaimedModels, result))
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
            LooseFiles = null;
            _meshes.Clear();
            Textures.Clear();
        }
    }

    internal sealed class PreparingCharacter
    {
        private readonly PreparedEncounterModels? _fallback;
        internal volatile PreparedEncounterModels? ClaimedModels;
        private volatile PreparedEncounterModels? _published;

        internal PreparingCharacter(PreparedEncounterModels models)
        {
            _fallback = models;
            Completion = Task.CompletedTask;
        }

        internal PreparingCharacter(Assets assets, EncounterModelRequest request, CancellationToken cancellation, bool prepareGarments = false)
        {
            _fallback = request.BodyOnly ? null : request.Partner;
            Completion = assets.PrepareInBackground(Read, cancellation);

            PreparedEncounterModels? Read(CancellationToken stop) => PreparedEncounterModels.TryRead(request, stop, this, prepareGarments);
        }

        internal PreparedEncounterModels? ReadyModels => _published ?? _fallback;
        internal Task Completion { get; }

        internal PreparedEncounterModels? TakeReadyModels()
        {
            PreparedEncounterModels? models = _published;
            ClaimedModels = models;

            return models ?? _fallback;
        }

        internal void Publish(PreparedEncounterModels models)
        {
            models.LooseFiles = Assets.ShareCharacterFiles();
            _published = models;
        }

        internal void ReleaseUnclaimedBuffers()
        {
            if (ClaimedModels is not null)
                return;

            // Publication can precede the final texture reads. Let the producer finish before clearing its buffers.
            if (Completion.IsCompleted)
                ReleasePublishedBuffers();
            else
                _ = Completion.ContinueWith(static (_, state) => ((PreparingCharacter)state!).ReleasePublishedBuffers(), this, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        internal void ReleasePublishedBuffers()
        {
            // A borrowed actor remains live even if the encounter never reaches its builder.
            _published?.ReleasePreparedBuffers();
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
        internal HashSet<string>? ActiveSkinParts { get; init; }

        internal EncounterModelRequest WithPartner(PreparedEncounterModels? partner)
        {
            if (partner is null || !partner.Matches(Member, Style))
                return this;

            // The live skin dictionary can change while the replacement is loading.
            return this with
            {
                Partner = partner,
                ActiveSkinParts = BodyOnly && partner.SharedTextures?.Skin is { } skin ? new HashSet<string>(skin.Keys, skin.Comparer) : null
            };
        }
    }

    internal sealed record PreparedFrame(Dictionary<int, int> Slots, Dictionary<XxVertex[], SurfaceArrays> Surfaces);
    internal sealed record BloodOverlay(XxModel Model, HashSet<string> Frames);

    internal sealed record PreparedBody(BodyModelKey Key, BodyAsset Source, XxModel Model);
    internal sealed record PreparedFace(XxFrame Root, CharacterAppearanceMotion.FacePose Pose, byte[]? Expression, CharacterFaceAnimation.Motion? Animation);
}