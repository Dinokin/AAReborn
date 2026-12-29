using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Rendering.Characters.Shared.Face;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Rendering.Characters.Shared.Native;
using AAReborn.Rendering.Characters.Shared.Physics;
using AAReborn.Storage.Cache;
using Godot;
using Array = System.Array;
using CharacterDisplaySettings = AAReborn.Rendering.Characters.Shared.Materials.CharacterDisplaySettings;
using CharacterLighting = AAReborn.Rendering.Characters.Shared.Materials.CharacterLighting;
using CharacterMosaicAnimation = AAReborn.Rendering.Characters.Shared.Materials.CharacterMosaicAnimation;
using CharacterPhysics = AAReborn.Rendering.Characters.Shared.Physics.CharacterPhysics;
using CharacterShadows = AAReborn.Rendering.Characters.Shared.Materials.CharacterShadows;
using CharacterSkinLiquidTextures = AAReborn.Rendering.Characters.Shared.Materials.CharacterSkinLiquidTextures;
using EncounterClothing = AAReborn.Rendering.Characters.HighDetail.Encounter.EncounterClothing;
using JoltGarment = AAReborn.Rendering.Characters.Shared.Physics.JoltGarment;
using TtyBody = AAReborn.Rendering.Characters.Shared.Physics.TtyBody;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    private const int HairPartCount = 4;
    private const int CardFaceSlotOffset = OriginalCardFields.Face;
    private const string GlassesAnchorName = "AS00_N_megane";

    public static BuildResult Build(
        RosterMember member, int useCase, bool outdoorShoes, WardrobePreviewMode wardrobeMode, int? conversationClip, EncounterBinding? encounter = null, Action<Action<float, float, double>>? bindFaceAnimation = null, Action<Action<Func<int, Vector3?>?>>? bindGazeTarget = null, CharacterLightingBinding? lighting = null, Action<Action<byte[], AauTanEdits>>? bindPalette = null, EncounterOutfit? previewOutfit = null, PreviewBinding? previewBinding = null, CardRenderPose? cardPose = null,
        ConversationPresentation conversation = default, PreparedEncounterModels? preparedModels = null)
    {
        bool catalog = wardrobeMode == WardrobePreviewMode.Catalog;
        WardrobeActions? wardrobeActions = null;
        Action<int, CharacterFaceExpression?>? changeConversationPose = null;
        CharacterAppearanceState appearanceState = conversation.Appearance ?? new CharacterAppearanceState((WardrobeSlot)useCase, ClothingPreviewState.Dressed);
        AauMemberAppearance? style = appearanceState.ResolveStyle(member);
        CampusResources? resources = previewBinding?.CampusResources;
        bool campus = resources is not null;
        WardrobeOutfit[]? wardrobe = !campus && encounter is null && wardrobeMode != WardrobePreviewMode.ReadOnly ? member.Wardrobe : null;

        // Each build owns its texture dictionaries, even if two outfit requests overlap.
        if (resources is not null && preparedModels is null)
            resources.WardrobeSources.Remove(member, out preparedModels);

        PreparedEncounterModels? prepared = preparedModels is { } candidate && candidate.Matches(member, style) ? candidate : null;
        using var assetContext = new Assets.CharacterAssetContext(member, prepared is null ? null : Interlocked.Exchange(ref prepared.LooseFiles, null));
        byte[] card = style?.NativeCard ?? member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        bool conversationPartner = conversationClip.HasValue && conversation.Clothing.HasValue;
        EncounterTextures? sharedTextures = encounter?.Textures ?? (conversationPartner || campus ? prepared?.SharedTextures ?? new EncounterTextures() : null);
        bool transfer = conversationPartner || encounter is { BodyOnly: false };

        if (transfer && prepared?.Resume is { } resume)
            return resume(new SceneChange(appearanceState, outdoorShoes, conversationClip, conversation, encounter, lighting, bindFaceAnimation, bindGazeTarget, prepared));

        sharedTextures?.Bind(card, style);
        int cardFieldsOffset = RosterCard.PreviewLength(card);
        Span<byte> appearance = card.AsSpan(cardFieldsOffset);
        var overrides = CardModelOverrides.FromMember(member, style);

        if (bindPalette is not null)
            overrides ??= new CardModelOverrides();

        bool photoPosing = previewBinding.HasValue;
        bool staged = wardrobeMode == WardrobePreviewMode.Poser;
        Action<Func<byte[], RosterMember, bool>, Action>? bindShape = previewBinding?.BindShape;
        bool liveSliders = bindShape is not null;
        List<CreatorModelTargets>? ruleTargets = liveSliders ? new List<CreatorModelTargets>() : null;

        if (liveSliders)
        {
            overrides ??= new CardModelOverrides();
            overrides.EnableLiveSliders();
        }

        bool male = (style is null ? member.Gender : RosterCard.CardGender(card)) == 0;
        string sex = male ? "S" : "A";
        string prefix = sex + "00";
        int height = RosterCard.ReadCampusBodyVariantField(appearance, !male);
        int figure = RosterCard.ReadCampusFigureField(appearance);
        WardrobeOutfit outfit = previewBinding?.CampusOutfit ?? appearanceState.ReadOutfit(member);
        ConversationClothing? conversationClothing = conversation.Clothing;
        ConversationLiquid? conversationLiquid = conversation.Liquid;
        int slot = outfit.Style;
        int originalOutfitSlot = slot;
        int faceSlot = appearance[CardFaceSlotOffset];

        BodyModelKey SelectBody(int variant, bool preview)
        {
            // Campus and Creator use the patched outfit model for the naked state.
            if (variant == (int)ClothingPreviewState.Naked && preview)
                return new BodyModelKey(prefix, height, male ? NakedMaleOutfitSlot : NakedFemaleOutfitSlot, (int)ClothingPreviewState.Dressed);

            return new BodyModelKey(prefix, height, variant == (int)ClothingPreviewState.Naked ? 0 : outfit.Style, variant);
        }

        PreparedEncounterModels? PrepareCampus(BodyModelKey key, PreparedEncounterModels? previous, EncounterOutfit? replacement)
        {
            var request = new EncounterModelRequest(member, style, appearanceState.Outfit, key.Variant)
            {
                Conversation = true,
                Campus = new CampusPreparation(resources!, outfit, key, overrides),
                Partner = previous,
                Replacement = replacement,
                Outdoor = outdoorShoes
            };

            return PreparedEncounterModels.TryRead(request, CancellationToken.None, null, true);
        }

        if (resources is not null && DiskCache.Generation >= 0)
        {
            BodyModelKey requested = SelectBody(previewOutfit?.BodyVariant ?? (int)ClothingPreviewState.Dressed, true);

            if (prepared?.Body?.Key != requested)
                prepared = PrepareCampus(requested, prepared, null) ?? prepared;
        }

        XxModel skeleton = prepared?.Skeleton ?? ReadSkeleton(prefix, height, resources, overrides);
        // Changing the fitting pose can still reuse matching skin textures from the outgoing body.
        EncounterClothing? previousFit = encounter is { Refit: false } ? encounter.Replacing : null;
        Dictionary<string, Transform3D>? restPose = previousFit?.RestPose;

        Dictionary<string, Transform3D> RestPose()
        {
            if (restPose is not null)
                return restPose;

            restPose = new Dictionary<string, Transform3D>(StringComparer.Ordinal);

            foreach (XxFrame frame in Frames(skeleton.Root))
                restPose.TryAdd(frame.Name, frame.Transform);

            return restPose;
        }

        byte[]? ReadDialoguePoses()
        {
            string name = FormattableString.Invariant($"H{sex}K00_00_{height:D2}_00.xa");

            return ReadModelBytes(Clothing, name, null, overrides);
        }

        byte[]? dialoguePoses = conversationClip.HasValue ? ReadDialoguePoses() : null;
        FormattableString previewMotionNameFormat = $"H{sex}E00_00_{height:D2}_00.xa";
        string poseName = FormattableString.Invariant(previewMotionNameFormat);
        byte[]? poseBytes = encounter is null && (dialoguePoses is null || wardrobe is not null || liveSliders) ? ReadModelBytes(Maker, poseName, null, overrides) : null;
        int lastEditorPoseNumber = photoPosing && !campus && poseBytes is not null ? XaAnimation.LastAuthoredClip(poseBytes) : 0;
        int editorClip = previewBinding is { PoseNumber: var poseNumber } && poseNumber <= lastEditorPoseNumber ? poseNumber : 0;

        OriginalPersonality? personality = Assets.Instance.Personalities.Find(member.Personality);
        int chest = appearance[OriginalCardFields.ChestSize];
        RibbonFit? ribbons = !male && figure < FigureCount ? RibbonFit.Create(figure, appearance) : null;
        int waist = appearance[OriginalCardFields.Waist];
        int openingClip = wardrobeMode == WardrobePreviewMode.Neutral ? WardrobePose.NeutralClip(male) : male && wardrobe is null ? 1 : PreviewClip(personality);
        bool editable = wardrobeMode != WardrobePreviewMode.Neutral && wardrobe is not null && poseBytes is not null;
        int editingClip = male ? 1 : editable ? PreviewClip(personality, true) : openingClip;
        // Build the skeleton, colliders and joint frames in the same pose before physics starts.
        int initialClip = cardPose?.Clip ?? (dialoguePoses is not null && conversationClip is { } clip && XaAnimation.IsClipIndex(clip) ? clip : dialoguePoses is not null ? PreviewClip(personality, conversation: true) : photoPosing ? editorClip : wardrobeMode is WardrobePreviewMode.KeepEditPose or WardrobePreviewMode.Catalog && editable ? WardrobePose.EditClip(male, openingClip, editingClip) : openingClip);
        Dictionary<string, Transform3D> rig = previousFit?.BasePose ?? ReadPreviewRig(initialClip);

        var model = new Node3D
        {
            Name = "CharacterModel"
        };

        model.SetMeta("preview_clip", initialClip);

        if (sharedTextures is not null)
        {
            // A position change stages a separate body while the live actor still owns its meshes.
            RenderedMeshes? previousMeshes = conversationPartner ? prepared?.Rendered : encounter?.PreviousMeshes;

            sharedTextures.Building = new RenderedMeshes
            {
                Model = model,
                Previous = previousMeshes,
                ShareGeometry = previousMeshes is not null
            };
        }

        Dictionary<string, Transform3D> ReadPreviewRig(int clip)
        {
            byte[]? motion = dialoguePoses ?? poseBytes;
            Dictionary<string, Transform3D>? pose = encounter != null ? new Dictionary<string, Transform3D>(encounter.Pose, StringComparer.Ordinal) : motion is null ? null : NativeAnimation.InitialPose(motion, clip);

            if (cardPose is not null && pose is null)
            {
                var missingPoseMessage = $"Missing card animation pose {clip} in {poseName}.";

                throw new InvalidDataException(missingPoseMessage);
            }

            if (!male && figure < FigureCount)
            {
                Dictionary<string, Transform3D> chestAdjustedPose = pose ??= new Dictionary<string, Transform3D>(StringComparer.Ordinal);
                ApplyChestSize(RestPose(), chestAdjustedPose, figure, chest);
                ribbons?.Apply(RestPose(), chestAdjustedPose);
            }

            Dictionary<string, Transform3D> frames = FrameTransforms(skeleton.Root, Transform3D.Identity, pose: pose);
            ApplyWaist(frames, male, figure, waist);

            return frames;
        }

        try
        {
            var physics = new CharacterPhysics
            {
                Name = "CharacterPhysics"
            };

            model.AddChild(physics);

            var bodyRig = new CharacterRig(model, "BodyRig");
            physics.Hair = new JoltHair(bodyRig.Skeleton, liveSliders);
            bodyRig.AddFrames(skeleton.Root, rig);
            ruleTargets?.Add(CreatorModelTargets.Defer(skeleton, bodyRig));
            int baseBoneCount = bodyRig.Skeleton.GetBoneCount();
            bodyRig.SharedBoneCount = baseBoneCount;
            EncounterOutfit? displayOutfit = encounter?.Outfit ?? conversationClothing?.Resolve(outfit) ?? previewOutfit;

            BodyModelKey bodyKey = SelectBody(displayOutfit?.BodyVariant ?? (int)ClothingPreviewState.Dressed, previewOutfit.HasValue);
            int bodyVariant = bodyKey.Variant;
            slot = bodyKey.Slot;
            PreparedBody? preparedBody = prepared?.Body is { } detachedBody && detachedBody.Key == bodyKey ? detachedBody : null;
            BodyAsset bodyAsset = catalog ? default : preparedBody?.Source ?? ReadBodyAsset(bodyKey, overrides);

            if (!catalog)
                slot = bodyAsset.Slot;

            string bodyName = bodyAsset.Name;
            AssetFile? body = bodyAsset.File;
            XxModel bodyModel = catalog ? null! : preparedBody?.Model ?? ParseModelAsset(bodyName, body, overrides);

            bodyAsset = bodyAsset with
            {
                File = null
            };

            XxModel legs = prepared?.Legs ?? ReadModel(FormattableString.Invariant($"{sex}01_00_{height:D2}_00.xx"), overrides);

            // Body replacements keep the live hair colliders and garment simulation.
            bool bodyOnly = encounter is { BodyOnly: true };

            if (!bodyOnly && !catalog && (male || figure < FigureCount))
            {
                physics.Hair.Colliders = prepared?.Colliders ?? ReadPhysics(Maker, FormattableString.Invariant($"{prefix}_00_{(male ? height : figure):D2}_00.bps"), resources, overrides);

                if (!male && encounter is not null)
                    physics.SetLiquidTarget(physics.Hair.Colliders);
            }

            if (!male && figure < FigureCount && prepared is null)
                legs = FitLegs(legs, BodyFigureSuffix(figure), overrides);

            if (!catalog && preparedBody is null)
                bodyModel = FitBodyModel(bodyModel, bodyKey with
                {
                    Slot = slot
                }, new BodyFit(figure, chest, appearance[OriginalCardFields.AreolaSize]), overrides);

            ruleTargets?.Add(CreatorModelTargets.Defer(legs, bodyRig));
            WardrobeSlot activeUseCase = appearanceState.Outfit;

            bool showMouthLiquid = conversationLiquid is { MouthVisible: true };
            CharacterSkinLiquidState? skinLiquidState = staged || encounter is not null ? member.Liquid.Skin : conversationLiquid?.Skin ?? (conversationClip.HasValue ? member.ModuleVisuals.Decals : null);
            int firstBodyNode = model.GetChildCount();
            Appearance bodyColors = null!;
            OutfitBuildContext context = null!;
            OutfitGeometry? geometry;
            XxModel? skirt;
            EncounterClothing? encounterClothing;

            if (!male && !staged && skinLiquidState is not null && !bodyOnly)
            {
                model.TreeEntered += ActivateDecals;
                model.TreeExiting += ReleaseDecals;

                void ActivateDecals()
                {
                    member.ModuleVisuals.ActiveDecals = skinLiquidState;
                }

                void ReleaseDecals()
                {
                    if (member.ModuleVisuals.ActiveDecals == skinLiquidState)
                        member.ModuleVisuals.ActiveDecals = null;
                }
            }

            Appearance BuildAppearance(ReadOnlySpan<byte> fields, Node3D owner, int garmentSlot, EncounterOutfit? display)
            {
                var mosaic = new CharacterMosaicAnimation();
                owner.AddChild(mosaic);

                var palette = new Appearance(fields, outfit, male, height, garmentSlot, overrides, outdoorShoes, wardrobe is not null)
                {
                    EncounterTextures = sharedTextures,
                    Campus = resources,
                    StageLighting = staged,
                    UseCase = activeUseCase,
                    DisplayOutfit = display,
                    MosaicAnimation = mosaic,
                    PredecodedTextures = prepared?.Textures,
                    KeepHiddenMeshes = bindShape is not null,
                    TrackPalette = bindPalette is not null,
                    RuleTargets = ruleTargets,
                    CreatorTextureNames = previewBinding?.TextureNames,
                    IncludeStrapOn = !male && encounter?.IncludeStrapOn == true,
                    KeepMouthLiquid = !male && (staged || encounter is not null || conversationClip.HasValue || showMouthLiquid),
                    KeepLip = photoPosing || cardPose is not null
                };

                if (!male && skinLiquidState is not null)
                {
                    var decals = new CharacterSkinLiquidTextures
                    {
                        Poser = staged
                    };

                    decals.Configure(skinLiquidState, palette.SkinTextures, overrides);
                    owner.AddChild(decals);
                    palette.SkinLiquid = decals;
                }

                return palette;
            }

            bodyRig.Skeleton.AddChild(physics.Secondary);

            if (!male && !bodyOnly)
            {
                physics.Cloth = new JoltGarment
                {
                    Name = "Garment"
                };

                bodyRig.Skeleton.AddChild(physics.Cloth);
            }

            MountOutfit(appearance);

            if (bodyOnly)
            {
                RenderedOutfit? renderedOutfit = sharedTextures?.Building is { } meshes ? new RenderedOutfit(preparedBody ?? new PreparedBody(bodyKey, bodyAsset, bodyModel), skirt, meshes) : null;

                return new BuildResult(model, null, null)
                {
                    Clothing = encounterClothing,
                    Replacement = renderedOutfit
                };
            }

            void FitSprings(ReadOnlySpan<byte> fields, CharacterRig target, TtyBody springs, Appearance palette)
            {
                int variant = palette.DisplayOutfit?.BodyVariant ?? (int)ClothingPreviewState.Dressed;
                bool clothedChest = palette.Style != NakedFemaleOutfitSlot && (encounter is null && conversationClothing is null ? variant != (int)ClothingPreviewState.Naked : (ClothingPreviewState)variant is ClothingPreviewState.Dressed or ClothingPreviewState.Underwear);
                string preset = FormattableString.Invariant($"A00_00_00_{fields[OriginalCardFields.ChestSoftness]:D2}.tty");
                var fit = new CharacterChestFit(RestPose(), figure, clothedChest, fields);
                byte[]? chestPreset = prepared?.ChestPreset ?? ReadModelBytes(Maker, preset, null, overrides);
                byte[]? glutePreset = variant == (int)ClothingPreviewState.Naked ? ReadModelBytes(Maker, "A00_01_00_00.tty", null, overrides) : null;
                springs.Configure(target.Skeleton, new TtyBody.Chest(fit, chestPreset), RestPose(), glutePreset);
            }

            void MountOutfit(ReadOnlySpan<byte> fields, Appearance? previous = null)
            {
                bodyColors = BuildAppearance(fields, model, slot, displayOutfit);
                bodyColors.PreviousSkinLiquid = previous?.SkinLiquid ?? encounter?.Replacing?.SkinLiquid;
                bodyColors.Patterns = encounter is null ? previous?.Patterns : encounter.Patterns ??= previous?.Patterns ?? [];

                context = new OutfitBuildContext
                {
                    Target = new EncounterClothing.Target(model, bodyRig),
                    Poser = staged,
                    Rig = rig,
                    Legs = legs,
                    LegSelection = prepared?.LegSelection ?? new CharacterLegSelection(legs.Root, male),
                    Prefix = prefix,
                    Male = male,
                    Outdoor = outdoorShoes,
                    Height = height,
                    BodyVariant = bodyVariant,
                    InitialClip = initialClip,
                    Conversation = conversationClip.HasValue,
                    Encounter = encounter is not null,
                    EditWardrobe = wardrobe is not null,
                    CampusFootwear = campus,
                    Overrides = overrides,
                    Prepared = prepared,
                    CardFields = wardrobe is not null ? fields.ToArray() : null
                };

                skirt = catalog || male || bodyVariant == 0 ? null : preparedBody is null ? ReadSkirtModel(slot, figure, overrides, prepared?.Skirt) : prepared!.Skirt;

                if (resources is not null)
                {
                    if (preparedBody is null)
                    {
                        resources.Share(bodyModel);

                        if (skirt is not null)
                            resources.Share(skirt);
                    }

                    if (prepared is null)
                        resources.Share(legs);
                }

                geometry = catalog ? null : BuildOutfitGeometry(context, new OutfitSource(outfit, bodyModel, skirt), bodyColors);

                if (encounter is not null && male)
                    SetEncounterAccessoryVisible(model, true, false);

                if (!male && (encounter is not null || staged))
                {
                    BloodOverlay overlay = encounter?.Blood ?? prepared?.Blood ?? ReadBloodOverlay(height, overrides);

                    if (encounter is not null)
                        encounter.Blood = overlay;

                    var bloodMeshes = new List<MeshInstance3D>();
                    AddMeshes(model, overlay.Model, overlay.Model.Root, Transform3D.Identity, bodyColors, ModelVisibility(overlay.Model, overlay.Frames.Contains, overlay.Frames.Contains), rig, skinRig: bodyRig, created: bloodMeshes, preparedMeshes: prepared?.Meshes(overlay.Model));
                    CharacterBodyVisibility.InitializeBlood(bloodMeshes);
                }

                if (!catalog && !male && figure < FigureCount)
                    FitSprings(fields, bodyRig, physics.Secondary, bodyColors);

                physics.Cloth?.SetSkirt(geometry?.SkirtMeshes ?? []);

                bool hasSkirt = geometry?.HasSkirt == true;
                model.SetMeta("encounter_skirt_available", hasSkirt);
                encounterClothing = null;

                if (encounter is not null)
                {
                    encounterClothing = new EncounterClothing
                    {
                        Rig = bodyRig,
                        BaseBoneCount = baseBoneCount,
                        BasePose = rig,
                        RestPose = restPose,
                        SkinLiquid = bodyColors.SkinLiquid,
                        BodyNodes = model.GetChildren().Where(IsReplaceableBodyNode).ToArray(),
                        HasSkirt = hasSkirt,
                        ReadFootwear = ReadEncounterFootwear,
                        BuildLegs = geometry!.BuildLegs!,
                        BuildSkirt = geometry.BuildSkirt!,
                        ReleaseBodyAssets = encounter.BodyOnly ? null : ReleaseOriginalBodyAssets
                    };

                    model.AddChild(encounterClothing);
                    encounterClothing.Initialize(context.Target, encounter.Outfit, physics);
                    encounter.Replacing = null;
                    encounter.PreviousMeshes = null;

                    bool IsReplaceableBodyNode(Node node) => node != bodyRig.Skeleton && node != physics;

                    void ReleaseOriginalBodyAssets()
                    {
                        geometry = null;
                        bodyColors = null!;
                        context = null!;
                        body = null;
                        legs = null!;
                    }
                }

                bodyColors.PreviousSkinLiquid = null;
                context.Prepared = null;
            }

            // A wardrobe change can retire the body's animated textures while the head stays live.
            Appearance colors = encounter is null && !transfer && !campus ? bodyColors : BuildAppearance(appearance, model, slot, displayOutfit);

            if (skeleton.Materials.Length != 0)
                AddMeshes(model, skeleton, skeleton.Root, Transform3D.Identity, colors, ModelVisibility(skeleton, static _ => true), rig, skinRig: bodyRig, skinRigidFrames: true);

            bindPalette?.Invoke((updatedCardFields, tanEdits) =>
            {
                using var paletteAssetContext = new Assets.CharacterAssetContext(member);
                bool tanChanged = overrides!.TanEdits != tanEdits;
                overrides.TanEdits = tanEdits;
                colors.RefreshPalette(updatedCardFields, tanChanged, model);

                if (context.CardFields is not null)
                    context.CardFields = SnapshotFields(context.CardFields, updatedCardFields);

                if (geometry?.LegChoices is { } choices)
                    foreach (EditableLegs choice in choices.Values)
                    {
                        if (ReferenceEquals(choice, geometry.VisibleLegs))
                        {
                            choice.Colors.RefreshPalette(updatedCardFields, tanChanged, model);
                        }
                        else
                        {
                            choice.PalettePending = true;
                            choice.TanPending |= tanChanged;
                        }
                    }
            });

            if (!catalog && wardrobe is not null)
                wardrobeActions = new WardrobeActions(UpdateWardrobePart, SelectLegs, SelectSkirt);

            if (!rig.TryGetValue("a01_J_Neck_03", out Transform3D head))
                throw new InvalidDataException("Character skeleton is missing its head attachment.");

            int headAttachmentStart = model.GetChildCount();

            head = NativeModel.FitHead(head, appearance[OriginalCardFields.HeadSize], appearance[OriginalCardFields.HeadLength]);
            FormattableString faceNameFormat = $"{prefix}_10_{faceSlot:D2}_00.xx";
            string faceName = FormattableString.Invariant(faceNameFormat);
            AssetFile? faceFile = prepared is null ? ReadModelAsset(Maker, faceName, "jg2e01_", overrides) : null;
            XxModel face = prepared?.Face ?? ParseModelAsset(faceName, faceFile, overrides);
            Func<string, bool> faceVisibility = FaceVisibility(face, false);
            string faceMotionName = Path.ChangeExtension(faceName, ".xa");
            PreparedFace? readyFace = prepared?.MorphedFace;
            byte[]? faceMotion = readyFace is null ? ReadModelBytes(Maker, faceMotionName, "jg2e01_", overrides) : readyFace.Expression;
            CharacterFaceAnimation.Motion? faceAnimationMotion = null;

            if (conversationClip.HasValue || encounter is not null || photoPosing)
                faceAnimationMotion = readyFace?.Animation ?? CharacterAppearanceMotion.ReadFaceMotion(faceMotion);

            Assets faceAssets = Assets.Instance;
            string faceEditMotionName = male ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa";
            byte[]? faceEdit = readyFace is null || liveSliders || cardPose?.Face is not null ? faceAssets.ReadSharedMember(Maker, faceEditMotionName) : null;
            List<MeshInstance3D>? faceMeshes = conversationClip.HasValue || encounter is not null || photoPosing || cardPose is not null ? new List<MeshInstance3D>() : null;
            CharacterRig? faceRenderRig = faceMeshes is not null ? new CharacterRig(model, "FaceRig") : null;
            List<MeshInstance3D>? creatorFaceMeshes = bindShape is null ? null : faceMeshes;
            PreparedEncounterModels? partner = null;

            if (transfer || campus)
            {
                var request = new EncounterModelRequest(member, style, appearanceState.Outfit, bodyVariant)
                {
                    Conversation = true
                };

                partner = new PreparedEncounterModels(request, skeleton, legs, face)
                {
                    SharedTextures = sharedTextures,
                    Rendered = sharedTextures!.Building,
                    Body = preparedBody ?? new PreparedBody(bodyKey, bodyAsset, bodyModel),
                    LegSelection = context.LegSelection,
                    Skirt = skirt,
                    Colliders = physics.Hair.Colliders,
                    Tongue = prepared?.Tongue
                };
            }

            FaceBuild builtFace = BuildFace(model, face, appearance, cardPose?.Face, faceMeshes);
            Dictionary<string, Transform3D> faceRig = builtFace.Rig;
            CharacterFaceAnimation? activeFaceAnimation = builtFace.Animation;
            CharacterFaceExpression? lastPhotoExpression = null;
            float editorEyes = CharacterFaceAnimation.MaximumOpenness;
            float editorMouth = 0;
            CharacterTongue? tongue = BuildTongue(model, prefix, faceSlot, head, colors, overrides, cardPose?.Face ?? InitialTongueState, prepared ?? partner);

            if (colors.KeepMouthLiquid)
                SetMouthLiquidVisible(model, showMouthLiquid);

            CharacterConversationFace? faceController = null;

            if (faceRenderRig is not null && faceMeshes is not null)
            {
                faceController = new CharacterConversationFace(model, faceRenderRig.Skeleton, bodyRig.Skeleton, faceMeshes)
                {
                    Gaze = campus ? null : prepared?.Gaze ?? ReadGaze(faceName, male, overrides),
                    ModuleVisuals = member.ModuleVisuals
                };

                if (tongue is not null)
                    faceController.ApplyTongueWidth = tongue.SetWidth;

                bindGazeTarget?.Invoke(otherCharacterFrameProvider => faceController.OtherCharacterFrame = otherCharacterFrameProvider);
            }

            if (cardPose != null)
                faceController?.SelectCardEyes(cardPose.Face);

            Dictionary<int, CreatorHairPart>? creatorHairParts = liveSliders ? new Dictionary<int, CreatorHairPart>(HairPartCount) : null;
            CreatorHairLayer[][]? creatorHairLayers = liveSliders ? new CreatorHairLayer[HairPartCount][] : null;

            for (var hairPartIndex = 0; hairPartIndex < HairPartCount; hairPartIndex++)
            {
                SelectHair(hairPartIndex, appearance);

                if (overrides is not null)
                    SelectHairLayers(hairPartIndex);
            }

            List<MeshInstance3D>? creatorGlasses = null;
            CreatorModelTargets? glassesTargets = null;
            SelectGlasses(appearance[OriginalCardFields.Glasses]);
            member.ModuleVisuals.Bind(model, ApplyModuleFaceVisibility);

            if (!Meshes(model).Any())
                throw new InvalidDataException("No drawable character meshes were found.");

            Dictionary<string, Transform3D>? fittedChestPose = null;
            int fittedChestSize = default;

            Dictionary<string, Transform3D>? FittedChest()
            {
                if (male || figure >= FigureCount)
                    return null;

                if (fittedChestPose is null || fittedChestSize != chest)
                {
                    fittedChestPose ??= new Dictionary<string, Transform3D>(StringComparer.Ordinal);
                    fittedChestPose.Clear();
                    ApplyChestSize(RestPose(), fittedChestPose, figure, chest);
                    fittedChestSize = chest;
                }

                return fittedChestPose;
            }

            ConversationPose? playbackPose = null;

            ConversationPose BindConversationPose()
            {
                playbackPose = new ConversationPose(skeleton.Root, FittedChest)
                {
                    Ribbons = ribbons,
                    WaistScale = WaistScale(male, figure, waist)
                };

                return playbackPose;
            }

            CharacterConversationAnimation? editorAnimation = null;
            CharacterConversationAnimation? bodyAnimation = null;
            MotionRig? motionRig = null;
            var headBinding = new NativeRig.HeadBinding(bodyRig.Skeleton.Handle, NativeModel.Inverse(rig["a01_J_Neck_03"]), bodyRig.Find("a01_J_Neck_03"));
            physics.Head = new NativeRig.BoundHead(headBinding, BindHeadPieces());

            if (previewBinding?.SequencePlayback == true)
                motionRig = new MotionRig(bodyRig.Skeleton, faceRenderRig!.Skeleton, activeFaceAnimation, physics)
                {
                    Controller = faceController,
                    Tongue = tongue,
                    FaceEffects = campus ? null : new CharacterFaceEffects.MotionEffects(faceMeshes!),
                    Footwear = geometry?.Footwear,
                    ChangeCampusClothing = campus ? ChangeClothing : null,
                    PrepareCampusBody = campus ? PrepareCampusClothing : null,
                    Head = physics.Head
                };

            bool fixedPreview = wardrobeMode == WardrobePreviewMode.Neutral || (wardrobeMode == WardrobePreviewMode.ReadOnly && encounter is null && conversationClip is null);

            if (!campus && poseBytes is not null && (photoPosing || fixedPreview))
            {
                var playback = new CharacterConversationAnimation.Playback(poseBytes, initialClip, BindConversationPose(), photoPosing ? CharacterConversationAnimation.PlaybackMode.Editor : CharacterConversationAnimation.PlaybackMode.FixedPreview);
                var animation = CharacterConversationAnimation.Create(model, physics, playback, faceController);

                if (photoPosing)
                    editorAnimation = animation;
            }

            if (photoPosing)
            {
                faceController?.DisableEditorCameraTracking();
                float? photoTongue = null;
                previewBinding?.BindPhotoFace?.Invoke(SelectPhotoFace);

                bindFaceAnimation?.Invoke((eyes, mouth, delta) =>
                {
                    editorEyes = eyes;
                    editorMouth = mouth;
                    faceController?.ApplyEditorExpression(eyes, mouth, activeFaceAnimation, delta);
                    tongue?.ApplyPhoto(mouth, photoTongue.GetValueOrDefault(), lastPhotoExpression?.PhotoTongueSample);
                });

                void SelectPhotoFace(CharacterFaceExpression expression, float? tongueOpening)
                {
                    photoTongue = tongueOpening;
                    CharacterFaceExpression? previous = lastPhotoExpression;
                    lastPhotoExpression = tongueOpening.HasValue ? expression : null;

                    if (previous?.PhotoGaze != expression.PhotoGaze)
                        faceController?.SetEditorGaze(expression.PhotoGaze);

                    if (activeFaceAnimation is not null)
                        activeFaceAnimation.PhotoRightEye = expression.PhotoRightEye;

                    if (previous is { } last &&
                        tongueOpening.HasValue &&
                        last with
                        {
                            PhotoRightEye = expression.PhotoRightEye,
                            PhotoTongueSample = expression.PhotoTongueSample,
                            PhotoGazeDegrees = expression.PhotoGazeDegrees,
                            PhotoRightGazeDegrees = expression.PhotoRightGazeDegrees
                        } ==
                        expression)
                        return;

                    if (previous is not { } previousShape || !tongueOpening.HasValue || previousShape.Eyes != expression.Eyes || previousShape.Mouth != expression.Mouth || previousShape.Brow != expression.Brow)
                        activeFaceAnimation?.SelectPhotoExpression(expression);

                    faceController?.Select(expression);
                    tongue?.Select(expression);
                }
            }

            void BindSkirtMotion(CharacterConversationAnimation animation, CharacterConversationAnimation? previous)
            {
                // 0x449F1B selects skirt motion by figure; the body XA uses height.
                string skirtMotionName = FormattableString.Invariant($"HAK02_00_00_{figure:D2}.xa");

                if (ReadModelBytes(Clothing, skirtMotionName, null, overrides) is { } motion)
                    animation.BindSkirtAnimation(motion, previous);
            }

            void BindPlayback(Action<Action<float, float, double>>? bindFace)
            {
                if (encounter is not null)
                {
                    encounter.Bind(bodyRig.Skeleton, physics.Head, male ? ReadEncounterAnatomyAttachment(skeleton.Root, bodyRig) : null);
                }
                else if (dialoguePoses is not null)
                {
                    bool animateSkirt = geometry?.AnimateSkirt == true;

                    if (bodyAnimation is null)
                    {
                        var playback = new CharacterConversationAnimation.Playback(dialoguePoses, initialClip, BindConversationPose())
                        {
                            Previous = conversation.PreviousAnimation
                        };

                        bodyAnimation = CharacterConversationAnimation.Create(model, physics, playback, faceController);

                        if (!male)
                            AttachConversationCondomPackage(bodyAnimation, bodyRig, colors);
                    }
                    else
                    {
                        bodyAnimation.RestartConversation(initialClip, animateSkirt);
                    }

                    if (animateSkirt && !bodyAnimation.HasSkirtAnimation)
                        BindSkirtMotion(bodyAnimation, conversation.PreviousAnimation);
                }

                CharacterFaceExpression? activeFace = null;
                var faceTransition = new CharacterExpressionTransition();
                bindFace?.Invoke(AnimateFace);

                void AnimateFace(float eyes, float mouth, double delta)
                {
                    NativeFace.MouthTiming timing = activeFace?.TimedMouthStart is { } start && encounter is not null ? new NativeFace.MouthTiming(start, encounter.RelativeMotionFrame(), CharacterFaceAnimation.TimedMouthCycleFrames) : new NativeFace.MouthTiming(mouth, 0, 0);

                    if (faceController is null)
                        faceTransition.Advance(delta, timing);
                    else
                        faceController.Apply(ref faceTransition, new NativeFace.FaceTick(delta, timing, eyes), activeFaceAnimation);

                    tongue?.Apply(faceTransition.MouthSample);
                }

                changeConversationPose = (clip, faceExpression) =>
                {
                    if (XaAnimation.IsClipIndex(clip))
                    {
                        bodyAnimation?.SelectClip(clip);
                        geometry?.SelectAccessory?.Invoke(clip);
                    }

                    ApplySkirtLift(clip);

                    if (faceExpression is not { } expression)
                        return;

                    if (expression == activeFace)
                    {
                        faceController?.Select(expression);

                        return;
                    }

                    CharacterFaceExpression shape = faceTransition.Select(expression);
                    activeFaceAnimation?.SelectExpression(shape);
                    activeFaceAnimation?.Apply(CharacterFaceAnimation.MaximumOpenness, 0);
                    faceController?.Select(expression);
                    tongue?.Select(expression);
                    activeFace = expression;
                };

                // Before the first spoken line (notably while choosing an
                // interruption), use the personality's original resting face.
                if (conversationClip is < 0 && ConversationRestingFace(personality) is { } restingFace)
                    changeConversationPose(NoConversationClip, restingFace);
            }

            if (bindShape is null && (conversationClip.HasValue || encounter is not null) && faceMeshes is not null)
                BindPlayback(bindFaceAnimation);
            else if (bindShape is null && cardPose is null && wardrobeActions is { } actions && editable)
                wardrobeActions = actions with
                {
                    UpdatePose = WardrobePose.Create(model, physics, ReadPreviewRig, new WardrobePose.Clips(male, initialClip, editingClip))
                };

            // Build callbacks share a closure. Only live shape edits rebuild meshes from the original files.
            if (!liveSliders)
            {
                body = null;
                faceFile = null;
                faceMotion = null;
                faceEdit = null;

                if (wardrobeActions?.UpdatePose is null)
                {
                    poseBytes = null;

                    if (!transfer)
                        dialoguePoses = null;
                }
            }

            Action<AauSliderValue[]>? updateAauSliders = null;

            if (bindShape is not null)
            {
                byte[] currentShape = appearance.ToArray();
                var faceTargets = creatorFaceMeshes!.ToDictionary(static faceMesh => faceMesh.Name.ToString());
                var bodyNames = Frames(bodyModel.Root).Select(frame => frame.Name).ToHashSet(StringComparer.Ordinal);
                var bodyTargets = new Dictionary<string, MeshInstance3D>(StringComparer.Ordinal);

                foreach (MeshInstance3D bodyMesh in model.GetNode<EditorOutfitMeshes>(EditorOutfitMeshes.NodeName).GetChildren().OfType<MeshInstance3D>())
                {
                    string name = bodyMesh.Name;

                    if (bodyNames.Contains(name))
                        bodyTargets.Add(name, bodyMesh);
                }

                Transform3D creatorHeadDelta = Transform3D.Identity;
                var refitHair = false;
                var refitCloth = false;
                updateAauSliders = UpdateAauSliders;
                bindShape(UpdateShape, FinishCreatorEdit);

                void FinishCreatorEdit()
                {
                    physics.Hair.FinishSliderEdit(refitHair);

                    if (refitCloth)
                        physics.Cloth?.Refit();

                    refitHair = false;
                    refitCloth = false;
                }

                bool UpdateShape(byte[] updatedCardFields, RosterMember updatedMember)
                {
                    using var shapeAssetContext = new Assets.CharacterAssetContext(updatedMember);
                    var changes = new CardAppearanceChanges(currentShape, updatedCardFields);
                    bool faceLayersChanged = changes.FaceLayers;
                    bool faceChanged = changes.Face;
                    bool glassesChanged = changes.Glasses;
                    bool chestSizeChanged = changes.ChestSize;
                    bool bodyMeshChanged = !male && (chestSizeChanged || changes.BodyDetailSize);
                    bool hairPartsChanged = changes.HairParts;
                    bool hairLayersChanged = overrides!.EditedExtraHair != updatedMember.EditedExtraHair;
                    overrides.EditedExtraHair = updatedMember.EditedExtraHair;

                    if (faceLayersChanged)
                    {
                        colors.RefreshFaceLayers(updatedCardFields);

                        foreach (MeshInstance3D mesh in faceTargets.Values)
                        {
                            string name = SourceFrame(mesh);

                            if (CreatorFaceLayer(name, prefix))
                                mesh.Visible = faceVisibility(name);
                        }
                    }

                    if (faceChanged)
                        RebuildEditorFace(updatedCardFields);

                    if (bodyMeshChanged)
                    {
                        XxModel updated = ParseModelAsset(bodyName, body, overrides);

                        updated = FitBodyModel(updated, bodyKey with
                        {
                            Slot = slot
                        }, new BodyFit(figure, updatedCardFields[OriginalCardFields.ChestSize], updatedCardFields[OriginalCardFields.AreolaSize]), overrides);

                        ruleTargets!.Remove(geometry!.BodyRuleTargets!);
                        ruleTargets.Add(geometry!.BodyRuleTargets = CreatorModelTargets.Defer(updated, bodyRig));

                        var replacements = new List<CreatorReplacement>(bodyTargets.Count);
                        AddMeshes(model, updated, updated.Root, Transform3D.Identity, colors, bodyTargets.ContainsKey, rig, skinRig: bodyRig, materialSources: bodyTargets, skinRigidFrames: liveSliders, replacements: replacements);
                        ReplaceCreatorMeshes(replacements);
                    }

                    bool waistChanged = changes.Waist;
                    bool ribbonChanged = ribbons.HasValue && (chestSizeChanged || updatedCardFields[OriginalCardFields.ChestHeight] != currentShape[OriginalCardFields.ChestHeight]);
                    bool proportionsChanged = waistChanged || chestSizeChanged || ribbonChanged;

                    if (proportionsChanged)
                    {
                        chest = updatedCardFields[OriginalCardFields.ChestSize];
                        waist = updatedCardFields[OriginalCardFields.Waist];

                        if (playbackPose is not null && waistChanged)
                            playbackPose.WaistScale = WaistScale(male, figure, waist);

                        if (ribbonChanged)
                        {
                            ribbons = RibbonFit.Create(figure, updatedCardFields);

                            if (playbackPose is not null)
                                playbackPose.Ribbons = ribbons;
                        }

                        // The editor animation writes the updated pose below. Only static previews need to read the clip.
                        if (editorAnimation is null)
                            bodyRig.Skeleton.ApplyModelPose(ReadPreviewRig(model.GetMeta("preview_clip").AsInt32()));
                        else
                            bodyRig.Skeleton.ResetBonePoses();

                        refitCloth |= waistChanged;
                    }

                    if (hairPartsChanged)
                        for (var hairPartIndex = 0; hairPartIndex < HairPartCount; hairPartIndex++)
                        {
                            if (changes.HairPart(hairPartIndex))
                                SelectHair(hairPartIndex, updatedCardFields);
                        }

                    if (glassesChanged)
                        SelectGlasses(updatedCardFields[OriginalCardFields.Glasses]);

                    bool headChanged = changes.Head;
                    bool hairChanged = headChanged || changes.Hair || hairPartsChanged || hairLayersChanged;

                    if (headChanged)
                        creatorHeadDelta = NativeModel.FitHead(rig["a01_J_Neck_03"], updatedCardFields[OriginalCardFields.HeadSize], updatedCardFields[OriginalCardFields.HeadLength], head);

                    if (hairChanged)
                    {
                        foreach ((int hairPartIndex, CreatorHairPart part) in creatorHairParts!)
                            part.Update(updatedCardFields[OriginalCardFields.HairAdjust0 + hairPartIndex], creatorHeadDelta);

                        for (var hairPartIndex = 0; hairPartIndex < HairPartCount; hairPartIndex++)
                        {
                            if (hairLayersChanged)
                                SelectHairLayers(hairPartIndex);

                            foreach (CreatorHairLayer layer in creatorHairLayers![hairPartIndex])
                                layer.Part?.Update(layer.Selection.Adjustment, creatorHeadDelta);
                        }

                        refitHair |= physics.Hair.AcceptSliderPose() || headChanged;
                    }

                    if (hairChanged || faceChanged || glassesChanged)
                        RefreshEditorAttachments(hairPartsChanged || hairLayersChanged || glassesChanged);
                    else if (proportionsChanged)
                        editorAnimation?.RefreshPose();

                    if (hairChanged || proportionsChanged)
                        colors.UpdateHairGlossProjections();

                    if (!catalog && !male && figure < FigureCount && changes.ChestFit)
                        FitSprings(updatedCardFields, bodyRig, physics.Secondary, bodyColors);

                    currentShape = SnapshotFields(currentShape, updatedCardFields);

                    return faceLayersChanged || faceChanged || glassesChanged || hairPartsChanged || hairLayersChanged || bodyMeshChanged;
                }

                void RebuildEditorFace(byte[] cardFields)
                {
                    using var temporary = new Node3D();
                    var temporaryRig = new CharacterRig(temporary, "FaceRig");
                    XxModel faceModel = ParseModelAsset(faceName, faceFile, overrides);
                    var generated = new List<MeshInstance3D>(faceTargets.Count);
                    FaceBuild updatedFace = BuildFace(temporary, faceModel, cardFields, null, generated, temporaryRig, faceTargets);

                    foreach (MeshInstance3D mesh in generated)
                    {
                        if (faceTargets.TryGetValue(mesh.Name, out MeshInstance3D? target))
                            target.Mesh = mesh.Mesh;
                    }

                    if (faceRenderRig is not null)
                        UpdateCreatorRest(faceRenderRig.Skeleton, updatedFace.Rig);

                    activeFaceAnimation = updatedFace.Animation;
                    activeFaceAnimation?.Retarget(faceTargets);

                    if (lastPhotoExpression is { } photoExpression && activeFaceAnimation is not null)
                    {
                        activeFaceAnimation.PhotoRightEye = photoExpression.PhotoRightEye;
                        activeFaceAnimation.SelectPhotoExpression(photoExpression);
                    }

                    faceController?.ApplyEditorGaze();
                    faceController?.ApplyEditorExpression(editorEyes, editorMouth, activeFaceAnimation, 0);
                    temporary.Free();
                }

                void RefreshEditorAttachments(bool rebind)
                {
                    if (rebind)
                        physics.Head = new NativeRig.BoundHead(headBinding, BindHeadPieces());
                    else if (creatorGlasses is not null)
                        UpdateGlassesOffset();

                    if (editorAnimation is not null)
                    {
                        editorAnimation.RefreshAttachments(creatorHeadDelta);
                    }
                    else
                    {
                        NativeRig.HeadPiece[] pieces = physics.Head.Pieces;
                        ulong tongueId = tongue?.GetInstanceId() ?? 0;

                        var first = 0;

                        for (var index = 0; index <= pieces.Length; index++)
                        {
                            if (index < pieces.Length && pieces[index].Kind != NativeRig.HeadPieceKind.Rig && pieces[index].Instance != tongueId)
                                continue;

                            if (index > first)
                                NativeRig.PlaceHead(pieces.AsSpan(first, index - first), creatorHeadDelta, false);

                            first = index + 1;
                        }
                    }
                }

                void UpdateAauSliders(AauSliderValue[] records)
                {
                    CardModelOverrides.SliderChanges changes = overrides!.UpdateLiveSliders(records, physics.Hair);
                    refitCloth |= changes.Garment;
                    bool refreshGlasses = changes.Face && creatorGlasses is not null;

                    if (refreshGlasses)
                        UpdateGlassesOffset();

                    if (!changes.Rig && !refreshGlasses)
                        return;

                    if (editorAnimation is not null)
                    {
                        editorAnimation.RefreshPose(changes.Rig);
                    }
                    else
                    {
                        var origin = new NativeRig.HeadOrigin(headBinding.InverseNeck, headBinding.Body, headBinding.Neck, 1);
                        NativeRig.PlaceHead(physics.Head.Pieces, creatorHeadDelta, changes.Rig, origin);
                    }

                    if (changes.Hair)
                        refitHair |= physics.Hair.AcceptSliderPose();

                    if (changes.Rig)
                        colors.UpdateHairGlossProjections();
                }
            }

            if (transfer && partner is not null)
            {
                partner.Resume = Resume;
                partner.Suspend = Suspend;
            }

            AttachScene(lighting);

            void ApplySkirtLift(int clip)
            {
                // 472290 selects A00_null_Su_n on these poses. Compare later wardrobe requests with the visible branch.
                if (clip is not (>= FirstSkirtLiftConversationClip and <= LastSkirtLiftConversationClip or ShowThatConversationClip) || geometry?.HasLiftedSkirt != true || displayOutfit?.HideSkirt == true)
                    return;

                geometry.SelectConversationSkirt!(MaximumSkirtLength);

                if (displayOutfit is { } current)
                    displayOutfit = current with
                    {
                        SkirtBranch = MaximumSkirtLength
                    };
            }

            bool ChangeConversationClothing(ConversationClothing clothing)
            {
                if (bodyAnimation is null || !ChangeClothing(clothing.Resolve(outfit)))
                    return false;

                conversationClothing = clothing;

                return true;
            }

            bool ChangeClothing(EncounterOutfit next)
            {
                if (geometry is null || partner is null)
                    return false;

                if (displayOutfit is not { } current || next.BodyVariant != current.BodyVariant)
                {
                    using var wardrobeAssets = new Assets.CharacterAssetContext(member);
                    using PreparedClothing preparedClothing = PrepareClothingBody(next, null);

                    return preparedClothing.Install();
                }

                int length = SkirtBranch(next);

                if (skirt is null || length == SkirtBranch(current))
                {
                    displayOutfit = next;

                    return true;
                }

                if (!next.HideSkirt && (geometry.SkirtMeshes is null || (length != geometry.SkirtLength && !(length == MaximumSkirtLength && geometry.HasLiftedSkirt))))
                {
                    using var wardrobeAssets = new Assets.CharacterAssetContext(member);
                    ReplaceSkirt(skirt, length);
                }
                else if (campus)
                {
                    if (geometry.SkirtMeshes is { } meshes && next.HideSkirt != current.HideSkirt)
                        foreach (MeshInstance3D mesh in meshes)
                            mesh.Visible = !next.HideSkirt;
                }
                else
                {
                    geometry.SelectConversationSkirt?.Invoke(length);
                }

                FinishClothing(next, bodyAnimation?.CurrentClip ?? initialClip);

                return true;
            }

            int SkirtBranch(EncounterOutfit clothing) => clothing.HideSkirt ? EncounterClothing.HiddenSkirt : Math.Clamp(clothing.SkirtBranch ?? outfit.SkirtLength, 0, MaximumSkirtLength);

            void FinishClothing(EncounterOutfit next, int clip)
            {
                displayOutfit = next;
                ApplySkirtLift(clip);

                physics.Cloth?.SetSkirt(!next.HideSkirt && geometry.SkirtMeshes is { } meshes ? meshes : Array.Empty<MeshInstance3D>());

                if (physics.Secondary.Runtime is { } runtime)
                    runtime.WardrobeFrame = Engine.GetProcessFrames() + 1;

                bodyAnimation?.RefreshPose();
            }

            void ReplaceSkirt(XxModel source, int length)
            {
                var staging = new Node3D();

                try
                {
                    // A mounted skirt already registered all its bones before branch filtering.
                    bool needsLayout = geometry!.SkirtMeshes is null;
                    CharacterRig incoming = needsLayout ? new CharacterRig(staging, "BodyRig") : bodyRig;

                    if (needsLayout)
                        incoming.CopyLayout(bodyRig, 0);

                    var target = new EncounterClothing.Target(staging, incoming);
                    var replacement = new OutfitGeometry(outfit, bodyColors);

                    var rendered = new RenderedMeshes
                    {
                        Model = model
                    };

                    sharedTextures!.Building = rendered;

                    BuildSkirtGeometry(context with
                    {
                        Target = target
                    }, source, replacement, length);

                    if (replacement.AnimateSkirt && !bodyAnimation!.HasSkirtAnimation)
                        BindSkirtMotion(bodyAnimation, bodyAnimation);

                    if (needsLayout)
                    {
                        int boneCount = bodyRig.Skeleton.GetBoneCount();

                        if (incoming.Skeleton.GetBoneCount() > boneCount)
                            EncounterClothing.CopyOutfitLayout(bodyRig, incoming, boneCount, physics.Hair);
                    }

                    RenderedMeshes current = partner!.Rendered!;

                    if (geometry.SkirtMeshes is { } oldSkirt)
                    {
                        if (!campus)
                            foreach (XxFrame frame in Frames(source.Root))
                                current.Frames.Remove(frame);

                        foreach (MeshInstance3D mesh in oldSkirt)
                            mesh.Free();
                    }

                    if (campus)
                        PublishCampusMeshes(rendered);
                    else
                        foreach (KeyValuePair<XxFrame, RenderedFrame> frame in rendered.Frames)
                            current.Frames[frame.Key] = frame.Value;

                    InstallClothingNodes(staging, needsLayout);
                    geometry.SkirtMeshes = replacement.SkirtMeshes;
                    geometry.SkirtLength = replacement.SkirtLength;
                    geometry.SelectConversationSkirt = replacement.SelectConversationSkirt;
                    geometry.HasLiftedSkirt = replacement.HasLiftedSkirt;
                }
                finally
                {
                    sharedTextures!.Building = null;
                    staging.Free();
                }
            }

            void PublishCampusMeshes(RenderedMeshes rendered)
            {
                // An opening conversation may still be reading the previous snapshot on a worker.
                Dictionary<XxFrame, RenderedFrame> previous = partner!.Rendered!.Frames;
                rendered.Frames.EnsureCapacity(previous.Count);

                foreach (KeyValuePair<XxFrame, RenderedFrame> frame in previous)
                {
                    if (GodotObject.IsInstanceValid(frame.Value.Instance))
                        rendered.Frames.TryAdd(frame.Key, frame.Value);
                }

                partner.Rendered = rendered;
            }

            PreparedClothing PrepareCampusClothing(EncounterOutfit next)
            {
                PreparedEncounterModels? incoming = DiskCache.Generation >= 0 ? PrepareCampus(SelectBody(next.BodyVariant, true), partner, next) : null;

                try
                {
                    return PrepareClothingBody(next, incoming);
                }
                finally
                {
                    incoming?.ReleasePreparedBuffers();
                }
            }

            PreparedClothing PrepareClothingBody(EncounterOutfit next, PreparedEncounterModels? clothing)
            {
                int clip = bodyAnimation?.CurrentClip ?? initialClip;
                BodyModelKey key = SelectBody(next.BodyVariant, campus);
                ReadOnlySpan<byte> fields = RosterCard.NativeFields(card);
                PreparedBody fitted = clothing?.Body ?? ReadFittedBody(key, new BodyFit(figure, chest, fields[OriginalCardFields.AreolaSize]), overrides);
                int styleSlot = fitted.Source.Slot;
                XxModel? nextSkirt = clothing?.Skirt;

                if (clothing is null && !male && key.Variant != 0)
                    nextSkirt = slot == styleSlot && bodyVariant != 0 ? skirt : ReadSkirtModel(styleSlot, figure, overrides);

                if (resources is not null && clothing is null)
                {
                    resources.Share(fitted.Model);

                    if (nextSkirt is not null && !ReferenceEquals(nextSkirt, skirt))
                        resources.Share(nextSkirt);
                }

                var staging = new Node3D();

                try
                {
                    var incoming = new CharacterRig(staging, "BodyRig");
                    incoming.AddFrames(skeleton.Root, rig);
                    incoming.SharedBoneCount = incoming.Skeleton.GetBoneCount();

                    var rendered = new RenderedMeshes
                    {
                        Model = model
                    };

                    sharedTextures!.Building = rendered;
                    Appearance palette = BuildAppearance(fields, staging, styleSlot, next);
                    palette.PredecodedTextures = clothing?.Textures;

                    OutfitBuildContext stagedContext = context with
                    {
                        Prepared = clothing,
                        Target = new EncounterClothing.Target(staging, incoming),
                        BodyVariant = key.Variant,
                        InitialClip = clip
                    };

                    OutfitGeometry replacement = BuildOutfitGeometry(stagedContext, new OutfitSource(outfit, fitted.Model, nextSkirt), palette);
                    stagedContext.Prepared = null;
                    palette.PredecodedTextures = null;
                    TtyBody? springs = null;

                    if (!male && figure < FigureCount)
                    {
                        springs = new TtyBody();
                        incoming.Skeleton.AddChild(springs);

                        FitSprings(fields, incoming, springs, palette);
                    }

                    return new PreparedClothing(staging, Install);

                    bool Install()
                    {
                        if (incoming.SharedBoneCount != baseBoneCount || !bodyRig.MatchesPrefix(incoming, baseBoneCount, false))
                            return false;

                        if (replacement.AnimateSkirt && !bodyAnimation!.HasSkirtAnimation)
                            BindSkirtMotion(bodyAnimation, bodyAnimation);

                        // The head palette marks the first retained child, just as it does on scene transfer.
                        for (int index = colors.MosaicAnimation!.GetIndex() - 1; index >= firstBodyNode; --index)
                            model.GetChild(index).Free();

                        EncounterClothing.CopyOutfitLayout(bodyRig, incoming, 0, physics.Hair);

                        if (springs is not null)
                            physics.Secondary.AdoptFit(springs, true);

                        InstallClothingNodes(staging, true);
                        stagedContext.Target = context.Target;
                        context = stagedContext;
                        geometry = replacement;
                        bodyColors = palette;
                        bodyVariant = key.Variant;
                        bodyKey = key;
                        bodyAsset = fitted.Source;
                        bodyModel = fitted.Model;
                        preparedBody = fitted;
                        slot = styleSlot;
                        skirt = nextSkirt;

                        if (campus)
                        {
                            PublishCampusMeshes(rendered);
                            motionRig!.Footwear = replacement.Footwear;
                        }

                        partner!.AdoptOutfit(new RenderedOutfit(fitted, skirt, rendered));
                        resources?.WardrobeSources.AddOrUpdate(member, partner.SnapshotCampus(true));
                        model.SetMeta("encounter_skirt_available", geometry.HasSkirt);
                        FinishClothing(next, clip);

                        return true;
                    }
                }
                catch
                {
                    staging.Free();

                    throw;
                }
                finally
                {
                    sharedTextures!.Building = null;
                }
            }

            void InstallClothingNodes(Node3D staging, bool hasRig)
            {
                if (campus)
                {
                    CharacterLighting.ForModel(model)?.Refresh(staging);
                    CharacterDisplaySettings.RefreshMeshes(staging);
                }

                int index = colors.MosaicAnimation!.GetIndex();
                int first = hasRig ? 1 : 0;

                for (int remaining = staging.GetChildCount() - first; remaining > 0; --remaining)
                {
                    Node node = staging.GetChild(first);
                    node.Reparent(model, false);
                    model.MoveChild(node, index++);
                }

                if (!campus)
                    EncounterClothing.RefreshMeshes(model);
            }

            void Suspend()
            {
                encounter = null;
                conversation = default;
                conversationClip = null;
                changeConversationPose = null;
                faceController!.OtherCharacterFrame = null;
                model.GetNodeOrNull<Node>(CharacterLiquidState.EffectsName)?.Free();
                model.GetNodeOrNull<Node>("ContactShadowMap")?.Free();

                foreach (Node child in model.GetChildren())
                {
                    if (child is CharacterLighting or CharacterShadows or CharacterDisplaySettings)
                        child.Free();
                }
            }

            BuildResult Resume(SceneChange next)
            {
                Node? retired = null;
                Node? retained = null;

                try
                {
                    partner!.Rendered!.ReleaseCasters();
                    model.GetParent()?.RemoveChild(model);
                    model.Transform = Transform3D.Identity;
                    model.Visible = true;

                    if (encounter is not null || conversationClip.HasValue)
                        Suspend();

                    prepared = next.Prepared;
                    WardrobeOutfit nextOutfit = next.Appearance.ReadOutfit(member);
                    EncounterOutfit? nextDisplay = next.Encounter?.Outfit ?? next.Conversation.Clothing?.Resolve(nextOutfit);
                    bool sameWardrobe = bodyAnimation is not null && activeUseCase == next.Appearance.Outfit && outdoorShoes == next.Outdoor && displayOutfit == nextDisplay && outfit.HasSameValues(nextOutfit);

                    encounter = next.Encounter;
                    conversation = next.Conversation;
                    conversationClip = next.Clip;
                    conversationClothing = conversation.Clothing;
                    outdoorShoes = next.Outdoor;
                    activeUseCase = next.Appearance.Outfit;
                    outfit = nextOutfit;
                    displayOutfit = nextDisplay;
                    skinLiquidState = encounter is not null ? member.Liquid.Skin : conversation.Liquid?.Skin ?? member.ModuleVisuals.Decals;
                    colors.SkinLiquid?.Rebind(skinLiquidState);

                    if (conversationClip.HasValue)
                        dialoguePoses ??= ReadDialoguePoses();

                    int openingPose = dialoguePoses is not null && conversationClip is { } selected ? XaAnimation.IsClipIndex(selected) ? selected : PreviewClip(personality, conversation: true) : openingClip;

                    model.SetMeta("preview_clip", openingPose);

                    bool reusePose = bodyAnimation is not null && conversationClothing.HasValue && initialClip == openingPose;

                    if (reusePose && sameWardrobe)
                    {
                        bodyColors.SkinLiquid?.Rebind(skinLiquidState);
                        geometry!.SelectAccessory?.Invoke(initialClip);

                        return ResumePlayback(next);
                    }

                    if (!reusePose)
                    {
                        initialClip = openingPose;
                        bodyAnimation?.Free();
                        bodyAnimation = null;
                        bodyRig.Skeleton.GetNodeOrNull<Node>("CondomPackageMount")?.Free();
                        rig = ReadPreviewRig(initialClip);
                    }

                    retired = new Node();
                    retained = new Node();

                    // Keep the head rigs intact while the outfit installs its own bones and meshes.
                    int headStart = colors.MosaicAnimation!.GetIndex();

                    while (model.GetChildCount() > headStart)
                        model.GetChild(headStart).Reparent(retained, false);

                    while (model.GetChildCount() > firstBodyNode)
                        model.GetChild(firstBodyNode).Reparent(retired, false);

                    sharedTextures!.Building = new RenderedMeshes
                    {
                        Model = model,
                        Previous = partner.Rendered
                    };

                    bodyVariant = displayOutfit?.BodyVariant ?? 1;
                    bodyKey = SelectBody(bodyVariant, false);
                    ReadOnlySpan<byte> fields = RosterCard.NativeFields(card);
                    preparedBody = prepared.Body is { } incoming && incoming.Key == bodyKey ? incoming : null;
                    PreparedBody selectedBody = preparedBody ?? ReadFittedBody(bodyKey, new BodyFit(figure, chest, fields[OriginalCardFields.AreolaSize]), overrides);
                    bodyAsset = selectedBody.Source;
                    bodyModel = selectedBody.Model;
                    slot = bodyAsset.Slot;
                    legs = partner.Legs;
                    bodyRig.Skeleton.ClearBones();
                    bodyRig.AddFrames(skeleton.Root, rig);
                    physics.Secondary.AnimatedSides = default;

                    if (physics.Cloth is { } cloth)
                    {
                        cloth.HoldFront = false;
                        physics.SetLiquidTarget(encounter is null ? null : physics.Hair.Colliders);
                    }

                    // Pattern and skin matches are independent of the incoming animation's pose.
                    MountOutfit(fields, bodyColors);
                    partner.Rendered = sharedTextures.Building;
                    partner.Body = selectedBody;
                    partner.Skirt = skirt;

                    foreach (Node node in retained.GetChildren())
                        node.Reparent(model, false);

                    physics.Head = physics.Head with
                    {
                        Binding = headBinding with
                        {
                            Neck = bodyRig.Find("a01_J_Neck_03")
                        }
                    };

                    return ResumePlayback(next);
                }
                catch
                {
                    model.Free();

                    throw;
                }
                finally
                {
                    retained?.Free();
                    retired?.Free();
                    ReleasePreparation();
                }
            }

            BuildResult ResumePlayback(SceneChange next)
            {
                NativeRig.PlaceHead(physics.Head.Pieces, rig["a01_J_Neck_03"], true, new NativeRig.HeadOrigin(headBinding.InverseNeck, Inverted: 1));
                SetMouthLiquidVisible(model, conversation.Liquid is { MouthVisible: true });
                tongue?.ResetExpression();
                faceController!.OtherCharacterFrame = null;
                next.BindGaze?.Invoke(provider => faceController.OtherCharacterFrame = provider);
                BindPlayback(next.BindFace);
                AttachScene(next.Lighting);

                return new BuildResult(model, null, changeConversationPose)
                {
                    Partner = partner,
                    Clothing = encounterClothing
                };
            }

            void AttachScene(CharacterLightingBinding? sceneLighting)
            {
                if (partner is not null)
                    partner.ChangeConversationClothing = conversation.Clothing.HasValue ? ChangeConversationClothing : null;

                if (sceneLighting is not null)
                {
                    var lightBinding = new CharacterLighting
                    {
                        Name = "CharacterLighting"
                    };

                    lightBinding.Configure(sceneLighting);
                    model.AddChild(lightBinding);
                }

                if (!staged)
                {
                    var shadows = new CharacterShadows
                    {
                        Name = "CharacterShadows"
                    };

                    model.AddChild(shadows);

                    if (partner?.Rendered is { } rendered)
                        rendered.Shadows = shadows;
                }

                model.AddChild(new CharacterDisplaySettings());

                if (!conversation.Detached)
                    member.Liquid.Attach(model);
            }

            if (resources is not null)
                resources.WardrobeSources.AddOrUpdate(member, partner!.SnapshotCampus(true));

            CharacterRig? catalogRig = catalog ? bodyRig.CreateCatalogOutfitRig() : null;

            return new BuildResult(model, wardrobeActions, changeConversationPose)
            {
                Partner = partner,
                DressCatalogModel = catalog ? DressCatalogModel : null,
                RuleTargets = ruleTargets is null ? [] : ruleTargets,
                CreatorRuleOverrides = photoPosing ? overrides : null,
                Clothing = encounterClothing,
                MotionRig = motionRig,
                ChangeUseCase = bindShape is null || wardrobe is null ? null : ChangeUseCase,
                EditorAnimation = editorAnimation,
                LastEditorPoseNumber = lastEditorPoseNumber,
                UpdateCardGaze = cardPose is null || faceController is null ? null : faceController.ApplyEyeGaze,
                UpdateAauSliders = updateAauSliders,
                UpdateEyeTextures = bindShape is null ? null : UpdateEyeTextures,
                UpdateHairHighlight = liveSliders ? colors.UpdateHairHighlight : null
            };

            void DressCatalogModel(RosterMember selection)
            {
                WardrobeOutfit garment = CharacterAppearanceState.Uniform.ReadOutfit(selection);

                BodyModelKey key = bodyKey with
                {
                    Slot = garment.Style
                };

                BodyAsset source = ReadBodyAsset(key, overrides);
                var fit = new BodyFit(figure, chest, context.CardFields![OriginalCardFields.AreolaSize]);

                XxModel fitted = FitBodyModel(ParseModelAsset(source.Name, source.File, overrides), key with
                {
                    Slot = source.Slot
                }, fit, overrides);

                XxModel? selectedSkirt = male ? null : ReadSkirtModel(source.Slot, figure, overrides);

                var meshes = new EditorOutfitMeshes
                {
                    Name = "CatalogOutfit"
                };

                model.AddChild(meshes);
                model.MoveChild(meshes, 0);
                catalogRig!.ResetCatalogOutfit();

                OutfitBuildContext garmentContext = context with
                {
                    Target = new EncounterClothing.Target(meshes, catalogRig),
                    EditWardrobe = false
                };

                var palette = new Appearance(context.CardFields, garment, male, height, source.Slot, overrides, outdoorShoes, false)
                {
                    MosaicAnimation = new CharacterMosaicAnimation(),
                    UseCase = activeUseCase
                };

                meshes.AddChild(palette.MosaicAnimation);
                OutfitGeometry catalogGeometry = BuildOutfitGeometry(garmentContext, new OutfitSource(garment, fitted, selectedSkirt), palette);
                physics.Cloth?.SetSkirt(catalogGeometry.SkirtMeshes ?? []);
            }

            NativeRig.HeadPiece[] BindHeadPieces()
            {
                List<NativeRig.HeadPiece> pieces = [];
                Transform3D glassesOffset = GlassesOffset();

                for (int child = headAttachmentStart, end = model.GetChildCount(); child < end; child++)
                {
                    Node attachment = model.GetChild(child);

                    if (attachment is CharacterSkeleton skeleton)
                    {
                        pieces.Add(new NativeRig.HeadPiece(skeleton.Handle, NativeRig.HeadPieceKind.Rig));
                    }
                    else if (attachment is MeshInstance3D { Skin: null } mesh)
                    {
                        bool glasses = liveSliders && creatorGlasses?.Contains(mesh) == true;
                        pieces.Add(new NativeRig.HeadPiece(mesh.GetInstanceId(), glasses ? NativeRig.HeadPieceKind.Glasses : NativeRig.HeadPieceKind.Rigid, glassesOffset));

                        if (glasses && glassesOffset != Transform3D.Identity)
                            mesh.Transform = glassesOffset;
                    }
                    else if (attachment is CharacterTongue)
                    {
                        pieces.Add(new NativeRig.HeadPiece(attachment.GetInstanceId(), NativeRig.HeadPieceKind.Rigid));
                    }
                }

                return pieces.ToArray();
            }

            Transform3D GlassesOffset()
            {
                if (!liveSliders || creatorGlasses is null || faceRenderRig is null)
                    return Transform3D.Identity;

                return faceRenderRig.Skeleton.RestOffset(faceRenderRig.Find(GlassesAnchorName), faceRig[GlassesAnchorName]);
            }

            void UpdateGlassesOffset()
            {
                Transform3D offset = GlassesOffset();

                foreach (ref NativeRig.HeadPiece piece in physics.Head.Pieces.AsSpan())
                {
                    if (piece.Kind == NativeRig.HeadPieceKind.Glasses)
                        piece = piece with
                        {
                            Rest = offset
                        };
                }
            }

            void SelectGlasses(byte slot)
            {
                if (glassesTargets is not null)
                {
                    ruleTargets!.Remove(glassesTargets);
                    glassesTargets = null;
                }

                if (creatorGlasses is not null)
                {
                    colors.ReleasePaletteMaterials(creatorGlasses);

                    foreach (MeshInstance3D mesh in creatorGlasses)
                    {
                        model.RemoveChild(mesh);
                        mesh.Free();
                    }
                }

                creatorGlasses = null;

                if (slot == 0 || !faceRig.TryGetValue(GlassesAnchorName, out Transform3D glassesAnchor))
                    return;

                XxModel? glasses = prepared?.Glasses;

                if (glasses is null)
                {
                    var glassesName = string.Create(CultureInfo.InvariantCulture, $"AS00_3{slot - 1}_00_00.xx");

                    if (ReadModelAsset(Maker, glassesName, "jg2e01_", overrides) is { } glassesFile)
                        glasses = ParseModelAsset(glassesName, glassesFile, overrides);
                }

                if (glasses is not null)
                {
                    if (partner is not null)
                        partner.Glasses = glasses;

                    XxFrame glassesFrameRoot = Attachment(glasses, GlassesAnchorName);
                    var meshes = new List<MeshInstance3D>();
                    Func<string, bool> glassesVisibility = ModelVisibility(glasses, static name => name.Contains("_O_", StringComparison.Ordinal));
                    Dictionary<string, Transform3D> frames = AddMeshes(model, glasses, glassesFrameRoot, glassesAnchor, colors, glassesVisibility, created: meshes);
                    ruleTargets?.Add(glassesTargets = CreatorModelTargets.Defer(glasses, null, glassesFrameRoot, meshes.Count == 0 ? null : new CreatorModelTargets.BakedPose(meshes[0], frames)));
                    creatorGlasses = meshes;

                    foreach (MeshInstance3D mesh in meshes)
                        mesh.Show();
                }
            }

            void ApplyModuleFaceVisibility()
            {
                CharacterModuleVisuals visuals = member.ModuleVisuals;

                if (!male && visuals.Override(ModuleFacePart.MouthLiquid) is { } mouthVisible)
                    SetMouthLiquidVisible(model, mouthVisible);

                if (creatorGlasses is not null && visuals.Override(ModuleFacePart.Glasses) is { } glassesVisible)
                    foreach (MeshInstance3D mesh in creatorGlasses)
                        mesh.Visible = glassesVisible;

                if (visuals.Override(ModuleFacePart.Tears).HasValue || visuals.Override(ModuleFacePart.Highlights).HasValue)
                    faceController?.RefreshVisuals();
            }

            CreatorHairPart? BuildHair(HairKey key, byte adjustment, string rigName)
            {
                HairPart? hairPart;

                if (prepared is null || !prepared.Hair.TryGetValue(key, out hairPart))
                {
                    hairPart = ReadHair(key, overrides, resources: resources);

                    if (hairPart is { } loaded)
                        resources?.Share(loaded.Model);
                }

                if (hairPart is not { } hair)
                {
                    partner?.Hair.TryAdd(key, null);

                    return null;
                }

                XxFrame hairRoot = Attachment(hair.Model, "AS00_N_kami");
                CharacterAppearanceMotion.HairLength? length = null;
                IReadOnlyDictionary<string, Transform3D>? hairPose = null;

                if (hair.Motion is not null)
                {
                    if (!liveSliders && hair.SampledLength == adjustment && hair.SampledPose is not null)
                    {
                        hairPose = hair.SampledPose;
                    }
                    else
                    {
                        length = CharacterAppearanceMotion.BindHair(Frames(hairRoot), hair.Motion);
                        hairPose = length?.Sample(adjustment);

                        // Creator resamples into a mutable dictionary. Only fixed poses can cross scenes.
                        if (!liveSliders && partner is not null)
                            hair = hair with
                            {
                                SampledLength = adjustment,
                                SampledPose = hairPose
                            };
                    }
                }

                partner?.Hair.TryAdd(key, hair);

                var hairRig = new CharacterRig(model, rigName);
                var hairMeshes = new List<MeshInstance3D>();
                Func<string, bool> hairVisibility = ModelVisibility(hair.Model, static name => name.StartsWith("A00_O_kami", StringComparison.Ordinal));
                AddMeshes(model, hair.Model, hairRoot, head, colors, hairVisibility, pose: hairPose, skinRig: hairRig, created: hairMeshes, skinRigidFrames: true, preparedMeshes: prepared?.Meshes(hair.Model));

                if (hair.Physics is { Bodies.Length: > 0 } hairPhysics)
                    physics.Hair.Attach(hairRig.Skeleton, hairPhysics, hairRoot);

                foreach (MeshInstance3D mesh in hairMeshes)
                    mesh.Show();

                if (ruleTargets is null)
                    return null;

                var part = new CreatorHairPart(hairMeshes, hairRig, UpdateHairPose)
                {
                    RuleTargets = CreatorModelTargets.Defer(hair.Model, hairRig, hairRoot)
                };

                ruleTargets.Add(part.RuleTargets);

                return part;

                void UpdateHairPose(byte updatedHairLength, Transform3D headDelta)
                {
                    // Only the Creator shape callback updates hair and it always builds a rig.
                    CharacterSkeleton hairSkeleton = hairRig!.Skeleton;

                    bool reset = updatedHairLength == adjustment;

                    if (!reset)
                    {
                        Dictionary<string, Transform3D>? adjusted = length?.Sample(updatedHairLength);
                        UpdateCreatorRest(hairSkeleton, FrameTransforms(hairRoot, head, pose: adjusted));
                        adjustment = updatedHairLength;
                    }

                    int rootBone = hairRig.Find(hairRoot.Name);
                    hairSkeleton.ApplyHairRoot(rootBone, headDelta, reset);
                }
            }

            void SelectHair(int hairPartIndex, ReadOnlySpan<byte> cardFields)
            {
                if (creatorHairParts is not null && creatorHairParts.Remove(hairPartIndex, out CreatorHairPart? previousHairPart))
                    RemoveHair(previousHairPart);

                var key = HairKey.FromCard(cardFields, hairPartIndex);
                byte adjustment = cardFields[OriginalCardFields.HairAdjust0 + hairPartIndex];
                var rigName = $"HairRig{hairPartIndex}_{key.Slot}_{key.Flip}";
                CreatorHairPart? part = BuildHair(key, adjustment, rigName);

                if (part is not null)
                    creatorHairParts![hairPartIndex] = part;
            }

            void SelectHairLayers(int hairPartIndex)
            {
                IReadOnlyList<AauExtraHair> selections = overrides!.ExtraHair(hairPartIndex);
                CreatorHairLayer[] previous = creatorHairLayers?[hairPartIndex] ?? [];
                CreatorHairLayer[] layers = creatorHairLayers is null || previous.Length == selections.Count ? previous : new CreatorHairLayer[selections.Count];
                int oldEnd = previous.Length;
                int newEnd = selections.Count;

                while (oldEnd > 0 && newEnd > 0 && previous[oldEnd - 1].Selection == selections[newEnd - 1])
                {
                    oldEnd--;
                    newEnd--;
                }

                if (oldEnd != newEnd && oldEnd < previous.Length)
                    Array.Copy(previous, oldEnd, layers, newEnd, previous.Length - oldEnd);

                for (int index = newEnd; index < oldEnd; index++)
                {
                    if (previous[index].Part is { } removed)
                        RemoveHair(removed);
                }

                for (var index = 0; index < newEnd; index++)
                {
                    AauExtraHair selection = selections[index];
                    CreatorHairLayer prior = index < oldEnd ? previous[index] : default;
                    CreatorHairPart? part = prior.Part;
                    var key = HairKey.FromPiece(hairPartIndex, selection);

                    if (prior.Selection is null || HairKey.FromPiece(hairPartIndex, prior.Selection) != key)
                    {
                        if (part is not null)
                            RemoveHair(part);

                        var rigName = $"HairRig{hairPartIndex}_{selection.Slot}_{selection.Flip}_Extra{index}";
                        part = BuildHair(key, selection.Adjustment, rigName);
                    }

                    if (creatorHairLayers is not null)
                        layers[index] = new CreatorHairLayer(selection, part);
                }

                if (creatorHairLayers is not null)
                    creatorHairLayers[hairPartIndex] = layers;
            }

            void RemoveHair(CreatorHairPart part)
            {
                if (part.RuleTargets is { } removed)
                    ruleTargets!.Remove(removed);

                colors.ReleasePaletteMaterials(part.Meshes);

                foreach (MeshInstance3D mesh in part.Meshes)
                {
                    model.RemoveChild(mesh);
                    mesh.Free();
                }

                if (part.Rig is not null)
                {
                    physics.Hair.Detach(part.Rig.Skeleton);
                    model.RemoveChild(part.Rig.Skeleton);
                    part.Rig.Skeleton.Free();
                }
            }

            void UpdateWardrobePart(int part)
            {
                using var wardrobeAssetContext = new Assets.CharacterAssetContext(member);
                geometry!.Outfit = wardrobe![(int)activeUseCase];
                geometry!.RefreshPart(part);
            }

            void SelectSkirt()
            {
                using var skirtAssetContext = new Assets.CharacterAssetContext(member);
                geometry!.Outfit = wardrobe![(int)activeUseCase];
                geometry!.SelectSkirt?.Invoke();
            }

            bool SelectLegs(bool outdoor)
            {
                using var legAssetContext = new Assets.CharacterAssetContext(member);
                geometry!.Outfit = wardrobe![(int)activeUseCase];

                return geometry.SelectLegs?.Invoke(outdoor) == true;
            }

            EncounterClothing.FootwearState ReadEncounterFootwear(EncounterClothing.Footwear selected)
            {
                WardrobeOutfit current = geometry!.Outfit;
                int socks = selected.ResolveSocks(current.Socks);
                int shoes = selected.Shoes ?? (outdoorShoes ? current.OutdoorShoes : current.IndoorShoes);

                return new EncounterClothing.FootwearState(socks > 0, shoes > 0, socks != current.Socks);
            }

            void UpdateEyeTextures(RosterMember updated)
            {
                byte[] native = updated.NativeCard!;
                overrides!.ApplyEyeEdits(updated.EditedAauEyes);
                colors.RefreshEyeTextures(native.AsSpan(RosterCard.PreviewLength(native)));
            }

            bool ChangeUseCase(int requestedUseCase)
            {
                WardrobeOutfit requested = wardrobe![requestedUseCase];

                if (requested.Style != originalOutfitSlot)
                    return false;

                activeUseCase = (WardrobeSlot)requestedUseCase;
                geometry!.Colors.UseCase = activeUseCase;

                foreach (EditableLegs choice in geometry.LegChoices!.Values)
                    choice.Colors.UseCase = activeUseCase;

                SelectLegs(outdoorShoes);
                SelectSkirt();

                for (var part = 0; part < WardrobeOutfit.PaletteColorCount; part++)
                    geometry.RefreshPart(part);

                return true;
            }

            Func<string, bool> FaceVisibility(XxModel source, bool keepLayers)
            {
                bool showEffects = previewBinding.HasValue || conversationClip.HasValue || encounter is not null;
                string lipFrame = prefix + "_O_kutibil";

                return ModelVisibility(source, StockFaceVisible, ReplacementFaceVisible);

                bool StockFaceVisible(string name)
                {
                    if (name == MouthLiquidFrame)
                        return colors.KeepMouthLiquid;

                    return (showEffects && CharacterFaceEffects.IsEffectFrame(name)) || FaceFrame(name, prefix, colors) || (keepLayers && CreatorFaceLayer(name, prefix));
                }

                bool ReplacementFaceVisible(string name)
                {
                    if (name == MouthLiquidFrame)
                        return colors.KeepMouthLiquid;

                    if (CharacterFaceEffects.IsEffectFrame(name))
                        return showEffects;

                    if (name == lipFrame)
                        return FaceFrame(name, prefix, colors);

                    return keepLayers || !CreatorFaceLayer(name, prefix) || FaceFrame(name, prefix, colors);
                }
            }

            FaceBuild BuildFace(Node3D meshParent, XxModel faceModel, ReadOnlySpan<byte> cardFields, CharacterFaceExpression? expression, List<MeshInstance3D>? created, CharacterRig? temporaryRig = null, IReadOnlyDictionary<string, MeshInstance3D>? materialSources = null)
            {
                string faceAttachmentName = prefix + "_N_kao";
                XxFrame root = Attachment(faceModel, faceAttachmentName);

                if (temporaryRig is null)
                    ruleTargets?.Add(CreatorModelTargets.Defer(faceModel, faceRenderRig, root));

                CharacterFaceAnimation? animation = null;

                if (faceAnimationMotion is not null)
                {
                    IEnumerable<XxFrame> animationFrames = Frames(root);
                    int browStyle = cardFields[OriginalCardFields.Eyebrow];
                    CharacterFaceExpression initialExpression = expression ?? new CharacterFaceExpression(0, CharacterFaceAnimation.MaximumOpenness, 0, photoPosing ? CharacterFaceAnimation.MaximumOpenness : 0, false);

                    animation = new CharacterFaceAnimation(animationFrames, faceAnimationMotion, browStyle, initialExpression)
                    {
                        ExpressionMotion = photoPosing ? null : faceMotion,
                        PoserEditing = !campus && previewBinding?.SequencePlayback == true
                    };
                }

                PreparedFace? preparedFace = expression is null && ReferenceEquals(faceModel, prepared?.Face) ? prepared?.MorphedFace : null;

                // ApplyFace changes vertices in place. Keep the source for the next scene's expression tracks.
                if (partner is not null && preparedFace is null)
                    root = PreparedEncounterModels.CloneFace(root);

                CharacterAppearanceMotion.FacePose facePose = preparedFace?.Pose ?? CharacterAppearanceMotion.ApplyFace(Frames(root), faceMotion, faceEdit, cardFields, expression);

                if (partner is not null)
                    partner.MorphedFace = preparedFace ?? new PreparedFace(root, facePose, faceMotion, faceAnimationMotion);

                Dictionary<string, XxVertex[]> blink = facePose.Blink;
                Transform3D? brow = facePose.ClosedBrow;

                Dictionary<string, Transform3D>? closedPose = brow is { } closedBrow
                    ? new Dictionary<string, Transform3D>(facePose.Pose, StringComparer.Ordinal)
                    {
                        [CharacterAppearanceMotion.BrowBone] = closedBrow
                    }
                    : null;

                Func<string, bool> isFaceFrameVisible = liveSliders ? FaceVisibility(faceModel, true) : faceVisibility;

                if (previewBinding?.EmoteFrames is { } emotes)
                    foreach (XxFrame frame in Frames(root))
                    {
                        if (frame.Name != "A00_U_emojis")
                            continue;

                        foreach (XxFrame group in frame.Children)
                        {
                            foreach (XxFrame part in Frames(group))
                            {
                                if (part.Surfaces.Length != 0)
                                    emotes[part.Name] = group.Name;
                            }
                        }

                        // AA2U's emotes are authored hidden. Studio needs these meshes available for toggling.
                        Func<string, bool> visible = isFaceFrameVisible;
                        isFaceFrameVisible = IncludeEmotes;

                        break;

                        bool IncludeEmotes(string name) => emotes.ContainsKey(name) || visible(name);
                    }

                IReadOnlyDictionary<string, Transform3D> faceLocalPose = facePose.Pose;
                CharacterRig? faceSkinRig = temporaryRig ?? faceRenderRig;
                Dictionary<string, Transform3D> rig = AddMeshes(meshParent, faceModel, preparedFace?.Root ?? root, head, colors, isFaceFrameVisible, pose: faceLocalPose, skinRig: faceSkinRig, blink: blink, closedPose: closedPose, created: created, faceAnimation: animation, materialSources: materialSources, skinRigidFrames: photoPosing || cardPose is not null, preparedMeshes: prepared?.Meshes(faceModel));

                if (bindShape is not null)
                    foreach (MeshInstance3D mesh in meshParent.GetChildren().OfType<MeshInstance3D>())
                    {
                        string name = SourceFrame(mesh);

                        if (CreatorFaceLayer(name, prefix))
                            mesh.Visible = faceVisibility(name);
                    }

                return new FaceBuild(rig, animation);
            }
        }
        catch
        {
            model.Free();

            throw;
        }
        finally
        {
            ReleasePreparation();
        }

        void ReleasePreparation()
        {
            if (sharedTextures?.Building is { } building)
            {
                building.Previous = null;
                sharedTextures.Building = null;
            }

            prepared?.ReleasePreparedBuffers();
            prepared = null;
        }
    }

    internal readonly record struct SceneChange(CharacterAppearanceState Appearance, bool Outdoor, int? Clip, ConversationPresentation Conversation, EncounterBinding? Encounter, CharacterLightingBinding? Lighting, Action<Action<float, float, double>>? BindFace, Action<Action<Func<int, Vector3?>?>>? BindGaze, PreparedEncounterModels Prepared);

    internal readonly record struct BuildResult(Node3D Model, WardrobeActions? WardrobeActions, Action<int, CharacterFaceExpression?>? ChangeConversationPose)
    {
        internal PreparedEncounterModels? Partner { get; init; }
        internal RenderedOutfit? Replacement { get; init; }
        internal IReadOnlyList<CreatorModelTargets> RuleTargets { get; init; } = [];
        internal CardModelOverrides? CreatorRuleOverrides { get; init; }
        internal Func<int, bool>? ChangeUseCase { get; init; }
        internal CharacterConversationAnimation? EditorAnimation { get; init; }
        internal int LastEditorPoseNumber { get; init; }
        internal Action<double>? UpdateCardGaze { get; init; }
        internal Action<AauSliderValue[]>? UpdateAauSliders { get; init; }
        internal Action<RosterMember>? UpdateEyeTextures { get; init; }
        internal Action<string?>? UpdateHairHighlight { get; init; }
        internal EncounterClothing? Clothing { get; init; }
        internal MotionRig? MotionRig { get; init; }
        internal Action<RosterMember>? DressCatalogModel { get; init; }
    }

    internal readonly record struct PreviewBinding(Action<Func<byte[], RosterMember, bool>, Action>? BindShape, int PoseNumber, HashSet<string>? TextureNames)
    {
        internal bool SequencePlayback { get; init; }
        internal Dictionary<string, string>? EmoteFrames { get; init; }
        internal CampusResources? CampusResources { get; init; }
        internal WardrobeOutfit? CampusOutfit { get; init; }
        internal Action<Action<CharacterFaceExpression, float?>>? BindPhotoFace { get; init; }
    }

    internal sealed record MotionRig(CharacterSkeleton Body, CharacterSkeleton Face, CharacterFaceAnimation? FaceAnimation, CharacterPhysics Physics)
    {
        internal CampusLegs? Footwear { get; set; }
        internal Func<EncounterOutfit, bool>? ChangeCampusClothing { get; init; }
        internal Func<EncounterOutfit, PreparedClothing>? PrepareCampusBody { get; init; }
        internal required NativeRig.BoundHead Head { get; init; }
        internal CharacterConversationFace? Controller { get; init; }
        internal CharacterTongue? Tongue { get; init; }
        internal CharacterFaceEffects.MotionEffects? FaceEffects { get; init; }

        internal void MoveHead(bool reset)
        {
            NativeRig.MoveHead(Head.Binding, Head.Pieces, reset);
        }

        internal void ResetSprings()
        {
            Physics.ResetSprings();
        }
    }

    private sealed record FaceBuild(Dictionary<string, Transform3D> Rig, CharacterFaceAnimation? Animation);
}