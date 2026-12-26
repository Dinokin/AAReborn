using System.Buffers;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Settings;
using AAReborn.Storage;
using Godot;
using Godot.Collections;
using Array = System.Array;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private const string Maker = "jg2e01_00_00";
    private const string MakerTextures = "jg2e03_00_00";
    private const string Clothing = "jg2p01_00_00";
    private const string ClothingTextures = "jg2p03_00_00";
    private const int FramePartNameOffset = 6;
    private const float ThumbnailHeadHeight = 18;
    private const int FigureCount = 3;
    internal const string RibbonBone = "a01_J_ribon_01";
    internal const string AlternateRibbonBone = "a01_J_ribon_n_01";
    private const int HairPartCount = 4;
    private const int SizeMidpoint = 50;
    private const float PercentReciprocal = 0.01f;
    private const int MaximumOpenness = 9;
    private const int MaximumBoneInfluences = 4;
    private const int RgbaBytes = 4;
    private const int CardFaceSlotOffset = OriginalCardFields.Face;
    internal const int MaximumSkirtLength = 2;
    private const int FirstSkirtLiftConversationClip = 45;
    private const int LastSkirtLiftConversationClip = 47;
    private const int ShowThatConversationClip = 50;
    private const int LastMaleStockOutfit = 3;
    private const int LastFemaleStockOutfit = 7;
    private const int NakedFemaleOutfitSlot = 5;
    private const int NakedMaleOutfitSlot = 3;
    private const string StockFemaleMosaicFrame = "A00_O_Smoza00";
    private const int NoConversationClip = -1;
    private const int ShoeSelectionCount = 5;
    private const int MaximumSockSelection = 5;
    private const float DefaultMouthWidthMaximum = 1.2f;
    private const float DefaultMouthWidthMinimum = 0.8f;
    private const int DefaultConversationClip = 59;
    private const int CardSkinColorOffset = OriginalCardFields.SkinColor;
    private const int CardMosaicOffset = OriginalCardFields.Mosaic;
    private const int CardIrisShapeOffset = OriginalCardFields.IrisShape;
    private const int CardEyelidOffset = OriginalCardFields.Eyelid;
    private const int CardUpperLashOffset = OriginalCardFields.UpperLash;
    private const int CardLowerLashOffset = OriginalCardFields.LowerLash;
    private const int CardMoleOffset = OriginalCardFields.Mole0;

    private const int EditingClipOffset = 4;

    private const string CreatorGlassesOffsetMetadata = "creator_glasses_offset";
    private const string GlassesAnchorName = "AS00_N_megane";
    private const string WornCondomFrame = "S00_O_gomu00";
    private const string StrapOnFrame = "A00_O_dan00";
    private const string EncounterAccessoryVisibleMetadata = "encounter_accessory_visible";

    internal const string WaistBone = "a01_J_Spin_010";
    internal static readonly CharacterFaceExpression InitialTongueState = new(0, MaximumOpenness, 0, MaximumOpenness, false);
    private static readonly string[] ClothingStems = ["sailor", "huku", "mizugi", "suit"];
    private static readonly string[] SkirtBranchNames = ["A00_null_Lo", "A00_null_So", "A00_null_Su_n"];

    private static readonly Transform3D CatalogHeadTransform = new(Basis.Identity, new Vector3(0, ThumbnailHeadHeight, 0));

    private static Appearance CatalogAppearance(RosterMember member, ReadOnlySpan<byte> cardFields) => new(cardFields, CharacterAppearanceState.Uniform.ReadOutfit(member), member.ModelGender == 0, 1, 0, CardModelOverrides.FromMember(member), false, false);

    internal static void AddCatalogHair(Node3D model, RosterMember member, int part)
    {
        using var assetContext = new Assets.CharacterAssetContext(member);
        byte[] card = member.ModelCard!;
        Span<byte> fields = card.AsSpan(RosterCard.PreviewLength(card));

        if (ReadHair(HairKey.FromCard(fields, part) with
        {
            Flip = 0
        }, null) is not { } hair)
            return;

        XxFrame root = Attachment(hair.Model, "AS00_N_kami");
        System.Collections.Generic.Dictionary<string, Transform3D>? pose = CharacterAppearanceMotion.BindHair(Frames(root), hair.Motion)?.Sample(fields[OriginalCardFields.HairAdjust0 + part]);
        AddMeshes(model, hair.Model, root, CatalogHeadTransform, CatalogAppearance(member, fields), static name => name.StartsWith("A00_O_kami", StringComparison.Ordinal), pose: pose);
    }

    internal static CatalogModel BuildCatalogHead(RosterMember member, CharacterLightingBinding lighting, string field)
    {
        using var assetContext = new Assets.CharacterAssetContext(member);
        byte[] nativeCardBytes = member.ModelCard!;
        int previewLength = RosterCard.PreviewLength(nativeCardBytes);
        Span<byte> cardFields = nativeCardBytes.AsSpan(previewLength);
        bool male = member.ModelGender == 0;
        Appearance colors = CatalogAppearance(member, cardFields);

        var model = new Node3D
        {
            Name = "CatalogHead"
        };

        try
        {
            string prefix = male ? "S00" : "A00";
            var faceName = $"{prefix}_10_{cardFields[CardFaceSlotOffset]:00}_00.xx";
            byte[]? faceModelBytes = ReadModelBytes(Maker, faceName, "jg2e01_", null);
            XxModel face = ParseModel(faceName, faceModelBytes);
            string faceAttachmentName = prefix + "_N_kao";
            XxFrame faceRoot = Attachment(face, faceAttachmentName);
            string faceMotionName = Path.ChangeExtension(faceName, ".xa");
            byte[]? faceMotion = ReadModelBytes(Maker, faceMotionName, "jg2e01_", null);
            string faceEditName = male ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa";
            byte[]? faceEdit = Assets.Instance.ReadMember(Maker, faceEditName);
            var variableFrames = new HashSet<string>(StringComparer.Ordinal);
            Action<int>? applyBrows = field == "eyebrow" ? CharacterAppearanceMotion.PrepareCatalogBrows(faceMotion, Frames(faceRoot), variableFrames) : null;
            var frameOrder = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);

            if (field is not ("hair" or "glasses" or "face"))
            {
                bool textureChoice = field is "eyeTexture" or "eyeHighlight" or "lipColor";

                foreach (XxFrame frame in Frames(faceRoot))
                {
                    if (frame.Surfaces.Length == 0)
                        continue;

                    frameOrder.TryAdd(frame.Name, frameOrder.Count);

                    if (textureChoice ? UsesCatalogTexture(face, frame, field) : frame.Name.Length > FramePartNameOffset && NumberedFaceLayer(frame.Name.AsSpan(FramePartNameOffset))?.Field == field)
                        variableFrames.Add(frame.Name);
                }
            }

            System.Collections.Generic.Dictionary<string, Transform3D> facePose = CharacterAppearanceMotion.ApplyFace(Frames(faceRoot), faceMotion, faceEdit, cardFields, null).Pose;
            var fixedMeshes = new List<MeshInstance3D>();
            System.Collections.Generic.Dictionary<string, Transform3D> anchors = AddMeshes(model, face, faceRoot, CatalogHeadTransform, colors, IsFixedFrame, pose: facePose, created: fixedMeshes);

            var light = new CharacterLighting
            {
                Name = "CharacterLighting"
            };

            light.Configure(lighting);
            model.AddChild(light);
            model.AddChild(new CharacterDisplaySettings());

            if (field != "glasses")
                AddGlasses(member);

            if (field == "glasses")
                return new CatalogModel(model, AddGlasses);

            return new CatalogModel(model, variableFrames.Count == 0 ? null : AddFaceChoice);

            bool IsFixedFrame(string name) => !variableFrames.Contains(name) && FaceFrame(name, prefix, colors);

            void AddFaceChoice(RosterMember selection)
            {
                byte[] card = selection.ModelCard!;
                Span<byte> fields = card.AsSpan(RosterCard.PreviewLength(card));
                applyBrows?.Invoke(fields[OriginalCardFields.Eyebrow]);
                Appearance palette = CatalogAppearance(selection, fields);
                var added = new List<MeshInstance3D>();
                AddMeshes(model, face, faceRoot, CatalogHeadTransform, palette, SelectedFrame, created: added, positionedFrames: anchors);
                var fixedIndex = 0;

                foreach (MeshInstance3D mesh in added)
                {
                    int order = frameOrder[SourceFrame(mesh)];

                    while (fixedIndex < fixedMeshes.Count && frameOrder[SourceFrame(fixedMeshes[fixedIndex])] < order)
                        fixedIndex++;

                    model.MoveChild(mesh, fixedIndex < fixedMeshes.Count ? fixedMeshes[fixedIndex].GetIndex() : light.GetIndex());
                }

                bool SelectedFrame(string name) => variableFrames.Contains(name) && FaceFrame(name, prefix, palette);
            }

            void AddGlasses(RosterMember selection)
            {
                byte[] card = selection.ModelCard!;
                int slot = card[RosterCard.PreviewLength(card) + OriginalCardFields.Glasses];

                if (slot == 0 || !anchors.TryGetValue(GlassesAnchorName, out Transform3D anchor))
                    return;

                var name = $"AS00_3{slot - 1}_00_00.xx";

                if (ReadModelBytes(Maker, name, "jg2e01_", null) is { } glassesBytes)
                {
                    XxModel glasses = ParseModel(name, glassesBytes);
                    AddMeshes(model, glasses, Attachment(glasses, GlassesAnchorName), anchor, colors, ModelVisibility(glasses, static frame => frame.Contains("_O_", StringComparison.Ordinal)));
                }
            }
        }
        catch
        {
            model.Free();

            throw;
        }
    }

    private static bool UsesCatalogTexture(XxModel model, XxFrame frame, string field)
    {
        foreach (XxSurface surface in frame.Surfaces)
        {
            if (surface.MaterialIndex < 0)
                continue;

            string material = model.Materials[surface.MaterialIndex].Name;
            int separator = material.IndexOf("_M_", StringComparison.Ordinal);
            ReadOnlySpan<char> part = material.AsSpan(separator < 0 ? 0 : separator + 3);

            if (field switch
            {
                "eyeTexture" => part is "meL" or "meR",
                "eyeHighlight" => part is "mehi",
                "lipColor" => part is "kutibil",
                _ => throw new ArgumentOutOfRangeException(nameof(field))
            })
                return true;
        }

        return false;
    }

    public static BuildResult Build(
        RosterMember member, int useCase, bool outdoorShoes, WardrobePreviewMode wardrobeMode, int? conversationClip, EncounterBinding? encounter = null, Action<Action<float, float, double>>? bindFaceAnimation = null, Action<Action<Func<int, Vector3?>?>>? bindGazeTarget = null, CharacterLightingBinding? lighting = null, Action<Action<byte[], AauTanEdits>>? bindPalette = null, EncounterOutfit? previewOutfit = null, CreatorPreviewBinding? creatorPreview = null, CardRenderPose? cardPose = null,
        ConversationPresentation conversation = default, PreparedEncounterModels? preparedModels = null)
    {
        using var assetContext = new Assets.CharacterAssetContext(member);
        bool catalog = wardrobeMode == WardrobePreviewMode.Catalog;
        WardrobeActions? wardrobeActions = null;
        Action<int, CharacterFaceExpression?>? changeConversationPose = null;
        CharacterAppearanceState appearanceState = conversation.Appearance ?? new CharacterAppearanceState((WardrobeSlot)useCase, ClothingPreviewState.Dressed);
        AauMemberAppearance? style = appearanceState.ResolveStyle(member);
        CampusResources? resources = creatorPreview?.CampusResources;
        bool campus = resources is not null;
        WardrobeOutfit[]? wardrobe = !campus && encounter is null && wardrobeMode != WardrobePreviewMode.ReadOnly ? member.Wardrobe : null;

        // Each build owns its texture dictionaries, even if two outfit requests overlap.
        if (resources is not null && preparedModels is null)
            resources.WardrobeSources.Remove(member, out preparedModels);

        PreparedEncounterModels? prepared = preparedModels is { } candidate && candidate.Matches(member, style) ? candidate : null;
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

        bool photoPosing = creatorPreview.HasValue;
        bool staged = wardrobeMode == WardrobePreviewMode.Poser;
        Action<Func<byte[], RosterMember, bool>, Action>? bindShape = creatorPreview?.BindShape;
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
        WardrobeOutfit outfit = creatorPreview?.CampusOutfit ?? appearanceState.ReadOutfit(member);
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
        System.Collections.Generic.Dictionary<string, Transform3D>? restPose = encounter?.Replacing?.RestPose;

        System.Collections.Generic.Dictionary<string, Transform3D> RestPose()
        {
            if (restPose is not null)
                return restPose;

            restPose = new System.Collections.Generic.Dictionary<string, Transform3D>(StringComparer.Ordinal);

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
        int lastEditorPoseNumber = photoPosing && !campus && poseBytes is not null ? CharacterPose.LastAuthoredClip(poseBytes) : 0;
        int editorClip = creatorPreview is { PoseNumber: var poseNumber } && poseNumber <= lastEditorPoseNumber ? poseNumber : 0;

        OriginalPersonality? personality = Assets.Instance.Personalities.Find(member.Personality);
        int chest = appearance[OriginalCardFields.ChestSize];
        RibbonFit? ribbons = !male && figure < FigureCount ? RibbonFit.Create(figure, appearance) : null;
        int waist = appearance[OriginalCardFields.Waist];
        int openingClip = wardrobeMode == WardrobePreviewMode.Neutral ? WardrobePose.NeutralClip(male) : male && wardrobe is null ? 1 : PreviewClip(personality);
        bool editable = wardrobeMode != WardrobePreviewMode.Neutral && wardrobe is not null && poseBytes is not null;
        int editingClip = male ? 1 : editable ? PreviewClip(personality, true) : openingClip;
        // Build the skeleton, colliders and joint frames in the same pose before physics starts.
        int initialClip = cardPose?.Clip ?? (dialoguePoses is not null && conversationClip is { } clip && CharacterPose.IsClipIndex(clip) ? clip : dialoguePoses is not null ? PreviewClip(personality, conversation: true) : photoPosing ? editorClip : wardrobeMode is WardrobePreviewMode.KeepEditPose or WardrobePreviewMode.Catalog && editable ? WardrobePose.EditClip(male, openingClip, editingClip) : openingClip);
        System.Collections.Generic.Dictionary<string, Transform3D> rig = encounter?.Replacing?.BasePose ?? ReadPreviewRig(initialClip);

        var model = new Node3D
        {
            Name = "CharacterModel"
        };

        model.SetMeta("preview_clip", initialClip);

        if (sharedTextures is not null)
            sharedTextures.Building = new RenderedMeshes
            {
                Model = model,
                Previous = conversationPartner ? prepared?.Rendered : null,
                ShareGeometry = conversationPartner && prepared?.Rendered is not null
            };

        System.Collections.Generic.Dictionary<string, Transform3D> ReadPreviewRig(int clip)
        {
            byte[]? motion = dialoguePoses ?? poseBytes;
            System.Collections.Generic.Dictionary<string, Transform3D>? pose = encounter != null ? new System.Collections.Generic.Dictionary<string, Transform3D>(encounter.Pose, StringComparer.Ordinal) : motion is null ? null : CharacterPose.Read(motion, clip);

            if (cardPose is not null && pose is null)
            {
                var missingPoseMessage = $"Missing card animation pose {clip} in {poseName}.";

                throw new InvalidDataException(missingPoseMessage);
            }

            if (!male && figure < FigureCount)
            {
                System.Collections.Generic.Dictionary<string, Transform3D> chestAdjustedPose = pose ??= new System.Collections.Generic.Dictionary<string, Transform3D>(StringComparer.Ordinal);
                ApplyChestSize(RestPose(), chestAdjustedPose, figure, chest);
                ribbons?.Apply(RestPose(), chestAdjustedPose);
            }

            System.Collections.Generic.Dictionary<string, Transform3D> frames = FrameTransforms(skeleton.Root, Transform3D.Identity, pose: pose);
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
            physics.Hair = new JoltHair(bodyRig.Skeleton);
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

            if (!catalog && (male || figure < FigureCount))
            {
                physics.Hair.Colliders = prepared?.Colliders ?? ReadPhysics(Maker, FormattableString.Invariant($"{prefix}_00_{(male ? height : figure):D2}_00.bps"), resources, overrides);

                if (!male && encounter is { BodyOnly: false })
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

            if (!male && !staged && skinLiquidState is not null && encounter?.BodyOnly != true)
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
                    CreatorTextureNames = creatorPreview?.TextureNames,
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

            if (!male)
            {
                physics.Cloth = new JoltGarment
                {
                    Name = "Garment"
                };

                bodyRig.Skeleton.AddChild(physics.Cloth);
            }

            MountOutfit(appearance);

            if (encounter is { BodyOnly: true })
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
                bool clothedChest = palette.Style != NakedFemaleOutfitSlot && (encounter is null && conversationClothing is null ? variant != (int)ClothingPreviewState.Naked : (EncounterMotion.BodyVariant)variant is EncounterMotion.BodyVariant.Dressed or EncounterMotion.BodyVariant.Underwear);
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
                bodyColors.Patterns = previous?.Patterns ?? encounter?.Patterns;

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

            Node3D[] HeadAttachments()
            {
                Array<Node> children = model.GetChildren();
                var attachments = new Node3D[Math.Max(0, children.Count - headAttachmentStart)];
                var count = 0;

                for (int index = headAttachmentStart; index < children.Count; index++)
                {
                    if (children[index] is Node3D attachment)
                        attachments[count++] = attachment;
                }

                if (count < attachments.Length)
                    Array.Resize(ref attachments, count);

                return attachments;
            }

            head = NativeAnimation.FitHead(head, appearance[OriginalCardFields.HeadSize], appearance[OriginalCardFields.HeadLength]);
            FormattableString faceNameFormat = $"{prefix}_10_{faceSlot:D2}_00.xx";
            string faceName = FormattableString.Invariant(faceNameFormat);
            AssetFile? faceFile = prepared is null ? ReadModelAsset(Maker, faceName, "jg2e01_", overrides) : null;
            XxModel face = prepared?.Face ?? (bindShape is null ? ParseFaceModelAsset(faceName, faceFile, overrides) : ParseModelAsset(faceName, faceFile, overrides));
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
            System.Collections.Generic.Dictionary<string, Transform3D> faceRig = builtFace.Rig;
            CharacterFaceAnimation? activeFaceAnimation = builtFace.Animation;
            CharacterFaceExpression? lastPhotoExpression = null;
            float editorEyes = MaximumOpenness;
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

            var creatorHairParts = new System.Collections.Generic.Dictionary<int, CreatorHairPart>();
            CreatorHairLayer[][]? creatorHairLayers = liveSliders ? new CreatorHairLayer[HairPartCount][] : null;

            for (var hairPartIndex = 0; hairPartIndex < HairPartCount; hairPartIndex++)
            {
                SelectHair(hairPartIndex, appearance);

                if (overrides is not null)
                    SelectHairLayers(hairPartIndex);
            }

            var creatorGlasses = new System.Collections.Generic.Dictionary<byte, List<MeshInstance3D>>();
            CreatorModelTargets? glassesTargets = null;
            SelectGlasses(appearance[OriginalCardFields.Glasses], true);
            member.ModuleVisuals.Bind(model, ApplyModuleFaceVisibility);

            if (!Meshes(model).Any())
                throw new InvalidDataException("No drawable character meshes were found.");

            System.Collections.Generic.Dictionary<string, Transform3D>? fittedChestPose = null;
            int fittedChestSize = default;

            System.Collections.Generic.Dictionary<string, Transform3D>? FittedChest()
            {
                if (male || figure >= FigureCount)
                    return null;

                if (fittedChestPose is null || fittedChestSize != chest)
                {
                    fittedChestPose ??= new System.Collections.Generic.Dictionary<string, Transform3D>(StringComparer.Ordinal);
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
            physics.Head = BindMotionHead(bodyRig, model, headAttachmentStart, rig["a01_J_Neck_03"]);

            if (creatorPreview?.SequencePlayback == true)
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
                Node3D[] headAttachments = HeadAttachments();
                var playback = new CharacterConversationAnimation.Playback(poseBytes, initialClip, BindConversationPose(), photoPosing ? CharacterConversationAnimation.PlaybackMode.Editor : CharacterConversationAnimation.PlaybackMode.FixedPreview);
                var animation = CharacterConversationAnimation.Create(model, new CharacterConversationAnimation.PoseRig(bodyRig, headAttachments, rig["a01_J_Neck_03"], physics), playback, faceController);

                if (photoPosing)
                    editorAnimation = animation;
            }

            if (photoPosing)
            {
                faceController?.DisableEditorCameraTracking();
                float? photoTongue = null;
                creatorPreview?.BindPhotoFace?.Invoke(SelectPhotoFace);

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

            Node3D[] playbackAttachments = [];
            Transform3D originalNeck = default;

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
                    encounter.Bind(bodyRig.Skeleton, playbackAttachments, originalNeck, male ? ReadEncounterAnatomyAttachment(skeleton.Root, bodyRig) : null);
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

                        bodyAnimation = CharacterConversationAnimation.Create(model, new CharacterConversationAnimation.PoseRig(bodyRig, playbackAttachments, originalNeck, physics), playback, faceController);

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
                    if (CharacterPose.IsClipIndex(clip))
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
                    activeFaceAnimation?.Apply(MaximumOpenness, 0);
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
            {
                playbackAttachments = HeadAttachments();
                originalNeck = rig["a01_J_Neck_03"];
                BindPlayback(bindFaceAnimation);
            }
            else if (bindShape is null && cardPose is null && wardrobeActions is { } actions && editable)
            {
                Node3D[] headAttachments = HeadAttachments();

                wardrobeActions = actions with
                {
                    UpdatePose = WardrobePose.Create(model, bodyRig.Skeleton, physics, headAttachments, rig["a01_J_Neck_03"], ReadPreviewRig, male, initialClip, editingClip)
                };
            }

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
                var bodyTargets = new System.Collections.Generic.Dictionary<string, MeshInstance3D>(StringComparer.Ordinal);

                foreach (MeshInstance3D bodyMesh in model.GetNode<EditorOutfitMeshes>(EditorOutfitMeshes.NodeName).GetChildren().OfType<MeshInstance3D>())
                {
                    string name = bodyMesh.Name;

                    if (bodyNames.Contains(name))
                        bodyTargets.Add(name, bodyMesh);
                }

                Transform3D creatorHeadDelta = Transform3D.Identity;
                var changedBodyFrames = new HashSet<int>();
                var refitHair = false;
                var refitCloth = false;
                updateAauSliders = UpdateAauSliders;
                bindShape(UpdateShape, FinishCreatorEdit);

                void FinishCreatorEdit()
                {
                    if (refitHair || physics.Hair.UsesChangedBones(changedBodyFrames))
                        physics.Hair.Refit();

                    if (refitCloth)
                        physics.Cloth?.Refit();

                    changedBodyFrames.Clear();
                    refitHair = false;
                    refitCloth = false;
                }

                bool UpdateShape(byte[] updatedCardFields, RosterMember updatedMember)
                {
                    using var shapeAssetContext = new Assets.CharacterAssetContext(updatedMember);
                    var changes = new OriginalCardFields.Changes(currentShape, updatedCardFields);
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
                    {
                        for (var hairPartIndex = 0; hairPartIndex < HairPartCount; hairPartIndex++)
                        {
                            if (changes.HairPart(hairPartIndex))
                                SelectHair(hairPartIndex, updatedCardFields);
                        }
                    }

                    if (glassesChanged)
                        SelectGlasses(updatedCardFields[OriginalCardFields.Glasses]);

                    bool headChanged = changes.Head;
                    bool hairChanged = headChanged || changes.Hair || hairPartsChanged || hairLayersChanged;

                    if (headChanged)
                        creatorHeadDelta = NativeAnimation.FitHead(rig["a01_J_Neck_03"], updatedCardFields[OriginalCardFields.HeadSize], updatedCardFields[OriginalCardFields.HeadLength], head);

                    if (hairChanged)
                    {
                        foreach ((int hairPartIndex, CreatorHairPart part) in creatorHairParts)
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
                        RefreshEditorAttachments();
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

                void RefreshEditorAttachments()
                {
                    physics.Head = BindMotionHead(bodyRig, model, headAttachmentStart, rig["a01_J_Neck_03"]);
                    Node3D[] attachments = HeadAttachments();

                    if (editorAnimation is not null)
                        editorAnimation.RefreshAttachments(attachments, creatorHeadDelta);
                    else
                        NativeAnimation.PlaceHead(BindHead(attachments, true), creatorHeadDelta, false);
                }

                void UpdateAauSliders(AauSliderValue[] records)
                {
                    CardModelOverrides.SliderChanges changes = overrides!.UpdateLiveSliders(records, changedBodyFrames);
                    refitCloth |= changes.Garment;

                    bool refreshGlasses = changes.Face && creatorGlasses.Count != 0;

                    if (refreshGlasses)
                    {
                        foreach (List<MeshInstance3D> meshes in creatorGlasses.Values)
                            UpdateGlassesOffset(meshes);
                    }

                    if (editorAnimation is not null)
                    {
                        editorAnimation.RefreshPose(changes.Rig, refreshGlasses);
                    }
                    else
                    {
                        Node3D[] attachments = HeadAttachments();
                        int headBone = bodyRig.Find("a01_J_Neck_03");
                        var origin = new NativeAnimation.HeadOrigin(rig["a01_J_Neck_03"], bodyRig.Skeleton.Handle, headBone);
                        NativeAnimation.PlaceHead(BindHead(attachments), creatorHeadDelta, changes.Rig, origin);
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
                System.Collections.Generic.Dictionary<XxFrame, RenderedFrame> previous = partner!.Rendered!.Frames;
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

                    int openingPose = dialoguePoses is not null && conversationClip is { } selected ? CharacterPose.IsClipIndex(selected) ? selected : PreviewClip(personality, conversation: true) : openingClip;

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

                    MountOutfit(fields, reusePose ? bodyColors : null);
                    partner.Rendered = sharedTextures.Building;
                    partner.Body = selectedBody;
                    partner.Skirt = skirt;

                    int firstAttachment = model.GetChildCount();

                    foreach (Node node in retained.GetChildren())
                        node.Reparent(model, false);

                    physics.Head = BindMotionHead(bodyRig, model, firstAttachment, originalNeck);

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
                NativeAnimation.PlaceHead(BindHead(playbackAttachments), rig["a01_J_Neck_03"], true, new NativeAnimation.HeadOrigin(originalNeck));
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

            Transform3D UpdateGlassesOffset(List<MeshInstance3D> meshes)
            {
                if (!liveSliders || faceRenderRig is null)
                    return Transform3D.Identity;

                int anchor = faceRenderRig.Find(GlassesAnchorName);
                Transform3D offset = faceRenderRig.Skeleton.RestOffset(anchor, faceRig[GlassesAnchorName]);

                foreach (MeshInstance3D mesh in meshes)
                    mesh.SetMeta(CreatorGlassesOffsetMetadata, offset);

                return offset;
            }

            void SelectGlasses(byte slot, bool initial = false)
            {
                if (glassesTargets is not null)
                {
                    ruleTargets!.Remove(glassesTargets);
                    glassesTargets = null;
                }

                foreach (List<MeshInstance3D> meshes in creatorGlasses.Values)
                {
                    colors.ReleasePaletteMaterials(meshes);

                    foreach (MeshInstance3D mesh in meshes)
                    {
                        model.RemoveChild(mesh);
                        mesh.Free();
                    }
                }

                creatorGlasses.Clear();

                if (slot == 0 || !faceRig.TryGetValue(GlassesAnchorName, out Transform3D glassesAnchor))
                    return;

                FormattableString glassesNameFormat = $"AS00_3{slot - 1}_00_00.xx";
                string glassesName = FormattableString.Invariant(glassesNameFormat);
                XxModel? glasses = prepared?.Glasses;

                if (glasses is null && ReadModelAsset(Maker, glassesName, "jg2e01_", overrides) is { } glassesFile)
                    glasses = ParseModelAsset(glassesName, glassesFile, overrides);

                if (glasses is not null)
                {
                    if (partner is not null)
                        partner.Glasses = glasses;

                    XxFrame glassesFrameRoot = Attachment(glasses, GlassesAnchorName);
                    var meshes = new List<MeshInstance3D>();
                    Func<string, bool> glassesVisibility = ModelVisibility(glasses, static name => name.Contains("_O_", StringComparison.Ordinal));
                    System.Collections.Generic.Dictionary<string, Transform3D> frames = AddMeshes(model, glasses, glassesFrameRoot, glassesAnchor, colors, glassesVisibility, created: meshes);
                    ruleTargets?.Add(glassesTargets = CreatorModelTargets.Defer(glasses, null, glassesFrameRoot, meshes.Count == 0 ? null : new CreatorModelTargets.BakedPose(meshes[0], frames)));
                    creatorGlasses.Add(slot, meshes);
                    Transform3D offset = UpdateGlassesOffset(meshes);

                    if (initial && offset != Transform3D.Identity)
                        NativeAnimation.PlaceHead(BindHead(meshes.ToArray()), Transform3D.Identity, false);

                    foreach (MeshInstance3D mesh in meshes)
                        mesh.Show();
                }
            }

            void ApplyModuleFaceVisibility()
            {
                CharacterModuleVisuals visuals = member.ModuleVisuals;

                if (!male && visuals.Override(ModuleFacePart.MouthLiquid) is { } mouthVisible)
                    SetMouthLiquidVisible(model, mouthVisible);

                if (visuals.Override(ModuleFacePart.Glasses) is { } glassesVisible)
                    foreach (List<MeshInstance3D> meshes in creatorGlasses.Values)
                    {
                        foreach (MeshInstance3D mesh in meshes)
                            mesh.Visible = glassesVisible;
                    }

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

                partner?.Hair.TryAdd(key, hairPart);

                if (hairPart is not { } hair)
                    return null;

                XxFrame hairRoot = Attachment(hair.Model, "AS00_N_kami");
                CharacterAppearanceMotion.HairLength? length = CharacterAppearanceMotion.BindHair(Frames(hairRoot), hair.Motion);
                System.Collections.Generic.Dictionary<string, Transform3D>? hairPose = length?.Sample(adjustment);

                if (bindShape is null)
                    length = null;

                var hairRig = new CharacterRig(model, rigName);
                var hairMeshes = new List<MeshInstance3D>();
                Func<string, bool> hairVisibility = ModelVisibility(hair.Model, static name => name.StartsWith("A00_O_kami", StringComparison.Ordinal));
                AddMeshes(model, hair.Model, hairRoot, head, colors, hairVisibility, pose: hairPose, skinRig: hairRig, created: hairMeshes, skinRigidFrames: true, preparedMeshes: prepared?.Meshes(hair.Model));

                if (hair.Physics is { Bodies.Length: > 0 } hairPhysics)
                    physics.Hair.Attach(hairRig.Skeleton, hairPhysics, hairRoot);

                var part = new CreatorHairPart(hairMeshes, hairRig, UpdateHairPose);

                if (ruleTargets is not null)
                {
                    part.RuleTargets = CreatorModelTargets.Defer(hair.Model, hairRig, hairRoot);
                    ruleTargets.Add(part.RuleTargets);
                }

                foreach (MeshInstance3D mesh in part.Meshes)
                    mesh.Show();

                return part;

                void UpdateHairPose(byte updatedHairLength, Transform3D headDelta)
                {
                    // Only the Creator shape callback updates hair and it always builds a rig.
                    CharacterSkeleton hairSkeleton = hairRig!.Skeleton;

                    bool reset = updatedHairLength == adjustment;

                    if (!reset)
                    {
                        System.Collections.Generic.Dictionary<string, Transform3D>? adjusted = length?.Sample(updatedHairLength);
                        UpdateCreatorRest(hairSkeleton, FrameTransforms(hairRoot, head, pose: adjusted));
                        adjustment = updatedHairLength;
                    }

                    int rootBone = hairRig.Find(hairRoot.Name);
                    hairSkeleton.ApplyHairRoot(rootBone, headDelta, reset);
                }
            }

            void SelectHair(int hairPartIndex, ReadOnlySpan<byte> cardFields)
            {
                if (creatorHairParts.Remove(hairPartIndex, out CreatorHairPart? previousHairPart))
                    RemoveHair(previousHairPart);

                var key = HairKey.FromCard(cardFields, hairPartIndex);
                byte adjustment = cardFields[OriginalCardFields.HairAdjust0 + hairPartIndex];
                var rigName = $"HairRig{hairPartIndex}_{key.Slot}_{key.Flip}";
                CreatorHairPart? part = BuildHair(key, adjustment, rigName);

                if (part is not null)
                    creatorHairParts[hairPartIndex] = part;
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
                bool showEffects = creatorPreview.HasValue || conversationClip.HasValue || encounter is not null;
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
                    CharacterFaceExpression initialExpression = expression ?? new CharacterFaceExpression(0, MaximumOpenness, 0, photoPosing ? MaximumOpenness : 0, false);

                    animation = new CharacterFaceAnimation(animationFrames, faceAnimationMotion, browStyle, initialExpression)
                    {
                        ExpressionMotion = photoPosing ? null : faceMotion,
                        PoserEditing = !campus && creatorPreview?.SequencePlayback == true
                    };
                }

                PreparedFace? preparedFace = expression is null && ReferenceEquals(faceModel, prepared?.Face) ? prepared?.MorphedFace : null;

                // ApplyFace changes vertices in place. Keep the source for the next scene's expression tracks.
                if (partner is not null && preparedFace is null)
                    root = PreparedEncounterModels.CloneFace(root);

                CharacterAppearanceMotion.FacePose facePose = preparedFace?.Pose ?? CharacterAppearanceMotion.ApplyFace(Frames(root), faceMotion, faceEdit, cardFields, expression);

                if (partner is not null)
                    partner.MorphedFace = preparedFace ?? new PreparedFace(root, facePose, faceMotion, faceAnimationMotion);

                System.Collections.Generic.Dictionary<string, XxVertex[]> blink = facePose.Blink;
                Transform3D? brow = facePose.ClosedBrow;

                System.Collections.Generic.Dictionary<string, Transform3D>? closedPose = brow is { } closedBrow
                    ? new System.Collections.Generic.Dictionary<string, Transform3D>(facePose.Pose, StringComparer.Ordinal)
                    {
                        [CharacterAppearanceMotion.BrowBone] = closedBrow
                    }
                    : null;

                Func<string, bool> isFaceFrameVisible = FaceVisibility(faceModel, bindShape is not null);
                IReadOnlyDictionary<string, Transform3D> faceLocalPose = facePose.Pose;
                CharacterRig? faceSkinRig = temporaryRig ?? faceRenderRig;
                System.Collections.Generic.Dictionary<string, Transform3D> rig = AddMeshes(meshParent, faceModel, preparedFace?.Root ?? root, head, colors, isFaceFrameVisible, pose: faceLocalPose, skinRig: faceSkinRig, blink: blink, closedPose: closedPose, created: created, faceAnimation: animation, materialSources: materialSources, skinRigidFrames: photoPosing || cardPose is not null, preparedMeshes: prepared?.Meshes(faceModel));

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

    private static NativeAnimation.BoundHead BindMotionHead(CharacterRig body, Node3D model, int firstAttachment, Transform3D neckRest)
    {
        var binding = new NativeAnimation.HeadBinding(body.Skeleton.Handle, NativeAnimation.Inverse(neckRest), body.Find("a01_J_Neck_03"));
        List<NativeAnimation.HeadPiece> attachments = [];

        for (int child = firstAttachment, end = model.GetChildCount(); child < end; child++)
        {
            Node attachment = model.GetChild(child);

            if (attachment is CharacterSkeleton skeleton)
            {
                skeleton.AppendHeadRoots(attachments);
            }
            else if (attachment is MeshInstance3D { Skin: null } or CharacterTongue)
            {
                Transform3D rest = attachment.HasMeta(CreatorGlassesOffsetMetadata) ? attachment.GetMeta(CreatorGlassesOffsetMetadata).AsTransform3D() : Transform3D.Identity;
                attachments.Add(new NativeAnimation.HeadPiece(attachment.GetInstanceId(), -1, rest));
            }
        }

        return new NativeAnimation.BoundHead(binding, attachments.ToArray());
    }

    internal static NativeAnimation.HeadPiece[] BindHead(Node3D[] attachments, bool rigidMeshesOnly = false)
    {
        const int liveRoots = -2;
        const int rigidNode = -1;
        var pieces = new List<NativeAnimation.HeadPiece>(attachments.Length);

        foreach (Node3D attachment in attachments)
        {
            if (rigidMeshesOnly && attachment is not MeshInstance3D)
                continue;

            if (attachment is CharacterSkeleton hair)
            {
                pieces.Add(new NativeAnimation.HeadPiece(hair.Handle, liveRoots, default));
            }
            else if (attachment is MeshInstance3D { Skin: null } or CharacterTongue)
            {
                Transform3D rest = attachment.HasMeta(CreatorGlassesOffsetMetadata) ? attachment.GetMeta(CreatorGlassesOffsetMetadata).AsTransform3D() : Transform3D.Identity;
                pieces.Add(new NativeAnimation.HeadPiece(attachment.GetInstanceId(), rigidNode, rest));
            }
        }

        return pieces.ToArray();
    }

    private static void ApplyChestSize(System.Collections.Generic.Dictionary<string, Transform3D> frames, System.Collections.Generic.Dictionary<string, Transform3D> pose, int figure, int chestSize)
    {
        // The dressed rig interpolates the TTY endpoints on either side of the neutral setting.
        string suffix = figure switch
        {
            0 => "s",
            1 => "",
            2 => "d",
            _ => ""
        };

        bool upperHalf = chestSize > SizeMidpoint;

        ReadOnlySpan<string> bones = ["a01_J_MuneL_01", "a01_J_MuneL_02", "a01_J_ChikuL_01", "a01_J_MuneR_01", "a01_J_MuneR_02", "a01_J_ChikuR_01"];
        Span<NativeAnimation.ChestRange> ranges = stackalloc NativeAnimation.ChestRange[bones.Length];
        var count = 0;

        foreach (char side in "LR")
        {
            var endpoint = $"AP_N_mune{side}";
            ranges[count++] = Range(endpoint, "01", suffix);
            ranges[count++] = Range(endpoint, "02", "s");
            ranges[count++] = Range(endpoint + "T", "01", "s");
        }

        NativeAnimation.FitChest(ranges, chestSize);

        for (var i = 0; i < ranges.Length; i++)
        {
            if (ranges[i].Present != 0)
                pose[bones[i]] = ranges[i].First;
        }

        NativeAnimation.ChestRange Range(string endpoint, string segment, string upperSuffix)
        {
            var middle = $"{endpoint}B_{segment}{suffix}";
            string low = upperHalf ? middle : $"{endpoint}_S_{segment}{suffix}";
            string high = upperHalf ? $"{endpoint}B_D_{segment}{upperSuffix}" : middle;

            return frames.TryGetValue(low, out Transform3D from) && frames.TryGetValue(high, out Transform3D to) ? new NativeAnimation.ChestRange(from, to, 1) : default;
        }
    }

    private static BpsModel? ReadPhysics(string pack, string name, CampusResources? resources, CardModelOverrides? overrides)
    {
        if (ReadModelBytes(pack, name, null, overrides) is not { } physicsBytes)
            return null;

        try
        {
            return resources?.Physics.GetValue(physicsBytes, BpsModel.Read) ?? BpsModel.Read(physicsBytes);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            var physicsLoadWarning = $"Could not load character physics '{name}'. {error.Message}";
            Assets.Log?.Warn(physicsLoadWarning);

            return null;
        }
    }

    private static byte[] SnapshotFields(byte[] previous, byte[] fields)
    {
        if (previous.Length != fields.Length)
            return fields.ToArray();

        fields.AsSpan().CopyTo(previous);

        return previous;
    }

    private static XxModel ApplyBodyFigures(XxModel model, BodyModelKey key, BodyFit fit, CardModelOverrides? overrides)
    {
        int slot = key.Variant == 0 ? NakedFemaleOutfitSlot : key.Slot;
        using IEnumerator<FigureCarrier> carriers = BodyFigureCarriers(slot, key.Variant).GetEnumerator();
        string suffix = BodyFigureSuffix(fit.Figure);
        byte[]? body = null;
        byte[]? smallChest = null;
        byte[]? largeChest = null;
        bool needsSmallChest = fit.Chest <= SizeMidpoint;

        List<FigureCarrier>? visited = suffix.Length > 0 && slot > 3 ? [] : null;

        while (carriers.MoveNext())
        {
            FigureCarrier carrier = carriers.Current;
            visited?.Add(carrier);
            // A mod can supply each surface from a different pack. Keep the first match for each.
            string stem = carrier.Stem + suffix;
            body ??= ReadModelBytes(carrier.Pack, stem + ".sviex", null, overrides);

            if (needsSmallChest)
                smallChest ??= ReadModelBytes(carrier.Pack, stem + "_S.sviex", null, overrides);

            largeChest ??= ReadModelBytes(carrier.Pack, stem + "_D.sviex", null, overrides);

            if (body is not null && largeChest is not null && (!needsSmallChest || smallChest is not null))
                break;
        }

        CharacterFigure.ApplyResult application = CharacterFigure.Apply(model, body, overrides);
        XxModel fitted = application.Model;

        // 0x52C8C0 retries the standard fit when any section of the selected fit fails to match.
        if (!application.AllSectionsMatched && suffix.Length > 0)
            foreach (FigureCarrier carrier in StandardCarriers())
            {
                if (ReadModelBytes(carrier.Pack, carrier.Stem + ".sviex", null, overrides) is not { } standardBody)
                    continue;

                fitted = CharacterFigure.Apply(fitted, standardBody, overrides).Model;

                break;
            }

        CharacterFigure.ApplyChestSurface(fitted, smallChest, largeChest, fit.Chest);

        return fitted;

        IEnumerable<FigureCarrier> StandardCarriers()
        {
            if (visited is null)
                return BodyFigureCarriers(slot, key.Variant);

            return ContinueSearch(visited);
        }

        IEnumerable<FigureCarrier> ContinueSearch(List<FigureCarrier> prior)
        {
            foreach (FigureCarrier carrier in prior)
                yield return carrier;

            while (carriers.MoveNext())
                yield return carriers.Current;
        }
    }

    private static IEnumerable<FigureCarrier> BodyFigureCarriers(int slot, int bodyVariant)
    {
        if (slot == NakedFemaleOutfitSlot)
        {
            yield return new FigureCarrier("jg2e04_00_00", "A00_00_O_body");

            yield break;
        }

        if (slot is >= 0 and <= 3)
        {
            yield return new FigureCarrier("jg2p04_00_00", FormattableString.Invariant($"A00_{bodyVariant:00}_O_{ClothingStems[slot]}"));

            yield break;
        }

        const string table = "jg2p_00_00_00_00.lst";
        Assets assets = Assets.Instance;

        foreach (string pack in assets.MemberPacks("jg2p04_", table))
        {
            if (pack == "jg2p04_00_00" || assets.ReadMember(pack, table) is not { } registryBytes)
                continue;

            foreach (string model in OriginalWardrobeCatalog.CarrierModels(registryBytes, slot))
                yield return new FigureCarrier(pack, FormattableString.Invariant($"A00_{bodyVariant:00}_O_{model}"));
        }
    }

    private static string BodyFigureSuffix(int figure)
    {
        return figure switch
        {
            0 => "_ho",
            1 => "",
            2 => "_de",
            _ => ""
        };
    }

    private static void ApplyBodyDetailUv(XxModel model, byte bodyDetailSize)
    {
        const string archive = "jg2e04_00_00";
        const string normal = "A00_O_tikubi00_uv.sviex";
        bool small = bodyDetailSize < SizeMidpoint;
        Assets lowerEndpointAssets = Assets.Instance;
        string lowerUvCarrierName = small ? "A00_O_tikubi00S_uv.sviex" : normal;
        byte[]? from = lowerEndpointAssets.ReadSharedMember(archive, lowerUvCarrierName);
        Assets upperEndpointAssets = Assets.Instance;
        string upperUvCarrierName = small ? normal : "A00_O_tikubi00D_uv.sviex";
        byte[]? to = upperEndpointAssets.ReadSharedMember(archive, upperUvCarrierName);
        int halfRangeSize;

        if (small)
        {
            halfRangeSize = bodyDetailSize;
        }
        else
        {
            int upperSize = bodyDetailSize - SizeMidpoint;
            halfRangeSize = Math.Min(upperSize, SizeMidpoint);
        }

        CharacterFigure.ApplyChestSurface(model, from, to, halfRangeSize, false);
    }

    private static CharacterFaceExpression? ConversationRestingFace(OriginalPersonality? personality)
    {
        if (personality?.Face is not { } face)
            return null;

        return new CharacterFaceExpression(face.Eyes, face.EyeOpenness, face.Mouth, face.MouthOpenness, false)
        {
            Brow = face.Brow,
            MouthWidthMaximum = face.MouthWidthMaximum ?? DefaultMouthWidthMaximum,
            MouthWidthMinimum = face.MouthWidthMinimum ?? DefaultMouthWidthMinimum
        };
    }

    private static int PreviewClip(OriginalPersonality? personality, bool editing = false, bool conversation = false)
    {
        // The wardrobe opens on selector 4. Its general editing stance is selector 2 plus four.
        // 449B70 -> 53A2C0(selector 9) uses the conversation idle in HAK.
        int editingClipOffset = editing ? EditingClipOffset : 0;
        int? authoredClip = conversation ? personality?.StandingClip : editing ? personality?.EditingPose : personality?.CardPose;
        int? selectedClip = authoredClip + editingClipOffset;

        return selectedClip is { } clip && CharacterPose.IsClipIndex(clip) ? clip : (conversation ? DefaultConversationClip : editing ? 0 : 1) + editingClipOffset;
    }

    internal static void ApplyWaist(System.Collections.Generic.Dictionary<string, Transform3D> frames, bool male, int figure, int waistSize)
    {
        if (frames.TryGetValue(WaistBone, out Transform3D frame))
            frames[WaistBone] = FitWaist(frame, male, figure, waistSize);
    }

    private static Transform3D FitWaist(Transform3D frame, bool male, int figure, int waistSize)
    {
        frame.Basis = frame.Basis.ScaledLocal(WaistScale(male, figure, waistSize));

        return frame;
    }

    private static Vector3 WaistScale(bool male, int figure, int waistSize)
    {
        if (male || figure is < 0 or >= FigureCount)
            return Vector3.One;

        return NativeAnimation.FitWaist(figure, waistSize);
    }

    private static void AttachConversationCondomPackage(CharacterConversationAnimation animation, CharacterRig bodyRig, Appearance colors)
    {
        const string handFrame = "null_handR";
        const string packageFrame = "null_gomMidou";
        const string modelName = "item_00_00_00.xx";
        const string motionName = "HIK00_00_01_00.xa";

        if (bodyRig.Find(handFrame) < 0 || Assets.Instance.ReadMember(Clothing, modelName) is not { } modelBytes || Assets.Instance.ReadMember(Clothing, motionName) is not { } motionBytes)
            return;

        XxModel source = Assets.Instance.ReadModel(modelBytes, modelName: modelName);

        if (Frames(source.Root).FirstOrDefault(static frame => frame.Name == packageFrame) is not { } frame)
            return;

        // AA2 attaches null_item to the right-hand marker, leaving the package's own track local to it.
        var mount = new CharacterMount
        {
            Name = "CondomPackageMount",
            BoneName = handFrame
        };

        var package = new Node3D
        {
            Name = "CondomPackage"
        };

        AddMeshes(package, source, frame, Transform3D.Identity, colors, static _ => true);
        mount.AddChild(package);
        bodyRig.Skeleton.AddChild(mount);
        animation.BindCondomPackage(package, frame.Name, new CharacterAppearanceMotion.BoneAnimation([frame], motionBytes));
    }

    private static EncounterAnatomyAttachment? ReadEncounterAnatomyAttachment(XxFrame root, CharacterRig rig)
    {
        const string anatomyFrame = "a00_N_Dankon_01";
        const string pelvisFrame = "a01_J_Kokan_010";
        int anatomyBone = rig.Find(anatomyFrame);
        int pelvisBone = rig.Find(pelvisFrame);

        if (anatomyBone < 0 || pelvisBone < 0 || FindRestTransform(root, anatomyFrame, true) is not { } anatomy || FindRestTransform(root, pelvisFrame, true) is not { } pelvis)
            return null;

        return new EncounterAnatomyAttachment(anatomyBone, pelvisBone, NativeAnimation.Compose(pelvis, anatomy, true));

        static Transform3D? FindRestTransform(XxFrame frame, string name, bool isRoot)
        {
            bool ignoreRootTransform = isRoot && !frame.AauTransformParent;

            if (frame.Name == name)
                return ignoreRootTransform ? Transform3D.Identity : LocalTransform(frame, null);

            foreach (XxFrame child in frame.Children)
            {
                if (FindRestTransform(child, name, isRoot && frame.AauTransformParent) is { } childTransform)
                    return ignoreRootTransform ? childTransform : NativeAnimation.Compose(LocalTransform(frame, null), childTransform);
            }

            return null;
        }
    }

    private static Transform3D LocalTransform(XxFrame frame, IReadOnlyDictionary<string, Transform3D>? pose) => pose is not null && pose.TryGetValue(frame.Name, out Transform3D animated) ? animated : AauSliderTransform.ForFrame(frame)?.Transform ?? frame.Transform;

    private static System.Collections.Generic.Dictionary<string, Transform3D> FrameTransforms(XxFrame root, Transform3D origin, IReadOnlyDictionary<string, Transform3D>? shared = null, IReadOnlyDictionary<string, Transform3D>? pose = null)
    {
        using var hierarchy = new FrameHierarchy(root, origin, new FrameTransformSources(shared, pose));
        var frames = new System.Collections.Generic.Dictionary<string, Transform3D>(hierarchy.Count, StringComparer.Ordinal);
        hierarchy.CopyTo(root, frames);

        return frames;
    }

    private static Func<string, bool> ModelVisibility(XxModel source, Func<string, bool> stock, Func<string, bool>? replacement = null)
    {
        System.Collections.Generic.Dictionary<string, bool>? authored = null;

        foreach (XxFrame frame in Frames(source.Root))
        {
            if ((source.IsReplacement || frame.IsObjectReplacement) && frame.Surfaces.Length != 0)
                (authored ??= new System.Collections.Generic.Dictionary<string, bool>(StringComparer.Ordinal)).TryAdd(frame.Name, !frame.Hidden);
        }

        if (authored is null)
            return stock;

        return name => authored.TryGetValue(name, out bool visible) ? visible && (replacement?.Invoke(name) ?? true) : stock(name);
    }

    private static System.Collections.Generic.Dictionary<string, Transform3D> AddMeshes(
        Node3D model, XxModel sourceModel, XxFrame rootFrame, Transform3D origin, Appearance appearance, Func<string, bool> visible, IReadOnlyDictionary<string, Transform3D>? shared = null, IReadOnlyDictionary<string, Transform3D>? pose = null, CharacterRig? skinRig = null, IReadOnlyDictionary<string, XxVertex[]>? blink = null, IReadOnlyDictionary<string, Transform3D>? closedPose = null, List<MeshInstance3D>? created = null, CharacterFaceAnimation? faceAnimation = null,
        IReadOnlyDictionary<string, MeshInstance3D>? materialSources = null, IReadOnlySet<string>? hiddenMaterials = null, bool skinRigidFrames = false, System.Collections.Generic.Dictionary<XxFrame, PreparedFrame>? preparedMeshes = null, System.Collections.Generic.Dictionary<string, Transform3D>? positionedFrames = null, List<CreatorReplacement>? replacements = null)
    {
        const int batchSize = 32;
        Span<NativeAnimation.SkinBind> bindings = stackalloc NativeAnimation.SkinBind[batchSize];
        appearance.CreatorTextureNames?.UnionWith(sourceModel.Textures.Keys);
        System.Collections.Generic.Dictionary<string, Transform3D> frames = positionedFrames ?? FrameTransforms(rootFrame, origin, shared, pose);
        System.Collections.Generic.Dictionary<string, Transform3D>? closedFrames = closedPose is null ? null : FrameTransforms(rootFrame, origin, shared, closedPose);
        using NodePath? skeletonPath = skinRig is null ? null : new NodePath(model is EditorOutfitMeshes ? $"../../{skinRig.Skeleton.Name}" : $"../{skinRig.Skeleton.Name}");

        if (positionedFrames is null)
            skinRig?.AddFrames(rootFrame, frames, origin);

        var materials = new System.Collections.Generic.Dictionary<(int, bool, bool, byte, XxOutline?, bool, XxHairGloss?, byte, XxMeshStencil, bool, SurfaceShadowMaterialKey, CharacterDrawPass), Material>();
        HashSet<XxFrame>? genitalAccessoryFrames = null;
        SurfaceArrays scratch = default;

        foreach (XxFrame frame in Frames(rootFrame))
        {
            // 50D2F0 toggles the accessory subtree from row 2 and looks up S00_O_dan01 separately.
            if (frame.Name is "S00_null_dan" or "A00_null_dan")
                (genitalAccessoryFrames ??= new HashSet<XxFrame>(ReferenceEqualityComparer.Instance)).UnionWith(Frames(frame));

            if (frame.Surfaces.Length == 0 || !visible(frame.Name))
                continue;

            bool encounterStrapOn = appearance.IncludeStrapOn && frame.Name == StrapOnFrame;

            XxVertex[]? closed = blink?.GetValueOrDefault(frame.Name);
            Transform3D openFrame = frames[frame.Name];
            Transform3D closedFrame = closedFrames?.GetValueOrDefault(frame.Name, openFrame) ?? openFrame;
            System.Collections.Generic.Dictionary<int, Transform3D>? bones = null;
            System.Collections.Generic.Dictionary<int, Transform3D>? closedBones = null;
            var slots = new System.Collections.Generic.Dictionary<int, int>(skinRig is null ? 0 : frame.Bones.Length);
            Skin? skin = skinRig is not null && (frame.Bones.Length != 0 || faceAnimation is not null || skinRigidFrames) ? new Skin() : null;

            bool needsPoses = faceAnimation is not null || closedFrames is not null;
            var bindIndex = 0;
            int frameBoneIndex = -1;
            System.Collections.Generic.Dictionary<string, AauSliderTransform>? sliders = frame.Bones.Length == 0 ? null : AauSliderTransform.ForBones(frame.Bones);

            for (var start = 0; start < frame.Bones.Length; start += batchSize)
            {
                int count = Math.Min(batchSize, frame.Bones.Length - start);

                for (var i = 0; i < count; i++)
                {
                    XxBone bone = frame.Bones[start + i];
                    AauSliderTransform? slider = sliders?.GetValueOrDefault(bone.Name);
                    ref NativeAnimation.SkinBind binding = ref bindings[i];
                    binding.Bind = bone.Bind;
                    binding.Modified = slider is null ? 0 : 1;

                    if (slider is not null)
                        binding.Modifier = slider.Transform;

                    binding.Joint = skin is null ? -1 : skinRig!.Find(bone.Name);
                    binding.HasOpen = 0;
                    binding.HasClosed = 0;

                    // Skinned surfaces use bind slots. Keep CPU poses only while an unskinned fallback is possible.
                    bool resolvePose = needsPoses || (bindIndex == 0 && binding.Joint < 0);

                    if (resolvePose && (frames.TryGetValue(bone.Name, out Transform3D transform) || (shared is not null && shared.TryGetValue(bone.Name, out transform))))
                    {
                        binding.Open = transform;
                        binding.HasOpen = 1;

                        if (closedFrames is not null && closedFrames.TryGetValue(bone.Name, out Transform3D closedTransform) && closedTransform != transform)
                        {
                            binding.Closed = closedTransform;
                            binding.HasClosed = 1;
                        }
                    }

                    if (binding.Joint >= 0)
                    {
                        slots[bone.VertexBoneIndex] = bindIndex;
                        slider?.AddBind(skin!, bindIndex, bone.Bind);
                        bindIndex++;
                    }
                }

                bool appendFrame = start + count == frame.Bones.Length && skin is not null && (bindIndex != 0 || faceAnimation is not null || skinRigidFrames);

                if (appendFrame)
                    frameBoneIndex = skinRig!.Find(frame.Name);

                NativeAnimation.BindSkin(skin, bindings[..count], appendFrame ? frameBoneIndex : null);

                if (!needsPoses && bindIndex != 0)
                    continue;

                for (var i = 0; i < count; i++)
                {
                    ref readonly NativeAnimation.SkinBind binding = ref bindings[i];

                    if (binding.HasOpen == 0)
                        continue;

                    int index = frame.Bones[start + i].VertexBoneIndex;
                    (bones ??= new System.Collections.Generic.Dictionary<int, Transform3D>(frame.Bones.Length))[index] = binding.Open;

                    if (binding.HasClosed != 0)
                        (closedBones ??= [])[index] = binding.Closed;
                }
            }

            if (bindIndex == 0 && faceAnimation is null && !skinRigidFrames)
                skin = null;

            if (skin is not null && frame.Bones.Length == 0)
            {
                frameBoneIndex = skinRig!.Find(frame.Name);
                NativeAnimation.BindRest(skin, [new NativeAnimation.RestBind(Transform3D.Identity, frameBoneIndex)]);
            }

            Godot.Collections.Array? faceChannels = null;
            System.Collections.Generic.Dictionary<XxVertex[], SurfaceArrays>? preparedSurfaces = null;
            bool animateBlink = closed is not null || closedBones is not null || closedFrame != openFrame;

            RenderedMeshes? rendered = skin is not null && !animateBlink && materialSources is null ? appearance.EncounterTextures?.Building : null;

            if (rendered is not null && hiddenMaterials is not null)
                foreach (XxSurface candidate in frame.Surfaces)
                {
                    if (!candidate.Disabled && candidate.MaterialIndex >= 0 && hiddenMaterials.Contains(sourceModel.Materials[candidate.MaterialIndex].Name))
                    {
                        rendered = null;

                        break;
                    }
                }

            RenderedFrame? match = faceAnimation is not null && rendered?.ShareGeometry == true ? null : rendered?.Find(frame, slots, bindIndex + 1, skeletonPath!);
            OrderedCharacterMesh? reused = match?.Instance;
            // Only immutable single-surface geometry is directly reusable. Every instance owns its skin and materials.
            CampusResources? campus = rendered is not null && faceAnimation is null && frame.Surfaces.Length == 1 ? appearance.Campus : null;
            ArrayMesh? sharedMesh = campus?.Find(frame.Surfaces[0], slots, bindIndex);
            ArrayMesh mesh = sharedMesh ?? match?.CampusGeometry ?? (reused is null ? new ArrayMesh() : (ArrayMesh)reused.Mesh);
            var materialIndex = 0;
            Material? campusMaterial = null;

            if (animateBlink)
            {
                mesh.BlendShapeMode = Mesh.BlendShapeMode.Normalized;
                mesh.AddBlendShape("Blink");
            }

            if (skin is not null && preparedMeshes?.TryGetValue(frame, out PreparedFrame? preparedFrame) == true && bindIndex == preparedFrame.Slots.Count && SameSkinSlots(slots, preparedFrame.Slots))
                preparedSurfaces = preparedFrame.Surfaces;

            CharacterDrawPass drawPass = frame.SortedDraw switch
            {
                { DisableDepthTest: true } => CharacterDrawPass.SortWithoutDepthTest,
                not null => CharacterDrawPass.SortByCamera,
                null => CharacterDrawPass.OrderedEarly
            };

            OrderedCharacterMesh CreateInstance() => new()
            {
                Name = frame.Name,
                Mesh = mesh,
                SortingUseAabbCenter = false,
                SortedDraw = frame.SortedDraw,
                CreatorRuleModel = appearance.KeepHiddenMeshes ? sourceModel.Name : null,
                DrawPass = drawPass,
                Stencil = frame.Surfaces[0].Stencil,
                CastsNativeShadow = frame.CastsShadow
            };

            // A conversation can borrow campus geometry, but owns its nodes, skin and lighting materials.
            OrderedCharacterMesh? borrowed = null;

            if (sharedMesh is not null || (reused is not null && rendered!.ShareGeometry))
            {
                borrowed = CreateInstance();
                reused = null;
            }

            foreach (XxSurface originalSurfaceData in DrawOrder(frame.Surfaces))
            {
                XxSurface surface = originalSurfaceData;

                if (surface.MaterialIndex < 0 || surface.Disabled || surface.Vertices.Length == 0 || surface.Indices.Length == 0)
                    continue;

                XxMaterial native = sourceModel.Materials[surface.MaterialIndex];

                if (hiddenMaterials?.Contains(native.Name) == true)
                    continue;

                if (!sourceModel.IsReplacement && !frame.IsObjectReplacement && frame.Name == StockFemaleMosaicFrame && IsStockFemaleMosaicMaterial(native))
                    // DEVIATION: original culls the reverse side of the stock female mosaic; now both sides draw. Reason: keep the mosaic visible when its reverse side is exposed.
                    surface = surface with
                    {
                        TwoSided = true
                    };

                XxOutline? outline = native.Color.A == 1 ? surface.Outline : null;

                if (!frame.ShadowReceiver)
                    surface = surface with
                    {
                        ShadowReceiver = false
                    };

                var shadow = new SurfaceShadowMaterialKey(surface.ShadowColor, surface.ShadowFacing, surface.ShadowBlur, surface.ShadowReceiver);
                (int MaterialIndex, bool Toon, bool TwoSided, byte AlphaCutoff, XxOutline? outline, bool Gloss, XxHairGloss? SphericalGloss, byte Flags, XxMeshStencil Stencil, bool HasShadowOverride, SurfaceShadowMaterialKey shadow, CharacterDrawPass drawPass) materialKey = (surface.MaterialIndex, frame.Toon, surface.TwoSided, surface.AlphaCutoff, outline, surface.Gloss, surface.SphericalGloss, surface.Flags, surface.Stencil, surface.HasShadowOverride, shadow, drawPass);

                // Poser edits highlight intensity independently even when both eyes share one source material.
                bool independentHighlight = faceAnimation?.PoserEditing == true && frame.Name.Contains("_O_mehiL", StringComparison.Ordinal);

                if (independentHighlight || !materials.TryGetValue(materialKey, out Material? material))
                {
                    Transform3D glossFrame = surface.SphericalGloss is { } gloss ? frames.GetValueOrDefault(gloss.ReferenceFrame, origin) : Transform3D.Identity;

                    if (reused is not null && native.Name.EndsWith("_M_kami", StringComparison.Ordinal) && surface.SphericalGloss is null)
                    {
                        material = mesh.SurfaceGetMaterial(materialIndex);
                    }
                    else if (materialSources is not null && materialSources.TryGetValue(frame.Name, out MeshInstance3D? existing) && mesh.GetSurfaceCount() < existing.Mesh.GetSurfaceCount())
                    {
                        int surfaceIndex = mesh.GetSurfaceCount();
                        material = existing.Mesh.SurfaceGetMaterial(surfaceIndex);
                    }
                    else
                    {
                        material = appearance.Material(native, new MaterialSource(sourceModel.Textures, surface), new MaterialOptions(frame.Toon, outline, glossFrame, drawPass));
                    }

                    if (!independentHighlight)
                        materials.Add(materialKey, material);

                    if (skinRig is not null && surface.SphericalGloss is { } spherical)
                        appearance.BindHairGlossProjection(material, skinRig, spherical);
                }

                if (borrowed is not null)
                {
                    borrowed.SetSurfaceOverrideMaterial(materialIndex++, material);

                    continue;
                }

                if (reused is not null)
                {
                    reused.SetSurfaceOverrideMaterial(materialIndex, null);
                    mesh.SurfaceSetMaterial(materialIndex, material);
                    materialIndex++;

                    continue;
                }

                XxSurface sourceSurface = surface;

                if (campus is not null)
                    campusMaterial = material;

                System.Collections.Generic.Dictionary<int, int>? skinBindSlots = skin is null ? null : slots;
                int fallbackBindSlot = skin is null ? 0 : bindIndex;
                bool retainChannels = skin is not null && faceAnimation?.NeedsChannels(frame) == true;
                Material? surfaceMaterial = campus is null ? material : null;

                if (preparedSurfaces?.TryGetValue(sourceSurface.Vertices, out SurfaceArrays arrays) == true)
                {
                    if (animateBlink && arrays.ClosedPositions.Length == 0)
                        arrays = PrepareSkinnedBlink(arrays, closed);
                }
                else
                {
                    SurfacePose? blinkPose = animateBlink ? new SurfacePose(closedBones, closedFrame, closed) : null;
                    var poseForSurface = new SurfacePose(bones, openFrame);
                    var palette = new SkinPalette(skinBindSlots, fallbackBindSlot);

                    if (!retainChannels)
                    {
                        PrepareVertices(sourceSurface, poseForSurface, palette, new SurfaceOutput(default, blinkPose, mesh, surfaceMaterial));

                        continue;
                    }

                    scratch = PrepareSurface(sourceSurface, poseForSurface, palette, blinkPose, scratch);
                    arrays = scratch;
                }

                faceChannels = InstallSurface(mesh, sourceSurface, surfaceMaterial, arrays, retainChannels);
            }

            if (mesh.GetSurfaceCount() > 0)
            {
                if (replacements is not null)
                {
                    replacements.Add(new CreatorReplacement(materialSources![frame.Name], mesh, skin));

                    continue;
                }

                if (campus is not null && sharedMesh is null && match is null)
                    mesh = campus.Store(frame.Surfaces[0], slots, bindIndex, mesh);

                OrderedCharacterMesh instance = reused ?? borrowed ?? CreateInstance();

                if (campusMaterial is not null)
                    instance.SetSurfaceOverrideMaterial(0, campusMaterial);

                instance.FrameTransform = openFrame;
                instance.RigFrame = frameBoneIndex;

                if (reused is not null)
                {
                    instance.GetParent().RemoveChild(instance);
                    instance.ResetForTransfer(skin!);

                    if (instance.HasMeta(EncounterAccessoryVisibleMetadata))
                        instance.RemoveMeta(EncounterAccessoryVisibleMetadata);

                    if (instance.HasMeta(CharacterDisplaySettings.GenitalAccessoryMetadata))
                        instance.RemoveMeta(CharacterDisplaySettings.GenitalAccessoryMetadata);
                }

                bool encounterAccessory = encounterStrapOn || frame.Name == WornCondomFrame;
                bool applyAccessorySettings = encounterAccessory || frame.Name == "S00_O_dan01" || genitalAccessoryFrames?.Contains(frame) == true;

                if (applyAccessorySettings)
                {
                    instance.SetMeta(CharacterDisplaySettings.GenitalAccessoryMetadata, true);

                    if (encounterAccessory)
                        instance.SetMeta(EncounterAccessoryVisibleMetadata, false);

                    instance.Visible = GenitalAccessoryVisible(instance, GameSettings.Instance?.GetValue("system", "show_body_detail").AsBool() ?? true);
                }

                if (skin is not null && reused is null)
                {
                    instance.Skin = skin;
                    instance.Skeleton = skeletonPath!;
                }

                instance.SourceFrame = frame.Name;
                model.AddChild(instance);
                created?.Add(instance);
                faceAnimation?.Attach(instance, frame, bones ?? [], openFrame, faceChannels);

                if (rendered is not null && (borrowed is null || sharedMesh is not null) && instance.Mesh == mesh)
                    rendered.Frames.TryAdd(frame, new RenderedFrame(instance, mesh.GetInstanceId(), slots, bindIndex + 1)
                    {
                        CampusGeometry = appearance.Campus is null ? null : mesh
                    });
            }
        }

        return frames;
    }

    private static XxSurface[] DrawOrder(XxSurface[] surfaces)
    {
        for (var i = 1; i < surfaces.Length; ++i)
        {
            if (surfaces[i].DrawPriority < surfaces[i - 1].DrawPriority)
                return surfaces.OrderBy(static surface => surface.DrawPriority).ToArray();
        }

        return surfaces;
    }

    private static bool ClothingFrame(string name, string prefix, bool male, int slot, int bodyVariant, bool encounter)
    {
        if (encounter && male && name == WornCondomFrame)
            return true;

        if (slot <= (male ? LastMaleStockOutfit : LastFemaleStockOutfit))
            return bodyVariant == 1 ? BodyFrame(name, prefix, male, slot) || (encounter && male && name is "S00_O_dan0" or "S00_O_dan1" or "S00_O_dan00" or "S00_O_dan01") : EncounterBodyFrame(name, prefix, male, slot, bodyVariant);

        // The optional accessory is present even in dressed banks and is not part of the outfit.
        if (name == prefix + "_O_dan00")
            return false;

        // Custom banks author their own body/detail coverage. Native 60CA00
        // draws their visible surfaces without the stock-bank name whitelist.
        // The table-driven accessory and inactive effect rules still apply.
        return true;
    }

    private static string SourceFrame(MeshInstance3D mesh) => mesh is OrderedCharacterMesh ordered ? ordered.SourceFrame : "";

    internal static void SetEncounterAccessoryVisible(Node3D model, bool male, bool enabled)
    {
        string frame = male ? WornCondomFrame : StrapOnFrame;
        bool show = GameSettings.Instance?.GetValue("system", "show_body_detail").AsBool() ?? true;

        foreach (Node child in model.GetChildren())
        {
            if (child is OrderedCharacterMesh mesh && mesh.SourceFrame == frame)
            {
                mesh.SetMeta(EncounterAccessoryVisibleMetadata, enabled);
                mesh.Visible = GenitalAccessoryVisible(mesh, show);
            }
        }
    }

    internal static bool GenitalAccessoryVisible(MeshInstance3D mesh, bool show) => mesh.GetMeta(EncounterAccessoryVisibleMetadata, true).AsBool() && show;

    private static bool BodyFrame(string name, string prefix, bool male, int slot)
    {
        switch (slot)
        {
            case 0 when male:
                return name is "S00_O_body00" or "S00_O_huku00" or "S00_O_huku01" or "S00_O_huku01U" or "S00_O_zubon00" or "A00_O_button00";
            case 0:
                return name is "A00_O_body00" or "A00_O_sailor00" or "A00_O_sailor00U" or "A00_O_eri00" or "A00_O_eri00U" or "A00_O_ribon00" or "A00_O_pantu00";
            case 3 when !male:
                return name is "A00_O_bura00" or "A00_O_suit00" or "A00_O_suit00U" or "A00_O_button00" or "A00_O_pantu00" or "A00_O_KP00";
            case 4 when !male:
                return name is "A00_O_body00" or "A00_O_blazer00" or "A00_O_blazer01" or "A00_O_shirt00" or "A00_O_eri00" or "A00_O_eri00U" or "A00_O_button00" or "A00_O_ribon00" or "A00_O_pantu00";
            case 6 when !male:
                return name is "A00_O_bura00" or "A00_O_pantu00";
            case 7 when !male:
                return name is "A00_O_body00" or "A00_O_vest00" or "A00_O_vest00U" or "A00_O_button00" or "A00_O_necktie00" or "A00_O_pantu00" or "A00_O_pantu00U";
            default:
                return GeneralBodyFrame(name, prefix, male, slot);
        }
    }

    private static bool GeneralBodyFrame(string name, string prefix, bool male, int slot)
    {
        string framePrefix = prefix + "_O_";

        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
            return false;

        ReadOnlySpan<char> part = name.AsSpan(6);

        if (slot == (male ? 3 : 5) && IsNudeDetailFrame(part, male))
            return true;

        return part.StartsWith("body", StringComparison.Ordinal) || part.StartsWith("huku", StringComparison.Ordinal) || part.StartsWith("zubon", StringComparison.Ordinal) || part.StartsWith("pantu", StringComparison.Ordinal) || part.StartsWith("sailor", StringComparison.Ordinal) || part.StartsWith("eri", StringComparison.Ordinal) || part.StartsWith("ribon", StringComparison.Ordinal) || part.StartsWith("kanagu", StringComparison.Ordinal);
    }

    private static bool EncounterBodyFrame(string name, string prefix, bool male, int slot, int bodyVariant)
    {
        string framePrefix = prefix + "_O_";

        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
            return false;

        ReadOnlySpan<char> part = name.AsSpan(6);

        if (bodyVariant == 0)
        {
            int nudeOutfitSlot = male ? 3 : 5;

            return BodyFrame(name, prefix, male, nudeOutfitSlot);
        }

        return BodyFrame(name, prefix, male, slot) ||
            IsNudeDetailFrame(part, male) ||
            part is "bura00" or "bura00U" or "pantu00U" or "KP00" ||
            part.StartsWith("body", StringComparison.Ordinal) ||
            part.StartsWith("vest", StringComparison.Ordinal) ||
            part.StartsWith("blazer", StringComparison.Ordinal) ||
            part.StartsWith("shirt", StringComparison.Ordinal) ||
            part.StartsWith("necktie", StringComparison.Ordinal) ||
            part.StartsWith("suit", StringComparison.Ordinal) ||
            part.StartsWith("mizugi", StringComparison.Ordinal);
    }

    private static bool IsNudeDetailFrame(ReadOnlySpan<char> part, bool male) => part is "tikubi00" or "Kmoza00" or "Kmoza01" || (male ? part is "dan0" or "dan1" or "dan00" or "dan01" : part is "Smoza00" or "Smoza01");

    private static bool HasStockFemaleMosaic(XxModel model)
    {
        if (model.IsReplacement || Frames(model.Root).FirstOrDefault(static frame => frame.Name == StockFemaleMosaicFrame) is not { IsObjectReplacement: false } mosaic)
            return false;

        return mosaic.Surfaces.Any(IsStockMosaicSurface);

        bool IsStockMosaicSurface(XxSurface surface) => !surface.Disabled && surface.MaterialIndex >= 0 && IsStockFemaleMosaicMaterial(model.Materials[surface.MaterialIndex]);
    }

    private static bool IsStockFemaleMosaicMaterial(XxMaterial material) => material.Name == "A00_M_Smoza_00" && material.Texture.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase);

    private static SkirtFrames GetSkirtFrames(XxFrame root)
    {
        System.Collections.Generic.Dictionary<string, XxFrame> frames = CharacterBodyVisibility.FirstFramesByName(root);
        var branches = new HashSet<string>[SkirtBranchNames.Length];
        var controlled = new HashSet<string>(StringComparer.Ordinal);

        for (var index = 0; index < SkirtBranchNames.Length; index++)
        {
            var branchFrames = new HashSet<string>(StringComparer.Ordinal);
            branches[index] = branchFrames;

            if (!frames.TryGetValue(SkirtBranchNames[index], out XxFrame? branch))
                continue;

            foreach (XxFrame frame in Frames(branch))
            {
                branchFrames.Add(frame.Name);
                controlled.Add(frame.Name);
            }
        }

        // 0x541780 switches the three length branches. Other skirt meshes keep their authored visibility.
        var shared = new HashSet<string>(StringComparer.Ordinal);

        foreach (XxFrame frame in frames.Values)
        {
            if (frame.Surfaces.Length != 0 && !frame.Hidden && !controlled.Contains(frame.Name))
                shared.Add(frame.Name);
        }

        return new SkirtFrames(branches, controlled, shared);
    }

    private static bool FaceFrame(string name, string prefix, Appearance appearance)
    {
        string framePrefix = prefix + "_O_";

        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
            return false;

        string part = name[6..];

        return part is "kao" or "kutinaka" or "ha" or "sirome" or "mayu" or "mayuline" or "mimi" or "mimiL" or "mimiR" || appearance.FaceLayers.Contains(part) || (part == "kutibil" && (appearance.Lipstick || appearance.KeepLip));
    }

    private static bool CreatorFaceLayer(string name, string prefix)
    {
        string framePrefix = prefix + "_O_";

        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
            return false;

        ReadOnlySpan<char> part = name.AsSpan(FramePartNameOffset);

        return part is "hokuroLU" or "hokuroRU" or "hokuroLS" or "hokuroRS" || NumberedFaceLayer(part) is not null;
    }

    internal static FaceLayerSlot? NumberedFaceLayer(ReadOnlySpan<char> part)
    {
        if (part.StartsWith("matugeU") && part.EndsWith("t"))
            part = part[..^1];

        int digits = part.Length;

        while (digits > 0 && char.IsAsciiDigit(part[digits - 1]))
            digits--;

        if (!byte.TryParse(part[digits..], out byte id))
            return null;

        return part[..digits] switch
        {
            "meL" or "meR" or "mehiL" or "mehiR" or "merefL" or "merefR" => new FaceLayerSlot("irisShape", id),
            "mabuta" => new FaceLayerSlot("eyelid", id),
            "matugeU" => new FaceLayerSlot("upperLash", id),
            "matugeS" => new FaceLayerSlot("lowerLash", id),
            _ => null
        };
    }

    internal readonly record struct FrameTransformSources(IReadOnlyDictionary<string, Transform3D>? Shared, IReadOnlyDictionary<string, Transform3D>? Pose);

    internal readonly ref struct FrameHierarchy
    {
        private readonly NativeAnimation.ModelFrame[] _frames;
        private readonly FrameTransformSources? _sources;
        internal readonly int Count;

        internal FrameHierarchy(XxFrame root, Transform3D origin, FrameTransformSources? sources = null)
        {
            _sources = sources;
            Count = CountFrames(root);
            _frames = ArrayPool<NativeAnimation.ModelFrame>.Shared.Rent(Count + 1);
            _frames[0] = new NativeAnimation.ModelFrame(origin, -1);
            RegisterBranch(root, 0, 1, true);
            NativeAnimation.ComposeHierarchy(_frames.AsSpan(0, Count + 1));
        }

        private static int CountFrames(XxFrame frame)
        {
            var count = 1;

            foreach (XxFrame child in frame.Children)
                count += CountFrames(child);

            return count;
        }

        private int RegisterBranch(XxFrame frame, int parent, int index, bool root)
        {
            // Duplicate names share a lookup key, but their children must inherit distinct transforms.
            if (_sources?.Shared is { } shared && shared.TryGetValue(frame.Name, out Transform3D transform))
                _frames[index] = new NativeAnimation.ModelFrame(transform, -1);
            else if (root && !frame.AauTransformParent)
                _frames[index] = _frames[parent];
            else
                _frames[index] = new NativeAnimation.ModelFrame(_sources is { } bindings ? LocalTransform(frame, bindings.Pose) : frame.Transform, parent);

            int next = index + 1;
            bool originalRoot = root && frame.AauTransformParent;

            foreach (XxFrame child in frame.Children)
                next = RegisterBranch(child, index, next, originalRoot);

            return next;
        }

        internal int CopyTo(XxFrame frame, System.Collections.Generic.Dictionary<string, Transform3D> frames, int index = 1)
        {
            frames.TryAdd(frame.Name, _frames[index++].Pose);

            foreach (XxFrame child in frame.Children)
                index = CopyTo(child, frames, index);

            return index;
        }

        internal int CopyHairReferences(XxFrame frame, CharacterSkeleton rig, Transform3D[] references, int index = 1)
        {
            int bone = rig.FindBone(frame.Name);

            if (bone >= 0 && references[bone] == default)
                references[bone] = _frames[index].Pose;

            index++;

            foreach (XxFrame child in frame.Children)
                index = CopyHairReferences(child, rig, references, index);

            return index;
        }

        public void Dispose()
        {
            ArrayPool<NativeAnimation.ModelFrame>.Shared.Return(_frames);
        }
    }

    internal readonly record struct SceneChange(CharacterAppearanceState Appearance, bool Outdoor, int? Clip, ConversationPresentation Conversation, EncounterBinding? Encounter, CharacterLightingBinding? Lighting, Action<Action<float, float, double>>? BindFace, Action<Action<Func<int, Vector3?>?>>? BindGaze, PreparedEncounterModels Prepared);

    internal readonly record struct RibbonFit(Basis Regular, Basis Alternate)
    {
        internal static RibbonFit Create(int figure, ReadOnlySpan<byte> fields) => NativeAnimation.FitRibbons(figure, fields[OriginalCardFields.ChestSize], fields[OriginalCardFields.ChestHeight]);

        internal void Apply(System.Collections.Generic.Dictionary<string, Transform3D> rest, System.Collections.Generic.Dictionary<string, Transform3D> pose)
        {
            Rotate(RibbonBone, Regular);
            Rotate(AlternateRibbonBone, Alternate);

            void Rotate(string name, Basis rotation)
            {
                if (pose.TryGetValue(name, out Transform3D local) || rest.TryGetValue(name, out local))
                    pose[name] = NativeAnimation.Compose(local, new Transform3D(rotation, Vector3.Zero));
            }
        }
    }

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

    internal readonly record struct CreatorPreviewBinding(Action<Func<byte[], RosterMember, bool>, Action>? BindShape, int PoseNumber, HashSet<string>? TextureNames)
    {
        internal bool SequencePlayback { get; init; }
        internal CampusResources? CampusResources { get; init; }
        internal WardrobeOutfit? CampusOutfit { get; init; }
        internal Action<Action<CharacterFaceExpression, float?>>? BindPhotoFace { get; init; }
    }

    internal sealed class PreparedClothing(Node3D staging, Func<bool> install) : IDisposable
    {
        public void Dispose()
        {
            staging.Free();
        }

        internal bool Install() => install();
    }

    internal sealed record MotionRig(CharacterSkeleton Body, CharacterSkeleton Face, CharacterFaceAnimation? FaceAnimation, CharacterPhysics Physics)
    {
        internal CampusLegs? Footwear { get; set; }
        internal Func<EncounterOutfit, bool>? ChangeCampusClothing { get; init; }
        internal Func<EncounterOutfit, PreparedClothing>? PrepareCampusBody { get; init; }
        internal required NativeAnimation.BoundHead Head { get; init; }
        internal CharacterConversationFace? Controller { get; init; }
        internal CharacterTongue? Tongue { get; init; }
        internal CharacterFaceEffects.MotionEffects? FaceEffects { get; init; }

        internal void MoveHead(bool reset)
        {
            NativeAnimation.MoveHead(Head.Binding, Head.Pieces, reset);
        }

        internal void ResetSprings()
        {
            Physics.ResetSprings();
        }
    }

    internal readonly record struct HairPart(XxModel Model, byte[]? Motion, BpsModel? Physics = null)
    {
        internal byte[]? Kys { get; init; }
    }

    private sealed record FaceBuild(System.Collections.Generic.Dictionary<string, Transform3D> Rig, CharacterFaceAnimation? Animation);

    internal sealed record WardrobeActions(Action<int> UpdateMaterial, Func<bool, bool> UpdateLegs, Action UpdateSkirt, Action<bool>? UpdatePose = null);

    internal enum WardrobePreviewMode
    {
        ReadOnly,
        Edit,
        KeepEditPose,
        Neutral,
        Catalog,
        Poser
    }

    internal readonly record struct EncounterOutfit(int BodyVariant, bool LiftSkirt, bool HideSkirt = false, int? Socks = null, int? Shoes = null)
    {
        internal int? SkirtBranch { get; init; }
        internal bool CampusBarefoot { get; init; }

        internal static EncounterOutfit? ForPreview(ClothingPreviewState clothing)
        {
            if (clothing == ClothingPreviewState.Dressed)
                return null;

            bool hideSkirt = clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear;

            return new EncounterOutfit((int)clothing, false, hideSkirt, clothing == ClothingPreviewState.Naked ? 0 : null, hideSkirt ? 0 : null);
        }

        internal static EncounterOutfit ForCampus(ClothingPreviewState clothing, CampusFootwearMode footwear, WardrobeOutfit outfit, int? skirtBranch)
        {
            bool barefoot = clothing == ClothingPreviewState.Naked || footwear == CampusFootwearMode.Barefoot;

            // 50D7D0 and 491C20 retain integrated socks in the high-detail model.
            return new EncounterOutfit((int)clothing, false, skirtBranch == -1 || clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear or ClothingPreviewState.ReducedUnderwear, barefoot && outfit.Socks != OriginalLegSelection.IntegratedSockSelection ? 0 : null, barefoot || footwear == CampusFootwearMode.SocksOnly ? 0 : null)
            {
                SkirtBranch = skirtBranch,
                CampusBarefoot = barefoot
            };
        }
    }

    internal readonly record struct ConversationClothing(ClothingPreviewState State, CampusFootwearMode Footwear, bool? HideSkirt, int? SkirtBranch = null)
    {
        internal EncounterOutfit Resolve(WardrobeOutfit wardrobe)
        {
            var outfit = EncounterOutfit.ForCampus(State, Footwear, wardrobe, SkirtBranch);

            return outfit with
            {
                HideSkirt = HideSkirt ?? outfit.HideSkirt
            };
        }
    }

    internal sealed record ConversationLiquid(CharacterSkinLiquidState? Skin, bool MouthVisible);

    internal readonly record struct ConversationPresentation(ConversationClothing? Clothing, ConversationLiquid? Liquid)
    {
        internal CharacterAppearanceState? Appearance { get; init; }
        internal bool Detached { get; init; }
        internal CharacterConversationAnimation? PreviousAnimation { get; init; }
    }

    internal readonly record struct EncounterAnatomyAttachment(int Bone, int Pelvis, Transform3D FromPelvis);

    internal sealed record EncounterBinding(IReadOnlyDictionary<string, Transform3D> Pose, Action<CharacterSkeleton, Node3D[], Transform3D, EncounterAnatomyAttachment?> Bind, EncounterOutfit Outfit, Func<float> RelativeMotionFrame)
    {
        internal required EncounterTextures Textures { get; init; }
        internal bool BodyOnly { get; init; }
        internal EncounterClothing? Replacing { get; set; }
        internal BloodOverlay? Blood { get; set; }
        internal System.Collections.Generic.Dictionary<int, AppliedPattern> Patterns { get; } = [];
        internal bool IncludeStrapOn { get; init; }
    }

    internal sealed record CatalogModel(Node3D Model, Action<RosterMember>? Select);


    private readonly record struct FigureCarrier(string Pack, string Stem);


    internal sealed class ConversationPose(XxFrame root, Func<System.Collections.Generic.Dictionary<string, Transform3D>?> fittedChest)
    {
        private readonly System.Collections.Generic.Dictionary<string, int> _indices = new(StringComparer.Ordinal);
        private readonly List<SliderFrame> _sliders = [];
        private int _alternateRibbon;
        private Transform3D _authoredWaist;
        private System.Collections.Generic.Dictionary<string, Transform3D>? _chest;
        private bool _firstSample;
        private NativeAnimation.LocalSlot[] _locals = [];
        private int _ribbon;
        private ulong _rigVersion;
        private int[] _trackSlots = [];
        private int _waist;
        internal RibbonFit? Ribbons { get; set; }
        internal Vector3 WaistScale { get; set; } = Vector3.One;
        internal NativeAnimation.Frame[] Frames { get; private set; } = [];

        private void Bind(ulong rigVersion, ReadOnlySpan<CharacterPose.Track> tracks)
        {
            _indices.Clear();
            List<Entry> entries = [];
            Register(root, -1, true);
            Frames = new NativeAnimation.Frame[entries.Count];

            _sliders.Clear();

            for (var index = 0; index < entries.Count; index++)
            {
                Entry entry = entries[index];
                ref NativeAnimation.Frame frame = ref Frames[index];
                frame.Parent = entry.Parent;
                frame.Slot = entry.ApplyLocal ? entry.Slot : -1;
                frame.Rest = entry.ApplyLocal ? entry.Frame.Transform : Transform3D.Identity;

                if (entry.ApplyLocal && AauSliderTransform.ForFrame(entry.Frame) is { } slider)
                    _sliders.Add(new SliderFrame(index, slider));
            }

            _firstSample = true;
            _waist = Index(WaistBone);
            _ribbon = Index(RibbonBone);
            _alternateRibbon = Index(AlternateRibbonBone);

            _trackSlots = new int[tracks.Length];
            int nextSlot = Frames.Length;

            for (var index = 0; index < tracks.Length; index++)
            {
                string name = tracks[index].Name;

                if (!_indices.TryGetValue(name, out int slot))
                {
                    slot = nextSlot++;
                    _indices.Add(name, slot);
                }

                _trackSlots[index] = slot;
            }

            _locals = new NativeAnimation.LocalSlot[nextSlot];
            _rigVersion = rigVersion;

            void Register(XxFrame frame, int parent, bool isRoot)
            {
                int index = entries.Count;

                if (!_indices.TryGetValue(frame.Name, out int slot))
                {
                    slot = index;
                    _indices.Add(frame.Name, index);
                }

                entries.Add(new Entry(frame, parent, slot, !isRoot || frame.AauTransformParent));

                foreach (XxFrame child in frame.Children)
                    Register(child, index, isRoot && frame.AauTransformParent);
            }
        }

        internal void Sample(ulong rigVersion, CharacterConversationAnimation.Timeline timeline)
        {
            if (rigVersion != _rigVersion || Frames.Length == 0)
                Bind(rigVersion, timeline.Tracks);

            Array.Clear(_locals);
            RefreshSliders();

            timeline.Scatter(_trackSlots, new NativeAnimation.PoseFrames(Frames, _locals), new NativeAnimation.Ribbons(_ribbon, _alternateRibbon, Ribbons));

            _chest = fittedChest();

            if (_chest is not null)
                foreach ((string bone, Transform3D pose) in _chest)
                    Override(bone, pose);
        }

        internal void SetLocal(string bone, Transform3D pose)
        {
            if (CanOverride(bone))
                Override(bone, pose);
        }

        internal void Override(string name, Transform3D pose)
        {
            if (_indices.TryGetValue(name, out int slot))
                _locals[slot] = new NativeAnimation.LocalSlot(pose, 1);
        }

        internal Transform3D? Local(string name) => _indices.TryGetValue(name, out int slot) ? _locals[slot].Local : null;

        internal void AdjustPhoto(CharacterSkeleton rig, Span<NativeAnimation.PhotoJoint> joints)
        {
            NativeAnimation.AdjustPhoto(rig, joints, NativeAnimation.PhotoPhase.Adjust, _locals);
        }

        internal int Slot(string name) => _indices.GetValueOrDefault(name, -1);

        internal int Index(string name)
        {
            int index = Slot(name);

            return index < Frames.Length ? index : -1;
        }

        internal bool CanOverride(string name) => _chest?.ContainsKey(name) != true;

        internal void RefreshSliders()
        {
            foreach (SliderFrame binding in _sliders)
                Frames[binding.Index].Rest = binding.Slider.Transform;
        }

        internal unsafe bool UpdateView(in NativeAnimation.View view, ref NativePlayback.ConversationState presentation, NativeAnimation.Neck* neck)
        {
            fixed (NativePlayback.BreathClock* state = &presentation.Breath)
            {
                return NativeAnimation.UpdateView(new NativeAnimation.PoseFrames(Frames, _locals), new NativeAnimation.Waist(_waist, WaistScale), view, new NativeAnimation.ViewState(state, neck));
            }
        }

        internal bool Submit(ref NativeAnimation.Submission submission)
        {
            if (_waist >= 0 && !_firstSample)
                Frames[_waist].Global = _authoredWaist;

            submission.First = _firstSample ? 1 : 0;
            bool extraJoints = NativeAnimation.Submit(ref submission, new NativeAnimation.PoseFrames(Frames, _locals), new NativeAnimation.Waist(_waist, WaistScale), ref _authoredWaist);
            _firstSample = false;

            return extraJoints;
        }

        private readonly record struct SliderFrame(int Index, AauSliderTransform Slider);
        private readonly record struct Entry(XxFrame Frame, int Parent, int Slot, bool ApplyLocal);
    }

    private readonly record struct SurfaceShadowMaterialKey(Color Color, float Facing, float Blur, bool Receiver);

    private readonly record struct SkirtFrames(HashSet<string>[] ByLength, HashSet<string> LengthControlled, HashSet<string> Shared)
    {
        internal bool VisibleAtLength(string name, HashSet<string> selected) => selected.Contains(name) || Shared.Contains(name);
    }

    internal readonly record struct FaceLayerSlot(string Field, byte Id);
}