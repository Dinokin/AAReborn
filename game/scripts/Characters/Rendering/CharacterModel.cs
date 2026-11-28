using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Settings;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    private const string Maker = "jg2e01_00_00";
    private const string MakerTextures = "jg2e03_00_00";
    private const string Clothing = "jg2p01_00_00";
    private const int ShiftJisCodePage = 932;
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
    private const int FaceVariantCacheLimit = 32;
    private const int MaximumOpenness = 9;
    private const int MillisecondsPerSecond = 1000;
    private const int MaximumBoneInfluences = 4;
    private const int BoneIndexBits = 8;
    private const int RgbaBytes = 4;
    private const int CardFaceSlotOffset = OriginalCardFields.Face;
    private const int ChestFieldBytes = 8;
    private const int MaximumSkirtLength = 2;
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
    private const int CardEyeProportionCount = 5;
    private const int CardIrisShapeOffset = OriginalCardFields.IrisShape;
    private const int CardIrisProportionCount = 3;
    private const int CardEyelidOffset = OriginalCardFields.Eyelid;
    private const int CardUpperLashOffset = OriginalCardFields.UpperLash;
    private const int CardLowerLashOffset = OriginalCardFields.LowerLash;
    private const int CardLashSelectionCount = 3;
    private const char LastIrisFrameSuffix = '3';
    private const char LastFaceLayerFrameSuffix = '7';
    private const int CardMoleOffset = OriginalCardFields.Mole0;
    private const int CardMoleCount = 4;
    private const int EditingClipOffset = 4;
    private const int MaleCreatorStandingClip = 1;
    private const int FemaleCreatorDignifiedStandingClip = 7;
    private const string CreatorSourceFrameMetadata = "creator_source_frame";
    private const string CreatorGlassesOffsetMetadata = "creator_glasses_offset";
    private const string GlassesAnchorName = "AS00_N_megane";
    private const string WornCondomFrame = "S00_O_gomu00";
    private const string WornCondomMetadata = "native_worn_condom";
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

    internal readonly record struct BuildResult(Node3D Model, WardrobeActions? WardrobeActions, Action<int, CharacterFaceExpression?>? ChangeConversationPose)
    {
        internal IReadOnlyList<CharacterMeshPart> MeshParts { get; init; } = [];
        internal Func<int, bool>? ChangeUseCase
        {
            get; init;
        }
        internal CharacterConversationAnimation? EditorAnimation
        {
            get; init;
        }
        internal Action<bool>? SetEditorLookAtCamera
        {
            get; init;
        }
        internal Action<double>? UpdateCardGaze
        {
            get; init;
        }
        internal Action<AauSliderValue[]>? UpdateAauSliders
        {
            get; init;
        }
        internal Action<RosterMember>? UpdateEyeTextures
        {
            get; init;
        }

    }
    internal readonly record struct HairPart(XxModel Model, byte[]? Motion, BpsModel? Physics)
    {
        internal byte[]? Kys
        {
            get; init;
        }
    }
    private sealed record FaceBuild(Dictionary<string, Transform3D> Rig, CharacterFaceAnimation? Animation, Transform3D? ClosedBrow);

    internal sealed record WardrobeActions(
        Action<int> UpdateMaterial,
        Action<bool> UpdateLegs,
        Action UpdateSkirt,
        Action<bool>? UpdatePose = null);

    internal enum WardrobePreviewMode
    {
        ReadOnly,
        Edit,
        KeepEditPose
    }

    internal readonly record struct EncounterOutfit(
        int BodyVariant,
        bool LiftSkirt,
        bool HideSkirt = false,
        int? Socks = null,
        int? Shoes = null)
    {
        internal static EncounterOutfit ForCampus(ClothingPreviewState clothing, CampusFootwearMode footwear, WardrobeOutfit outfit)
        {
            bool barefoot = clothing == ClothingPreviewState.Naked || footwear == CampusFootwearMode.Barefoot;
            // 50D7D0 and 491C20 retain integrated socks in the high-detail model.
            return new((int)clothing, false,
                HideSkirt: clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear or ClothingPreviewState.ReducedUnderwear,
                Socks: barefoot && outfit.Socks != OriginalLegSelection.IntegratedSockSelection ? 0 : null,
                Shoes: barefoot || footwear == CampusFootwearMode.SocksOnly ? 0 : null);
        }
    }

    internal readonly record struct ConversationClothing(ClothingPreviewState State, CampusFootwearMode Footwear, bool? HideSkirt)
    {
        internal EncounterOutfit Resolve(WardrobeOutfit wardrobe)
        {
            var outfit = EncounterOutfit.ForCampus(State, Footwear, wardrobe);

            return outfit with { HideSkirt = HideSkirt ?? outfit.HideSkirt };
        }
    }

    internal sealed record ConversationLiquid(CharacterSkinLiquidState? Skin, bool MouthVisible);

    internal sealed record EncounterBinding(IReadOnlyDictionary<string, Transform3D> Pose,
        Action<Skeleton3D, Node3D[], Transform3D> Bind, EncounterOutfit Outfit, Func<float> RelativeMotionFrame);

    internal static Node3D BuildCatalogHead(CharacterRenderCard selected, int? hairPart, CharacterLightingBinding? lighting)
    {
        var member = selected.Member;
        var nativeCardBytes = member.NativeCard!;
        int previewLength = RosterCard.PreviewLength(nativeCardBytes);
        var cardFields = nativeCardBytes.AsSpan(previewLength);
        var outfit = CharacterAppearanceState.Uniform.ReadOutfit(member);
        bool male = member.Gender == 0;
        var colors = new Appearance(
            cardFields,
            outfit,
            male,
            1,
            0,
            null,
            false,
            false);
        var model = new Node3D
        {
            Name = "CatalogHead"
        };
        try
        {
            var headPosition = new Vector3(0, ThumbnailHeadHeight, 0);
            var head = new Transform3D(Basis.Identity, headPosition);
            string prefix = member.Gender == 0 ? "S00" : "A00";
            string faceName = $"{prefix}_10_{cardFields[CardFaceSlotOffset]:00}_00.xx";
            string faceModelName = faceName;
            byte[]? faceModelBytes = ReadModelBytes(
                Maker,
                faceName,
                "jg2e01_",
                null);
            var face = ParseModel(faceModelName, faceModelBytes);
            global::AAReborn.Formats.Original.Models.XxModel faceModel = face;
            string faceAttachmentName = prefix + "_N_kao";
            var faceRoot = Attachment(faceModel, faceAttachmentName);
            var faceFrames = Frames(faceRoot);
            string faceMotionName = Path.ChangeExtension(faceName, ".xa");
            var faceMotion = ReadModelBytes(
                Maker,
                faceMotionName,
                "jg2e01_",
                null);
            string faceEditName = member.Gender == 0 ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa";
            var faceEdit = Assets.Instance.ReadMember(Maker, faceEditName);
            var facePose = CharacterAppearanceMotion.ApplyFace(
                faceFrames,
                faceMotion,
                faceEdit,
                cardFields,
                null).Pose;
            AddMeshes(
                model,
                face,
                faceRoot,
                head,
                colors,
                name => FaceFrame(name, prefix, colors),
                pose: facePose);
            if (hairPart is { } part && ReadHair(
                part,
                cardFields[OriginalCardFields.Hair0 + part],
                0,
                null) is { } hair)
            {
                var root = Attachment(hair.Model, "AS00_N_kami");
                global::System.Collections.Generic.IEnumerable<global::AAReborn.Formats.Original.Models.XxFrame> hairFrames = Frames(root);
                byte[]? hairMotionBytes = hair.Motion;
                byte hairLength = cardFields[OriginalCardFields.HairAdjust0 + part];
                var pose = CharacterAppearanceMotion.AdjustHair(hairFrames, hairMotionBytes, hairLength);
                AddMeshes(
                    model,
                    hair.Model,
                    root,
                    head,
                    colors,
                    name => name.StartsWith("A00_O_kami", StringComparison.Ordinal),
                    pose: pose);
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

    public static BuildResult Build(
        CharacterRenderCard selected,
        int useCase,
        bool outdoorShoes,
        WardrobePreviewMode wardrobeMode,
        int? conversationClip,
        EncounterBinding? encounter = null,
        Action<Action<float, float, double>>? bindFaceAnimation = null,
        Action<Action<Func<int, Vector3?>?>>? bindGazeTarget = null,
        CharacterLightingBinding? lighting = null,
        Action<Action<byte[]>>? bindPalette = null,
        EncounterOutfit? previewOutfit = null,
        Action<Action<byte[]>>? bindShape = null,
        CardRenderPose? cardPose = null,
        ConversationLiquid? conversationLiquid = null,
        Action<Action<CharacterAppearanceSettings?>>? bindAppearance = null,
        ConversationClothing? conversationClothing = null)
    {
        WardrobeActions? wardrobeActions = null;
        Action<int, CharacterFaceExpression?>? changeConversationPose = null;
        var member = selected.Member;
        var wardrobe = encounter is null && wardrobeMode != WardrobePreviewMode.ReadOnly ? member.Wardrobe : null;
        byte[] card = member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        int cardFieldsOffset = RosterCard.PreviewLength(card);
        var appearance = card.AsSpan(cardFieldsOffset);
        var overrides = CardModelOverrides.FromMember(selected.Member);
        if (bindAppearance is not null)
        {
            overrides ??= new CardModelOverrides();
        }
        bool liveSliders = bindShape is not null;
        if (liveSliders)
        {
            overrides ??= new CardModelOverrides();
            overrides.EnableLiveSliders();
        }
        bool male = member.Gender == 0;
        string sex = male ? "S" : "A";
        string prefix = sex + "00";
        int height = RosterCard.ReadCampusBodyVariantField(appearance, !male);
        int figure = RosterCard.ReadCampusFigureField(appearance);
        var appearanceState = new CharacterAppearanceState((WardrobeSlot)useCase, ClothingPreviewState.Dressed);
        var outfit = appearanceState.ReadOutfit(member);
        int slot = outfit.Style;
        int originalOutfitSlot = slot;
        byte originalSkirtFlag = outfit.SkirtFlag;
        int faceSlot = appearance[CardFaceSlotOffset];
        global::System.FormattableString skeletonNameFormat = $"{prefix}_00_{height:D2}_00h.xx";
        string skeletonName = FormattableString.Invariant(skeletonNameFormat);
        var skeleton = ReadModel(Maker, skeletonName, overrides: overrides);
        global::System.FormattableString previewMotionNameFormat = $"H{sex}E00_00_{height:D2}_00.xa";
        var poseName = FormattableString.Invariant(previewMotionNameFormat);
        var poseBytes = encounter is null ? ReadModelBytes(
            Maker,
            poseName,
            null,
            overrides) : null;
        byte[]? dialoguePoses = null;
        if (conversationClip.HasValue)
        {
            FormattableString dialogueNameFormat = $"H{sex}K00_00_{height:D2}_00.xa";
            string dialogueName = FormattableString.Invariant(dialogueNameFormat);
            dialoguePoses = ReadModelBytes(
                Clothing,
                dialogueName,
                null,
                overrides);
        }
        var personality = Assets.Instance.ReadCreatorPersonality(member.Personality);
        int chest = appearance[OriginalCardFields.ChestSize];
        int waist = appearance[OriginalCardFields.Waist];
        int openingClip = male && wardrobe is null ? 1 : PreviewClip(personality);
        bool editable = wardrobe is not null && poseBytes is not null;
        int editingClip = male ? 1 : editable ? PreviewClip(personality, editing: true) : openingClip;
        // Build the skeleton, colliders and joint frames in the same pose before physics starts.
        int initialClip = cardPose?.Clip ?? (dialoguePoses is not null && conversationClip is { } clip && CharacterPose.IsClipIndex(clip) ? clip
            : dialoguePoses is not null ? PreviewClip(personality, conversation: true)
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
            var pose = encounter is { } animation ? new Dictionary<string, Transform3D>(animation.Pose, StringComparer.Ordinal)
                : motion is null ? null : CharacterPose.Read(motion, clip);
            if (cardPose is not null && pose is null)
            {
                string missingPoseMessage = $"Missing card animation pose {clip} in {poseName}.";
                throw new InvalidDataException(missingPoseMessage);
            }

            if (!male && figure < FigureCount)
            {
                global::AAReborn.Formats.Original.Models.XxFrame skeletonRoot = skeleton.Root;
                global::System.Collections.Generic.Dictionary<string, global::Godot.Transform3D> chestAdjustedPose = pose ??= new(StringComparer.Ordinal);
                ApplyChestSize(
                    skeletonRoot,
                    chestAdjustedPose,
                    figure,
                    chest);
            }

            var frames = FrameTransforms(skeleton.Root, Transform3D.Identity, pose: pose);
            ApplyWaist(
                frames,
                male,
                figure,
                waist);

            return frames;
        }

        try
        {
            var physics = new CharacterPhysics
            {
                Name = "CharacterPhysics",
                UseRigScaleForWriteback = liveSliders
            };
            model.AddChild(physics);

            var bodyRig = new CharacterRig(model, "BodyRig");
            bodyRig.AddFrames(skeleton.Root, rig);
            var displayOutfit = encounter?.Outfit ?? conversationClothing?.Resolve(outfit) ?? previewOutfit;
            int bodyVariant = displayOutfit?.BodyVariant ?? 1;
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

            string bodyArchive = bodyVariant == 0 ? Maker : Clothing;
            global::System.FormattableString bodyNameFormat = $"{prefix}_{slot:D2}_{height:D2}_{bodyVariant:D2}.xx";
            string bodyName = FormattableString.Invariant(bodyNameFormat);
            var body = ReadModelAsset(
                bodyArchive,
                bodyName,
                "jg2p01_",
                overrides);
            if (body is null)
            {
                slot = 0;
                global::System.FormattableString fallbackBodyNameFormat = $"{prefix}_00_{height:D2}_{bodyVariant:D2}.xx";
                bodyName = FormattableString.Invariant(fallbackBodyNameFormat);
                body = ReadModelAsset(
                    bodyArchive,
                    bodyName,
                    "jg2p01_",
                    overrides);
            }
            var bodyModel = ParseModelAsset(bodyName, body, overrides);
            global::System.FormattableString legsNameFormat = $"{sex}01_00_{height:D2}_00.xx";
            string legsModelName = FormattableString.Invariant(legsNameFormat);
            var legs = ReadModel(Maker, legsModelName, overrides: overrides);
            CharacterChestPhysics? chestPhysics = null;
            CharacterGlutePhysics? glutePhysics = null;
            if (male || figure < FigureCount)
            {
                FormattableString bodyPhysicsName = $"{prefix}_00_{(male ? height : figure):D2}_00.bps";
                physics.AddBodyCarrier(bodyRig, ReadPhysics(Maker, FormattableString.Invariant(bodyPhysicsName), null, overrides), ignoresLiquidProjectiles: male);
            }

            if (!male && figure < FigureCount)
            {
                FormattableString chestPresetName = $"A00_00_00_{appearance[OriginalCardFields.ChestSoftness]:D2}.tty";
                // Native 0x52D9F0 uses the clothed bank for the full dressed and underwear variants.
                bool clothed = slot != NakedFemaleOutfitSlot && (encounter is null && conversationClothing is null
                    ? previewOutfit is not { BodyVariant: 0 }
                    : (EncounterMotion.BodyVariant)bodyVariant is EncounterMotion.BodyVariant.Dressed or EncounterMotion.BodyVariant.Underwear);
                var rest = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
                foreach (var frame in Frames(skeleton.Root))
                    rest.TryAdd(frame.Name, frame.Transform);

                var fit = new CharacterChestFit(rest, figure, clothed, appearance.Slice(OriginalCardFields.ChestSize, ChestFieldBytes));
                byte[]? chestPresetBytes = ReadModelBytes(Maker, FormattableString.Invariant(chestPresetName), null, overrides);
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

                string suffix = BodyFigureSuffix(figure);
                int figureSlot = bodyVariant == 0 ? 5 : slot;
                XxModel baseFigureModel = bodyModel;
                byte[]? bodyFigureCarrierBytes = ReadBodyFigure(figureSlot, suffix, bodyVariant, overrides);
                bodyModel = CharacterFigure.Apply(baseFigureModel, bodyFigureCarrierBytes, overrides);
                int chestSize = appearance[OriginalCardFields.ChestSize];
                XxModel chestSurfaceModel = bodyModel;
                byte[]? smallChestSurfaceBytes = null;
                if (chestSize <= SizeMidpoint)
                {
                    string smallSuffix = suffix + "_S";
                    smallChestSurfaceBytes = ReadBodyFigure(figureSlot, smallSuffix, bodyVariant, overrides);
                }
                int chestFigureSlot = figureSlot;
                string largeChestSuffix = suffix + "_D";
                byte[]? largeChestSurfaceBytes = ReadBodyFigure(chestFigureSlot, largeChestSuffix, bodyVariant, overrides);
                CharacterFigure.ApplyChestSurface(
                    chestSurfaceModel,
                    smallChestSurfaceBytes,
                    largeChestSurfaceBytes,
                    chestSize);
                XxModel baseLegsModel = legs;
                string legsFigureCarrierName = $"A01_00_O_body{suffix}.sviex";
                byte[]? legsFigureCarrierBytes = ReadModelBytes("jg2e04_00_00", legsFigureCarrierName, null, overrides);
                legs = CharacterFigure.Apply(baseLegsModel, legsFigureCarrierBytes, overrides);
            }
            if (!male && (slot == 5 || bodyVariant is 0 or 2 or 4))
            {
                ApplyBodyDetailUv(bodyModel, appearance[OriginalCardFields.AreolaSize]);
            }

            var meshParts = CharacterMeshVisibility.Describe(bodyModel);
            meshParts.AddRange(CharacterMeshVisibility.Describe(legs));

            var mosaicAnimation = new CharacterMosaicAnimation();
            model.AddChild(mosaicAnimation);
            bool showMouthLiquid = conversationLiquid is { MouthVisible: true };
            var colors = new Appearance(
                appearance,
                outfit,
                male,
                height,
                slot,
                overrides,
                outdoorShoes,
                wardrobe is not null)
            {
                UseCase = (WardrobeSlot)useCase,
                MosaicAnimation = mosaicAnimation,
                KeepHiddenMeshes = bindShape is not null,
                KeepMouthLiquid = !male && (encounter is not null || showMouthLiquid)
            };
            colors.KeepLip = bindShape is not null || cardPose is not null;
            var skinLiquidState = encounter is null ? conversationLiquid?.Skin : member.Liquid.Skin;
            if (!male && skinLiquidState is not null)
            {
                var skinLiquid = new CharacterSkinLiquidTextures();
                skinLiquid.Configure(skinLiquidState, colors.SkinTextures, overrides);
                model.AddChild(skinLiquid);
                colors.SkinLiquid = skinLiquid;
            }
            // Stock banks have explicit alternate-mesh selections. Custom banks are complete
            // outfit variants: their drawable meshes need not use stock frame or material names.
            // Native draw traversal (60CA00) likewise uses visibility flags, not a name whitelist.
            // The native male initializer also hides the table's accessory subtree.
            // A mod may add meshes below it that are not in the stock name whitelist.
            bool preparedMaleConversation = male && encounter is null && conversationClip.HasValue && wardrobe is null &&
                originalOutfitSlot != 3 && bodyVariant != 0;
            var conversationAccessoryFrames = preparedMaleConversation ? new HashSet<string>(StringComparer.Ordinal) : null;
            HashSet<string> hiddenPreviewFrames;
            if (encounter is null)
            {
                bool hideAccessory = !male || (slot != 3 && bodyVariant != 0);
                // DEVIATION: original AA2Edit hides the skin cover when editing the mosaic texture (0x504AD0); now the naked preview hides it too. Reason: the overlapping skin covers the mosaic in Forward+.
                bool showStockFemaleMosaic = !male && slot == NakedFemaleOutfitSlot && HasStockFemaleMosaic(bodyModel);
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
                ? Frames(bodyModel.Root).FirstOrDefault(frame => frame.Name == conversationAccessoryOverlayName)
                : null;
            // Stock selections override authored visibility; custom body meshes retain it.
            if (slot > (male ? LastMaleStockOutfit : LastFemaleStockOutfit))
            {
                foreach (var frame in Frames(bodyModel.Root))
                {
                    if (frame.Hidden)
                    {
                        hiddenPreviewFrames.Add(frame.Name);
                    }
                }
            }
            HashSet<string> bloodFramesInBody = encounter is not null && !male ? CharacterBodyVisibility.BloodFrames(bodyModel.Root) : [];
            global::Godot.Node3D bodyMeshParent = model;
            global::AAReborn.Formats.Original.Models.XxModel bodyMeshSource = bodyModel;
            global::AAReborn.Formats.Original.Models.XxFrame bodyFrameRoot = bodyModel.Root;
            global::Godot.Transform3D bodyOriginTransform = Transform3D.Identity;
            global::AAReborn.Characters.Rendering.CharacterModel.Appearance bodyAppearance = colors;
            string accessoryFrame = prefix + "_O_dan00";
            bool IsBodyFrameEnabled(string name)
            {
                return !hiddenPreviewFrames.Contains(name) && !bloodFramesInBody.Contains(name);
            }

            var isBodyFrameVisible = ModelVisibility(
                bodyModel,
                name => IsBodyFrameEnabled(name) && ClothingFrame(
                    name,
                    prefix,
                    male,
                    slot,
                    bodyVariant,
                    encounter is not null),
                name => IsBodyFrameEnabled(name) && name != accessoryFrame && (encounter is not null || name != WornCondomFrame));
            var bodyMeshes = preparedMaleConversation ? new List<MeshInstance3D>() : null;
            global::System.Collections.Generic.IReadOnlyDictionary<string, global::Godot.Transform3D> sharedBodyFrames = rig;
            global::AAReborn.Characters.Rendering.Shared.CharacterRig bodySkinRig = bodyRig;
            global::System.Collections.Generic.IReadOnlySet<string>? hiddenBodyMaterials = encounter is null ? CharacterBodyVisibility.TransparentPreviewMaterials(male) : null;
            AddMeshes(
                bodyMeshParent,
                bodyMeshSource,
                bodyFrameRoot,
                bodyOriginTransform,
                bodyAppearance,
                name => IsConversationAccessory(name) || isBodyFrameVisible(name),
                sharedBodyFrames,
                skinRig: bodySkinRig,
                created: bodyMeshes,
                hiddenMaterials: hiddenBodyMaterials,
                editableMeshes: meshParts,
                skinRigidFrames: liveSliders);
            var conversationAccessoryMeshes = bodyMeshes?.Where(
                mesh => IsConversationAccessory(mesh.GetMeta(CreatorSourceFrameMetadata).AsString())).ToArray();
            if (conversationAccessoryMeshes is { Length: > 0 })
            {
                if (conversationAccessoryOverlay is { } overlay && !conversationAccessoryFrames!.Contains(overlay.Name))
                {
                    foreach (var mesh in conversationAccessoryMeshes.Where(
                        mesh => mesh.GetMeta(CreatorSourceFrameMetadata).AsString() == overlay.Name))
                        mesh.Visible = CharacterMeshVisibility.Visible(mesh, !overlay.Hidden);
                }
                SelectConversationAccessory(initialClip);
            }

            bool IsConversationAccessory(string name)
            {
                return conversationAccessoryFrames?.Contains(name) == true || conversationAccessoryOverlay?.Name == name;
            }

            void SelectConversationAccessory(int clip)
            {
                if (conversationAccessoryMeshes is null)
                    return;

                bool visible = clip == ShowThatConversationClip;
                foreach (var mesh in conversationAccessoryMeshes)
                {
                    if (visible || conversationAccessoryFrames!.Contains(mesh.GetMeta(CreatorSourceFrameMetadata).AsString()))
                        mesh.Visible = CharacterMeshVisibility.Visible(mesh, visible);
                }
            }

            if (encounter is not null && male)
            {
                SetWornCondom(model, false);
            }

            if (encounter is not null && !male)
            {
                FormattableString bloodModelName = $"A00_00_{height:D2}_00.xx";
                string bloodMember = FormattableString.Invariant(bloodModelName);
                var bloodModel = ReadModel(Maker, bloodMember, overrides: overrides);
                var bloodFrames = CharacterBodyVisibility.BloodFrames(bloodModel.Root);
                var bloodMeshes = new List<MeshInstance3D>();
                AddMeshes(
                    model,
                    bloodModel,
                    bloodModel.Root,
                    Transform3D.Identity,
                    colors,
                    ModelVisibility(bloodModel, bloodFrames.Contains, bloodFrames.Contains),
                    rig,
                    skinRig: bodyRig,
                    created: bloodMeshes);
                CharacterBodyVisibility.InitializeBlood(bloodMeshes);
            }

            int activeUseCase = (int)appearanceState.Outfit;
            var legSelection = new CharacterLegSelection(legs.Root, male);
            var legChoices = new Dictionary<(int Socks, int Shoes, bool Outdoor), (Appearance Colors, List<MeshInstance3D> Meshes)>();
            (Appearance Colors, List<MeshInstance3D> Meshes)? visibleLegs = null;
            var characterFields = wardrobe is null ? null : appearance.ToArray();
            if (wardrobe is null)
            {
                int selectedSocks = displayOutfit?.Socks ?? outfit.Socks;
                int selectedShoes = displayOutfit?.Shoes ?? (outdoorShoes ? outfit.OutdoorShoes : outfit.IndoorShoes);
                AddLegs(
                    selectedSocks,
                    selectedShoes,
                    colors,
                    null);
            }
            else
            {
                SelectLegs(outdoorShoes);
            }

            void AddLegs(
                int socks,
                int shoes,
                Appearance legColors,
                List<MeshInstance3D>? meshes)
            {
                var names = legSelection.Frames(socks, shoes) ?? legSelection.Frames(0, 0);
                bool IsSelected(string name)
                {
                    return names?.Contains(name) == true;
                }

                var legVisibility = ModelVisibility(
                    legs,
                    IsSelected,
                    name => IsSelected(name) || !legSelection.Controls(name));

                AddMeshes(
                    model,
                    legs,
                    legs.Root,
                    Transform3D.Identity,
                    legColors,
                    legVisibility,
                    rig,
                    skinRig: bodyRig,
                    created: meshes,
                    editableMeshes: meshParts,
                    skinRigidFrames: liveSliders);
            }

            void SelectLegs(bool outdoor)
            {
                var selectedOutfit = wardrobe![activeUseCase];
                var legSelectionKey = (displayOutfit?.Socks ?? (int)selectedOutfit.Socks, displayOutfit?.Shoes ?? (outdoor ? selectedOutfit.OutdoorShoes : selectedOutfit.IndoorShoes), outdoor);
                // 5415C0 leaves the previous branch visible for an unsupported combination.
                if (visibleLegs is not null && legSelection.Frames(legSelectionKey.Item1, legSelectionKey.Item2) is null)
                {
                    return;
                }

                if (!legChoices.TryGetValue(legSelectionKey, out var choice))
                {
                    choice = (new Appearance(
                        characterFields,
                        selectedOutfit,
                        male,
                        height,
                        slot,
                        overrides,
                        outdoor,
                        editWardrobe: true)
                    {
                        UseCase = colors.UseCase,
                        MosaicAnimation = mosaicAnimation,
                        KeepHiddenMeshes = colors.KeepHiddenMeshes
                    }, []);
                    choice.Colors.SkinLiquid = colors.SkinLiquid;
                    AddLegs(
                        legSelectionKey.Item1,
                        legSelectionKey.Item2,
                        choice.Colors,
                        choice.Meshes);
                    legChoices.Add(legSelectionKey, choice);
                }
                if (visibleLegs is { } previousLegChoice)
                {
                    foreach (var mesh in previousLegChoice.Meshes)
                    {
                        mesh.Hide();
                    }
                }

                for (int part = 7; part <= 9; part++)
                {
                    choice.Colors.RefreshPart(selectedOutfit, part);
                }

                if (choice.Colors.KeepHiddenMeshes)
                {
                    choice.Colors.RefreshMeshVisibility();
                }
                else
                {
                    foreach (var mesh in choice.Meshes)
                    {
                        mesh.Visible = CharacterMeshVisibility.Visible(mesh, true);
                    }
                }

                visibleLegs = choice;
            }

            Action selectSkirt = static () => { };
            Action? selectConversationSkirt = null;
            byte[]? conversationSkirtMotion = null;
            model.SetMeta("encounter_skirt_available", false);
            if (!male && bodyVariant != 0 &&
                (slot is 0 or 3 || slot >= 4 && outfit.SkirtFlag != 0))
            {
                global::System.FormattableString skirtNameFormat = $"A02_{slot:D2}_00_{figure:D2}.xx";
                string skirtName = FormattableString.Invariant(skirtNameFormat);
                string skirtArchive = slot == 0 ? Maker : Clothing;
                if (ReadModelAsset(
                    skirtArchive,
                    skirtName,
                    "jg2p01_",
                    overrides) is { } skirtFile)
                {
                    model.SetMeta("encounter_skirt_available", true);
                    if (displayOutfit?.HideSkirt != true)
                    {
                        var skirt = ParseModelAsset(skirtName, skirtFile, overrides);
                        meshParts.AddRange(CharacterMeshVisibility.Describe(skirt));
                        var branches = SkirtBranches(skirt.Root);
                        int skirtLengthIndex = displayOutfit?.LiftSkirt == true ? MaximumSkirtLength : Math.Min(outfit.SkirtLength, (byte)MaximumSkirtLength);
                        var controlled = branches.SelectMany(
                            branch => branch).ToHashSet(StringComparer.Ordinal);
                        var selectedBranch = branches[skirtLengthIndex];
                        var skirtVisibility = ModelVisibility(
                            skirt,
                            name => selectedBranch.Contains(name),
                            name => !controlled.Contains(name) || selectedBranch.Contains(name));
                        bool conversationSkirt = wardrobe is null && conversationClip.HasValue && encounter is null && branches[MaximumSkirtLength].Count > 0;
                        var buildVisibility = skirtVisibility;
                        if (wardrobe is not null)
                            buildVisibility = ModelVisibility(skirt, controlled.Contains);
                        else if (conversationSkirt)
                            buildVisibility = ModelVisibility(skirt, ConversationSkirtFrame);

                        var meshes = new List<MeshInstance3D>();
                        AddMeshes(
                            model,
                            skirt,
                            skirt.Root,
                            Transform3D.Identity,
                            colors,
                            buildVisibility,
                            rig,
                            skinRig: bodyRig,
                            created: meshes,
                            editableMeshes: meshParts,
                            skinRigidFrames: liveSliders);
                        if (meshes.Count > 0)
                        {
                            FormattableString skirtPhysicsName = $"A02_{slot:D2}_00_01.bps";
                            var carrier = ReadPhysics(skirtArchive, FormattableString.Invariant(skirtPhysicsName), "jg2p01_", overrides);
                            physics.AddAccessoryCarrier(bodyRig, carrier, ignoresLiquidProjectiles: true, isSkirt: true);

                            if (dialoguePoses is not null && encounter is null)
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

                        bool ConversationSkirtFrame(string name)
                        {
                            return selectedBranch.Contains(name) || branches[MaximumSkirtLength].Contains(name);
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
                                bool original = skirtVisibility(mesh.GetMeta(CreatorSourceFrameMetadata).AsString());
                                colors.SetOriginalMeshVisibility(mesh, original);
                                mesh.Visible = CharacterMeshVisibility.Visible(mesh, original);
                            }
                        }
                    }
                }
            }

            bindPalette?.Invoke(
                updatedCardFields =>
            {
                colors.RefreshPalette(updatedCardFields);
                if (characterFields is not null)
                {
                    characterFields = updatedCardFields.ToArray();
                }

                foreach (var choice in legChoices.Values)
                {
                    choice.Colors.RefreshPalette(updatedCardFields);
                }

                foreach (var shadows in model.GetChildren().OfType<CharacterShadows>())
                {
                    shadows.RefreshAppearance();
                }
            });

            bindAppearance?.Invoke(
                appearanceSettings =>
            {
                var previousVisibility = overrides!.Appearance?.MeshVisibility ?? [];
                overrides.WithAppearance(appearanceSettings);
                var currentVisibility = appearanceSettings?.MeshVisibility ?? [];
                if (!previousVisibility.SequenceEqual(currentVisibility))
                {
                    colors.RefreshMeshVisibility();
                    visibleLegs?.Colors.RefreshMeshVisibility();
                    CharacterLighting.ForModel(model)?.Refresh();
                    foreach (var shadows in model.GetChildren().OfType<CharacterShadows>())
                    {
                        shadows.RefreshMeshes();
                    }
                }
            });

            if (wardrobe is not null)
            {
                wardrobeActions = new WardrobeActions(
                    part =>
                {
                    var selectedOutfit = wardrobe![activeUseCase];
                    colors.RefreshPart(selectedOutfit, part);
                    visibleLegs?.Colors.RefreshPart(selectedOutfit, part);
                },
                    SelectLegs,
                    selectSkirt);
            }

            if (!rig.TryGetValue("a01_J_Neck_03", out var head))
            {
                throw new InvalidDataException("Character skeleton is missing its head attachment.");
            }

            int headAttachmentStart = model.GetChildCount();
            float headWidth = Proportion(appearance[OriginalCardFields.HeadSize], MinimumHeadWidth, MaximumHeadWidth);
            float headLength = Proportion(appearance[OriginalCardFields.HeadLength], MinimumHeadLength, MaximumHeadLength);
            float scaledHeadHeight = headWidth * headLength;
            var headScale = new Vector3(headWidth, scaledHeadHeight, headWidth);
            var headBasis = Basis.FromScale(headScale);
            head *= new Transform3D(headBasis, Vector3.Zero);
            global::System.FormattableString faceNameFormat = $"{prefix}_10_{faceSlot:D2}_00.xx";
            string faceName = FormattableString.Invariant(faceNameFormat);
            var faceFile = ReadModelAsset(
                Maker,
                faceName,
                "jg2e01_",
                overrides);
            var face = ParseModelAsset(faceName, faceFile, overrides);
            var faceVisibility = FaceVisibility(face, keepLayers: false);
            string faceMotionName = Path.ChangeExtension(faceName, ".xa");
            byte[]? faceMotion = ReadModelBytes(
                Maker,
                faceMotionName,
                "jg2e01_",
                overrides);
            global::AAReborn.AssetLoading.Assets faceAssets = Assets.Instance;
            string faceEditMotionName = male ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa";
            byte[]? faceEdit = faceAssets.ReadMember(Maker, faceEditMotionName);
            var faceMeshes = conversationClip.HasValue || encounter is not null || bindShape is not null || cardPose is not null ? new List<MeshInstance3D>() : null;
            var faceRenderRig = faceMeshes is not null ? new CharacterRig(model, "FaceRig") : null;
            var creatorFaceMeshes = bindShape is null ? null : faceMeshes;
            var generatedFaceMeshes = faceMeshes ?? creatorFaceMeshes;
            var builtFace = BuildFace(
                model,
                face,
                appearance,
                cardPose?.Face,
                generatedFaceMeshes);
            var faceRig = builtFace.Rig;
            var activeFaceAnimation = builtFace.Animation;
            float editorEyes = MaximumOpenness;
            float editorMouth = 0;
            var initialTongueState = cardPose?.Face ?? new CharacterFaceExpression(
                0,
                MaximumOpenness,
                0,
                MaximumOpenness,
                false);
            var tongue = BuildTongue(
                model,
                prefix,
                faceSlot,
                head,
                colors,
                overrides,
                initialTongueState);
            if (colors.KeepMouthLiquid)
                SetMouthLiquidVisible(model, showMouthLiquid);

            CharacterConversationFace? faceController = null;
            if (faceRenderRig is not null && faceMeshes is not null)
            {
                string eyeDescriptorName = Path.ChangeExtension(faceName, ".eyes");
                var eyeData = ReadModelBytes(
                    Maker,
                    eyeDescriptorName,
                    "jg2e01_",
                    overrides);
                string neckDescriptorName = male ? "s00_00_00_00.neck" : "a00_00_00_00.neck";
                var neckData = ReadModelBytes(
                    Maker,
                    neckDescriptorName,
                    null,
                    overrides);
                CharacterConversationGaze? gaze = null;
                if (eyeData is not null && neckData is not null)
                {
                    var eyeDescriptor = CharacterConversationGaze.ReadEyes(eyeData);
                    var neckDescriptor = CharacterConversationGaze.ReadNeck(neckData);
                    gaze = new CharacterConversationGaze(eyeDescriptor, neckDescriptor);
                }
                var gazeRouting = OriginalGazeRouting.Load(Assets.Instance.ReadMember);
                global::Godot.Node3D faceControllerModel = model;
                global::Godot.Skeleton3D faceSkeleton = faceRenderRig.Skeleton;
                global::Godot.Skeleton3D bodySkeleton = bodyRig.Skeleton;
                global::System.Collections.Generic.IEnumerable<global::Godot.MeshInstance3D> controlledFaceMeshes = faceMeshes;
                global::AAReborn.Characters.Rendering.Shared.CharacterConversationGaze? gazeController = gaze;
                string eyeTargetsName = Path.ChangeExtension(faceName, ".dat");
                byte[]? eyeTargetsBytes = ReadModelBytes(
                    Maker,
                    eyeTargetsName,
                    "jg2e01_",
                    overrides);
                var eyeLookTargets = CharacterConversationGaze.ReadLookTargets(eyeTargetsBytes);
                byte[]? neckTargetsBytes = ReadModelBytes(
                    Maker,
                    "LookTarget_00.dat",
                    null,
                    overrides);
                var neckLookTargets = CharacterConversationGaze.ReadLookTargets(neckTargetsBytes);
                faceController = new(
                    faceControllerModel,
                    faceSkeleton,
                    bodySkeleton,
                    controlledFaceMeshes,
                    gazeController,
                    gazeRouting,
                    eyeLookTargets,
                    neckLookTargets);
                if (tongue is not null)
                {
                    faceController.ApplyTongueWidth = tongue.SetWidth;
                }
                bindGazeTarget?.Invoke(
                    otherCharacterFrameProvider => faceController.OtherCharacterFrame = otherCharacterFrameProvider);
            }

            if (cardPose is { } capturePose)
                faceController?.SelectCardEyes(capturePose.Face);

            var creatorHairParts = new Dictionary<int, CreatorHairPart>();
            var extraHairUpdates = new List<Action<Transform3D>>();
            for (int hairPartIndex = 0; hairPartIndex < HairPartCount; hairPartIndex++)
            {
                SelectHair(hairPartIndex, appearance);
                if (overrides is null)
                    continue;

                var extras = overrides.ExtraHair(hairPartIndex);
                for (int index = 0; index < extras.Count; index++)
                {
                    var extra = extras[index];
                    string rigName = $"HairRig{hairPartIndex}_{extra.Slot}_{extra.Flip}_Extra{index}";
                    var part = BuildHair(
                        hairPartIndex,
                        extra.Slot,
                        extra.Flip,
                        extra.Adjustment,
                        rigName);
                    if (part is not null)
                    {
                        extraHairUpdates.Add(
                            delta => part.Update(extra.Adjustment, delta));
                    }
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

                byte hairSlot = cardFields[OriginalCardFields.Hair0 + hairPartIndex];
                byte hairFlip = cardFields[OriginalCardFields.HairFlip0 + hairPartIndex];
                byte adjustment = cardFields[OriginalCardFields.HairAdjust0 + hairPartIndex];
                string rigName = $"HairRig{hairPartIndex}_{hairSlot}_{hairFlip}";
                var part = BuildHair(
                    hairPartIndex,
                    hairSlot,
                    hairFlip,
                    adjustment,
                    rigName);
                if (part is not null)
                    creatorHairParts[hairPartIndex] = part;
            }

            CreatorHairPart? BuildHair(int hairPartIndex, byte slot, byte flip, byte adjustment, string rigName)
            {
                if (ReadHair(
                    hairPartIndex,
                    slot,
                    flip,
                    overrides) is not { } hair)
                {
                    return null;
                }

                var hairRoot = Attachment(hair.Model, "AS00_N_kami");
                var frames = Frames(hairRoot);
                var hairPose = CharacterAppearanceMotion.AdjustHair(frames, hair.Motion, adjustment);
                var hairRig = hair.Physics is not null || liveSliders
                    ? new CharacterRig(model, rigName)
                    {
                        UseAnimatedGravity = true
                    }
                    : null;
                var hairMeshes = new List<MeshInstance3D>();
                var hairVisibility = ModelVisibility(
                    hair.Model,
                    name => name.StartsWith("A00_O_kami", StringComparison.Ordinal));
                AddMeshes(
                    model,
                    hair.Model,
                    hairRoot,
                    head,
                    colors,
                    hairVisibility,
                    pose: hairPose,
                    skinRig: hairRig,
                    created: hairMeshes,
                    skinRigidFrames: liveSliders);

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

                var part = new CreatorHairPart(
                    hairMeshes,
                    hairRig,
                    hair.Physics,
                    UpdateHairPose);
                foreach (var mesh in part.Meshes)
                {
                    mesh.Show();
                }
                if (part.Rig is not null)
                    physics.AddAccessoryCarrier(part.Rig, part.Physics, ignoresLiquidProjectiles: male || hairPartIndex == FrontHairPartIndex);

                return part;
            }
            var creatorGlasses = new Dictionary<byte, List<MeshInstance3D>>();
            SelectGlasses(appearance[OriginalCardFields.Glasses], Transform3D.Identity);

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
                {
                    return;
                }
                global::System.FormattableString glassesNameFormat = $"AS00_3{slot - 1}_00_00.xx";
                string glassesName = FormattableString.Invariant(glassesNameFormat);
                if (ReadModelAsset(
                    Maker,
                    glassesName,
                    "jg2e01_",
                    overrides) is { } glassesFile)
                {
                    var glasses = ParseModelAsset(glassesName, glassesFile, overrides);
                    global::Godot.Node3D glassesMeshParent = model;
                    global::AAReborn.Formats.Original.Models.XxModel glassesModel = glasses;
                    global::AAReborn.Formats.Original.Models.XxFrame glassesFrameRoot = Attachment(glasses, GlassesAnchorName);
                    var meshes = new List<MeshInstance3D>();
                    var glassesVisibility = ModelVisibility(
                        glasses,
                        name => name.Contains("_O_", StringComparison.Ordinal));
                    AddMeshes(
                        glassesMeshParent,
                        glassesModel,
                        glassesFrameRoot,
                        glassesAnchor,
                        colors,
                        glassesVisibility,
                        created: meshes);
                    creatorGlasses.Add(slot, meshes);
                    var offset = UpdateGlassesOffset(meshes);
                    foreach (var mesh in meshes)
                    {
                        mesh.Transform = delta * offset;
                        mesh.Show();
                    }
                }
            }

            Transform3D UpdateGlassesOffset(List<MeshInstance3D> meshes)
            {
                if (!liveSliders || faceRenderRig is null)
                    return Transform3D.Identity;

                int anchor = faceRenderRig.Find(GlassesAnchorName);
                var offset = faceRenderRig.Skeleton.GetBoneGlobalRest(anchor) * faceRig[GlassesAnchorName].AffineInverse();
                foreach (var mesh in meshes)
                {
                    mesh.SetMeta(CreatorGlassesOffsetMetadata, offset);
                }

                return offset;
            }
            if (!model.GetChildren().Any(
                modelChild => modelChild is MeshInstance3D))
            {
                throw new InvalidDataException("No drawable character meshes were found.");
            }

            CharacterConversationAnimation? editorAnimation = null;
            if (bindShape is not null && poseBytes is not null)
            {
                var headAttachments = model.GetChildren()
                    .Skip(headAttachmentStart)
                    .OfType<Node3D>()
                    .ToArray();
                Func<Dictionary<string, Transform3D>, Dictionary<string, Transform3D>> mapEditorFrames = samples =>
                {
                    if (!male && figure < FigureCount)
                    {
                        ApplyChestSize(
                            skeleton.Root,
                            samples,
                            figure,
                            chest);
                    }
                    var frames = FrameTransforms(skeleton.Root, Transform3D.Identity, pose: samples);
                    ApplyWaist(
                        frames,
                        male,
                        figure,
                        waist);

                    return frames;
                };
                Func<Dictionary<string, Transform3D>, Dictionary<string, Transform3D>, double, bool>? constraints = faceController is null ? null : faceController.ConstrainNeck;
                editorAnimation = CharacterConversationAnimation.Create(
                    model,
                    bodyRig.Skeleton,
                    headAttachments,
                    rig["a01_J_Neck_03"],
                    poseBytes,
                    initialClip,
                    mapEditorFrames,
                    physics,
                    constraints: constraints,
                    editorAnimation: true);
                faceController?.SetEditorCameraTracking(false);
                bindFaceAnimation?.Invoke(
                    (eyes, mouth, delta) =>
                    {
                        editorEyes = eyes;
                        editorMouth = mouth;
                        faceController?.ApplyEditorExpression(
                            eyes,
                            mouth,
                            activeFaceAnimation,
                            delta);
                        tongue?.Apply(mouth);
                    });
            }
            else if (encounter is { } animated)
            {
                global::System.Action<global::Godot.Skeleton3D, global::Godot.Node3D[], global::Godot.Transform3D> bindEncounterRig = animated.Bind;
                global::Godot.Skeleton3D encounterSkeleton = bodyRig.Skeleton;
                global::Godot.Node3D[] encounterHeadAttachments = model.GetChildren()
                    .Skip(headAttachmentStart)
                    .OfType<Node3D>()
                    .ToArray();
                bindEncounterRig(encounterSkeleton, encounterHeadAttachments,
                    rig["a01_J_Neck_03"]);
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
                    Func<Dictionary<string, Transform3D>, Dictionary<string, Transform3D>> mapFrames = samples =>
                    {
                        if (!male && figure < FigureCount)
                        {
                            ApplyChestSize(
                                skeleton.Root,
                                samples,
                                figure,
                                chest);
                        }

                        var frames = FrameTransforms(skeleton.Root, Transform3D.Identity, pose: samples);
                        ApplyWaist(
                            frames,
                            male,
                            figure,
                            waist);

                        return frames;
                    };
                    Func<Dictionary<string, Transform3D>, Dictionary<string, Transform3D>, double, bool>? constraints = faceController is null ? null : faceController.ConstrainNeck;
                    bodyAnimation = CharacterConversationAnimation.Create(
                        model,
                        bodyRig.Skeleton,
                        headAttachments,
                        rig["a01_J_Neck_03"],
                        dialoguePoses,
                        initialClip,
                        mapFrames,
                        physics,
                        constraints: constraints);
                    if (conversationSkirtMotion is not null)
                        bodyAnimation.BindSkirtAnimation(conversationSkirtMotion);

                    if (!male)
                        AttachConversationCondomPackage(bodyAnimation, bodyRig, colors);
                }
                byte[] faceCard = appearance.ToArray();
                CharacterFaceExpression? activeFace = null;
                var eyeTransition = new CharacterExpressionTransition();
                var mouthTransition = new CharacterExpressionTransition();
                var browTransition = new CharacterExpressionTransition();
                double faceClock = 0;
                bindFaceAnimation?.Invoke(
                    (eyes, mouth, delta) =>
                {
                    faceClock += Math.Max(0, delta) * MillisecondsPerSecond;
                    float mouthSample = activeFace?.TimedMouthStart is { } timedMouthStart && encounter is { } faceMotion
                        ? timedMouthStart + faceMotion.RelativeMotionFrame() % CharacterFaceAnimation.TimedMouthCycleFrames : mouth;
                    var controller = faceController;
                    if (controller is not null)
                    {
                        float eyeProgress = eyeTransition.Sample(faceClock).Progress;
                        float mouthProgress = mouthTransition.Sample(faceClock).Progress;
                        float browProgress = browTransition.Sample(faceClock).Progress;
                        controller.Apply(
                            eyes,
                            mouthSample,
                            delta,
                            activeFaceAnimation,
                            eyeProgress,
                            mouthProgress,
                            browProgress);
                    }
                    tongue?.Apply(mouthSample);
                });
                var variants = new Dictionary<CharacterFaceExpression,
                    (Dictionary<StringName, Mesh> Meshes, CharacterFaceAnimation? Animation)>();
                var variantOrder = new Queue<CharacterFaceExpression>();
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

                    if (faceExpression is not { } expression)
                    {
                        return;
                    }

                    if (expression == activeFace)
                    {
                        faceController?.Select(expression);

                        return;
                    }
                    eyeTransition.Select(expression.Eyes, faceClock);
                    mouthTransition.Select(expression.Mouth, faceClock);
                    browTransition.Select(expression.Brow, faceClock);
                    // Non-morph effects must not multiply the cached mesh variants.
                    var shape = new CharacterFaceExpression(
                        expression.Eyes,
                        expression.EyeOpenness,
                        expression.Mouth,
                        expression.MouthOpenness,
                        false)
                    {
                        Brow = expression.Brow,
                        MouthMinimum = expression.MouthMinimum,
                        TimedMouthStart = expression.TimedMouthStart,
                        PreviousEyes = eyeTransition.Sample(faceClock).PreviousExpressionIndex,
                        PreviousMouth = mouthTransition.Sample(faceClock).PreviousExpressionIndex,
                        PreviousBrow = browTransition.Sample(faceClock).PreviousExpressionIndex,
                    };
                    if (!variants.TryGetValue(shape, out var variant))
                    {
                        var temporary = new Node3D();
                        try
                        {
                            var generated = new List<MeshInstance3D>();
                            var variantSource = ParseModelAsset(faceName, faceFile, overrides);
                            var variantRig = new CharacterRig(temporary, "FaceRig");
                            var builtVariant = BuildFace(
                                temporary,
                                variantSource,
                                faceCard,
                                shape,
                                generated,
                                variantRig);
                            variant = (generated.ToDictionary(
                                mesh => mesh.Name,
                                mesh => mesh.Mesh), builtVariant.Animation);
                            variants.Add(shape, variant);
                            variantOrder.Enqueue(shape);
                            if (variantOrder.Count > FaceVariantCacheLimit)
                            {
                                global::System.Collections.Generic.Dictionary<global::AAReborn.Characters.Rendering.Shared.CharacterFaceExpression, (global::System.Collections.Generic.Dictionary<global::Godot.StringName, global::Godot.Mesh> Meshes, global::AAReborn.Characters.Rendering.Shared.CharacterFaceAnimation? Animation)> faceVariants = variants;
                                global::AAReborn.Characters.Rendering.Shared.CharacterFaceExpression oldestFaceShape = variantOrder.Dequeue();
                                faceVariants.Remove(oldestFaceShape);
                            }
                        }
                        finally
                        {
                            temporary.Free();
                        }
                    }
                    foreach (var mesh in faceMeshes)
                    {
                        if (variant.Meshes.TryGetValue(mesh.Name, out var replacement))
                        {
                            mesh.Mesh = replacement;
                        }
                    }

                    activeFaceAnimation = variant.Animation;
                    activeFaceAnimation?.Retarget(faceMeshes);
                    activeFaceAnimation?.Apply(MaximumOpenness, 0);
                    faceController?.Select(expression);
                    tongue?.Select(expression);
                    activeFace = expression;
                };
                // Before the first spoken line (notably while choosing an
                // interruption), use the personality's original resting face.
                if (conversationClip is < 0 && ConversationRestingFace(personality) is { } restingFace)
                {
                    changeConversationPose(NoConversationClip, restingFace);
                }
            }
            else if (bindShape is null && cardPose is null && wardrobeActions is { } actions && editable)
            {
                var headAttachments = model.GetChildren()
                    .Skip(headAttachmentStart)
                    .OfType<Node3D>()
                    .ToArray();
                wardrobeActions = actions with
                {
                    UpdatePose = WardrobePose.Create(
                        model,
                        bodyRig.Skeleton,
                        physics,
                        headAttachments,
                        rig["a01_J_Neck_03"],
                        ReadPreviewRig,
                        male,
                        initialClip,
                        editingClip)
                };
            }
            Action<AauSliderValue[]>? updateAauSliders = null;
            if (bindShape is not null)
            {
                byte[] currentShape = appearance.ToArray();
                var faceTargets = creatorFaceMeshes!.ToDictionary(
                    faceMesh => faceMesh.Name.ToString());
                var bodyTargets = model.GetChildren()
                    .OfType<MeshInstance3D>()
                    .Where(
                        bodyMesh => Frames(bodyModel.Root).Any(
                            bodyFrame => bodyFrame.Name == bodyMesh.Name.ToString()))
                    .ToDictionary(
                        bodyMesh => bodyMesh.Name.ToString());
                var headBase = head;
                var creatorHeadDelta = Transform3D.Identity;
                updateAauSliders = UpdateAauSliders;
                bindShape(
                    updatedCardFields =>
                {
                    var changes = new OriginalCardFields.Changes(currentShape, updatedCardFields);
                    if (changes.FaceLayers)
                    {
                        colors.RefreshFaceLayers(updatedCardFields);
                        foreach (var mesh in faceTargets.Values)
                        {
                            string name = mesh.GetMeta(CreatorSourceFrameMetadata).AsString();
                            if (CreatorFaceLayer(name, prefix))
                            {
                                mesh.Visible = faceVisibility(name);
                            }
                        }
                    }
                    if (changes.Glasses && !changes.Head)
                    {
                        SelectGlasses(updatedCardFields[OriginalCardFields.Glasses], creatorHeadDelta);
                    }
                    if (changes.Face)
                    {
                        RebuildEditorFace(updatedCardFields);
                    }
                    if (!male && (changes.ChestSize || changes.BodyDetailSize))
                    {
                        var updated = ParseModelAsset(bodyName, body, overrides);
                        if (figure < FigureCount)
                        {
                            string suffix = BodyFigureSuffix(figure);
                            int figureSlot = bodyVariant == 0 ? 5 : slot;
                            global::AAReborn.Formats.Original.Models.XxModel updatedBaseFigureModel = updated;
                            byte[]? updatedBodyFigureCarrierBytes = ReadBodyFigure(figureSlot, suffix, bodyVariant, overrides);
                            updated = CharacterFigure.Apply(updatedBaseFigureModel, updatedBodyFigureCarrierBytes, overrides);
                            global::AAReborn.Formats.Original.Models.XxModel updatedChestSurfaceModel = updated;
                            byte[]? updatedSmallChestSurfaceBytes = null;
                            if (updatedCardFields[OriginalCardFields.ChestSize] <= SizeMidpoint)
                            {
                                string smallSuffix = suffix + "_S";
                                updatedSmallChestSurfaceBytes = ReadBodyFigure(figureSlot, smallSuffix, bodyVariant, overrides);
                            }
                            int updatedChestFigureSlot = figureSlot;
                            string updatedLargeChestSuffix = suffix + "_D";
                            byte[]? updatedLargeChestSurfaceBytes = ReadBodyFigure(updatedChestFigureSlot, updatedLargeChestSuffix, bodyVariant, overrides);
                            CharacterFigure.ApplyChestSurface(
                                updatedChestSurfaceModel,
                                updatedSmallChestSurfaceBytes,
                                updatedLargeChestSurfaceBytes,
                                updatedCardFields[OriginalCardFields.ChestSize]);
                        }
                        if (slot == 5 || bodyVariant is 0 or 2 or 4)
                        {
                            ApplyBodyDetailUv(updated, updatedCardFields[OriginalCardFields.AreolaSize]);
                        }

                        using var temporary = new Node3D();
                        AddMeshes(
                            temporary,
                            updated,
                            updated.Root,
                            Transform3D.Identity,
                            colors,
                            bodyTargets.ContainsKey,
                            rig,
                            skinRig: bodyRig,
                            materialSources: bodyTargets,
                            skinRigidFrames: liveSliders);
                        ReplaceCreatorMeshes(temporary, bodyTargets);
                        temporary.Free();
                    }
                    bool rigChanged = changes.Head || changes.Waist || changes.ChestSize || changes.Hair || changes.HairParts;
                    if (rigChanged)
                    {
                        chest = updatedCardFields[OriginalCardFields.ChestSize];
                        waist = updatedCardFields[OriginalCardFields.Waist];
                        float width = Proportion(updatedCardFields[OriginalCardFields.HeadSize], MinimumHeadWidth, MaximumHeadWidth);
                        float headLengthScale = Proportion(updatedCardFields[OriginalCardFields.HeadLength], MinimumHeadLength, MaximumHeadLength);
                        var neck = rig["a01_J_Neck_03"];
                        float scaledHeight = width * headLengthScale;
                        var scale = new Vector3(width, scaledHeight, width);
                        var basis = Basis.FromScale(scale);
                        var newHead = neck * new Transform3D(basis, Vector3.Zero);
                        var delta = newHead * headBase.AffineInverse();
                        creatorHeadDelta = delta;
                        physics.RebuildForPose(
                            () =>
                        {
                            if (changes.Waist || changes.ChestSize)
                            {
                                global::Godot.Skeleton3D updatedBodySkeleton = bodyRig.Skeleton;
                                int previewClipIndex = model.GetMeta("preview_clip").AsInt32();
                                global::System.Collections.Generic.IReadOnlyDictionary<string, global::Godot.Transform3D> updatedBodyFrames = ReadPreviewRig(previewClipIndex);
                                CharacterRig.ApplyModelPose(updatedBodySkeleton, updatedBodyFrames);
                            }

                            foreach (var mesh in model.GetChildren().Skip(headAttachmentStart).OfType<MeshInstance3D>().Where(
                                attachmentMesh => attachmentMesh.Skin is null))
                            {
                                mesh.Transform = delta;
                            }

                            if (changes.HairParts)
                            {
                                for (int hairPartIndex = 0; hairPartIndex < HairPartCount; hairPartIndex++)
                                {
                                    if (changes.HairPart(hairPartIndex))
                                    {
                                        SelectHair(hairPartIndex, updatedCardFields);
                                    }
                                }
                            }
                            if (changes.Glasses)
                            {
                                SelectGlasses(updatedCardFields[OriginalCardFields.Glasses], delta);
                            }
                            foreach (var (hairPartIndex, part) in creatorHairParts)
                            {
                                byte adjustment = updatedCardFields[OriginalCardFields.HairAdjust0 + hairPartIndex];
                                part.Update(adjustment, delta);
                            }
                            foreach (var update in extraHairUpdates)
                            {
                                update(delta);
                            }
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
                        var rest = Frames(skeleton.Root).GroupBy(
                            skeletonFrame => skeletonFrame.Name).ToDictionary(
                                frameGroup => frameGroup.Key,
                                frameGroup => frameGroup.First().Transform);
                        bool clothed = previewOutfit is not { BodyVariant: 0 } && slot != NakedFemaleOutfitSlot;
                        var chestFields = updatedCardFields.AsSpan(OriginalCardFields.ChestSize, ChestFieldBytes);
                        var fit = new CharacterChestFit(rest, figure, clothed, chestFields);
                        string presetName = $"A00_00_00_{updatedCardFields[OriginalCardFields.ChestSoftness]:D2}.tty";
                        byte[]? preset = ReadModelBytes(Maker, presetName, null, overrides);
                        chestPhysics = CharacterChestPhysics.Create(bodyRig.Skeleton, preset, figure, chest, clothed, fit);
                        if (chestPhysics is not null)
                            model.AddChild(chestPhysics);
                    }
                    // The preview refresh reapplies the authored rig before the next physics tick.
                    if (rigChanged || changes.Face || changes.Glasses || !male && changes.ChestFit)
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
                    var updatedFace = BuildFace(
                        temporary,
                        faceModel,
                        cardFields,
                        null,
                        null,
                        temporaryRig,
                        materialSources: faceTargets);
                    var meshes = temporary.GetChildren().OfType<MeshInstance3D>().ToDictionary(
                        mesh => mesh.Name,
                        mesh => mesh.Mesh);
                    foreach (var mesh in creatorFaceMeshes!)
                    {
                        if (meshes.TryGetValue(mesh.Name, out var replacement))
                        {
                            mesh.Mesh = replacement;
                        }
                    }
                    if (faceRenderRig is not null)
                    {
                        UpdateCreatorRest(faceRenderRig.Skeleton, updatedFace.Rig);
                    }
                    activeFaceAnimation = updatedFace.Animation;
                    activeFaceAnimation?.Retarget(creatorFaceMeshes);
                    faceController?.ApplyEditorExpression(
                        editorEyes,
                        editorMouth,
                        activeFaceAnimation,
                        0);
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
                    bool rigChanged = overrides!.UpdateLiveSliders(records);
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
                            editorAnimation.RefreshPose(resetPoses: rigChanged);
                            return;
                        }

                        var attachments = model.GetChildren().Skip(headAttachmentStart).OfType<Node3D>().ToArray();
                        int headBone = bodyRig.Find("a01_J_Neck_03");
                        var delta = bodyRig.Skeleton.GetBoneGlobalPose(headBone) * rig["a01_J_Neck_03"].AffineInverse();
                        MoveHead(attachments, delta * creatorHeadDelta, resetPoses: rigChanged);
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

            return new BuildResult(
                model,
                wardrobeActions,
                changeConversationPose)
            {
                MeshParts = CharacterMeshVisibility.Capture(meshParts, model),
                ChangeUseCase = bindShape is null || wardrobe is null ? null : ChangeUseCase,
                EditorAnimation = editorAnimation,
                SetEditorLookAtCamera = editorAnimation is null || faceController is null ? null : faceController.SetEditorCameraTracking,
                UpdateCardGaze = cardPose is null || faceController is null ? null : faceController.ApplyEyeGaze,
                UpdateAauSliders = updateAauSliders,
                UpdateEyeTextures = bindShape is null ? null : UpdateEyeTextures
            };

            void UpdateEyeTextures(RosterMember updated)
            {
                byte[] native = updated.NativeCard!;
                overrides!.ApplyEyeEdits(updated.EditedAauEyes);
                colors.RefreshEyeTextures(native.AsSpan(RosterCard.PreviewLength(native)));
            }

            bool ChangeUseCase(int requestedUseCase)
            {
                var requested = wardrobe![requestedUseCase];
                if (requested.Style != originalOutfitSlot || requested.SkirtFlag != originalSkirtFlag)
                {
                    return false;
                }

                activeUseCase = requestedUseCase;
                colors.UseCase = (WardrobeSlot)requestedUseCase;
                foreach (var choice in legChoices.Values)
                {
                    choice.Colors.UseCase = colors.UseCase;
                }
                SelectLegs(outdoorShoes);
                selectSkirt();
                for (int part = 0; part < WardrobeOutfit.PaletteColorCount; part++)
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
                bool showEffects = conversationClip.HasValue || encounter is not null;
                string lipFrame = prefix + "_O_kutibil";

                return ModelVisibility(
                    source,
                    StockFaceVisible,
                    ReplacementFaceVisible);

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
                    {
                        return showEffects;
                    }
                    if (name == lipFrame)
                    {
                        return FaceFrame(name, prefix, colors);
                    }

                    return keepLayers || !CreatorFaceLayer(name, prefix) || FaceFrame(name, prefix, colors);
                }
            }

            FaceBuild BuildFace(
                Node3D meshParent,
                XxModel faceModel,
                ReadOnlySpan<byte> cardFields,
                CharacterFaceExpression? expression,
                List<MeshInstance3D>? created,
                CharacterRig? temporaryRig = null,
                IReadOnlyDictionary<string, MeshInstance3D>? materialSources = null)
            {
                global::AAReborn.Formats.Original.Models.XxModel attachmentModel = faceModel;
                string faceAttachmentName = prefix + "_N_kao";
                var root = Attachment(attachmentModel, faceAttachmentName);
                CharacterFaceAnimation? animation = null;
                if (conversationClip.HasValue || encounter is not null || bindShape is not null)
                {
                    var animationFrames = Frames(root);
                    int browStyle = cardFields[OriginalCardFields.Eyebrow];
                    var initialExpression = expression ?? new CharacterFaceExpression(
                        0,
                        MaximumOpenness,
                        0,
                        bindShape is null ? 0 : MaximumOpenness,
                        false);
                    animation = CharacterAppearanceMotion.ReadFaceAnimation(
                        animationFrames,
                        faceMotion,
                        browStyle,
                        initialExpression);
                }
                var appearanceFrames = Frames(root);
                var facePose = CharacterAppearanceMotion.ApplyFace(
                    appearanceFrames,
                    faceMotion,
                    faceEdit,
                    cardFields,
                    expression);
                var blink = facePose.Blink;
                var brow = facePose.ClosedBrow;
                Dictionary<string, Transform3D>? closedPose = brow is { } closedBrow
                    ? new(facePose.Pose, StringComparer.Ordinal)
                    {
                        [CharacterAppearanceMotion.BrowBone] = closedBrow
                    } : null;

                global::Godot.Node3D faceMeshParent = meshParent;
                global::AAReborn.Formats.Original.Models.XxModel faceMeshSource = faceModel;
                global::AAReborn.Formats.Original.Models.XxFrame faceFrameRoot = root;
                global::Godot.Transform3D faceOriginTransform = head;
                global::AAReborn.Characters.Rendering.CharacterModel.Appearance faceAppearance = colors;
                var isFaceFrameVisible = FaceVisibility(faceModel, keepLayers: bindShape is not null);
                global::System.Collections.Generic.IReadOnlyDictionary<string, global::Godot.Transform3D> faceLocalPose = facePose.Pose;
                global::AAReborn.Characters.Rendering.Shared.CharacterRig? faceSkinRig = temporaryRig ?? faceRenderRig;
                var rig = AddMeshes(
                    faceMeshParent,
                    faceMeshSource,
                    faceFrameRoot,
                    faceOriginTransform,
                    faceAppearance,
                    isFaceFrameVisible,
                    pose: faceLocalPose,
                    skinRig: faceSkinRig,
                    blink: blink,
                    closedPose: closedPose,
                    created: created,
                    faceAnimation: animation,
                    materialSources: materialSources,
                    skinRigidFrames: bindShape is not null || cardPose is not null);

                if (bindShape is not null)
                {
                    foreach (var mesh in meshParent.GetChildren().OfType<MeshInstance3D>())
                    {
                        string name = mesh.GetMeta(CreatorSourceFrameMetadata).AsString();
                        if (CreatorFaceLayer(name, prefix))
                        {
                            mesh.Visible = faceVisibility(name);
                        }
                    }
                }

                return new FaceBuild(rig, animation, facePose.ClosedBrow);
            }
        }
        catch
        {
            model.Free();
            throw;
        }
    }

    internal static void MoveHead(Node3D[] attachments, Transform3D headDelta, bool resetPoses = true)
    {
        foreach (var attachment in attachments)
        {
            if (attachment is Skeleton3D hair)
            {
                if (resetPoses)
                {
                    hair.ResetBonePoses();
                }

                for (int bone = 0; bone < hair.GetBoneCount(); bone++)
                {
                    if (hair.GetBoneParent(bone) < 0)
                    {
                        global::Godot.Skeleton3D hairSkeleton = hair;
                        int rootBoneIndex = bone;
                        global::Godot.Transform3D adjustedRootPose = headDelta * hair.GetBoneRest(bone);
                        hairSkeleton.SetBonePose(rootBoneIndex, adjustedRootPose);
                    }
                }
            }
            else if (attachment is MeshInstance3D { Skin: null } or CharacterTongue)
            {
                attachment.Transform = attachment.HasMeta(CreatorGlassesOffsetMetadata)
                    ? headDelta * attachment.GetMeta(CreatorGlassesOffsetMetadata).AsTransform3D()
                    : headDelta;
            }
        }
    }

    private static void ApplyChestSize(
        XxFrame skeleton,
        Dictionary<string, Transform3D> pose,
        int figure,
        int chestSize)
    {
        var frames = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
        foreach (var frame in Frames(skeleton))
        {
            frames.TryAdd(frame.Name, frame.Transform);
        }

        // The dressed rig interpolates the TTY endpoints on either side of the neutral setting.
        string suffix = figure switch
        {
            0 => "s",
            1 => "",
            2 => "d",
            _ => ""
        };
        bool upperHalf = chestSize > SizeMidpoint;
        float endpointBlendWeight = (Math.Min(chestSize, MaximumSize) - (upperHalf ? SizeMidpoint : 0)) * HalfSizeReciprocal;
        foreach (char side in "LR")
        {
            string endpoint = $"AP_N_mune{side}";
            string primaryChestBoneName = $"a01_J_Mune{side}_01";
            Blend(
                primaryChestBoneName,
                endpoint,
                "01",
                suffix);
            string secondaryChestBoneName = $"a01_J_Mune{side}_02";
            Blend(
                secondaryChestBoneName,
                endpoint,
                "02",
                "s");
            string nippleBoneName = $"a01_J_Chiku{side}_01";
            string nippleEndpointPrefix = endpoint + "T";
            Blend(
                nippleBoneName,
                nippleEndpointPrefix,
                "01",
                "s");
        }

        void Blend(
            string bone,
            string endpoint,
            string segment,
            string upperSuffix)
        {
            string middle = $"{endpoint}B_{segment}{suffix}";
            string low = upperHalf ? middle : $"{endpoint}_S_{segment}{suffix}";
            string high = upperHalf ? $"{endpoint}B_D_{segment}{upperSuffix}" : middle;
            if (frames.TryGetValue(low, out var from) && frames.TryGetValue(high, out var to))
            {
                pose[bone] = from.InterpolateWith(to, endpointBlendWeight);
            }
        }
    }

    private static BpsModel? ReadPhysics(
        string pack,
        string name,
        string? registry,
        CardModelOverrides? overrides)
    {
        if (ReadModelBytes(
            pack,
            name,
            registry,
            overrides) is not { } physicsBytes)
        {
            return null;
        }

        try
        {
            return BpsModel.Read(physicsBytes);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            string physicsLoadWarning = $"Could not load character physics '{name}'. {error.Message}";
            GD.PushWarning(physicsLoadWarning);

            return null;
        }
    }

    private static byte[]? ReadBodyFigure(int slot, string suffix, int bodyVariant, CardModelOverrides? overrides)
    {
        var assets = Assets.Instance;
        if (slot == 5)
        {
            string bodyFigureCarrierName = $"A00_00_O_body{suffix}.sviex";

            return ReadModelBytes("jg2e04_00_00", bodyFigureCarrierName, null, overrides);
        }

        if (slot is >= 0 and <= 3)
        {
            string[] stems = ["sailor", "huku", "mizugi", "suit"];

            global::System.FormattableString outfitFigureNameFormat = $"A00_{bodyVariant:00}_O_{stems[slot]}{suffix}.sviex";
            string outfitFigureCarrierName = FormattableString.Invariant(outfitFigureNameFormat);

            return ReadModelBytes("jg2p04_00_00", outfitFigureCarrierName, null, overrides);
        }

        const string table = "jg2p_00_00_00_00.lst";
        foreach (string pack in assets.MemberPacks("jg2p04_", table))
        {
            if (pack == "jg2p04_00_00" || assets.ReadMember(pack, table) is not { } registryBytes)
            {
                continue;
            }

            foreach (string model in OriginalWardrobeCatalog.CarrierModels(registryBytes, slot))
            {
                string carrierName = FormattableString.Invariant($"A00_{bodyVariant:00}_O_{model}{suffix}.sviex");
                if (ReadModelBytes(pack, carrierName, null, overrides) is { } carrier)
                    return carrier;
            }
        }

        return null;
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
        global::AAReborn.AssetLoading.Assets lowerEndpointAssets = Assets.Instance;
        string lowerUvCarrierName = small ? "A00_O_tikubi00S_uv.sviex" : normal;
        var from = lowerEndpointAssets.ReadMember(archive, lowerUvCarrierName);
        global::AAReborn.AssetLoading.Assets upperEndpointAssets = Assets.Instance;
        string upperUvCarrierName = small ? normal : "A00_O_tikubi00D_uv.sviex";
        var to = upperEndpointAssets.ReadMember(archive, upperUvCarrierName);
        global::AAReborn.Formats.Original.Models.XxModel uvTargetModel = model;
        byte[]? lowerUvCarrierBytes = from;
        byte[]? upperUvCarrierBytes = to;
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
        CharacterFigure.ApplyChestSurface(
            uvTargetModel,
            lowerUvCarrierBytes,
            upperUvCarrierBytes,
            halfRangeSize,
            blendNormals: false);
    }

    private static CharacterFaceExpression? ConversationRestingFace(OriginalPersonality? personality)
    {
        if (personality?.Face is not { } face)
            return null;

        return new(face.Eyes, face.EyeOpenness, face.Mouth, face.MouthOpenness, false)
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

    internal static void ApplyWaist(
        Dictionary<string, Transform3D> frames,
        bool male,
        int figure,
        int waistSize)
    {
        const string bone = "a01_J_Spin_010";
        if (male || figure is < 0 or >= FigureCount || !frames.TryGetValue(bone, out var frame))
        {
            return;
        }

        float[] lowX = [0.85f, 0.80f, 0.75f], highX = [1.20f, 1.18f, 1.10f];
        byte clampedWidthSize = (byte)Math.Clamp(waistSize, 0, MaximumSize);
        float waistWidthScale = Proportion(clampedWidthSize, lowX[figure], highX[figure]);
        byte clampedDepthSize = (byte)Math.Clamp(waistSize, 0, MaximumSize);
        float maximumDepthScale = figure == 0 ? SlimWaistDepthMaximum : 1f;
        float waistDepthScale = Proportion(clampedDepthSize, WaistDepthMinimum, maximumDepthScale);
        var scale = new Vector3(waistWidthScale, 1,
            waistDepthScale);
        var basis = Basis.FromScale(scale);
        frames[bone] = frame * new Transform3D(basis, Vector3.Zero);
    }

    private static void AttachConversationCondomPackage(CharacterConversationAnimation animation, CharacterRig bodyRig, Appearance colors)
    {
        const string handFrame = "null_handR";
        const string packageFrame = "null_gomMidou";
        const string modelName = "item_00_00_00.xx";
        const string motionName = "HIK00_00_01_00.xa";
        if (bodyRig.Find(handFrame) < 0 ||
            Assets.Instance.ReadMember(Clothing, modelName) is not { } modelBytes ||
            Assets.Instance.ReadMember(Clothing, motionName) is not { } motionBytes)
            return;

        var source = Assets.Instance.ReadModel(modelBytes, modelName: modelName);
        if (Frames(source.Root).FirstOrDefault(frame => frame.Name == packageFrame) is not { } frame)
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
        AddMeshes(package, source, frame, Transform3D.Identity, colors, _ => true);
        mount.AddChild(package);
        bodyRig.Skeleton.AddChild(mount);
        animation.BindCondomPackage(package, frame.Name, CharacterAppearanceMotion.ReadBoneAnimation([frame], motionBytes));
    }

    private static Dictionary<string, Transform3D> FrameTransforms(
        XxFrame root,
        Transform3D origin,
        IReadOnlyDictionary<string, Transform3D>? shared = null,
        IReadOnlyDictionary<string, Transform3D>? pose = null)
    {
        var frames = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
        Register(root, origin, true);

        return frames;

        void Register(XxFrame frame, Transform3D parentTransform, bool isRoot)
        {
            var local = pose is not null && pose.TryGetValue(frame.Name, out var animated) ? animated : AauSliderTransform.ForFrame(frame)?.Transform ?? frame.Transform;
            var transform = shared is not null && shared.TryGetValue(frame.Name, out var sharedFrameTransform)
                ? sharedFrameTransform : isRoot && !frame.AauTransformParent ? parentTransform : parentTransform * local;
            frames.TryAdd(frame.Name, transform);
            foreach (var childFrame in frame.Children)
            {
                bool originalRoot = isRoot && frame.AauTransformParent;
                Register(childFrame, transform, originalRoot);
            }
        }
    }

    private readonly record struct SurfaceShadowMaterialKey(Color Color, float Facing, float Blur, bool Receiver);

    private static Func<string, bool> ModelVisibility(XxModel source, Func<string, bool> stock, Func<string, bool>? replacement = null)
    {
        Dictionary<string, bool>? authored = null;
        foreach (var frame in Frames(source.Root))
        {
            if ((source.IsReplacement || frame.IsObjectReplacement) && frame.Surfaces.Length != 0)
            {
                (authored ??= new(StringComparer.Ordinal)).TryAdd(frame.Name, !frame.Hidden);
            }
        }

        if (authored is null)
        {
            return stock;
        }

        return name => authored.TryGetValue(name, out bool visible) ? visible && (replacement?.Invoke(name) ?? true) : stock(name);
    }

    private static Dictionary<string, Transform3D> AddMeshes(
        Node3D model,
        XxModel sourceModel,
        XxFrame rootFrame,
        Transform3D origin,
        Appearance appearance,
        Func<string, bool> visible,
        IReadOnlyDictionary<string, Transform3D>? shared = null,
        IReadOnlyDictionary<string, Transform3D>? pose = null,
        CharacterRig? skinRig = null,
        IReadOnlyDictionary<string, XxVertex[]>? blink = null,
        IReadOnlyDictionary<string, Transform3D>? closedPose = null,
        List<MeshInstance3D>? created = null,
        CharacterFaceAnimation? faceAnimation = null,
        IReadOnlyDictionary<string, MeshInstance3D>? materialSources = null,
        IReadOnlySet<string>? hiddenMaterials = null,
        IReadOnlyList<CharacterMeshPart>? editableMeshes = null,
        bool skinRigidFrames = false)
    {
        var frames = FrameTransforms(
            rootFrame,
            origin,
            shared,
            pose);
        var closedFrames = closedPose is null ? null : FrameTransforms(
            rootFrame,
            origin,
            shared,
            closedPose);
        skinRig?.AddFrames(rootFrame, frames, origin);
        var materials = new Dictionary<(int, bool, bool, byte, XxOutline?, bool, XxHairGloss?, byte, XxMeshStencil, bool, SurfaceShadowMaterialKey, CharacterDrawPass), Material>();
        var visibility = editableMeshes is null ? new Dictionary<XxFrame, bool>() : CharacterMeshVisibility.Resolve(sourceModel, appearance.AppearanceSettings, appearance.UseCase);
        HashSet<XxFrame>? genitalAccessoryFrames = null;
        foreach (var frame in Frames(rootFrame))
        {
            // 50D2F0 toggles the accessory subtree from row 2 and looks up S00_O_dan01 separately.
            if (frame.Name is "S00_null_dan" or "A00_null_dan")
                (genitalAccessoryFrames ??= new(ReferenceEqualityComparer.Instance)).UnionWith(Frames(frame));

            bool? editedVisibility = visibility.TryGetValue(frame, out bool requested) ? requested : null;
            bool original = visible(frame.Name);
            bool selected = editedVisibility ?? original;
            var editablePart = editableMeshes?.FirstOrDefault(
                part => part.Model == sourceModel.Name && ReferenceEquals(part.Frame, frame));
            bool retainHidden = appearance.KeepHiddenMeshes && editablePart is not null;
            if (frame.Surfaces.Length == 0 || (!selected && !retainHidden))
            {
                continue;
            }

            var mesh = new ArrayMesh();
            var closed = blink?.GetValueOrDefault(frame.Name);
            var openFrame = frames[frame.Name];
            var closedFrame = closedFrames?.GetValueOrDefault(frame.Name, openFrame) ?? openFrame;
            var bones = new Dictionary<int, Transform3D>();
            Dictionary<int, Transform3D>? closedBones = null;
            var slots = new Dictionary<int, int>();
            Skin? skin = skinRig is not null && (frame.Bones.Length != 0 || faceAnimation is not null || skinRigidFrames) ? new Skin() : null;
            foreach (var bone in frame.Bones)
            {
                var slider = AauSliderTransform.ForBone(frame.Bones, bone.Name);
                var bind = slider is null ? bone.Bind : bone.Bind * slider.Transform;
                if (frames.TryGetValue(bone.Name, out var transform) ||
                    (shared is not null && shared.TryGetValue(bone.Name, out transform)))
                {
                    bones[bone.VertexBoneIndex] = transform * bind;
                    if (closedFrames is not null && closedFrames.TryGetValue(bone.Name, out var closedTransform) &&
                        closedTransform != transform)
                    {
                        (closedBones ??= [])[bone.VertexBoneIndex] = closedTransform * bind;
                    }
                }
                if (skin is not null && skinRig!.Find(bone.Name) is var skeletonBoneIndex && skeletonBoneIndex >= 0)
                {
                    int bindIndex = skin.GetBindCount();
                    slots[bone.VertexBoneIndex] = bindIndex;
                    skin.AddBind(skeletonBoneIndex, bind);
                    slider?.AddBind(skin, bindIndex, bone.Bind);
                }
            }
            if (skin?.GetBindCount() == 0 && faceAnimation is null && !skinRigidFrames)
            {
                skin = null;
            }

            if (skin is not null)
            {
                global::Godot.Skin meshSkin = skin;
                int frameBoneIndex = skinRig!.Find(frame.Name);
                meshSkin.AddBind(frameBoneIndex, Transform3D.Identity);
            }

            if (closed is not null || closedBones is not null || closedFrame != openFrame)
            {
                mesh.BlendShapeMode = Mesh.BlendShapeMode.Normalized;
                mesh.AddBlendShape("Blink");
            }
            var hiddenSurfaces = new List<int>();
            bool originalSurface = false;
            var drawPass = frame.SortedDraw switch
            {
                { DisableDepthTest: true } => CharacterDrawPass.SortWithoutDepthTest,
                not null => CharacterDrawPass.SortByCamera,
                null => CharacterDrawPass.OrderedEarly
            };
            foreach (var originalSurfaceData in frame.Surfaces.OrderBy(surface => surface.DrawPriority))
            {
                var surface = originalSurfaceData;
                if (surface.MaterialIndex < 0 || surface.Disabled)
                {
                    continue;
                }

                var native = sourceModel.Materials[surface.MaterialIndex];
                bool hiddenSurface = hiddenMaterials?.Contains(native.Name) == true;
                if (editedVisibility is not true && hiddenSurface && !retainHidden)
                {
                    continue;
                }
                if (hiddenSurface)
                {
                    hiddenSurfaces.Add(mesh.GetSurfaceCount());
                }
                else
                {
                    originalSurface = true;
                }

                if (!sourceModel.IsReplacement && !frame.IsObjectReplacement && frame.Name == StockFemaleMosaicFrame && IsStockFemaleMosaicMaterial(native))
                {
                    // DEVIATION: original culls the reverse side of the stock female mosaic; now both sides draw. Reason: keep the mosaic visible when its reverse side is exposed.
                    surface = surface with
                    {
                        TwoSided = true
                    };
                }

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
                    var glossFrame = surface.SphericalGloss is { } gloss
                        ? frames.GetValueOrDefault(gloss.ReferenceFrame, origin) : Transform3D.Identity;
                    if (materialSources is not null && materialSources.TryGetValue(frame.Name, out var existing) &&
                        mesh.GetSurfaceCount() < existing.Mesh.GetSurfaceCount())
                    {
                        int surfaceIndex = mesh.GetSurfaceCount();
                        material = existing.Mesh.SurfaceGetMaterial(surfaceIndex);
                    }
                    else
                    {
                        material = appearance.Material(
                            native,
                            new(sourceModel.Textures, surface),
                            new(frame.Toon, outline, glossFrame, drawPass));
                    }
                    materials.Add(materialKey, material);
                    if (skinRig is not null && surface.SphericalGloss is { } spherical)
                        appearance.BindHairGlossProjection(material, skinRig, spherical);
                }
                global::Godot.ArrayMesh targetMesh = mesh;
                global::AAReborn.Formats.Original.Models.XxSurface sourceSurface = surface;
                global::System.Collections.Generic.Dictionary<int, global::Godot.Transform3D> bindTransforms = bones;
                global::Godot.Transform3D openFrameTransform = openFrame;
                global::Godot.Material surfaceMaterial = material;
                global::System.Collections.Generic.Dictionary<int, int>? skinBindSlots = skin is null ? null : slots;
                int fallbackBindSlot = skin is null ? 0 : skin.GetBindCount() - 1;
                AddSurface(
                    targetMesh,
                    sourceSurface,
                    bindTransforms,
                    openFrameTransform,
                    surfaceMaterial,
                    skinBindSlots,
                    fallbackBindSlot,
                    closed,
                    closedBones,
                    closedFrame);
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
                bool applyAccessorySettings = frame.Name switch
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
                    string skeletonPath = $"../{skinRig!.Skeleton.Name}";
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
                        bool genitalAccessory = instance.GetMeta(CharacterDisplaySettings.GenitalAccessoryMetadata, false).AsBool();
                        bool showDetail = !genitalAccessory || GenitalAccessoryVisible(instance, GameSettings.Instance?.GetValue("system", "show_body_detail").AsBool() ?? true);
                        bool originallyVisible = original && originalSurface && showDetail;
                        appearance.RegisterMeshVisibility(
                            instance,
                            editablePart,
                            originallyVisible,
                            hiddenSurfaces);
                    }
                }
                instance.SetMeta(CreatorSourceFrameMetadata, frame.Name);
                model.AddChild(instance);
                created?.Add(instance);
                if (faceAnimation is not null)
                {
                    faceAnimation.Attach(
                        instance,
                        frame,
                        bones,
                        openFrame,
                        openness =>
                    {
                        var local = pose is null ? new Dictionary<string, Transform3D>(StringComparer.Ordinal)
                            : new Dictionary<string, Transform3D>(pose, StringComparer.Ordinal);
                        if (frames.ContainsKey(CharacterAppearanceMotion.BrowBone))
                        {
                            var brow = Frames(rootFrame).First(
                                bone => bone.Name == CharacterAppearanceMotion.BrowBone);
                            var basePose = local.GetValueOrDefault(CharacterAppearanceMotion.BrowBone, brow.Transform);
                            local[CharacterAppearanceMotion.BrowBone] = faceAnimation.GetBrowPose(openness, basePose);
                        }
                        var sample = FrameTransforms(
                            rootFrame,
                            origin,
                            shared,
                            local);

                        global::System.Collections.Generic.Dictionary<int, global::Godot.Transform3D> blinkBindTransforms = frame.Bones.Where(
                            bone => sample.ContainsKey(bone.Name)).ToDictionary(
                                bone => bone.VertexBoneIndex,
                                bone => sample[bone.Name] * bone.Bind);

                        return new CharacterFaceAnimation.EyeTransforms(
                            blinkBindTransforms,
                            sample[frame.Name]);
                    });
                }
            }
        }

        return frames;
    }

    private static bool ClothingFrame(
        string name,
        string prefix,
        bool male,
        int slot,
        int bodyVariant,
        bool encounter)
    {
        if (encounter && male && name == WornCondomFrame)
        {
            return true;
        }

        if (slot <= (male ? LastMaleStockOutfit : LastFemaleStockOutfit))
        {
            return bodyVariant == 1 ? BodyFrame(
                name,
                prefix,
                male,
                slot) || (encounter && male && name is "S00_O_dan0" or "S00_O_dan1" or "S00_O_dan00" or "S00_O_dan01") :
                EncounterBodyFrame(
                    name,
                    prefix,
                    male,
                    slot,
                    bodyVariant);
        }

        // The optional accessory is present even in dressed banks and is not part of the outfit.
        if (name == prefix + "_O_dan00")
        {
            return false;
        }

        // Custom banks author their own body/detail coverage. Native 60CA00
        // draws their visible surfaces without the stock-bank name whitelist.
        // The table-driven accessory and inactive effect rules still apply.
        return true;
    }

    internal static void SetWornCondom(Node3D model, bool enabled)
    {
        foreach (var mesh in model.GetChildren().OfType<MeshInstance3D>())
        {
            if (mesh.Name == WornCondomFrame)
            {
                mesh.SetMeta(WornCondomMetadata, enabled);
                mesh.Visible = GenitalAccessoryVisible(mesh, GameSettings.Instance?.GetValue("system", "show_body_detail").AsBool() ?? true);
            }
        }
    }

    internal static bool GenitalAccessoryVisible(MeshInstance3D mesh, bool show)
    {
        return (mesh.Name != WornCondomFrame || mesh.GetMeta(WornCondomMetadata, false).AsBool()) && CharacterMeshVisibility.Visible(mesh, show);
    }

    private static bool BodyFrame(
        string name,
        string prefix,
        bool male,
        int slot)
    {
        switch (slot)
        {
            case 0 when male:
                return name is "S00_O_body00" or "S00_O_huku00" or "S00_O_huku01" or "S00_O_huku01U"
                or "S00_O_zubon00" or "A00_O_button00";
            case 0:
                return name is "A00_O_body00" or "A00_O_sailor00" or "A00_O_sailor00U" or "A00_O_eri00"
                or "A00_O_eri00U" or "A00_O_ribon00" or "A00_O_pantu00";
            case 3 when !male:
                return name is "A00_O_bura00" or "A00_O_suit00" or "A00_O_suit00U" or "A00_O_button00"
                or "A00_O_pantu00" or "A00_O_KP00";
            case 4 when !male:
                return name is "A00_O_body00" or "A00_O_blazer00" or "A00_O_blazer01" or "A00_O_shirt00"
                or "A00_O_eri00" or "A00_O_eri00U" or "A00_O_button00" or "A00_O_ribon00" or "A00_O_pantu00";
            case 6 when !male:
                return name is "A00_O_bura00" or "A00_O_pantu00";
            case 7 when !male:
                return name is "A00_O_body00" or "A00_O_vest00" or "A00_O_vest00U" or "A00_O_button00" or "A00_O_necktie00"
                or "A00_O_pantu00" or "A00_O_pantu00U";
            default:
                return GeneralBodyFrame(
                    name,
                    prefix,
                    male,
                    slot);
        }
    }

    private static bool GeneralBodyFrame(
        string name,
        string prefix,
        bool male,
        int slot)
    {
        string framePrefix = prefix + "_O_";
        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var part = name.AsSpan(6);
        if (slot == (male ? 3 : 5) && IsNudeDetailFrame(part, male))
        {
            return true;
        }

        return part.StartsWith("body", StringComparison.Ordinal) || part.StartsWith("huku", StringComparison.Ordinal)
            || part.StartsWith("zubon", StringComparison.Ordinal) || part.StartsWith("pantu", StringComparison.Ordinal)
            || part.StartsWith("sailor", StringComparison.Ordinal) || part.StartsWith("eri", StringComparison.Ordinal)
            || part.StartsWith("ribon", StringComparison.Ordinal) || part.StartsWith("kanagu", StringComparison.Ordinal);
    }

    private static bool EncounterBodyFrame(
        string name,
        string prefix,
        bool male,
        int slot,
        int bodyVariant)
    {
        string framePrefix = prefix + "_O_";
        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var part = name.AsSpan(6);
        if (bodyVariant == 0)
        {
            string bodyFrameName = name;
            string bodyFramePrefix = prefix;
            bool isMaleBody = male;
            int nudeOutfitSlot = male ? 3 : 5;

            return BodyFrame(
                bodyFrameName,
                bodyFramePrefix,
                isMaleBody,
                nudeOutfitSlot);
        }

        return BodyFrame(
            name,
            prefix,
            male,
            slot) || IsNudeDetailFrame(part, male) || part is "bura00" or "bura00U" or "pantu00U" or
            "KP00" || part.StartsWith("body", StringComparison.Ordinal) ||
            part.StartsWith("vest", StringComparison.Ordinal) || part.StartsWith("blazer", StringComparison.Ordinal) ||
            part.StartsWith("shirt", StringComparison.Ordinal) || part.StartsWith("necktie", StringComparison.Ordinal) ||
            part.StartsWith("suit", StringComparison.Ordinal);
    }

    private static bool IsNudeDetailFrame(ReadOnlySpan<char> part, bool male)
    {
        return part is "tikubi00" or "Kmoza00" or "Kmoza01" ||
        (male ? part is "dan0" or "dan1" or "dan00" or "dan01" : part is "Smoza00" or "Smoza01");
    }

    private static bool HasStockFemaleMosaic(XxModel model)
    {
        if (model.IsReplacement || Frames(model.Root).FirstOrDefault(frame => frame.Name == StockFemaleMosaicFrame) is not { IsObjectReplacement: false } mosaic)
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

    private static HashSet<string>[] SkirtBranches(XxFrame root)
    {
        string[] names = ["A00_null_Lo", "A00_null_So", "A00_null_Su_n"];

        return names.Select(
            name => Frames(root).FirstOrDefault(
                frame => frame.Name == name) is { } branch
            ? Frames(branch).Select(
                frame => frame.Name).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal)).ToArray();
    }

    private static bool FaceFrame(string name, string prefix, Appearance appearance)
    {
        string framePrefix = prefix + "_O_";
        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var part = name[6..];

        return part is "kao" or "kutinaka" or "ha" or "sirome" or "mayu" or "mayuline" or "mimi" or "mimiL" or "mimiR"
            || appearance.FaceLayers.Contains(part)
            || (part == "kutibil" && (appearance.Lipstick || appearance.KeepLip));
    }

    private static bool CreatorFaceLayer(string name, string prefix)
    {
        string framePrefix = prefix + "_O_";
        if (!name.StartsWith(framePrefix, StringComparison.Ordinal))
        {
            return false;
        }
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
            float blend = cardSize * HalfSizeReciprocal;

            return Mathf.Lerp(lower, 1, blend);
        }
        float upperBlend = (cardSize - SizeMidpoint) * HalfSizeReciprocal;

        return Mathf.Lerp(1, upper, upperBlend);
    }
}
