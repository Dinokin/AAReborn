using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Settings;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private static readonly string[] ClothingStems = ["sailor", "huku", "mizugi", "suit"];
    private static readonly string[] SkirtBranchNames = ["A00_null_Lo", "A00_null_So", "A00_null_Su_n"];
    private const string Maker = "jg2e01_00_00";
    private const string MakerTextures = "jg2e03_00_00";
    private const string Clothing = "jg2p01_00_00";
    private const int FramePartNameOffset = 6;
    private const float ThumbnailHeadHeight = 18;
    private const int FigureCount = 3;
    private const int HairPartCount = 4;
    private const int FrontHairPartIndex = 0;
    private const int MaximumSize = 100;
    private const int SizeMidpoint = 50;
    private const float HalfSizeReciprocal = 0.02f;
    private const float PercentReciprocal = 0.01f;
    private const float MinimumHeadWidth = 0.95f;
    private const float MaximumHeadWidth = 1.14f;
    private const float MinimumHeadLength = 0.90f;
    private const float MaximumHeadLength = 1.10f;
    private const int MaximumOpenness = 9;
    private const int MillisecondsPerSecond = 1000;
    private const int MaximumBoneInfluences = 4;
    private const int BoneIndexBits = 8;
    private const int RgbaBytes = 4;
    private const int CardFaceSlotOffset = OriginalCardFields.Face;
    private const int ChestFieldBytes = 8;
    internal const int MaximumSkirtLength = 2;
    private const int FirstSkirtLiftConversationClip = 45;
    private const int LastSkirtLiftConversationClip = 47;
    private const int ShowThatConversationClip = 50;
    private const int LastMaleStockOutfit = 3;
    private const int LastFemaleStockOutfit = 7;
    private const int NakedFemaleOutfitSlot = 5;
    private const string StockFemaleMosaicFrame = "A00_O_Smoza00";
    private const string GlutePreset = "A00_01_00_00.tty";
    private const int NoConversationClip = -1;
    private const float WaistDepthMinimum = 0.75f;
    private const float SlimWaistDepthMaximum = 1.10f;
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
    private const char LastIrisFrameSuffix = '3';
    private const char LastFaceLayerFrameSuffix = '7';
    private const int CardMoleOffset = OriginalCardFields.Mole0;
    private const int EditingClipOffset = 4;
    // The raw XX skeleton can place the upper spine below the waist. XA's reference pose supplies the joint spacing for retargeting.
    private const int CreatorReferenceClip = 0;
    private const int MaleCreatorStandingClip = 1;
    private const int FemaleCreatorDignifiedStandingClip = 7;
    private const string CreatorSourceFrameMetadata = "creator_source_frame";
    private const string CreatorGlassesOffsetMetadata = "creator_glasses_offset";
    private const string GlassesAnchorName = "AS00_N_megane";
    private const string WornCondomFrame = "S00_O_gomu00";
    private const string WornCondomMetadata = "native_worn_condom";

    internal readonly record struct BuildResult(Node3D Model, WardrobeActions? WardrobeActions, Action<int, CharacterFaceExpression?>? ChangeConversationPose)
    {
        internal IReadOnlyList<CharacterMeshPart> MeshParts { get; init; } = [];
        internal Func<int, bool>? ChangeUseCase { get; init; }
        internal CharacterConversationAnimation? EditorAnimation { get; init; }
        internal Action<bool>? SetEditorLookAtCamera { get; init; }
        internal Action<double>? UpdateCardGaze { get; init; }
        internal Action<AauSliderValue[]>? UpdateAauSliders { get; init; }
        internal Action<RosterMember>? UpdateEyeTextures { get; init; }
        internal EncounterClothing? Clothing { get; init; }
        internal MotionRig? MotionRig { get; init; }
    }

    internal sealed record MotionRig(Skeleton3D Body, Skeleton3D Face, CharacterFaceAnimation? FaceAnimation, CharacterPhysics Physics)
    {
        internal required Action<bool> MoveHead { get; init; }
        internal CharacterChestPhysics? Chest { get; init; }
        internal CharacterGlutePhysics? Glutes { get; init; }
        internal MmdSkirtCloth? Skirt { get; init; }
        internal required List<MmdHairDamping> HairDamping { get; init; }

        internal void ResetSprings()
        {
            Chest?.ResetForPose();
            Glutes?.ResetForPose();
            foreach (var hair in HairDamping)
                hair.ResetForPose();
        }
    }

    internal readonly record struct HairPart(XxModel Model, byte[]? Motion, BpsModel? Physics)
    {
        internal byte[]? Kys { get; init; }
    }

    private sealed record FaceBuild(Dictionary<string, Transform3D> Rig, CharacterFaceAnimation? Animation);

    internal sealed record WardrobeActions(Action<int> UpdateMaterial, Action<bool> UpdateLegs, Action UpdateSkirt, Action<bool>? UpdatePose = null);

    internal enum WardrobePreviewMode
    {
        ReadOnly,
        Edit,
        KeepEditPose
    }

    internal readonly record struct EncounterOutfit(int BodyVariant, bool LiftSkirt, bool HideSkirt = false, int? Socks = null, int? Shoes = null)
    {
        internal int? SkirtBranch { get; init; }

        internal static EncounterOutfit ForCampus(ClothingPreviewState clothing, CampusFootwearMode footwear, WardrobeOutfit outfit, int? skirtBranch)
        {
            var barefoot = clothing == ClothingPreviewState.Naked || footwear == CampusFootwearMode.Barefoot;
            // 50D7D0 and 491C20 retain integrated socks in the high-detail model.
            return new EncounterOutfit((int)clothing, false, skirtBranch == -1 || clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear or ClothingPreviewState.ReducedUnderwear,
                barefoot && outfit.Socks != OriginalLegSelection.IntegratedSockSelection ? 0 : null, barefoot || footwear == CampusFootwearMode.SocksOnly ? 0 : null)
            {
                SkirtBranch = skirtBranch
            };
        }
    }

    internal readonly record struct ConversationClothing(ClothingPreviewState State, CampusFootwearMode Footwear, bool? HideSkirt, int? SkirtBranch = null)
    {
        internal EncounterOutfit Resolve(WardrobeOutfit wardrobe)
        {
            var outfit = EncounterOutfit.ForCampus(State, Footwear, wardrobe, SkirtBranch);

            return outfit with { HideSkirt = HideSkirt ?? outfit.HideSkirt };
        }
    }

    internal sealed record ConversationLiquid(CharacterSkinLiquidState? Skin, bool MouthVisible);

    internal readonly record struct ConversationPresentation(ConversationClothing? Clothing, ConversationLiquid? Liquid)
    {
        internal CharacterAppearanceState? Appearance { get; init; }
        internal CharacterConversationAnimation? PreviousAnimation { get; init; }
    }

    internal sealed record EncounterBinding(IReadOnlyDictionary<string, Transform3D> Pose, Action<Skeleton3D, Node3D[], Transform3D> Bind, EncounterOutfit Outfit, Func<float> RelativeMotionFrame)
    {
        internal bool BodyOnly { get; init; }
    }

    internal static Node3D BuildCatalogHead(RosterMember member, int? hairPart, CharacterLightingBinding? lighting)
    {
        var nativeCardBytes = member.ModelCard!;
        var previewLength = RosterCard.PreviewLength(nativeCardBytes);
        var cardFields = nativeCardBytes.AsSpan(previewLength);
        var outfit = CharacterAppearanceState.Uniform.ReadOutfit(member);
        var male = member.ModelGender == 0;
        var colors = new Appearance(cardFields, outfit, male, 1, 0, null, false, false);
        var model = new Node3D
        {
            Name = "CatalogHead"
        };
        try
        {
            var headPosition = new Vector3(0, ThumbnailHeadHeight, 0);
            var head = new Transform3D(Basis.Identity, headPosition);
            var prefix = male ? "S00" : "A00";
            var faceName = $"{prefix}_10_{cardFields[CardFaceSlotOffset]:00}_00.xx";
            var faceModelBytes = ReadModelBytes(Maker, faceName, "jg2e01_", null);
            var face = ParseModel(faceName, faceModelBytes);
            var faceAttachmentName = prefix + "_N_kao";
            var faceRoot = Attachment(face, faceAttachmentName);
            var faceFrames = Frames(faceRoot);
            var faceMotionName = Path.ChangeExtension(faceName, ".xa");
            var faceMotion = ReadModelBytes(Maker, faceMotionName, "jg2e01_", null);
            var faceEditName = male ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa";
            var faceEdit = Assets.Instance.ReadMember(Maker, faceEditName);
            var facePose = CharacterAppearanceMotion.ApplyFace(faceFrames, faceMotion, faceEdit, cardFields, null).Pose;
            AddMeshes(model, face, faceRoot, head, colors, name => FaceFrame(name, prefix, colors), pose: facePose);
            if (hairPart is { } part && ReadHair(part, cardFields[OriginalCardFields.Hair0 + part], 0, null) is { } hair)
            {
                var root = Attachment(hair.Model, "AS00_N_kami");
                var hairFrames = Frames(root);
                var hairMotionBytes = hair.Motion;
                var hairLength = cardFields[OriginalCardFields.HairAdjust0 + part];
                var pose = CharacterAppearanceMotion.AdjustHair(hairFrames, hairMotionBytes, hairLength);
                AddMeshes(model, hair.Model, root, head, colors, static name => name.StartsWith("A00_O_kami", StringComparison.Ordinal), pose: pose);
            }

            if (lighting is not null)
            {
                var light = new CharacterLighting
                {
                    Name = "CharacterLighting"
                };
                light.Configure(lighting);
                model.AddChild(light);
            }

            model.AddChild(new CharacterDisplaySettings());

            return model;
        }
        catch
        {
            model.Free();
            throw;
        }
    }

    public static BuildResult Build(RosterMember member, int useCase, bool outdoorShoes, WardrobePreviewMode wardrobeMode, int? conversationClip, EncounterBinding? encounter = null,
        Action<Action<float, float, double>>? bindFaceAnimation = null, Action<Action<Func<int, Vector3?>?>>? bindGazeTarget = null, CharacterLightingBinding? lighting = null,
        Action<Action<byte[]>>? bindPalette = null, EncounterOutfit? previewOutfit = null, Action<Action<byte[]>>? bindShape = null, CardRenderPose? cardPose = null,
        Action<Action<CharacterAppearanceSettings?>>? bindAppearance = null, ConversationPresentation conversation = default, PreparedEncounterModels? preparedModels = null,
        CharacterFaceAnimation.Shape[]? motionPalette = null)
    {
        WardrobeActions? wardrobeActions = null;
        Action<int, CharacterFaceExpression?>? changeConversationPose = null;
        var wardrobe = encounter is null && wardrobeMode != WardrobePreviewMode.ReadOnly ? member.Wardrobe : null;
        var appearanceState = conversation.Appearance ?? new CharacterAppearanceState((WardrobeSlot)useCase, ClothingPreviewState.Dressed);
        var style = appearanceState.ResolveStyle(member);
        var prepared = preparedModels is { } candidate && candidate.Matches(member, style) ? candidate : null;
        var card = style?.NativeCard ?? member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        var cardFieldsOffset = RosterCard.PreviewLength(card);
        var appearance = card.AsSpan(cardFieldsOffset);
        var overrides = CardModelOverrides.FromMember(member, style);
        if (bindAppearance is not null)
            overrides ??= new CardModelOverrides();

        var liveSliders = bindShape is not null;
        bool skinBodyFrames = liveSliders || motionPalette is not null;
        if (liveSliders)
        {
            overrides ??= new CardModelOverrides();
            overrides.EnableLiveSliders();
        }

        var male = (style is null ? member.Gender : RosterCard.CardGender(card)) == 0;
        var sex = male ? "S" : "A";
        var prefix = sex + "00";
        var height = RosterCard.ReadCampusBodyVariantField(appearance, !male);
        var figure = RosterCard.ReadCampusFigureField(appearance);
        var outfit = appearanceState.ReadOutfit(member);
        var conversationClothing = conversation.Clothing;
        var conversationLiquid = conversation.Liquid;
        var slot = outfit.Style;
        var originalOutfitSlot = slot;
        int faceSlot = appearance[CardFaceSlotOffset];
        FormattableString skeletonNameFormat = $"{prefix}_00_{height:D2}_00h.xx";
        var skeletonName = FormattableString.Invariant(skeletonNameFormat);
        var skeleton = prepared?.Skeleton ?? ReadModel(skeletonName, overrides);
        Dictionary<string, Transform3D>? restPose = null;

        Dictionary<string, Transform3D> RestPose()
        {
            if (restPose is not null)
                return restPose;

            restPose = new(StringComparer.Ordinal);
            foreach (var frame in Frames(skeleton.Root))
                restPose.TryAdd(frame.Name, frame.Transform);

            return restPose;
        }
        byte[]? dialoguePoses = null;
        if (conversationClip.HasValue)
        {
            FormattableString dialogueNameFormat = $"H{sex}K00_00_{height:D2}_00.xa";
            var dialogueName = FormattableString.Invariant(dialogueNameFormat);
            dialoguePoses = ReadModelBytes(Clothing, dialogueName, null, overrides);
        }

        FormattableString previewMotionNameFormat = $"H{sex}E00_00_{height:D2}_00.xa";
        var poseName = FormattableString.Invariant(previewMotionNameFormat);
        var poseBytes = encounter is null && (dialoguePoses is null || wardrobe is not null || liveSliders) ? ReadModelBytes(Maker, poseName, null, overrides) : null;
        var personality = Assets.Instance.ReadCreatorPersonality(member.Personality);
        int chest = appearance[OriginalCardFields.ChestSize];
        int waist = appearance[OriginalCardFields.Waist];
        var openingClip = male && wardrobe is null ? 1 : PreviewClip(personality);
        var editable = wardrobe is not null && poseBytes is not null;
        var editingClip = male ? 1 : editable ? PreviewClip(personality, true) : openingClip;
        // Build the skeleton, colliders and joint frames in the same pose before physics starts.
        var initialClip = cardPose?.Clip ?? (dialoguePoses is not null && conversationClip is { } clip && CharacterPose.IsClipIndex(clip) ? clip
            : dialoguePoses is not null ? PreviewClip(personality, conversation: true)
            : motionPalette is not null ? CreatorReferenceClip
            : liveSliders ? (male ? MaleCreatorStandingClip : FemaleCreatorDignifiedStandingClip)
            : wardrobeMode == WardrobePreviewMode.KeepEditPose && editable ? WardrobePose.EditClip(male, openingClip, editingClip) : openingClip);
        var rig = ReadPreviewRig(initialClip);
        var model = new Node3D
        {
            Name = "CharacterModel"
        };
        model.SetMeta("preview_clip", initialClip);

        Dictionary<string, Transform3D> ReadPreviewRig(int clip)
        {
            var motion = dialoguePoses ?? poseBytes;
            var pose = encounter != null ? new Dictionary<string, Transform3D>(encounter.Pose, StringComparer.Ordinal) : motion is null ? null : CharacterPose.Read(motion, clip);
            if (cardPose is not null && pose is null)
            {
                var missingPoseMessage = $"Missing card animation pose {clip} in {poseName}.";
                throw new InvalidDataException(missingPoseMessage);
            }

            if (!male && figure < FigureCount)
            {
                var chestAdjustedPose = pose ??= new Dictionary<string, Transform3D>(StringComparer.Ordinal);
                ApplyChestSize(RestPose(), chestAdjustedPose, figure, chest);
            }

            var frames = FrameTransforms(skeleton.Root, Transform3D.Identity, pose: pose);
            ApplyWaist(frames, male, figure, waist);

            return frames;
        }

        try
        {
            var physics = new CharacterPhysics
            {
                Name = "CharacterPhysics",
                IsCreatorPreview = liveSliders
            };
            model.AddChild(physics);

            var bodyRig = new CharacterRig(model, "BodyRig");
            bodyRig.AddFrames(skeleton.Root, rig);
            var baseBoneCount = encounter is null ? 0 : bodyRig.Skeleton.GetBoneCount();
            var displayOutfit = encounter?.Outfit ?? conversationClothing?.Resolve(outfit) ?? previewOutfit;
            var bodyVariant = displayOutfit?.BodyVariant ?? 1;
            // Creator Naked uses the same patched outfit model as the wardrobe.
            // The encounter base-body path intentionally remains separate.
            if (previewOutfit is { BodyVariant: 0 })
            {
                slot = male ? 3 : NakedFemaleOutfitSlot;
                bodyVariant = 1;
            }
            else if (bodyVariant == 0)
            {
                slot = 0;
            }

            var bodyKey = new BodyModelKey(prefix, height, slot, bodyVariant);
            var preparedBody = prepared?.Body is { } detachedBody && detachedBody.Key == bodyKey ? detachedBody : null;
            var bodyAsset = preparedBody?.Source ?? ReadBodyAsset(bodyKey, overrides);
            slot = bodyAsset.Slot;
            var bodyName = bodyAsset.Name;
            var body = bodyAsset.File;
            var bodyModel = preparedBody?.Model ?? ParseModelAsset(bodyName, body, overrides);
            FormattableString legsNameFormat = $"{sex}01_00_{height:D2}_00.xx";
            var legsModelName = FormattableString.Invariant(legsNameFormat);
            var legs = prepared?.Legs ?? ReadModel(legsModelName, overrides);
            CharacterChestPhysics? chestPhysics = null;
            CharacterGlutePhysics? glutePhysics = null;
            BpsModel? bodyCarrier = null;
            MmdSkirtCloth? mmdSkirt = null;
            if (male || figure < FigureCount)
            {
                FormattableString bodyPhysicsName = $"{prefix}_00_{(male ? height : figure):D2}_00.bps";
                bodyCarrier = ReadPhysics(Maker, FormattableString.Invariant(bodyPhysicsName), null, overrides);
                physics.AddBodyCarrier(bodyRig, bodyCarrier, male);
            }

            if (!male && figure < FigureCount)
            {
                FormattableString chestPresetName = $"A00_00_00_{appearance[OriginalCardFields.ChestSoftness]:D2}.tty";
                // Native 0x52D9F0 uses the clothed bank for the full dressed and underwear variants.
                var clothed = slot != NakedFemaleOutfitSlot && (encounter is null && conversationClothing is null
                    ? previewOutfit is not { BodyVariant: 0 }
                    : (EncounterMotion.BodyVariant)bodyVariant is EncounterMotion.BodyVariant.Dressed or EncounterMotion.BodyVariant.Underwear);
                var rest = RestPose();

                var fit = new CharacterChestFit(rest, figure, clothed, appearance.Slice(OriginalCardFields.ChestSize, ChestFieldBytes));
                var chestPresetBytes = ReadModelBytes(Maker, FormattableString.Invariant(chestPresetName), null, overrides);
                chestPhysics = CharacterChestPhysics.Create(bodyRig.Skeleton, chestPresetBytes, figure, chest, clothed, fit);
                if (chestPhysics is not null)
                    model.AddChild(chestPhysics);

                // Native presets 0 and 2 pass the authored pose through. A bare rig starts with preset 1.
                if (displayOutfit is { BodyVariant: (int)ClothingPreviewState.Naked })
                {
                    glutePhysics = CharacterGlutePhysics.Create(bodyRig.Skeleton, ReadModelBytes(Maker, GlutePreset, null, overrides), rest);
                    if (glutePhysics is not null)
                        model.AddChild(glutePhysics);
                }

                if (prepared is null)
                    legs = FitLegs(legs, BodyFigureSuffix(figure), overrides);
            }

            if (preparedBody is null)
                bodyModel = FitBodyModel(bodyModel, bodyKey with { Slot = slot }, new(figure, chest, appearance[OriginalCardFields.AreolaSize]), overrides);

            var bodyParts = CharacterMeshVisibility.Describe(bodyModel);
            var legParts = CharacterMeshVisibility.Describe(legs);
            List<CharacterMeshPart> meshParts = [.. bodyParts, .. legParts];

            var showMouthLiquid = conversationLiquid is { MouthVisible: true };
            var skinLiquidState = encounter is not null ? member.Liquid.Skin : conversationLiquid?.Skin ?? (conversationClip.HasValue ? member.ModuleVisuals.Decals : null);
            var bodyColors = BuildAppearance(appearance);
            if (!male && skinLiquidState is not null && encounter?.BodyOnly != true)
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

            Appearance BuildAppearance(ReadOnlySpan<byte> fields)
            {
                var mosaic = new CharacterMosaicAnimation();
                model.AddChild(mosaic);
                var palette = new Appearance(fields, outfit, male, height, slot, overrides, outdoorShoes, wardrobe is not null)
                {
                    UseCase = (WardrobeSlot)useCase,
                    MosaicAnimation = mosaic,
                    PredecodedTextures = prepared?.Textures,
                    KeepHiddenMeshes = bindShape is not null,
                    KeepMouthLiquid = !male && (encounter is not null || conversationClip.HasValue || showMouthLiquid),
                    KeepLip = bindShape is not null || cardPose is not null
                };
                if (!male && skinLiquidState is not null)
                {
                    var decals = new CharacterSkinLiquidTextures();
                    decals.Configure(skinLiquidState, palette.SkinTextures, overrides);
                    model.AddChild(decals);
                    palette.SkinLiquid = decals;
                }

                return palette;
            }

            // Stock banks have explicit alternate-mesh selections. Custom banks are complete
            // outfit variants: their drawable meshes need not use stock frame or material names.
            // Native draw traversal (60CA00) likewise uses visibility flags, not a name whitelist.
            // The native male initializer also hides the table's accessory subtree.
            // A mod may add meshes below it that are not in the stock name whitelist.
            var preparedMaleConversation = male && encounter is null && conversationClip.HasValue && wardrobe is null && originalOutfitSlot != 3 && bodyVariant != 0;
            var conversationAccessoryFrames = preparedMaleConversation ? new HashSet<string>(StringComparer.Ordinal) : null;
            HashSet<string> hiddenPreviewFrames;
            if (encounter is null)
            {
                var hideAccessory = !male || (slot != 3 && bodyVariant != 0);
                // DEVIATION: original AA2Edit hides the skin cover when editing the mosaic texture (0x504AD0); now the naked preview hides it too. Reason: the overlapping skin covers the mosaic in Forward+.
                var showStockFemaleMosaic = !male && slot == NakedFemaleOutfitSlot && HasStockFemaleMosaic(bodyModel);
                var hiddenBranches = OriginalBodyVisibility.HiddenFrames(male, hideAccessory, showStockFemaleMosaic);
                hiddenPreviewFrames = CharacterBodyVisibility.HiddenPreviewFrames(bodyModel.Root, hiddenBranches, conversationAccessoryFrames);
            }
            else
            {
                hiddenPreviewFrames = [];
            }

            // 50EFD0 binds row 2 to cache slot 5. 50D2F0 also unhides
            // S00_O_dan01 directly when applying conversation clip 50.
            const string conversationAccessoryOverlayName = "S00_O_dan01";
            var conversationAccessoryOverlay = preparedMaleConversation
                ? Frames(bodyModel.Root).FirstOrDefault(static frame => frame.Name == conversationAccessoryOverlayName)
                : null;
            // Stock selections override authored visibility; custom body meshes retain it.
            if (slot > (male ? LastMaleStockOutfit : LastFemaleStockOutfit))
                foreach (var frame in Frames(bodyModel.Root))
                    if (frame.Hidden)
                        hiddenPreviewFrames.Add(frame.Name);

            var bloodFramesInBody = encounter is not null && !male ? CharacterBodyVisibility.BloodFrames(bodyModel.Root) : [];
            var bodyMeshSource = bodyModel;
            var bodyFrameRoot = bodyModel.Root;
            var bodyOriginTransform = Transform3D.Identity;
            var accessoryFrame = prefix + "_O_dan00";

            var isBodyFrameVisible = ModelVisibility(bodyModel, name => IsBodyFrameEnabled(name) && ClothingFrame(name, prefix, male, slot, bodyVariant, encounter is not null),
                name => IsBodyFrameEnabled(name) && name != accessoryFrame && (encounter is not null || name != WornCondomFrame));
            var bodyMeshes = preparedMaleConversation ? new List<MeshInstance3D>() : null;
            IReadOnlyDictionary<string, Transform3D> sharedBodyFrames = rig;
            IReadOnlySet<string>? hiddenBodyMaterials = encounter is null ? OriginalBodyVisibility.TransparentMaterials(male) : null;
            AddMeshes(model, bodyMeshSource, bodyFrameRoot, bodyOriginTransform, bodyColors, name => IsConversationAccessory(name) || isBodyFrameVisible(name), sharedBodyFrames,
                skinRig: bodyRig, created: bodyMeshes, hiddenMaterials: hiddenBodyMaterials, editableMeshes: bodyParts, skinRigidFrames: skinBodyFrames, preparedMeshes: prepared?.Meshes(bodyModel));
            var conversationAccessoryMeshes = bodyMeshes?.Where(mesh => IsConversationAccessory(mesh.GetMeta(CreatorSourceFrameMetadata).AsString())).ToArray();
            if (conversationAccessoryMeshes is { Length: > 0 })
            {
                if (conversationAccessoryOverlay is { } overlay && !conversationAccessoryFrames!.Contains(overlay.Name))
                    foreach (var mesh in conversationAccessoryMeshes.Where(mesh => mesh.GetMeta(CreatorSourceFrameMetadata).AsString() == overlay.Name))
                        mesh.Visible = CharacterMeshVisibility.Visible(mesh, !overlay.Hidden);
                SelectConversationAccessory(initialClip);
            }

            if (encounter is not null && male) SetWornCondom(model, false);

            if (encounter is not null && !male)
            {
                FormattableString bloodModelName = $"A00_00_{height:D2}_00.xx";
                var bloodMember = FormattableString.Invariant(bloodModelName);
                var bloodModel = prepared?.Blood ?? ReadModel(bloodMember, overrides);
                var bloodFrames = CharacterBodyVisibility.BloodFrames(bloodModel.Root);
                var bloodMeshes = new List<MeshInstance3D>();
                AddMeshes(model, bloodModel, bloodModel.Root, Transform3D.Identity, bodyColors, ModelVisibility(bloodModel, bloodFrames.Contains, bloodFrames.Contains), rig, skinRig: bodyRig, created: bloodMeshes, preparedMeshes: prepared?.Meshes(bloodModel));
                CharacterBodyVisibility.InitializeBlood(bloodMeshes);
            }

            var activeUseCase = (int)appearanceState.Outfit;
            var legSelection = new CharacterLegSelection(legs.Root, male);
            var legChoices = new Dictionary<(int Socks, int Shoes, bool Outdoor), (Appearance Colors, List<MeshInstance3D> Meshes)>();
            (Appearance Colors, List<MeshInstance3D> Meshes)? visibleLegs = null;
            var characterFields = wardrobe is null ? null : appearance.ToArray();
            var garmentTarget = new EncounterClothing.Target(model, bodyRig);
            var selectSkirt = static () => { };
            Action? selectConversationSkirt = null;
            byte[]? conversationSkirtMotion = null;
            XxModel? skirtModel = null;
            if (!male && bodyVariant != 0)
                skirtModel = preparedBody is null ? ReadSkirtModel(slot, figure, overrides) : prepared!.Skirt;

            model.SetMeta("encounter_skirt_available", skirtModel is not null);
            EncounterClothing? encounterClothing = null;
            if (encounter is not null)
            {
                var defaultShoes = outdoorShoes ? outfit.OutdoorShoes : outfit.IndoorShoes;
                encounterClothing = new EncounterClothing
                {
                    Rig = bodyRig,
                    BaseBoneCount = baseBoneCount,
                    BodyNodes = model.GetChildren().Where(IsReplaceableBodyNode).ToArray(),
                    Defaults = new(outfit.Socks, defaultShoes),
                    SkirtLength = outfit.SkirtLength,
                    HasSkirt = skirtModel is not null,
                    BuildLegs = BuildEncounterLegs,
                    BuildSkirt = BuildEncounterSkirt,
                    ReleaseBodyAssets = encounter.BodyOnly ? null : ReleaseOriginalBodyAssets
                };
                model.AddChild(encounterClothing);
                encounterClothing.Initialize(garmentTarget, encounter.Outfit, physics);
                if (encounter.BodyOnly)
                    return new BuildResult(model, null, null) { Clothing = encounterClothing };

                bool IsReplaceableBodyNode(Node node)
                {
                    return node != bodyRig.Skeleton && node != physics;
                }

                void ReleaseOriginalBodyAssets()
                {
                    // The head's animation callbacks keep this build's captured locals alive across body swaps.
                    bodyColors = null!;
                    body = null;
                    legs = null!;
                    legSelection = null!;
                    legParts.Clear();
                    skirtModel = null;
                }
            }
            else if (wardrobe is null)
            {
                var selectedSocks = displayOutfit?.Socks ?? outfit.Socks;
                var selectedShoes = displayOutfit?.Shoes ?? (outdoorShoes ? outfit.OutdoorShoes : outfit.IndoorShoes);
                AddLegs(garmentTarget, new(selectedSocks, selectedShoes), bodyColors, null);
            }
            else
            {
                SelectLegs(outdoorShoes);
            }

            if (encounter is null && skirtModel is { } skirt && displayOutfit?.HideSkirt != true)
            {
                var skirtParts = CharacterMeshVisibility.Describe(skirt);
                meshParts.AddRange(skirtParts);
                var skirtFrames = GetSkirtFrames(skirt.Root);
                var branches = skirtFrames.ByLength;
                var skirtLengthIndex = displayOutfit?.LiftSkirt == true ? MaximumSkirtLength : Math.Clamp(displayOutfit?.SkirtBranch ?? outfit.SkirtLength, 0, MaximumSkirtLength);
                var selectedBranch = branches[skirtLengthIndex];
                var skirtVisibility = ModelVisibility(skirt, SelectedSkirtFrame, SelectedReplacement);
                var conversationSkirt = wardrobe is null && conversationClip.HasValue && branches[MaximumSkirtLength].Count > 0;
                var buildVisibility = skirtVisibility;
                if (wardrobe is not null)
                    buildVisibility = ModelVisibility(skirt, EditableSkirtFrame);
                else if (conversationSkirt)
                    buildVisibility = ModelVisibility(skirt, ConversationSkirtFrame);

                var meshes = new List<MeshInstance3D>();
                AddMeshes(model, skirt, skirt.Root, Transform3D.Identity, bodyColors, buildVisibility, rig,
                    skinRig: bodyRig, created: meshes, editableMeshes: skirtParts, skinRigidFrames: skinBodyFrames, preparedMeshes: prepared?.Meshes(skirt));
                if (meshes.Count > 0)
                {
                    FormattableString skirtPhysicsName = $"A02_{slot:D2}_00_01.bps";
                    var carrier = ReadPhysics(slot == 0 ? Maker : Clothing, FormattableString.Invariant(skirtPhysicsName), "jg2p01_", overrides);
                    if (motionPalette is not null && bodyCarrier is not null && carrier is not null)
                        mmdSkirt = MmdSkirtCloth.Create(bodyRig, meshes, carrier, bodyCarrier);

                    if (mmdSkirt is not null)
                        model.AddChild(mmdSkirt);
                    else if (motionPalette is null)
                        physics.AddAccessoryCarrier(bodyRig, carrier, true, true);

                    if (dialoguePoses is not null)
                    {
                        // 0x449F1B selects skirt motion by figure; the body XA uses height.
                        FormattableString skirtMotionName = $"HAK02_00_00_{figure:D2}.xa";
                        conversationSkirtMotion = ReadModelBytes(Clothing, FormattableString.Invariant(skirtMotionName), null, overrides);
                    }

                    if (wardrobe is not null)
                    {
                        selectSkirt = SelectWardrobeSkirt;
                        selectSkirt();
                    }
                    else if (conversationSkirt)
                    {
                        SelectSkirtBranch(skirtLengthIndex);
                        selectConversationSkirt = () => SelectSkirtBranch(MaximumSkirtLength);
                    }
                }

                bool SelectedSkirtFrame(string name)
                {
                    return skirtFrames.VisibleAtLength(name, selectedBranch);
                }

                bool EditableSkirtFrame(string name)
                {
                    return skirtFrames.LengthControlled.Contains(name) || skirtFrames.Shared.Contains(name);
                }

                bool ConversationSkirtFrame(string name)
                {
                    return SelectedSkirtFrame(name) || branches[MaximumSkirtLength].Contains(name);
                }

                bool SelectedReplacement(string name)
                {
                    return !skirtFrames.LengthControlled.Contains(name) || selectedBranch.Contains(name);
                }

                void SelectWardrobeSkirt()
                {
                    SelectSkirtBranch(Math.Min(wardrobe![activeUseCase].SkirtLength, (byte)MaximumSkirtLength));
                }

                void SelectSkirtBranch(int branch)
                {
                    selectedBranch = (uint)branch < branches.Length ? branches[branch] : [];
                    foreach (var mesh in meshes)
                    {
                        var original = skirtVisibility(mesh.GetMeta(CreatorSourceFrameMetadata).AsString());
                        bodyColors.SetOriginalMeshVisibility(mesh, original);
                        mesh.Visible = CharacterMeshVisibility.Visible(mesh, original);
                    }
                }
            }

            // An encounter can retire the entire body's animated textures while the head stays live.
            var colors = encounter is null ? bodyColors : BuildAppearance(appearance);
            if (skeleton.Materials.Length != 0)
                AddMeshes(model, skeleton, skeleton.Root, Transform3D.Identity, colors, ModelVisibility(skeleton, static _ => true), rig, skinRig: bodyRig, skinRigidFrames: true);

            bindPalette?.Invoke(updatedCardFields =>
            {
                colors.RefreshPalette(updatedCardFields);
                if (characterFields is not null) characterFields = updatedCardFields.ToArray();

                foreach (var choice in legChoices.Values) choice.Colors.RefreshPalette(updatedCardFields);

                foreach (var shadows in model.GetChildren().OfType<CharacterShadows>()) shadows.RefreshAppearance();
            });

            bindAppearance?.Invoke(appearanceSettings =>
            {
                var previousVisibility = overrides!.Appearance?.MeshVisibility ?? [];
                overrides.SetAppearance(appearanceSettings);
                var currentVisibility = appearanceSettings?.MeshVisibility ?? [];
                if (!previousVisibility.SequenceEqual(currentVisibility))
                {
                    colors.RefreshMeshVisibility();
                    visibleLegs?.Colors.RefreshMeshVisibility();
                    CharacterLighting.ForModel(model)?.Refresh();
                    foreach (var shadows in model.GetChildren().OfType<CharacterShadows>()) shadows.RefreshMeshes();
                }
            });

            if (wardrobe is not null)
                wardrobeActions = new WardrobeActions(part =>
                {
                    var selectedOutfit = wardrobe![activeUseCase];
                    colors.RefreshPart(selectedOutfit, part);
                    visibleLegs?.Colors.RefreshPart(selectedOutfit, part);
                }, SelectLegs, selectSkirt);

            if (!rig.TryGetValue("a01_J_Neck_03", out var head)) throw new InvalidDataException("Character skeleton is missing its head attachment.");

            var headAttachmentStart = model.GetChildCount();
            var headWidth = Proportion(appearance[OriginalCardFields.HeadSize], MinimumHeadWidth, MaximumHeadWidth);
            var headLength = Proportion(appearance[OriginalCardFields.HeadLength], MinimumHeadLength, MaximumHeadLength);
            var scaledHeadHeight = headWidth * headLength;
            var headScale = new Vector3(headWidth, scaledHeadHeight, headWidth);
            var headBasis = Basis.FromScale(headScale);
            head *= new Transform3D(headBasis, Vector3.Zero);
            FormattableString faceNameFormat = $"{prefix}_10_{faceSlot:D2}_00.xx";
            var faceName = FormattableString.Invariant(faceNameFormat);
            var faceFile = prepared is null ? ReadModelAsset(Maker, faceName, "jg2e01_", overrides) : null;
            var face = prepared?.Face ?? ParseModelAsset(faceName, faceFile, overrides);
            var faceVisibility = FaceVisibility(face, false);
            var faceMotionName = Path.ChangeExtension(faceName, ".xa");
            var faceMotion = ReadModelBytes(Maker, faceMotionName, "jg2e01_", overrides);
            var faceAnimationMotion = conversationClip.HasValue || encounter is not null || bindShape is not null || motionPalette is not null ? CharacterAppearanceMotion.ReadFaceMotion(faceMotion) : null;
            var faceAssets = Assets.Instance;
            var faceEditMotionName = male ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa";
            var faceEdit = faceAssets.ReadMember(Maker, faceEditMotionName);
            var faceMeshes = conversationClip.HasValue || encounter is not null || bindShape is not null || cardPose is not null || motionPalette is not null ? new List<MeshInstance3D>() : null;
            var faceRenderRig = faceMeshes is not null ? new CharacterRig(model, "FaceRig") : null;
            var creatorFaceMeshes = bindShape is null ? null : faceMeshes;
            var builtFace = BuildFace(model, face, appearance, cardPose?.Face, faceMeshes);
            var faceRig = builtFace.Rig;
            var activeFaceAnimation = builtFace.Animation;
            float editorEyes = MaximumOpenness;
            float editorMouth = 0;
            var initialTongueState = cardPose?.Face ?? new CharacterFaceExpression(0, MaximumOpenness, 0, MaximumOpenness, false);
            var tongue = BuildTongue(model, prefix, faceSlot, head, colors, overrides, initialTongueState, prepared);

            if (colors.KeepMouthLiquid)
                SetMouthLiquidVisible(model, showMouthLiquid);

            CharacterConversationFace? faceController = null;
            if (faceRenderRig is not null && faceMeshes is not null && motionPalette is null)
            {
                var eyeDescriptorName = Path.ChangeExtension(faceName, ".eyes");
                var eyeData = ReadModelBytes(Maker, eyeDescriptorName, "jg2e01_", overrides);
                var neckDescriptorName = male ? "s00_00_00_00.neck" : "a00_00_00_00.neck";
                var neckData = ReadModelBytes(Maker, neckDescriptorName, null, overrides);
                CharacterConversationGaze? gaze = null;
                if (eyeData is not null && neckData is not null)
                {
                    var eyeDescriptor = CharacterGazeFormat.ReadEyes(eyeData);
                    var neckDescriptor = CharacterGazeFormat.ReadNeck(neckData);
                    gaze = new CharacterConversationGaze(eyeDescriptor, neckDescriptor);
                }

                var gazeRouting = OriginalGazeRouting.Load(Assets.Instance.ReadMember);
                var faceSkeleton = faceRenderRig.Skeleton;
                var bodySkeleton = bodyRig.Skeleton;
                IEnumerable<MeshInstance3D> controlledFaceMeshes = faceMeshes;
                var gazeController = gaze;
                var eyeTargetsName = Path.ChangeExtension(faceName, ".dat");
                var eyeTargetsBytes = ReadModelBytes(Maker, eyeTargetsName, "jg2e01_", overrides);
                var eyeLookTargets = CharacterConversationGaze.ReadLookTargets(eyeTargetsBytes);
                var neckTargetsBytes = ReadModelBytes(Maker, "LookTarget_00.dat", null, overrides);
                var neckLookTargets = CharacterConversationGaze.ReadLookTargets(neckTargetsBytes);
                faceController = new CharacterConversationFace(model, faceSkeleton, bodySkeleton, controlledFaceMeshes, gazeController, gazeRouting, eyeLookTargets, neckLookTargets)
                {
                    ModuleVisuals = member.ModuleVisuals
                };
                if (tongue is not null) faceController.ApplyTongueWidth = tongue.SetWidth;
                bindGazeTarget?.Invoke(otherCharacterFrameProvider => faceController.OtherCharacterFrame = otherCharacterFrameProvider);
            }

            if (cardPose != null)
                faceController?.SelectCardEyes(cardPose.Face);

            var torsoContact = motionPalette is not null && bodyCarrier is not null ? MmdHairTorsoContact.Create(bodyRig, bodyCarrier) : null;
            List<MmdHairDamping>? hairDamping = motionPalette is null ? null : [];
            var creatorHairParts = new Dictionary<int, CreatorHairPart>();
            var extraHairUpdates = new List<Action<Transform3D>>();
            for (var hairPartIndex = 0; hairPartIndex < HairPartCount; hairPartIndex++)
            {
                SelectHair(hairPartIndex, appearance);
                if (overrides is null)
                    continue;

                var extras = overrides.ExtraHair(hairPartIndex);
                for (var index = 0; index < extras.Count; index++)
                {
                    var extra = extras[index];
                    var rigName = $"HairRig{hairPartIndex}_{extra.Slot}_{extra.Flip}_Extra{index}";
                    var part = BuildHair(hairPartIndex, extra.Slot, extra.Flip, extra.Adjustment, rigName);
                    if (part is not null)
                        extraHairUpdates.Add(delta => part.Update(extra.Adjustment, delta));
                }
            }

            var creatorGlasses = new Dictionary<byte, List<MeshInstance3D>>();
            SelectGlasses(appearance[OriginalCardFields.Glasses], Transform3D.Identity);
            member.ModuleVisuals.Bind(model, ApplyModuleFaceVisibility);

            if (!model.GetChildren().Any(static modelChild => modelChild is MeshInstance3D))
                throw new InvalidDataException("No drawable character meshes were found.");

            Dictionary<string, Transform3D>? fittedChestPose = null;
            int fittedChestSize = default;

            Dictionary<string, Transform3D>? FittedChest()
            {
                if (male || figure >= FigureCount)
                    return null;

                if (fittedChestPose is null || fittedChestSize != chest)
                {
                    fittedChestPose ??= new(StringComparer.Ordinal);
                    fittedChestPose.Clear();
                    ApplyChestSize(RestPose(), fittedChestPose, figure, chest);
                    fittedChestSize = chest;
                }

                return fittedChestPose;
            }

            ConversationPose BindConversationPose()
            {
                return new ConversationPose(skeleton.Root, FittedChest, pose => FitWaist(pose, male, figure, waist));
            }

            CharacterConversationAnimation? editorAnimation = null;
            MotionRig? motionRig = null;
            if (motionPalette is not null)
            {
                motionRig = new(bodyRig.Skeleton, faceRenderRig!.Skeleton, activeFaceAnimation, physics)
                {
                    Chest = chestPhysics,
                    Glutes = glutePhysics,
                    Skirt = mmdSkirt,
                    HairDamping = hairDamping!,
                    MoveHead = BindMotionHead(bodyRig, model, headAttachmentStart, rig["a01_J_Neck_03"])
                };
            }
            if (bindShape is not null && poseBytes is not null)
            {
                var headAttachments = model.GetChildren().Skip(headAttachmentStart).OfType<Node3D>().ToArray();
                editorAnimation = CharacterConversationAnimation.Create(model, new(bodyRig.Skeleton, headAttachments, rig["a01_J_Neck_03"], physics), new(poseBytes, initialClip, BindConversationPose(), true), faceController);
                faceController?.SetEditorCameraTracking(false);
                bindFaceAnimation?.Invoke((eyes, mouth, delta) =>
                {
                    editorEyes = eyes;
                    editorMouth = mouth;
                    faceController?.ApplyEditorExpression(eyes, mouth, activeFaceAnimation, delta);
                    tongue?.Apply(mouth);
                });
            }
            else if (encounter != null)
            {
                var bindEncounterRig = encounter.Bind;
                var encounterSkeleton = bodyRig.Skeleton;
                var encounterHeadAttachments = model.GetChildren().Skip(headAttachmentStart).OfType<Node3D>().ToArray();
                bindEncounterRig(encounterSkeleton, encounterHeadAttachments, rig["a01_J_Neck_03"]);
            }

            if (bindShape is null && (conversationClip.HasValue || encounter is not null) && faceMeshes is not null)
            {
                CharacterConversationAnimation? bodyAnimation = null;
                if (encounter is null && dialoguePoses is not null)
                {
                    var headAttachments = model.GetChildren()
                        .Skip(headAttachmentStart)
                        .OfType<Node3D>()
                        .ToArray();
                    var playback = new CharacterConversationAnimation.Playback(dialoguePoses, initialClip, BindConversationPose()) { Previous = conversation.PreviousAnimation };
                    bodyAnimation = CharacterConversationAnimation.Create(model, new(bodyRig.Skeleton, headAttachments, rig["a01_J_Neck_03"], physics), playback, faceController);

                    if (conversationSkirtMotion is not null)
                        bodyAnimation.BindSkirtAnimation(conversationSkirtMotion, conversation.PreviousAnimation);

                    if (!male)
                        AttachConversationCondomPackage(bodyAnimation, bodyRig, colors);
                }

                CharacterFaceExpression? activeFace = null;
                var eyeTransition = new CharacterExpressionTransition();
                var mouthTransition = new CharacterExpressionTransition();
                var browTransition = new CharacterExpressionTransition();
                double faceClock = 0;
                bindFaceAnimation?.Invoke((eyes, mouth, delta) =>
                {
                    faceClock += Math.Max(0, delta) * MillisecondsPerSecond;
                    var mouthSample = activeFace?.TimedMouthStart is { } timedMouthStart && encounter != null ? timedMouthStart + encounter.RelativeMotionFrame() % CharacterFaceAnimation.TimedMouthCycleFrames : mouth;
                    if (faceController is not null)
                    {
                        var eyeProgress = eyeTransition.Sample(faceClock).Progress;
                        var mouthProgress = mouthTransition.Sample(faceClock).Progress;
                        var browProgress = browTransition.Sample(faceClock).Progress;
                        faceController.Apply(eyes, mouthSample, delta, activeFaceAnimation, eyeProgress, mouthProgress, browProgress);
                    }

                    tongue?.Apply(mouthSample);
                });
                changeConversationPose = (clip, faceExpression) =>
                {
                    if (CharacterPose.IsClipIndex(clip))
                    {
                        bodyAnimation?.SelectClip(clip);
                        SelectConversationAccessory(clip);
                    }

                    // 472290 selects A00_null_Su_n on these poses when a skirt is attached.
                    if (clip is >= FirstSkirtLiftConversationClip and <= LastSkirtLiftConversationClip or ShowThatConversationClip)
                        selectConversationSkirt?.Invoke();

                    if (faceExpression is not { } expression) return;

                    if (expression == activeFace)
                    {
                        faceController?.Select(expression);

                        return;
                    }

                    eyeTransition.Select(expression.Eyes, faceClock);
                    mouthTransition.Select(expression.Mouth, faceClock);
                    browTransition.Select(expression.Brow, faceClock);
                    var shape = expression with
                    {
                        PreviousEyes = eyeTransition.Sample(faceClock).PreviousExpressionIndex,
                        PreviousMouth = mouthTransition.Sample(faceClock).PreviousExpressionIndex,
                        PreviousBrow = browTransition.Sample(faceClock).PreviousExpressionIndex,
                    };
                    activeFaceAnimation?.SelectExpression(shape);
                    activeFaceAnimation?.Apply(MaximumOpenness, 0);
                    faceController?.Select(expression);
                    tongue?.Select(expression);
                    activeFace = expression;
                };
                // Before the first spoken line (notably while choosing an
                // interruption), use the personality's original resting face.
                if (conversationClip is < 0 && ConversationRestingFace(personality) is { } restingFace) changeConversationPose(NoConversationClip, restingFace);
            }
            else if (bindShape is null && cardPose is null && wardrobeActions is { } actions && editable)
            {
                var headAttachments = model.GetChildren()
                    .Skip(headAttachmentStart)
                    .OfType<Node3D>()
                    .ToArray();
                wardrobeActions = actions with
                {
                    UpdatePose = WardrobePose.Create(model, bodyRig.Skeleton, physics, headAttachments, rig["a01_J_Neck_03"], ReadPreviewRig, male, initialClip, editingClip)
                };
            }

            Action<AauSliderValue[]>? updateAauSliders = null;
            if (bindShape is not null)
            {
                var currentShape = appearance.ToArray();
                var faceTargets = creatorFaceMeshes!.ToDictionary(static faceMesh => faceMesh.Name.ToString());
                var bodyNames = Frames(bodyModel.Root).Select(frame => frame.Name).ToHashSet(StringComparer.Ordinal);
                var bodyTargets = new Dictionary<string, MeshInstance3D>(StringComparer.Ordinal);
                foreach (var bodyMesh in model.GetChildren().OfType<MeshInstance3D>())
                {
                    string name = bodyMesh.Name;
                    if (bodyNames.Contains(name))
                        bodyTargets.Add(name, bodyMesh);
                }

                var headBase = head;
                var creatorHeadDelta = Transform3D.Identity;
                updateAauSliders = UpdateAauSliders;
                bindShape(updatedCardFields =>
                {
                    var changes = new OriginalCardFields.Changes(currentShape, updatedCardFields);
                    if (changes.FaceLayers)
                    {
                        colors.RefreshFaceLayers(updatedCardFields);
                        foreach (var mesh in faceTargets.Values)
                        {
                            var name = mesh.GetMeta(CreatorSourceFrameMetadata).AsString();
                            if (CreatorFaceLayer(name, prefix)) mesh.Visible = faceVisibility(name);
                        }
                    }

                    if (changes.Glasses && !changes.Head)
                        SelectGlasses(updatedCardFields[OriginalCardFields.Glasses], creatorHeadDelta);

                    if (changes.Face)
                        RebuildEditorFace(updatedCardFields);

                    if (!male && (changes.ChestSize || changes.BodyDetailSize))
                    {
                        var updated = ParseModelAsset(bodyName, body, overrides);
                        updated = FitBodyModel(updated, bodyKey with { Slot = slot }, new(figure, updatedCardFields[OriginalCardFields.ChestSize], updatedCardFields[OriginalCardFields.AreolaSize]), overrides);

                        using var temporary = new Node3D();
                        AddMeshes(temporary, updated, updated.Root, Transform3D.Identity, colors, bodyTargets.ContainsKey, rig, skinRig: bodyRig, materialSources: bodyTargets, skinRigidFrames: liveSliders);
                        ReplaceCreatorMeshes(temporary, bodyTargets);
                        temporary.Free();
                    }

                    var rigChanged = changes.Head || changes.Waist || changes.ChestSize || changes.Hair || changes.HairParts;
                    if (rigChanged)
                    {
                        chest = updatedCardFields[OriginalCardFields.ChestSize];
                        waist = updatedCardFields[OriginalCardFields.Waist];
                        var width = Proportion(updatedCardFields[OriginalCardFields.HeadSize], MinimumHeadWidth, MaximumHeadWidth);
                        var headLengthScale = Proportion(updatedCardFields[OriginalCardFields.HeadLength], MinimumHeadLength, MaximumHeadLength);
                        var neck = rig["a01_J_Neck_03"];
                        var scaledHeight = width * headLengthScale;
                        var scale = new Vector3(width, scaledHeight, width);
                        var basis = Basis.FromScale(scale);
                        var newHead = neck * new Transform3D(basis, Vector3.Zero);
                        var delta = newHead * headBase.AffineInverse();
                        creatorHeadDelta = delta;
                        physics.RebuildForPose(() =>
                        {
                            if (changes.Waist || changes.ChestSize)
                            {
                                var updatedBodySkeleton = bodyRig.Skeleton;
                                var previewClipIndex = model.GetMeta("preview_clip").AsInt32();
                                IReadOnlyDictionary<string, Transform3D> updatedBodyFrames = ReadPreviewRig(previewClipIndex);
                                CharacterRig.ApplyModelPose(updatedBodySkeleton, updatedBodyFrames);
                            }

                            foreach (var mesh in model.GetChildren().Skip(headAttachmentStart).OfType<MeshInstance3D>().Where(static attachmentMesh => attachmentMesh.Skin is null))
                                mesh.Transform = delta;

                            if (changes.HairParts)
                                for (var hairPartIndex = 0; hairPartIndex < HairPartCount; hairPartIndex++)
                                    if (changes.HairPart(hairPartIndex))
                                        SelectHair(hairPartIndex, updatedCardFields);

                            if (changes.Glasses) SelectGlasses(updatedCardFields[OriginalCardFields.Glasses], delta);
                            foreach (var (hairPartIndex, part) in creatorHairParts)
                            {
                                var adjustment = updatedCardFields[OriginalCardFields.HairAdjust0 + hairPartIndex];
                                part.Update(adjustment, delta);
                            }

                            foreach (var update in extraHairUpdates)
                                update(delta);
                            RefreshEditorAttachments();
                        });
                    }
                    else if (changes.Face || changes.Glasses)
                    {
                        RefreshEditorAttachments();
                    }

                    if (!male && changes.ChestFit && figure < FigureCount)
                    {
                        if (chestPhysics is not null)
                        {
                            model.RemoveChild(chestPhysics);
                            chestPhysics.QueueFree();
                        }

                        var clothed = previewOutfit is not { BodyVariant: 0 } && slot != NakedFemaleOutfitSlot;
                        var chestFields = updatedCardFields.AsSpan(OriginalCardFields.ChestSize, ChestFieldBytes);
                        var fit = new CharacterChestFit(RestPose(), figure, clothed, chestFields);
                        var presetName = $"A00_00_00_{updatedCardFields[OriginalCardFields.ChestSoftness]:D2}.tty";
                        var preset = ReadModelBytes(Maker, presetName, null, overrides);
                        chestPhysics = CharacterChestPhysics.Create(bodyRig.Skeleton, preset, figure, chest, clothed, fit);
                        if (chestPhysics is not null)
                            model.AddChild(chestPhysics);
                    }

                    // The preview refresh reapplies the authored rig before the next physics tick.
                    if (rigChanged || changes.Face || changes.Glasses || (!male && changes.ChestFit))
                        chestPhysics?.ApplyPose();
                    if (rigChanged)
                        glutePhysics?.ApplyPose();

                    currentShape = updatedCardFields.ToArray();
                });

                void RebuildEditorFace(byte[] cardFields)
                {
                    using var temporary = new Node3D();
                    var temporaryRig = new CharacterRig(temporary, "FaceRig");
                    var faceModel = ParseModelAsset(faceName, faceFile, overrides);
                    var updatedFace = BuildFace(temporary, faceModel, cardFields, null, null, temporaryRig, faceTargets);
                    var meshes = temporary.GetChildren().OfType<MeshInstance3D>().ToDictionary(static mesh => mesh.Name, static mesh => mesh.Mesh);
                    foreach (var mesh in creatorFaceMeshes!)
                        if (meshes.TryGetValue(mesh.Name, out var replacement))
                            mesh.Mesh = replacement;

                    if (faceRenderRig is not null)
                        UpdateCreatorRest(faceRenderRig.Skeleton, updatedFace.Rig);
                    activeFaceAnimation = updatedFace.Animation;
                    activeFaceAnimation?.Retarget(creatorFaceMeshes);
                    faceController?.ApplyEditorExpression(editorEyes, editorMouth, activeFaceAnimation, 0);
                    temporary.Free();
                }

                void RefreshEditorAttachments()
                {
                    if (editorAnimation is not null)
                    {
                        var attachments = model.GetChildren()
                            .Skip(headAttachmentStart)
                            .OfType<Node3D>()
                            .ToArray();
                        editorAnimation.RefreshAttachments(attachments, creatorHeadDelta);
                    }
                }

                void UpdateAauSliders(AauSliderValue[] records)
                {
                    var rigChanged = overrides!.UpdateLiveSliders(records);
                    foreach (var meshes in creatorGlasses.Values)
                        UpdateGlassesOffset(meshes);

                    if (rigChanged)
                        physics.RebuildForPose(RefreshPose);
                    else
                        RefreshPose();

                    if (editorAnimation is not null)
                    {
                        chestPhysics?.ApplyPose();
                        glutePhysics?.ApplyPose();
                    }

                    colors.UpdateHairGlossProjections();

                    void RefreshPose()
                    {
                        if (editorAnimation is not null)
                        {
                            editorAnimation.RefreshPose(rigChanged);
                            return;
                        }

                        var attachments = model.GetChildren().Skip(headAttachmentStart).OfType<Node3D>().ToArray();
                        var headBone = bodyRig.Find("a01_J_Neck_03");
                        var delta = bodyRig.Skeleton.GetBoneGlobalPose(headBone) * rig["a01_J_Neck_03"].AffineInverse();
                        MoveHead(attachments, delta * creatorHeadDelta, rigChanged);
                    }
                }
            }

            if (lighting is not null)
            {
                var lightBinding = new CharacterLighting
                {
                    Name = "CharacterLighting"
                };
                lightBinding.Configure(lighting);
                model.AddChild(lightBinding);
            }

            var shadowController = new CharacterShadows
            {
                Name = "CharacterShadows"
            };
            model.AddChild(shadowController);
            model.AddChild(new CharacterDisplaySettings());
            member.Liquid.Attach(model);

            return new BuildResult(model, wardrobeActions, changeConversationPose)
            {
                MeshParts = meshParts,
                Clothing = encounterClothing,
                MotionRig = motionRig,
                ChangeUseCase = bindShape is null || wardrobe is null ? null : ChangeUseCase,
                EditorAnimation = editorAnimation,
                SetEditorLookAtCamera = editorAnimation is null || faceController is null ? null : faceController.SetEditorCameraTracking,
                UpdateCardGaze = cardPose is null || faceController is null ? null : faceController.ApplyEyeGaze,
                UpdateAauSliders = updateAauSliders,
                UpdateEyeTextures = bindShape is null ? null : UpdateEyeTextures
            };

            Transform3D UpdateGlassesOffset(List<MeshInstance3D> meshes)
            {
                if (!liveSliders || faceRenderRig is null)
                    return Transform3D.Identity;

                var anchor = faceRenderRig.Find(GlassesAnchorName);
                var offset = faceRenderRig.Skeleton.GetBoneGlobalRest(anchor) * faceRig[GlassesAnchorName].AffineInverse();
                foreach (var mesh in meshes) mesh.SetMeta(CreatorGlassesOffsetMetadata, offset);

                return offset;
            }

            void SelectGlasses(byte slot, Transform3D delta)
            {
                foreach (var meshes in creatorGlasses.Values)
                {
                    colors.ReleasePaletteMaterials(meshes);
                    foreach (var mesh in meshes)
                    {
                        model.RemoveChild(mesh);
                        mesh.Free();
                    }
                }

                creatorGlasses.Clear();
                if (slot == 0 || !faceRig.TryGetValue(GlassesAnchorName, out var glassesAnchor))
                    return;

                FormattableString glassesNameFormat = $"AS00_3{slot - 1}_00_00.xx";
                var glassesName = FormattableString.Invariant(glassesNameFormat);
                var glasses = prepared?.Glasses;
                if (glasses is null && ReadModelAsset(Maker, glassesName, "jg2e01_", overrides) is { } glassesFile)
                    glasses = ParseModelAsset(glassesName, glassesFile, overrides);

                if (glasses is not null)
                {
                    var glassesFrameRoot = Attachment(glasses, GlassesAnchorName);
                    var meshes = new List<MeshInstance3D>();
                    var glassesVisibility = ModelVisibility(glasses, static name => name.Contains("_O_", StringComparison.Ordinal));
                    AddMeshes(model, glasses, glassesFrameRoot, glassesAnchor, colors, glassesVisibility, created: meshes);
                    creatorGlasses.Add(slot, meshes);
                    var offset = UpdateGlassesOffset(meshes);
                    foreach (var mesh in meshes)
                    {
                        mesh.Transform = delta * offset;
                        mesh.Show();
                    }
                }
            }

            void ApplyModuleFaceVisibility()
            {
                var visuals = member.ModuleVisuals;
                if (!male && visuals.Override(ModuleFacePart.MouthLiquid) is { } mouthVisible)
                    SetMouthLiquidVisible(model, mouthVisible);

                if (visuals.Override(ModuleFacePart.Glasses) is { } glassesVisible)
                    foreach (var meshes in creatorGlasses.Values)
                        foreach (var mesh in meshes)
                            mesh.Visible = glassesVisible;

                if (visuals.Override(ModuleFacePart.Tears).HasValue || visuals.Override(ModuleFacePart.Highlights).HasValue)
                    faceController?.RefreshVisuals();
            }

            CreatorHairPart? BuildHair(int hairPartIndex, byte slot, byte flip, byte adjustment, string rigName)
            {
                var hairPart = prepared?.Hair.TryGetValue(new(hairPartIndex, slot, flip), out var loaded) == true ? loaded : ReadHair(hairPartIndex, slot, flip, overrides);
                if (hairPart is not { } hair)
                    return null;

                var hairRoot = Attachment(hair.Model, "AS00_N_kami");
                var frames = Frames(hairRoot);
                var hairPose = CharacterAppearanceMotion.AdjustHair(frames, hair.Motion, adjustment);
                var hairRig = hair.Physics is not null || liveSliders
                    ? new CharacterRig(model, rigName)
                    {
                        UseAnimatedGravity = true,
                        DynamicContactSolverBias = motionPalette is not null ? MmdHairDamping.ContactSolverBias : 0f
                    }
                    : null;
                var hairMeshes = new List<MeshInstance3D>();
                var hairVisibility = ModelVisibility(hair.Model, static name => name.StartsWith("A00_O_kami", StringComparison.Ordinal));
                AddMeshes(model, hair.Model, hairRoot, head, colors, hairVisibility, pose: hairPose, skinRig: hairRig, created: hairMeshes, skinRigidFrames: liveSliders, preparedMeshes: prepared?.Meshes(hair.Model));

                var part = new CreatorHairPart(hairMeshes, hairRig, hair.Physics, UpdateHairPose);
                foreach (var mesh in part.Meshes) mesh.Show();
                if (part.Rig is not null)
                {
                    physics.AddAccessoryCarrier(part.Rig, part.Physics, male || hairPartIndex == FrontHairPartIndex);
                    if (hairDamping is not null && part.Physics is not null)
                        MmdHairDamping.Attach(part.Rig, part.Physics, hairDamping, torsoContact?.Bind(part.Rig.Skeleton, hairMeshes));
                }

                return part;

                void UpdateHairPose(byte updatedHairLength, Transform3D headDelta)
                {
                    // Only the Creator shape callback updates hair and it always builds a rig.
                    var hairSkeleton = hairRig!.Skeleton;
                    var adjusted = CharacterAppearanceMotion.AdjustHair(frames, hair.Motion, updatedHairLength);
                    var posedFrames = FrameTransforms(hairRoot, headDelta * head, pose: adjusted);
                    var restFrames = FrameTransforms(hairRoot, head, pose: adjusted);
                    UpdateCreatorRest(hairSkeleton, restFrames);
                    CharacterRig.ApplyModelPose(hairSkeleton, posedFrames);
                }
            }

            void SelectHair(int hairPartIndex, ReadOnlySpan<byte> cardFields)
            {
                if (creatorHairParts.Remove(hairPartIndex, out var previousHairPart))
                {
                    colors.ReleasePaletteMaterials(previousHairPart.Meshes);
                    foreach (var mesh in previousHairPart.Meshes)
                    {
                        model.RemoveChild(mesh);
                        mesh.Free();
                    }

                    if (previousHairPart.Rig is not null)
                    {
                        physics.RemoveCarrier(previousHairPart.Rig);
                        model.RemoveChild(previousHairPart.Rig.Skeleton);
                        previousHairPart.Rig.Skeleton.Free();
                    }
                }

                var hairSlot = cardFields[OriginalCardFields.Hair0 + hairPartIndex];
                var hairFlip = cardFields[OriginalCardFields.HairFlip0 + hairPartIndex];
                var adjustment = cardFields[OriginalCardFields.HairAdjust0 + hairPartIndex];
                var rigName = $"HairRig{hairPartIndex}_{hairSlot}_{hairFlip}";
                var part = BuildHair(hairPartIndex, hairSlot, hairFlip, adjustment, rigName);
                if (part is not null)
                    creatorHairParts[hairPartIndex] = part;
            }

            void SelectLegs(bool outdoor)
            {
                var selectedOutfit = wardrobe![activeUseCase];
                var legSelectionKey = (displayOutfit?.Socks ?? selectedOutfit.Socks, displayOutfit?.Shoes ?? (outdoor ? selectedOutfit.OutdoorShoes : selectedOutfit.IndoorShoes), outdoor);
                // 5415C0 leaves the previous branch visible for an unsupported combination.
                if (visibleLegs is not null && legSelection.Frames(legSelectionKey.Item1, legSelectionKey.Item2) is null) return;

                if (!legChoices.TryGetValue(legSelectionKey, out var choice))
                {
                    choice = (new Appearance(characterFields, selectedOutfit, male, height, slot, overrides, outdoor, true)
                    {
                        UseCase = bodyColors.UseCase,
                        MosaicAnimation = bodyColors.MosaicAnimation,
                        KeepHiddenMeshes = bodyColors.KeepHiddenMeshes
                    }, []);
                    choice.Colors.SkinLiquid = bodyColors.SkinLiquid;
                    AddLegs(garmentTarget, new(legSelectionKey.Item1, legSelectionKey.Item2), choice.Colors, choice.Meshes);
                    legChoices.Add(legSelectionKey, choice);
                }

                if (visibleLegs is { } previousLegChoice)
                    foreach (var mesh in previousLegChoice.Meshes)
                        mesh.Hide();

                for (var part = 7; part <= 9; part++) choice.Colors.RefreshPart(selectedOutfit, part);

                if (choice.Colors.KeepHiddenMeshes)
                    choice.Colors.RefreshMeshVisibility();
                else
                    foreach (var mesh in choice.Meshes)
                        mesh.Visible = CharacterMeshVisibility.Visible(mesh, true);

                visibleLegs = choice;
            }

            EncounterClothing.Garment BuildEncounterLegs(EncounterClothing.Target target, EncounterClothing.Footwear choice)
            {
                var meshes = new List<MeshInstance3D>();
                AddLegs(target, choice, bodyColors, meshes);

                return new(meshes.ToArray());
            }

            EncounterClothing.Garment BuildEncounterSkirt(EncounterClothing.Target target, int branch)
            {
                var parts = CharacterMeshVisibility.Describe(skirtModel!);
                var skirtFrames = GetSkirtFrames(skirtModel!.Root);
                var selected = skirtFrames.ByLength[branch];
                var meshes = new List<MeshInstance3D>();
                AddMeshes(target.Model, skirtModel, skirtModel.Root, Transform3D.Identity, bodyColors, ModelVisibility(skirtModel, SelectedSkirtFrame, SelectedReplacement), rig, skinRig: target.Rig, created: meshes, editableMeshes: parts, preparedMeshes: prepared?.Meshes(skirtModel));
                var physicsName = FormattableString.Invariant($"A02_{slot:D2}_00_01.bps");
                var carrier = meshes.Count == 0 ? null : ReadPhysics(slot == 0 ? Maker : Clothing, physicsName, "jg2p01_", overrides);

                return new(meshes.ToArray(), carrier);

                bool SelectedSkirtFrame(string name)
                {
                    return skirtFrames.VisibleAtLength(name, selected);
                }

                bool SelectedReplacement(string name)
                {
                    return !skirtFrames.LengthControlled.Contains(name) || selected.Contains(name);
                }
            }

            void AddLegs(EncounterClothing.Target target, EncounterClothing.Footwear choice, Appearance legColors, List<MeshInstance3D>? meshes)
            {
                var names = legSelection.Frames(choice.Socks, choice.Shoes) ?? legSelection.Frames(0, 0);

                var legVisibility = ModelVisibility(legs, IsSelected, ShowReplacement);
                AddMeshes(target.Model, legs, legs.Root, Transform3D.Identity, legColors, legVisibility, rig, skinRig: target.Rig, created: meshes, editableMeshes: legParts, skinRigidFrames: skinBodyFrames, preparedMeshes: prepared?.Meshes(legs));

                bool IsSelected(string name)
                {
                    return names?.Contains(name) == true;
                }

                bool ShowReplacement(string name)
                {
                    return IsSelected(name) || !legSelection.Controls(name);
                }
            }

            void SelectConversationAccessory(int clip)
            {
                if (conversationAccessoryMeshes is null)
                    return;

                var visible = clip == ShowThatConversationClip;
                foreach (var mesh in conversationAccessoryMeshes)
                    if (visible || conversationAccessoryFrames!.Contains(mesh.GetMeta(CreatorSourceFrameMetadata).AsString()))
                        mesh.Visible = CharacterMeshVisibility.Visible(mesh, visible);
            }

            bool IsConversationAccessory(string name)
            {
                return conversationAccessoryFrames?.Contains(name) == true || conversationAccessoryOverlay?.Name == name;
            }

            bool IsBodyFrameEnabled(string name)
            {
                return !hiddenPreviewFrames.Contains(name) && !bloodFramesInBody.Contains(name);
            }

            void UpdateEyeTextures(RosterMember updated)
            {
                var native = updated.NativeCard!;
                overrides!.ApplyEyeEdits(updated.EditedAauEyes);
                colors.RefreshEyeTextures(native.AsSpan(RosterCard.PreviewLength(native)));
            }

            bool ChangeUseCase(int requestedUseCase)
            {
                var requested = wardrobe![requestedUseCase];
                if (requested.Style != originalOutfitSlot)
                    return false;

                activeUseCase = requestedUseCase;
                colors.UseCase = (WardrobeSlot)requestedUseCase;
                foreach (var choice in legChoices.Values) choice.Colors.UseCase = colors.UseCase;
                SelectLegs(outdoorShoes);
                selectSkirt();
                for (var part = 0; part < WardrobeOutfit.PaletteColorCount; part++)
                {
                    colors.RefreshPart(requested, part);
                    visibleLegs?.Colors.RefreshPart(requested, part);
                }

                colors.RefreshMeshVisibility();
                visibleLegs?.Colors.RefreshMeshVisibility();

                return true;
            }

            Func<string, bool> FaceVisibility(XxModel source, bool keepLayers)
            {
                var showEffects = conversationClip.HasValue || encounter is not null;
                var lipFrame = prefix + "_O_kutibil";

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

                    if (CharacterFaceEffects.IsEffectFrame(name)) return showEffects;
                    if (name == lipFrame) return FaceFrame(name, prefix, colors);

                    return keepLayers || !CreatorFaceLayer(name, prefix) || FaceFrame(name, prefix, colors);
                }
            }

            FaceBuild BuildFace(Node3D meshParent, XxModel faceModel, ReadOnlySpan<byte> cardFields, CharacterFaceExpression? expression, List<MeshInstance3D>? created,
                CharacterRig? temporaryRig = null, IReadOnlyDictionary<string, MeshInstance3D>? materialSources = null)
            {
                var faceAttachmentName = prefix + "_N_kao";
                var root = Attachment(faceModel, faceAttachmentName);
                CharacterFaceAnimation? animation = null;
                if (faceAnimationMotion is not null)
                {
                    var animationFrames = Frames(root);
                    int browStyle = cardFields[OriginalCardFields.Eyebrow];
                    var initialExpression = expression ?? new CharacterFaceExpression(0, MaximumOpenness, 0, bindShape is null ? 0 : MaximumOpenness, false);
                    animation = new CharacterFaceAnimation(animationFrames, faceAnimationMotion, browStyle, initialExpression)
                    {
                        Palette = motionPalette,
                        ExpressionMotion = bindShape is null && motionPalette is null ? faceMotion : null
                    };
                }

                var preparedFace = expression is null && ReferenceEquals(faceModel, prepared?.Face) ? prepared?.MorphedFace : null;
                var facePose = preparedFace?.Pose ?? CharacterAppearanceMotion.ApplyFace(Frames(root), faceMotion, faceEdit, cardFields, expression);
                var blink = facePose.Blink;
                var brow = facePose.ClosedBrow;
                var closedPose = brow is { } closedBrow
                    ? new Dictionary<string, Transform3D>(facePose.Pose, StringComparer.Ordinal) { [CharacterAppearanceMotion.BrowBone] = closedBrow }
                    : null;

                var isFaceFrameVisible = FaceVisibility(faceModel, bindShape is not null);
                IReadOnlyDictionary<string, Transform3D> faceLocalPose = facePose.Pose;
                var faceSkinRig = temporaryRig ?? faceRenderRig;
                var rig = AddMeshes(meshParent, faceModel, preparedFace?.Root ?? root, head, colors, isFaceFrameVisible, pose: faceLocalPose, skinRig: faceSkinRig,
                    blink: blink, closedPose: closedPose, created: created, faceAnimation: animation, materialSources: materialSources, skinRigidFrames: bindShape is not null || cardPose is not null || motionPalette is not null, preparedMeshes: prepared?.Meshes(faceModel));

                if (bindShape is not null)
                    foreach (var mesh in meshParent.GetChildren().OfType<MeshInstance3D>())
                    {
                        var name = mesh.GetMeta(CreatorSourceFrameMetadata).AsString();
                        if (CreatorFaceLayer(name, prefix)) mesh.Visible = faceVisibility(name);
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
            prepared?.Textures.Clear();
            prepared = null;
        }
    }

    private readonly record struct HeadRoot(Skeleton3D Skeleton, int Bone, Transform3D Rest);
    private readonly record struct RigidHeadAttachment(Node3D Node, Transform3D Rest);

    private static Action<bool> BindMotionHead(CharacterRig body, Node3D model, int firstAttachment, Transform3D neckRest)
    {
        int neck = body.Find("a01_J_Neck_03");
        var inverseNeck = neckRest.AffineInverse();
        List<Skeleton3D> skeletons = [];
        List<HeadRoot> roots = [];
        List<RigidHeadAttachment> rigid = [];
        for (int child = firstAttachment, end = model.GetChildCount(); child < end; child++)
        {
            var attachment = model.GetChild(child);
            if (attachment is Skeleton3D skeleton)
            {
                skeletons.Add(skeleton);
                for (int bone = 0, count = skeleton.GetBoneCount(); bone < count; bone++)
                    if (skeleton.GetBoneParent(bone) < 0)
                        roots.Add(new(skeleton, bone, skeleton.GetBoneRest(bone)));
            }
            else if (attachment is MeshInstance3D { Skin: null } or CharacterTongue)
            {
                var rest = attachment.HasMeta(CreatorGlassesOffsetMetadata) ? attachment.GetMeta(CreatorGlassesOffsetMetadata).AsTransform3D() : Transform3D.Identity;
                rigid.Add(new((Node3D)attachment, rest));
            }
        }

        return Apply;

        void Apply(bool reset)
        {
            var delta = body.Skeleton.GetBoneGlobalPose(neck) * inverseNeck;
            if (reset)
                foreach (var skeleton in skeletons)
                    skeleton.ResetBonePoses();

            foreach (var root in roots)
                root.Skeleton.SetBonePose(root.Bone, delta * root.Rest);

            foreach (var piece in rigid)
                piece.Node.Transform = delta * piece.Rest;
        }
    }

    internal static void MoveHead(Node3D[] attachments, Transform3D headDelta, bool resetPoses = true)
    {
        foreach (var attachment in attachments)
            if (attachment is Skeleton3D hair)
            {
                if (resetPoses) hair.ResetBonePoses();

                for (int bone = 0, boneCount = hair.GetBoneCount(); bone < boneCount; bone++)
                    if (hair.GetBoneParent(bone) < 0)
                    {
                        var adjustedRootPose = headDelta * hair.GetBoneRest(bone);
                        hair.SetBonePose(bone, adjustedRootPose);
                    }
            }
            else if (attachment is MeshInstance3D { Skin: null } or CharacterTongue)
            {
                attachment.Transform = attachment.HasMeta(CreatorGlassesOffsetMetadata)
                    ? headDelta * attachment.GetMeta(CreatorGlassesOffsetMetadata).AsTransform3D()
                    : headDelta;
            }
    }

    private static void ApplyChestSize(Dictionary<string, Transform3D> frames, Dictionary<string, Transform3D> pose, int figure, int chestSize)
    {
        // The dressed rig interpolates the TTY endpoints on either side of the neutral setting.
        var suffix = figure switch
        {
            0 => "s",
            1 => "",
            2 => "d",
            _ => ""
        };
        var upperHalf = chestSize > SizeMidpoint;
        var endpointBlendWeight = (Math.Min(chestSize, MaximumSize) - (upperHalf ? SizeMidpoint : 0)) * HalfSizeReciprocal;
        foreach (var side in "LR")
        {
            var endpoint = $"AP_N_mune{side}";
            var primaryChestBoneName = $"a01_J_Mune{side}_01";
            Blend(primaryChestBoneName, endpoint, "01", suffix);
            var secondaryChestBoneName = $"a01_J_Mune{side}_02";
            Blend(secondaryChestBoneName, endpoint, "02", "s");
            var nippleBoneName = $"a01_J_Chiku{side}_01";
            var nippleEndpointPrefix = endpoint + "T";
            Blend(nippleBoneName, nippleEndpointPrefix, "01", "s");
        }

        void Blend(string bone, string endpoint, string segment, string upperSuffix)
        {
            var middle = $"{endpoint}B_{segment}{suffix}";
            var low = upperHalf ? middle : $"{endpoint}_S_{segment}{suffix}";
            var high = upperHalf ? $"{endpoint}B_D_{segment}{upperSuffix}" : middle;
            if (frames.TryGetValue(low, out var from) && frames.TryGetValue(high, out var to)) pose[bone] = from.InterpolateWith(to, endpointBlendWeight);
        }
    }

    private static BpsModel? ReadPhysics(string pack, string name,
        string? registry, CardModelOverrides? overrides)
    {
        if (ReadModelBytes(pack, name, registry, overrides) is not { } physicsBytes) return null;

        try
        {
            return BpsModel.Read(physicsBytes);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            var physicsLoadWarning = $"Could not load character physics '{name}'. {error.Message}";
            GD.PushWarning(physicsLoadWarning);

            return null;
        }
    }

    private readonly record struct FigureCarrier(string Pack, string Stem);

    private static XxModel ApplyBodyFigures(XxModel model, BodyModelKey key, BodyFit fit, CardModelOverrides? overrides)
    {
        var carriers = BodyFigureCarriers(key.Variant == 0 ? NakedFemaleOutfitSlot : key.Slot, key.Variant);
        string suffix = BodyFigureSuffix(fit.Figure);
        byte[]? body = null;
        byte[]? smallChest = null;
        byte[]? largeChest = null;
        bool needsSmallChest = fit.Chest <= SizeMidpoint;
        foreach (var carrier in carriers)
        {
            // A mod can supply each surface from a different pack. Keep the first match for each.
            string stem = carrier.Stem + suffix;
            body ??= ReadModelBytes(carrier.Pack, stem + ".sviex", null, overrides);
            if (needsSmallChest)
                smallChest ??= ReadModelBytes(carrier.Pack, stem + "_S.sviex", null, overrides);

            largeChest ??= ReadModelBytes(carrier.Pack, stem + "_D.sviex", null, overrides);
            if (body is not null && largeChest is not null && (!needsSmallChest || smallChest is not null))
                break;
        }

        var application = CharacterFigure.Apply(model, body, overrides);
        var fitted = application.Model;
        // 0x52C8C0 retries the standard fit when any section of the selected fit fails to match.
        if (!application.AllSectionsMatched && suffix.Length > 0)
        {
            foreach (var carrier in carriers)
            {
                if (ReadModelBytes(carrier.Pack, carrier.Stem + ".sviex", null, overrides) is not { } standardBody)
                    continue;

                fitted = CharacterFigure.Apply(fitted, standardBody, overrides).Model;
                break;
            }
        }

        CharacterFigure.ApplyChestSurface(fitted, smallChest, largeChest, fit.Chest);

        return fitted;
    }

    private static IEnumerable<FigureCarrier> BodyFigureCarriers(int slot, int bodyVariant)
    {
        if (slot == NakedFemaleOutfitSlot)
        {
            yield return new("jg2e04_00_00", "A00_00_O_body");
            yield break;
        }

        if (slot is >= 0 and <= 3)
        {
            yield return new("jg2p04_00_00", FormattableString.Invariant($"A00_{bodyVariant:00}_O_{ClothingStems[slot]}"));
            yield break;
        }

        const string table = "jg2p_00_00_00_00.lst";
        var assets = Assets.Instance;
        foreach (var pack in assets.MemberPacks("jg2p04_", table))
        {
            if (pack == "jg2p04_00_00" || assets.ReadMember(pack, table) is not { } registryBytes)
                continue;

            foreach (var model in OriginalWardrobeCatalog.CarrierModels(registryBytes, slot))
                yield return new(pack, FormattableString.Invariant($"A00_{bodyVariant:00}_O_{model}"));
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
        var small = bodyDetailSize < SizeMidpoint;
        var lowerEndpointAssets = Assets.Instance;
        var lowerUvCarrierName = small ? "A00_O_tikubi00S_uv.sviex" : normal;
        var from = lowerEndpointAssets.ReadMember(archive, lowerUvCarrierName);
        var upperEndpointAssets = Assets.Instance;
        var upperUvCarrierName = small ? normal : "A00_O_tikubi00D_uv.sviex";
        var to = upperEndpointAssets.ReadMember(archive, upperUvCarrierName);
        int halfRangeSize;
        if (small)
        {
            halfRangeSize = bodyDetailSize;
        }
        else
        {
            var upperSize = bodyDetailSize - SizeMidpoint;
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
        var editingClipOffset = editing ? EditingClipOffset : 0;
        var authoredClip = conversation ? personality?.StandingClip : editing ? personality?.EditingPose : personality?.CardPose;
        var selectedClip = authoredClip + editingClipOffset;

        return selectedClip is { } clip && CharacterPose.IsClipIndex(clip) ? clip : (conversation ? DefaultConversationClip : editing ? 0 : 1) + editingClipOffset;
    }

    private const string WaistBone = "a01_J_Spin_010";

    internal static void ApplyWaist(Dictionary<string, Transform3D> frames, bool male, int figure, int waistSize)
    {
        if (frames.TryGetValue(WaistBone, out var frame))
            frames[WaistBone] = FitWaist(frame, male, figure, waistSize);
    }

    private static Transform3D FitWaist(Transform3D frame, bool male, int figure, int waistSize)
    {
        if (male || figure is < 0 or >= FigureCount)
            return frame;

        ReadOnlySpan<float> lowX = [0.85f, 0.80f, 0.75f];
        ReadOnlySpan<float> highX = [1.20f, 1.18f, 1.10f];
        var clampedWidthSize = (byte)Math.Clamp(waistSize, 0, MaximumSize);
        var waistWidthScale = Proportion(clampedWidthSize, lowX[figure], highX[figure]);
        var clampedDepthSize = (byte)Math.Clamp(waistSize, 0, MaximumSize);
        var maximumDepthScale = figure == 0 ? SlimWaistDepthMaximum : 1f;
        var waistDepthScale = Proportion(clampedDepthSize, WaistDepthMinimum, maximumDepthScale);
        var scale = new Vector3(waistWidthScale, 1, waistDepthScale);
        var basis = Basis.FromScale(scale);
        return frame * new Transform3D(basis, Vector3.Zero);
    }

    private static void AttachConversationCondomPackage(CharacterConversationAnimation animation, CharacterRig bodyRig, Appearance colors)
    {
        const string handFrame = "null_handR";
        const string packageFrame = "null_gomMidou";
        const string modelName = "item_00_00_00.xx";
        const string motionName = "HIK00_00_01_00.xa";
        if (bodyRig.Find(handFrame) < 0 || Assets.Instance.ReadMember(Clothing, modelName) is not { } modelBytes || Assets.Instance.ReadMember(Clothing, motionName) is not { } motionBytes)
            return;

        var source = Assets.Instance.ReadModel(modelBytes, modelName: modelName);
        if (Frames(source.Root).FirstOrDefault(static frame => frame.Name == packageFrame) is not { } frame)
            return;

        // AA2 attaches null_item to the right-hand marker, leaving the package's own track local to it.
        var mount = new BoneAttachment3D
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

    private readonly record struct FrameTransformSources(IReadOnlyDictionary<string, Transform3D>? Shared, IReadOnlyDictionary<string, Transform3D>? Pose);

    internal sealed class ConversationPose(XxFrame root, Func<Dictionary<string, Transform3D>?> fittedChest, Func<Transform3D, Transform3D> fitWaist)
    {
        private readonly Dictionary<string, XxFrame[]?> _paths = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Transform3D> _frames = new(StringComparer.Ordinal);
        private Dictionary<string, Transform3D>? _chest;
        private ulong _rigVersion;
        internal Dictionary<string, Transform3D> Locals { get; } = new(StringComparer.Ordinal);

        internal void Fit(ulong rigVersion)
        {
            if (rigVersion != _rigVersion)
            {
                _paths.Clear();
                _rigVersion = rigVersion;
            }

            _chest = fittedChest();
            if (_chest is not null)
                foreach (var (bone, pose) in _chest)
                    Locals[bone] = pose;
        }

        internal void SetLocal(string bone, Transform3D pose)
        {
            if (_chest?.ContainsKey(bone) != true)
                Locals[bone] = pose;
        }

        internal Transform3D? Frame(string name)
        {
            if (!_paths.TryGetValue(name, out var path))
            {
                path = BindPath(name);
                _paths.Add(name, path);
            }

            if (path is null)
                return null;

            var transform = Transform3D.Identity;
            foreach (var frame in path)
                transform *= LocalTransform(frame, Locals);

            return name == WaistBone ? fitWaist(transform) : transform;
        }

        private XxFrame[]? BindPath(string name)
        {
            var ancestors = new List<XxFrame>();
            return Find(root, true) ? ancestors.ToArray() : null;

            bool Find(XxFrame frame, bool isRoot)
            {
                var applyLocal = !isRoot || frame.AauTransformParent;
                if (applyLocal)
                    ancestors.Add(frame);

                if (frame.Name == name)
                    return true;

                foreach (var child in frame.Children)
                    if (Find(child, isRoot && frame.AauTransformParent))
                        return true;

                if (applyLocal)
                    ancestors.RemoveAt(ancestors.Count - 1);

                return false;
            }
        }

        internal Dictionary<string, Transform3D> Map()
        {
            _frames.Clear();
            FillFrameTransforms(root, Transform3D.Identity, _frames, new(null, Locals));
            if (_frames.TryGetValue(WaistBone, out var waist))
                _frames[WaistBone] = fitWaist(waist);

            return _frames;
        }
    }

    private static Transform3D LocalTransform(XxFrame frame, IReadOnlyDictionary<string, Transform3D>? pose)
    {
        return pose is not null && pose.TryGetValue(frame.Name, out var animated) ? animated : AauSliderTransform.ForFrame(frame)?.Transform ?? frame.Transform;
    }

    private static Dictionary<string, Transform3D> FrameTransforms(XxFrame root, Transform3D origin, IReadOnlyDictionary<string, Transform3D>? shared = null, IReadOnlyDictionary<string, Transform3D>? pose = null)
    {
        var frames = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
        FillFrameTransforms(root, origin, frames, new(shared, pose));

        return frames;
    }

    private static void FillFrameTransforms(XxFrame root, Transform3D origin, Dictionary<string, Transform3D> frames, FrameTransformSources sources)
    {
        Register(root, origin, true);

        void Register(XxFrame frame, Transform3D parentTransform, bool isRoot)
        {
            var transform = sources.Shared is not null && sources.Shared.TryGetValue(frame.Name, out var sharedFrameTransform) ? sharedFrameTransform : isRoot && !frame.AauTransformParent ? parentTransform : parentTransform * LocalTransform(frame, sources.Pose);
            frames.TryAdd(frame.Name, transform);
            foreach (var childFrame in frame.Children)
            {
                var originalRoot = isRoot && frame.AauTransformParent;
                Register(childFrame, transform, originalRoot);
            }
        }
    }

    private readonly record struct SurfaceShadowMaterialKey(Color Color, float Facing, float Blur, bool Receiver);

    private static Func<string, bool> ModelVisibility(XxModel source, Func<string, bool> stock, Func<string, bool>? replacement = null)
    {
        Dictionary<string, bool>? authored = null;
        foreach (var frame in Frames(source.Root))
            if ((source.IsReplacement || frame.IsObjectReplacement) && frame.Surfaces.Length != 0)
                (authored ??= new Dictionary<string, bool>(StringComparer.Ordinal)).TryAdd(frame.Name, !frame.Hidden);

        if (authored is null)
            return stock;

        return name => authored.TryGetValue(name, out var visible) ? visible && (replacement?.Invoke(name) ?? true) : stock(name);
    }

    private static Dictionary<string, Transform3D> AddMeshes(Node3D model, XxModel sourceModel, XxFrame rootFrame, Transform3D origin, Appearance appearance, Func<string, bool> visible,
        IReadOnlyDictionary<string, Transform3D>? shared = null, IReadOnlyDictionary<string, Transform3D>? pose = null, CharacterRig? skinRig = null, IReadOnlyDictionary<string, XxVertex[]>? blink = null,
        IReadOnlyDictionary<string, Transform3D>? closedPose = null, List<MeshInstance3D>? created = null, CharacterFaceAnimation? faceAnimation = null, IReadOnlyDictionary<string, MeshInstance3D>? materialSources = null,
        IReadOnlySet<string>? hiddenMaterials = null, IReadOnlyList<CharacterMeshPart>? editableMeshes = null, bool skinRigidFrames = false,
        Dictionary<XxFrame, PreparedFrame>? preparedMeshes = null)
    {
        var frames = FrameTransforms(rootFrame, origin, shared, pose);
        var closedFrames = closedPose is null ? null : FrameTransforms(rootFrame, origin, shared, closedPose);
        skinRig?.AddFrames(rootFrame, frames, origin);
        var materials = new Dictionary<(int, bool, bool, byte, XxOutline?, bool, XxHairGloss?, byte, XxMeshStencil, bool, SurfaceShadowMaterialKey, CharacterDrawPass), Material>();
        Dictionary<XxFrame, CharacterMeshPart>? partsByFrame = null;
        if (editableMeshes is not null)
        {
            partsByFrame = new(ReferenceEqualityComparer.Instance);
            foreach (var part in editableMeshes)
                partsByFrame.TryAdd(part.Frame, part);
        }
        var visibility = editableMeshes is null ? null : CharacterMeshVisibility.Resolve(sourceModel, appearance.AppearanceSettings, appearance.UseCase, editableMeshes);
        HashSet<XxFrame>? genitalAccessoryFrames = null;
        foreach (var frame in Frames(rootFrame))
        {
            // 50D2F0 toggles the accessory subtree from row 2 and looks up S00_O_dan01 separately.
            if (frame.Name is "S00_null_dan" or "A00_null_dan")
                (genitalAccessoryFrames ??= new HashSet<XxFrame>(ReferenceEqualityComparer.Instance)).UnionWith(Frames(frame));

            bool? editedVisibility = visibility?.TryGetValue(frame, out var requested) == true ? requested : null;
            var original = visible(frame.Name);
            var selected = editedVisibility ?? original;
            var editablePart = partsByFrame?.GetValueOrDefault(frame);
            var retainHidden = appearance.KeepHiddenMeshes && editablePart is not null;
            if (frame.Surfaces.Length == 0 || (!selected && !retainHidden))
                continue;

            var mesh = new ArrayMesh();
            var closed = blink?.GetValueOrDefault(frame.Name);
            var openFrame = frames[frame.Name];
            var closedFrame = closedFrames?.GetValueOrDefault(frame.Name, openFrame) ?? openFrame;
            var bones = new Dictionary<int, Transform3D>();
            Dictionary<int, Transform3D>? closedBones = null;
            var slots = new Dictionary<int, int>();
            var skin = skinRig is not null && (frame.Bones.Length != 0 || faceAnimation is not null || skinRigidFrames) ? new Skin() : null;
            foreach (var bone in frame.Bones)
            {
                var slider = AauSliderTransform.ForBone(frame.Bones, bone.Name);
                var bind = slider is null ? bone.Bind : bone.Bind * slider.Transform;
                if (frames.TryGetValue(bone.Name, out var transform) || (shared is not null && shared.TryGetValue(bone.Name, out transform)))
                {
                    bones[bone.VertexBoneIndex] = transform * bind;
                    if (closedFrames is not null && closedFrames.TryGetValue(bone.Name, out var closedTransform) &&
                        closedTransform != transform)
                        (closedBones ??= [])[bone.VertexBoneIndex] = closedTransform * bind;
                }

                if (skin is not null && skinRig!.Find(bone.Name) is var skeletonBoneIndex && skeletonBoneIndex >= 0)
                {
                    var bindIndex = skin.GetBindCount();
                    slots[bone.VertexBoneIndex] = bindIndex;
                    skin.AddBind(skeletonBoneIndex, bind);
                    slider?.AddBind(skin, bindIndex, bone.Bind);
                }
            }

            if (skin?.GetBindCount() == 0 && faceAnimation is null && !skinRigidFrames)
                skin = null;

            if (skin is not null)
            {
                var frameBoneIndex = skinRig!.Find(frame.Name);
                skin.AddBind(frameBoneIndex, Transform3D.Identity);
            }

            Dictionary<XxVertex[], SurfaceArrays>? preparedSurfaces = null;
            bool animateBlink = closed is not null || closedBones is not null || closedFrame != openFrame;
            if (animateBlink)
            {
                mesh.BlendShapeMode = Mesh.BlendShapeMode.Normalized;
                mesh.AddBlendShape("Blink");
            }
            if (skin is not null && preparedMeshes?.TryGetValue(frame, out var preparedFrame) == true &&
                preparedFrame.Slots.Count == slots.Count && skin.GetBindCount() == preparedFrame.Slots.Count + 1 &&
                preparedFrame.Slots.All(pair => slots.TryGetValue(pair.Key, out int slot) && slot == pair.Value))
            {
                preparedSurfaces = preparedFrame.Surfaces;
            }

            var hiddenSurfaces = new List<int>();
            var originalSurface = false;
            var drawPass = frame.SortedDraw switch
            {
                { DisableDepthTest: true } => CharacterDrawPass.SortWithoutDepthTest,
                not null => CharacterDrawPass.SortByCamera,
                null => CharacterDrawPass.OrderedEarly
            };
            foreach (var originalSurfaceData in frame.Surfaces.OrderBy(static surface => surface.DrawPriority))
            {
                var surface = originalSurfaceData;
                if (surface.MaterialIndex < 0 || surface.Disabled) continue;

                var native = sourceModel.Materials[surface.MaterialIndex];
                var hiddenSurface = hiddenMaterials?.Contains(native.Name) == true;
                if (editedVisibility is not true && hiddenSurface && !retainHidden) continue;

                if (hiddenSurface)
                    hiddenSurfaces.Add(mesh.GetSurfaceCount());
                else
                    originalSurface = true;

                if (!sourceModel.IsReplacement && !frame.IsObjectReplacement && frame.Name == StockFemaleMosaicFrame && IsStockFemaleMosaicMaterial(native))
                    // DEVIATION: original culls the reverse side of the stock female mosaic; now both sides draw. Reason: keep the mosaic visible when its reverse side is exposed.
                    surface = surface with
                    {
                        TwoSided = true
                    };

                var outline = native.Color.A == 1 ? surface.Outline : null;
                if (!frame.ShadowReceiver)
                    surface = surface with
                    {
                        ShadowReceiver = false
                    };
                var shadow = new SurfaceShadowMaterialKey(surface.ShadowColor, surface.ShadowFacing, surface.ShadowBlur, surface.ShadowReceiver);
                var materialKey = (surface.MaterialIndex, frame.Toon, surface.TwoSided, surface.AlphaCutoff,
                    outline, surface.Gloss, surface.SphericalGloss, surface.Flags, surface.Stencil, surface.HasShadowOverride, shadow, drawPass);
                if (!materials.TryGetValue(materialKey, out var material))
                {
                    var glossFrame = surface.SphericalGloss is { } gloss ? frames.GetValueOrDefault(gloss.ReferenceFrame, origin) : Transform3D.Identity;
                    if (materialSources is not null && materialSources.TryGetValue(frame.Name, out var existing) && mesh.GetSurfaceCount() < existing.Mesh.GetSurfaceCount())
                    {
                        var surfaceIndex = mesh.GetSurfaceCount();
                        material = existing.Mesh.SurfaceGetMaterial(surfaceIndex);
                    }
                    else
                    {
                        material = appearance.Material(
                            native,
                            new MaterialSource(sourceModel.Textures, surface),
                            new MaterialOptions(frame.Toon, outline, glossFrame, drawPass));
                    }

                    materials.Add(materialKey, material);
                    if (skinRig is not null && surface.SphericalGloss is { } spherical)
                        appearance.BindHairGlossProjection(material, skinRig, spherical);
                }

                var sourceSurface = surface;
                var surfaceMaterial = material;
                var skinBindSlots = skin is null ? null : slots;
                var fallbackBindSlot = skin is null ? 0 : skin.GetBindCount() - 1;
                if (preparedSurfaces?.TryGetValue(sourceSurface.Vertices, out var arrays) == true)
                {
                    if (animateBlink && arrays.ClosedPositions.Length == 0)
                        arrays = PrepareSkinnedBlink(arrays, closed);

                    InstallSurface(mesh, sourceSurface.Indices, surfaceMaterial, arrays);
                }
                else
                    AddSurface(mesh, sourceSurface, bones, openFrame, surfaceMaterial, skinBindSlots, fallbackBindSlot, closed, closedBones, closedFrame);
            }

            if (mesh.GetSurfaceCount() > 0)
            {
                var instance = new OrderedCharacterMesh
                {
                    Name = frame.Name,
                    Mesh = mesh,
                    SortingUseAabbCenter = false,
                    SortedDraw = frame.SortedDraw,
                    FrameTransform = openFrame,
                    RigFrame = skin is null ? -1 : skinRig!.Find(frame.Name),
                    DrawPass = drawPass,
                    Stencil = frame.Surfaces[0].Stencil,
                    CastsNativeShadow = frame.CastsShadow
                };
                // Retained Creator meshes must keep their base visibility when display settings are applied.
                var applyAccessorySettings = frame.Name switch
                {
                    WornCondomFrame => true,
                    "S00_O_dan01" => original && originalSurface,
                    _ => original && originalSurface && genitalAccessoryFrames?.Contains(frame) == true
                };
                if (applyAccessorySettings)
                {
                    instance.SetMeta(CharacterDisplaySettings.GenitalAccessoryMetadata, true);
                    instance.Visible = GenitalAccessoryVisible(instance, GameSettings.Instance?.GetValue("system", "show_body_detail").AsBool() ?? true);
                }

                if (skin is not null)
                {
                    instance.Skin = skin;
                    var skeletonPath = $"../{skinRig!.Skeleton.Name}";
                    instance.Skeleton = new NodePath(skeletonPath);
                }

                if (editedVisibility is { } forced)
                {
                    CharacterMeshVisibility.SetOverride(instance, forced);
                    instance.Visible = forced;
                }

                if (editablePart is not null)
                {
                    CharacterMeshVisibility.Tag(instance, editablePart);
                    if (retainHidden)
                    {
                        var genitalAccessory = instance.GetMeta(CharacterDisplaySettings.GenitalAccessoryMetadata, false).AsBool();
                        var showDetail = !genitalAccessory || GenitalAccessoryVisible(instance, GameSettings.Instance?.GetValue("system", "show_body_detail").AsBool() ?? true);
                        var originallyVisible = original && originalSurface && showDetail;
                        appearance.RegisterMeshVisibility(instance, editablePart, originallyVisible, hiddenSurfaces);
                    }
                }

                instance.SetMeta(CreatorSourceFrameMetadata, frame.Name);
                model.AddChild(instance);
                created?.Add(instance);
                faceAnimation?.Attach(instance, frame, bones, openFrame);
            }
        }

        return frames;
    }

    private static bool ClothingFrame(string name, string prefix, bool male, int slot, int bodyVariant, bool encounter)
    {
        if (encounter && male && name == WornCondomFrame) return true;

        if (slot <= (male ? LastMaleStockOutfit : LastFemaleStockOutfit))
            return bodyVariant == 1
                ? BodyFrame(name, prefix, male, slot) || (encounter && male && name is "S00_O_dan0" or "S00_O_dan1" or "S00_O_dan00" or "S00_O_dan01")
                : EncounterBodyFrame(name, prefix, male, slot, bodyVariant);

        // The optional accessory is present even in dressed banks and is not part of the outfit.
        if (name == prefix + "_O_dan00")
            return false;

        // Custom banks author their own body/detail coverage. Native 60CA00
        // draws their visible surfaces without the stock-bank name whitelist.
        // The table-driven accessory and inactive effect rules still apply.
        return true;
    }

    internal static void SetWornCondom(Node3D model, bool enabled)
    {
        foreach (var mesh in model.GetChildren().OfType<MeshInstance3D>())
            if (mesh.Name == WornCondomFrame)
            {
                mesh.SetMeta(WornCondomMetadata, enabled);
                mesh.Visible = GenitalAccessoryVisible(mesh, GameSettings.Instance?.GetValue("system", "show_body_detail").AsBool() ?? true);
            }
    }

    internal static bool GenitalAccessoryVisible(MeshInstance3D mesh, bool show)
    {
        return (mesh.Name != WornCondomFrame || mesh.GetMeta(WornCondomMetadata, false).AsBool()) && CharacterMeshVisibility.Visible(mesh, show);
    }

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
        var framePrefix = prefix + "_O_";
        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
            return false;

        var part = name.AsSpan(6);
        if (slot == (male ? 3 : 5) && IsNudeDetailFrame(part, male))
            return true;

        return part.StartsWith("body", StringComparison.Ordinal) || part.StartsWith("huku", StringComparison.Ordinal)
                                                                 || part.StartsWith("zubon", StringComparison.Ordinal) || part.StartsWith("pantu", StringComparison.Ordinal)
                                                                 || part.StartsWith("sailor", StringComparison.Ordinal) || part.StartsWith("eri", StringComparison.Ordinal)
                                                                 || part.StartsWith("ribon", StringComparison.Ordinal) || part.StartsWith("kanagu", StringComparison.Ordinal);
    }

    private static bool EncounterBodyFrame(string name, string prefix, bool male, int slot, int bodyVariant)
    {
        var framePrefix = prefix + "_O_";
        if (!name.StartsWith(framePrefix, StringComparison.Ordinal)) return false;

        var part = name.AsSpan(6);
        if (bodyVariant == 0)
        {
            var nudeOutfitSlot = male ? 3 : 5;

            return BodyFrame(name, prefix, male, nudeOutfitSlot);
        }

        return BodyFrame(name, prefix, male, slot) || IsNudeDetailFrame(part, male) || part is "bura00" or "bura00U" or "pantu00U" or "KP00" ||
               part.StartsWith("body", StringComparison.Ordinal) || part.StartsWith("vest", StringComparison.Ordinal) ||
               part.StartsWith("blazer", StringComparison.Ordinal) || part.StartsWith("shirt", StringComparison.Ordinal) ||
               part.StartsWith("necktie", StringComparison.Ordinal) || part.StartsWith("suit", StringComparison.Ordinal) ||
               part.StartsWith("mizugi", StringComparison.Ordinal);
    }

    private static bool IsNudeDetailFrame(ReadOnlySpan<char> part, bool male)
    {
        return part is "tikubi00" or "Kmoza00" or "Kmoza01" || (male ? part is "dan0" or "dan1" or "dan00" or "dan01" : part is "Smoza00" or "Smoza01");
    }

    private static bool HasStockFemaleMosaic(XxModel model)
    {
        if (model.IsReplacement || Frames(model.Root).FirstOrDefault(static frame => frame.Name == StockFemaleMosaicFrame) is not { IsObjectReplacement: false } mosaic)
            return false;

        return mosaic.Surfaces.Any(IsStockMosaicSurface);

        bool IsStockMosaicSurface(XxSurface surface)
        {
            return !surface.Disabled && surface.MaterialIndex >= 0 && IsStockFemaleMosaicMaterial(model.Materials[surface.MaterialIndex]);
        }
    }

    private static bool IsStockFemaleMosaicMaterial(XxMaterial material)
    {
        return material.Name == "A00_M_Smoza_00" && material.Texture.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase);
    }

    private readonly record struct SkirtFrames(HashSet<string>[] ByLength, HashSet<string> LengthControlled, HashSet<string> Shared)
    {
        internal bool VisibleAtLength(string name, HashSet<string> selected)
        {
            return selected.Contains(name) || Shared.Contains(name);
        }
    }

    private static SkirtFrames GetSkirtFrames(XxFrame root)
    {
        var frames = CharacterBodyVisibility.FirstFramesByName(root);
        var branches = new HashSet<string>[SkirtBranchNames.Length];
        var controlled = new HashSet<string>(StringComparer.Ordinal);
        for (int index = 0; index < SkirtBranchNames.Length; index++)
        {
            var branchFrames = frames.TryGetValue(SkirtBranchNames[index], out var branch)
                ? Frames(branch).Select(frame => frame.Name).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            branches[index] = branchFrames;
            controlled.UnionWith(branchFrames);
        }

        // 0x541780 switches the three length branches. Other skirt meshes keep their authored visibility.
        var shared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var frame in frames.Values)
            if (frame.Surfaces.Length != 0 && !frame.Hidden && !controlled.Contains(frame.Name))
                shared.Add(frame.Name);

        return new(branches, controlled, shared);
    }

    private static bool FaceFrame(string name, string prefix, Appearance appearance)
    {
        var framePrefix = prefix + "_O_";
        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
            return false;

        var part = name[6..];

        return part is "kao" or "kutinaka" or "ha" or "sirome" or "mayu" or "mayuline" or "mimi" or "mimiL" or "mimiR"
               || appearance.FaceLayers.Contains(part) || (part == "kutibil" && (appearance.Lipstick || appearance.KeepLip));
    }

    private static bool CreatorFaceLayer(string name, string prefix)
    {
        var framePrefix = prefix + "_O_";
        if (!name.StartsWith(framePrefix, StringComparison.Ordinal)) return false;

        return name.AsSpan(FramePartNameOffset) switch
        {
            ['m', 'e', 'L' or 'R', >= '0' and <= LastIrisFrameSuffix] => true,
            ['m', 'e', 'h', 'i', 'L' or 'R', >= '0' and <= LastIrisFrameSuffix] => true,
            ['m', 'e', 'r', 'e', 'f', 'L' or 'R', >= '0' and <= LastIrisFrameSuffix] => true,
            ['m', 'a', 'b', 'u', 't', 'a', >= '0' and <= LastFaceLayerFrameSuffix] => true,
            ['m', 'a', 't', 'u', 'g', 'e', 'U' or 'S', >= '0' and <= LastFaceLayerFrameSuffix] => true,
            ['m', 'a', 't', 'u', 'g', 'e', 'U', >= '0' and <= LastFaceLayerFrameSuffix, 't'] => true,
            "hokuroLU" or "hokuroRU" or "hokuroLS" or "hokuroRS" => true,
            _ => false
        };
    }

    private static float Proportion(byte cardSize, float lower, float upper)
    {
        if (cardSize <= SizeMidpoint)
        {
            var blend = cardSize * HalfSizeReciprocal;

            return Mathf.Lerp(lower, 1, blend);
        }

        var upperBlend = (cardSize - SizeMidpoint) * HalfSizeReciprocal;

        return Mathf.Lerp(1, upper, upperBlend);
    }
}
