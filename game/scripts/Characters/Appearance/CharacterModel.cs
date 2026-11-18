using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Godot;

internal static partial class CharacterModel
{
    private const string Maker = "jg2e01_00_00";
    private const string MakerTextures = "jg2e03_00_00";
    private const string Clothing = "jg2p01_00_00";
    private const int ShiftJisCodePage = 932;
    private const int CreatorThumbnailKind = -2;
    private const int FramePartNameOffset = 6;
    private const float ThumbnailHeadHeight = 18;
    private const int FigureCount = 3;
    private const int HairPartCount = 4;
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
    private const int HairSlotOffset = 0x67a;
    private const int HairLengthOffset = 0x67e;
    private const int HairFlipOffset = 0x682;
    private const int CardFigureOffset = 0x42b;
    private const int CardHeadWidthOffset = 0x42c;
    private const int CardHeadLengthOffset = 0x42d;
    private const int CardWaistOffset = 0x42e;
    private const int CardChestOffset = 0x42f;
    private const int CardBodyDetailSizeOffset = 0x430;
    private const int CardChestPresetOffset = 0x437;
    private const int CardFaceSlotOffset = 0x448;
    private const int ChestFieldBytes = 8;
    private const int MaximumSkirtLength = 2;
    private const int LastMaleStockOutfit = 3;
    private const int LastFemaleStockOutfit = 7;
    private const int WardrobeSocksOffset = 5;
    private const int WardrobeIndoorShoesOffset = 6;
    private const int WardrobeOutdoorShoesOffset = 7;
    private const int NoConversationClip = -1;
    private const float WaistDepthMinimum = 0.75f;
    private const float SlimWaistDepthMaximum = 1.10f;
    private const int ShoeSelectionCount = 5;
    private const int MaximumSockSelection = 5;
    private const float DefaultMouthWidthMaximum = 1.2f;
    private const float DefaultMouthWidthMinimum = 0.8f;
    private const int DefaultConversationClip = 59;
    private const int CardSkinColorOffset = 0x438;
    private const int CardMosaicOffset = 0x447;
    private const int CardEyeProportionOffset = 0x449;
    private const int CardEyeProportionCount = 5;
    private const int CardIrisShapeOffset = 0x44e;
    private const int CardIrisProportionOffset = 0x44f;
    private const int CardIrisProportionCount = 3;
    private const int CardEyelidOffset = 0x66c;
    private const int CardUpperLashOffset = 0x66d;
    private const int CardLowerLashOffset = 0x66e;
    private const int CardLashSelectionCount = 3;
    private const char LastIrisFrameSuffix = '3';
    private const char LastFaceLayerFrameSuffix = '7';
    private const int CardGlassesOffset = 0x66f;
    private const int CardMoleOffset = 0x670;
    private const int CardMoleCount = 4;
    private const int OutfitSkirtFlagOffset = 0x4a;
    private const int EditingClipOffset = 4;
    private const string CreatorSourceFrameMetadata = "creator_source_frame";
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

    internal static void ComposeLowSkin(Image image, Color skin, float tanStrength)
    {
        Appearance.ComposeLowSkin(image, skin, tanStrength);
    }

    internal readonly record struct BuildResult(Node3D Model, WardrobeActions? WardrobeActions, Action<int, CharacterFaceExpression?>? ChangeConversationPose)
    {
        internal IReadOnlyList<CharacterMeshPart> MeshParts { get; init; } = [];
        internal Func<int, bool>? ChangeUseCase
        {
            get; init;
        }
        internal IReadOnlyList<CharacterEditorPose> EditorPoses { get; init; } = [];
        internal CharacterConversationAnimation? EditorAnimation
        {
            get; init;
        }
        internal Action<bool>? SetEditorLookAtCamera
        {
            get; init;
        }
        internal int InitialEditorClip
        {
            get; init;
        }

    }
    internal readonly record struct HairPart(XxModel Model, byte[]? Motion, BpsModel? Physics);
    private sealed record FaceBuild(Dictionary<string, Transform3D> Rig, CharacterFaceAnimation? Animation, Transform3D? ClosedBrow);

    internal sealed record WardrobeActions(
        Action<int> UpdateMaterial,
        Action<bool> UpdateLegs,
        Action UpdateSkirt,
        Action<bool>? UpdatePose = null);

    internal readonly record struct EncounterOutfit(
        int BodyVariant,
        bool LiftSkirt,
        bool HideSkirt = false,
        int? Socks = null,
        int? Shoes = null);

    internal sealed record EncounterBinding(IReadOnlyDictionary<string, Transform3D> Pose,
        Action<Skeleton3D, Node3D[], Transform3D> Bind, EncounterOutfit Outfit);

    internal static Node3D BuildThumbnail(CharacterCard selected, int thumbnailKind, CharacterLightingBinding? lighting)
    {
        if (thumbnailKind == CreatorThumbnailKind)
        {
            return Build(
                selected,
                0,
                false,
                true,
                null,
                lighting: lighting).Model;
        }

        var member = selected.Member;
        var nativeCardBytes = member.NativeCard!;
        int previewLength = RosterCard.PreviewLength(nativeCardBytes);
        var cardFields = nativeCardBytes.AsSpan(previewLength);
        var outfit = WardrobeFile.Read(member).Slice(0, WardrobeFile.RecordSize);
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
            global::XxModel faceModel = face;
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
            if (thumbnailKind >= 0 && ReadHair(
                thumbnailKind,
                cardFields[HairSlotOffset + thumbnailKind],
                0,
                null) is { } hair)
            {
                var root = Attachment(hair.Model, "AS00_N_kami");
                global::System.Collections.Generic.IEnumerable<global::XxFrame> hairFrames = Frames(root);
                byte[]? hairMotionBytes = hair.Motion;
                byte hairLength = cardFields[HairLengthOffset + thumbnailKind];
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
        CharacterCard selected,
        int useCase,
        bool outdoorShoes,
        bool editingPose,
        int? conversationClip,
        EncounterBinding? encounter = null,
        Action<Action<float, float, double>>? bindFaceAnimation = null,
        Action<Action<Func<int, Vector3?>?>>? bindGazeTarget = null,
        CharacterLightingBinding? lighting = null,
        Action<Action<byte[]>>? bindPalette = null,
        EncounterOutfit? previewOutfit = null,
        Action<Action<byte[]>>? bindShape = null,
        CardRenderPose? cardPose = null,
        bool preserveSkinLiquid = false,
        Action<Action<CharacterAppearanceSettings?>>? bindAppearance = null)
    {
        WardrobeActions? wardrobeActions = null;
        Action<int, CharacterFaceExpression?>? changeConversationPose = null;
        var member = selected.Member;
        byte[] card = member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        int cardFieldsOffset = RosterCard.PreviewLength(card);
        var appearance = card.AsSpan(cardFieldsOffset);
        var overrides = RosterCard.ModelOverrides(selected);
        if (bindAppearance is not null)
        {
            overrides ??= new CardModelOverrides();
        }
        bool male = member.Gender == 0;
        string sex = male ? "S" : "A";
        string prefix = sex + "00";
        int height = appearance[male ? MaleCardHeightOffset : FemaleCardHeightOffset];
        int figure = appearance[CardFigureOffset];
        var wardrobeFields = WardrobeFile.Read(member);
        int outfitOffset = useCase * WardrobeFile.RecordSize;
        var outfit = wardrobeFields.Slice(outfitOffset, WardrobeFile.RecordSize);
        int slot = BinaryPrimitives.ReadInt32LittleEndian(outfit);
        int originalOutfitSlot = slot;
        byte originalSkirtFlag = outfit[OutfitSkirtFlagOffset];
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
        int personality = appearance[0x41d];
        int chest = appearance[CardChestOffset];
        int waist = appearance[CardWaistOffset];
        int openingClip = male && member.Wardrobe is null ? 1 : PreviewClip(personality);
        bool editable = member.Wardrobe is not null && poseBytes is not null;
        int editingClip = male ? 1 : editable ? PreviewClip(personality, editing: true) : openingClip;
        // Build the skeleton, colliders and joint frames in the same pose before physics starts.
        int initialClip = cardPose?.Clip ?? (dialoguePoses is not null && conversationClip is { } clip && CharacterPose.IsClipIndex(clip) ? clip
            : dialoguePoses is not null ? PreviewClip(personality, conversation: true)
            : editingPose && editable ? WardrobePose.EditClip(male, openingClip, editingClip) : openingClip);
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
                global::XxFrame skeletonRoot = skeleton.Root;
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
            var physics = encounter is null ? new CharacterPhysics
            {
                Name = "CharacterPhysics"
            } : null;
            if (physics is not null)
            {
                model.AddChild(physics);
            }

            var bodyRig = new CharacterRig(model, "BodyRig");
            bodyRig.AddFrames(skeleton.Root, rig);
            if (encounter is not null && !male && figure < FigureCount)
            {
                FormattableString collisionName = $"A00_00_{figure:D2}_00.bps";
                string collisionMember = FormattableString.Invariant(collisionName);
                var collisionData = ReadPhysics(
                    Maker,
                    collisionMember,
                    null,
                    overrides);
                AddLiquidCollisions(model, bodyRig, collisionData);
            }
            var displayOutfit = encounter?.Outfit ?? previewOutfit;
            int bodyVariant = displayOutfit?.BodyVariant ?? 1;
            // Creator Naked uses the same patched outfit model as the wardrobe.
            // The encounter base-body path intentionally remains separate.
            if (previewOutfit is { BodyVariant: 0 })
            {
                slot = male ? 3 : 5;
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
            if (!male && figure < FigureCount)
            {
                if (physics is not null)
                {
                    global::CharacterPhysics bodyPhysics = physics;
                    global::CharacterRig bodyCarrierRig = bodyRig;
                    global::System.FormattableString bodyPhysicsNameFormat = $"A00_00_{figure:D2}_00.bps";
                    string bodyPhysicsName = FormattableString.Invariant(bodyPhysicsNameFormat);
                    global::BpsModel? bodyCarrierPhysics = ReadPhysics(
                        Maker,
                        bodyPhysicsName,
                        null,
                        overrides);
                    bodyPhysics.AddCarrier(bodyCarrierRig, bodyCarrierPhysics);
                    global::System.FormattableString chestPresetNameFormat = $"A00_00_00_{appearance[CardChestPresetOffset]:D2}.tty";
                    string tty = FormattableString.Invariant(chestPresetNameFormat);
                    bool clothed = previewOutfit is not { BodyVariant: 0 } && slot != 5;
                    var rest = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
                    foreach (var frame in Frames(skeleton.Root))
                    {
                        rest.TryAdd(frame.Name, frame.Transform);
                    }

                    var chestFields = appearance.Slice(CardChestOffset, ChestFieldBytes);
                    var fit = new CharacterChestFit(
                        rest,
                        figure,
                        clothed,
                        chestFields);
                    global::Godot.Skeleton3D chestSkeleton = bodyRig.Skeleton;
                    byte[]? chestPresetBytes = ReadModelBytes(
                        Maker,
                        tty,
                        null,
                        overrides);
                    var chestPhysics = CharacterChestPhysics.Create(
                        chestSkeleton,
                        chestPresetBytes,
                        figure,
                        chest,
                        clothed,
                        fit);
                    if (chestPhysics is not null)
                    {
                        model.AddChild(chestPhysics);
                    }
                }

                string suffix = BodyFigureSuffix(figure);
                int figureSlot = bodyVariant == 0 ? 5 : slot;
                global::XxModel baseFigureModel = bodyModel;
                byte[]? bodyFigureCarrierBytes = ReadBodyFigure(figureSlot, suffix, bodyVariant);
                bodyModel = CharacterFigure.Apply(baseFigureModel, bodyFigureCarrierBytes, overrides);
                int chestSize = appearance[CardChestOffset];
                global::XxModel chestSurfaceModel = bodyModel;
                byte[]? smallChestSurfaceBytes = null;
                if (chestSize <= SizeMidpoint)
                {
                    string smallSuffix = suffix + "_S";
                    smallChestSurfaceBytes = ReadBodyFigure(figureSlot, smallSuffix, bodyVariant);
                }
                int chestFigureSlot = figureSlot;
                string largeChestSuffix = suffix + "_D";
                byte[]? largeChestSurfaceBytes = ReadBodyFigure(chestFigureSlot, largeChestSuffix, bodyVariant);
                CharacterFigure.ApplyChestSurface(
                    chestSurfaceModel,
                    smallChestSurfaceBytes,
                    largeChestSurfaceBytes,
                    chestSize);
                global::XxModel baseLegsModel = legs;
                global::Assets legsAssets = Assets.Instance;
                string legsFigureCarrierName = $"A01_00_O_body{suffix}.sviex";
                byte[]? legsFigureCarrierBytes = legsAssets.ReadMember("jg2e04_00_00", legsFigureCarrierName);
                legs = CharacterFigure.Apply(baseLegsModel, legsFigureCarrierBytes, overrides);
            }
            if (!male && (slot == 5 || bodyVariant is 0 or 2 or 4))
            {
                ApplyBodyDetailUv(bodyModel, appearance[CardBodyDetailSizeOffset]);
            }

            var meshParts = CharacterMeshVisibility.Describe(bodyModel);
            meshParts.AddRange(CharacterMeshVisibility.Describe(legs));

            var colors = new Appearance(
                appearance,
                outfit,
                male,
                height,
                slot,
                overrides,
                outdoorShoes,
                member.Wardrobe is not null)
            {
                UseCase = (WardrobeSlot)useCase,
                KeepHiddenMeshes = bindShape is not null
            };
            colors.KeepLip = bindShape is not null || cardPose is not null;
            if (!male && (encounter is not null || preserveSkinLiquid))
            {
                var skinLiquid = new CharacterSkinLiquidTextures();
                skinLiquid.Configure(member.Liquid.Skin, colors.SkinTextures, overrides);
                model.AddChild(skinLiquid);
                colors.SkinLiquid = skinLiquid;
            }
            // Stock banks have explicit alternate-mesh selections. Custom banks are complete
            // outfit variants: their drawable meshes need not use stock frame or material names.
            // Native draw traversal (60CA00) likewise uses visibility flags, not a name whitelist.
            // The native male initializer also hides the table's accessory subtree.
            // A mod may add meshes below it that are not in the stock name whitelist.
            HashSet<string> hiddenPreviewFrames;
            if (encounter is null)
            {
                bool hideAccessory = !male || (slot != 3 && bodyVariant != 0);
                hiddenPreviewFrames = CharacterBodyVisibility.HiddenPreviewFrames(bodyModel.Root, male, hideAccessory: hideAccessory);
            }
            else
            {
                hiddenPreviewFrames = [];
            }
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
            global::XxModel bodyMeshSource = bodyModel;
            global::XxFrame bodyFrameRoot = bodyModel.Root;
            global::Godot.Transform3D bodyOriginTransform = Transform3D.Identity;
            global::CharacterModel.Appearance bodyAppearance = colors;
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
                name => IsBodyFrameEnabled(name) && name != accessoryFrame && (encounter is not null || name != "S00_O_gomu00"));
            global::System.Collections.Generic.IReadOnlyDictionary<string, global::Godot.Transform3D> sharedBodyFrames = rig;
            global::CharacterRig bodySkinRig = bodyRig;
            global::System.Collections.Generic.IReadOnlySet<string>? hiddenBodyMaterials = encounter is null ? CharacterBodyVisibility.TransparentPreviewMaterials(male) : null;
            AddMeshes(
                bodyMeshParent,
                bodyMeshSource,
                bodyFrameRoot,
                bodyOriginTransform,
                bodyAppearance,
                isBodyFrameVisible,
                sharedBodyFrames,
                skinRig: bodySkinRig,
                hiddenMaterials: hiddenBodyMaterials,
                editableMeshes: meshParts);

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

            var wardrobe = encounter is null ? member.Wardrobe : null;
            int recordOffset = useCase * WardrobeFile.RecordSize;
            var legSelection = new CharacterLegSelection(legs.Root, male);
            var legChoices = new Dictionary<(int Socks, int Shoes, bool Outdoor), (Appearance Colors, List<MeshInstance3D> Meshes)>();
            (Appearance Colors, List<MeshInstance3D> Meshes)? visibleLegs = null;
            var characterFields = wardrobe is null ? null : appearance.ToArray();
            if (wardrobe is null)
            {
                int selectedSocks = displayOutfit?.Socks ?? outfit[5];
                int selectedShoes = displayOutfit?.Shoes ?? outfit[outdoorShoes ? 7 : 6];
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
                    editableMeshes: meshParts);
            }

            void SelectLegs(bool outdoor)
            {
                var wardrobeRecord = wardrobe.AsSpan(recordOffset, WardrobeFile.RecordSize);
                var legSelectionKey = (displayOutfit?.Socks ?? (int)wardrobeRecord[5], displayOutfit?.Shoes ?? (int)wardrobeRecord[outdoor ? 7 : 6], outdoor);
                // 5415C0 leaves the previous branch visible for an unsupported combination.
                if (visibleLegs is not null && legSelection.Frames(legSelectionKey.Item1, legSelectionKey.Item2) is null)
                {
                    return;
                }

                if (!legChoices.TryGetValue(legSelectionKey, out var choice))
                {
                    choice = (new Appearance(
                        characterFields,
                        wardrobeRecord,
                        male,
                        height,
                        slot,
                        overrides,
                        outdoor,
                        editWardrobe: true)
                    {
                        UseCase = colors.UseCase,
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
                    choice.Colors.RefreshPart(wardrobeRecord, part);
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
            model.SetMeta("encounter_skirt_available", false);
            if (!male && bodyVariant != 0 &&
                (slot is 0 or 3 || slot >= 4 && outfit[OutfitSkirtFlagOffset] != 0))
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
                        int skirtLengthIndex = displayOutfit?.LiftSkirt == true ? MaximumSkirtLength : Math.Min(outfit[4], (byte)MaximumSkirtLength);
                        var controlled = branches.SelectMany(
                            branch => branch).ToHashSet(StringComparer.Ordinal);
                        var selectedBranch = branches[skirtLengthIndex];
                        var skirtVisibility = ModelVisibility(
                            skirt,
                            name => selectedBranch.Contains(name),
                            name => !controlled.Contains(name) || selectedBranch.Contains(name));
                        var buildVisibility = wardrobe is null ? skirtVisibility : ModelVisibility(skirt, controlled.Contains);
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
                            editableMeshes: meshParts);
                        if (meshes.Count > 0)
                        {
                            global::System.FormattableString skirtPhysicsNameFormat = $"A02_{slot:D2}_00_01.bps";
                            string bps = FormattableString.Invariant(skirtPhysicsNameFormat);
                            if (physics is not null)
                            {
                                var carrier = ReadPhysics(
                                    skirtArchive,
                                    bps,
                                    "jg2p01_",
                                    overrides);
                                physics.AddCarrier(
                                    bodyRig,
                                    carrier,
                                    floorGravity: true,
                                    tuneMotion: true);
                            }
                            if (wardrobe is not null)
                            {
                                selectSkirt = () =>
                                {
                                    selectedBranch = branches[Math.Min(wardrobe[recordOffset + 4], (byte)MaximumSkirtLength)];
                                    foreach (var mesh in meshes)
                                    {
                                        string meshName = mesh.GetMeta(CreatorSourceFrameMetadata).AsString();
                                        bool original = skirtVisibility(meshName);
                                        colors.SetOriginalMeshVisibility(mesh, original);
                                        mesh.Visible = CharacterMeshVisibility.Visible(mesh, original);
                                    }
                                };
                                selectSkirt();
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
                string previousTan = overrides!.CustomTan;
                uint? previousTanColor = overrides.CustomTanColor;
                var previousVisibility = overrides.Appearance?.MeshVisibility ?? [];
                overrides!.WithAppearance(appearanceSettings, member.Gender);
                if (previousTan != overrides.CustomTan || previousTanColor != overrides.CustomTanColor)
                {
                    colors.RefreshSkin();
                    foreach (var choice in legChoices.Values)
                    {
                        choice.Colors.RefreshSkin();
                    }
                    foreach (var shadows in model.GetChildren().OfType<CharacterShadows>())
                    {
                        shadows.RefreshAppearance();
                    }
                }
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
                    var wardrobeRecord = wardrobe.AsSpan(recordOffset, WardrobeFile.RecordSize);
                    colors.RefreshPart(wardrobeRecord, part);
                    visibleLegs?.Colors.RefreshPart(wardrobeRecord, part);
                },
                    SelectLegs,
                    selectSkirt);
            }

            if (!rig.TryGetValue("a01_J_Neck_03", out var head))
            {
                throw new InvalidDataException("Character skeleton is missing its head attachment.");
            }

            int headAttachmentStart = model.GetChildCount();
            float headWidth = Proportion(appearance[CardHeadWidthOffset], MinimumHeadWidth, MaximumHeadWidth);
            float headLength = Proportion(appearance[CardHeadLengthOffset], MinimumHeadLength, MaximumHeadLength);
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
            global::Assets faceAssets = Assets.Instance;
            string faceEditMotionName = male ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa";
            byte[]? faceEdit = faceAssets.ReadMember(Maker, faceEditMotionName);
            var faceMeshes = conversationClip.HasValue || encounter is not null || bindShape is not null ? new List<MeshInstance3D>() : null;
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
                var routingBytes = Assets.Instance.ReadMember("jg2e00_00_00", "jg2_EyeNeck.lst");
                global::Godot.Node3D faceControllerModel = model;
                global::Godot.Skeleton3D faceSkeleton = faceRenderRig.Skeleton;
                global::Godot.Skeleton3D bodySkeleton = bodyRig.Skeleton;
                global::System.Collections.Generic.IEnumerable<global::Godot.MeshInstance3D> controlledFaceMeshes = faceMeshes;
                global::CharacterConversationGaze? gazeController = gaze;
                global::CharacterConversationGaze.RoutingTable? gazeRouting = routingBytes is null ? null : CharacterConversationGaze.ReadRouting(routingBytes);
                string eyeTargetsName = Path.ChangeExtension(faceName, ".dat");
                byte[]? eyeTargetsBytes = ReadModelBytes(
                    Maker,
                    eyeTargetsName,
                    "jg2e01_",
                    overrides);
                global::CharacterConversationGaze.LookTargets eyeLookTargets = CharacterConversationGaze.ReadLookTargets(eyeTargetsBytes);
                byte[]? neckTargetsBytes = ReadModelBytes(
                    Maker,
                    "LookTarget_00.dat",
                    null,
                    overrides);
                global::CharacterConversationGaze.LookTargets neckLookTargets = CharacterConversationGaze.ReadLookTargets(neckTargetsBytes);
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
                        physics?.RemoveCarrier(previousHairPart.Rig);
                        model.RemoveChild(previousHairPart.Rig.Skeleton);
                        previousHairPart.Rig.Skeleton.Free();
                    }
                }

                byte hairSlot = cardFields[HairSlotOffset + hairPartIndex];
                byte hairFlip = cardFields[HairFlipOffset + hairPartIndex];
                byte adjustment = cardFields[HairLengthOffset + hairPartIndex];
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
                var hairRig = hair.Physics is null ? null : new CharacterRig(model, rigName);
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
                    created: hairMeshes);

                var targets = hairMeshes.ToDictionary(
                    mesh => mesh.GetMeta(CreatorSourceFrameMetadata).AsString());
                Action<byte, Transform3D> update = (updatedHairLength, headDelta) =>
                {
                    var adjusted = CharacterAppearanceMotion.AdjustHair(frames, hair.Motion, updatedHairLength);
                    if (hairRig is not null)
                    {
                        var headOrigin = headDelta * head;
                        var posedFrames = FrameTransforms(hairRoot, headOrigin, pose: adjusted);
                        var restFrames = FrameTransforms(hairRoot, head, pose: adjusted);
                        UpdateCreatorRest(hairRig.Skeleton, restFrames);
                        ApplyCreatorRig(hairRig.Skeleton, posedFrames);
                    }
                    else
                    {
                        using var temporary = new Node3D();
                        AddMeshes(
                            temporary,
                            hair.Model,
                            hairRoot,
                            head,
                            colors,
                            targets.ContainsKey,
                            pose: adjusted,
                            materialSources: targets);
                        ReplaceCreatorMeshes(temporary, targets);
                        temporary.Free();
                        foreach (var mesh in targets.Values)
                        {
                            mesh.Transform = headDelta;
                        }
                    }
                };

                var part = new CreatorHairPart(
                    hairMeshes,
                    hairRig,
                    hair.Physics,
                    update);
                foreach (var mesh in part.Meshes)
                {
                    mesh.Show();
                }
                if (part.Rig is not null)
                {
                    physics?.AddCarrier(
                        part.Rig,
                        part.Physics,
                        floorGravity: true,
                        tuneMotion: true);
                }

                return part;
            }
            var creatorGlasses = new Dictionary<byte, List<MeshInstance3D>>();
            SelectGlasses(appearance[CardGlassesOffset], Transform3D.Identity);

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
                if (slot == 0 || !faceRig.TryGetValue("AS00_N_megane", out var glassesAnchor))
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
                    global::XxModel glassesModel = glasses;
                    global::XxFrame glassesFrameRoot = Attachment(glasses, "AS00_N_megane");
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
                    ShowGlasses(meshes);
                }
                void ShowGlasses(List<MeshInstance3D> meshes)
                {
                    foreach (var mesh in meshes)
                    {
                        mesh.Transform = delta;
                        mesh.Show();
                    }
                }
            }
            if (!model.GetChildren().Any(
                modelChild => modelChild is MeshInstance3D))
            {
                throw new InvalidDataException("No drawable character meshes were found.");
            }

            CharacterConversationAnimation? editorAnimation = null;
            if (bindShape is not null && poseBytes is not null && physics is not null)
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
                Action<Action> rebuildPhysics = physics.RebuildForPose;
                editorAnimation = CharacterConversationAnimation.Create(
                    model,
                    bodyRig.Skeleton,
                    headAttachments,
                    rig["a01_J_Neck_03"],
                    poseBytes,
                    initialClip,
                    mapEditorFrames,
                    constraints: constraints,
                    rebuildPhysics: rebuildPhysics,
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
                if (encounter is null && dialoguePoses is not null && physics is not null)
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
                    Action<Action> rebuildPhysics = physics.RebuildForPose;
                    bodyAnimation = CharacterConversationAnimation.Create(
                        model,
                        bodyRig.Skeleton,
                        headAttachments,
                        rig["a01_J_Neck_03"],
                        dialoguePoses,
                        initialClip,
                        mapFrames,
                        constraints: constraints,
                        rebuildPhysics: rebuildPhysics);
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
                    var controller = faceController;
                    if (controller is not null)
                    {
                        float eyeProgress = eyeTransition.Sample(faceClock).Progress;
                        float mouthProgress = mouthTransition.Sample(faceClock).Progress;
                        float browProgress = browTransition.Sample(faceClock).Progress;
                        controller.Apply(
                            eyes,
                            mouth,
                            delta,
                            activeFaceAnimation,
                            eyeProgress,
                            mouthProgress,
                            browProgress);
                    }
                    tongue?.Apply(mouth);
                });
                var variants = new Dictionary<CharacterFaceExpression,
                    (Dictionary<StringName, Mesh> Meshes, CharacterFaceAnimation? Animation)>();
                var variantOrder = new Queue<CharacterFaceExpression>();
                changeConversationPose = (clip, faceExpression) =>
                {
                    if (CharacterPose.IsClipIndex(clip))
                    {
                        bodyAnimation?.SelectClip(clip);
                    }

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
                                global::System.Collections.Generic.Dictionary<global::CharacterFaceExpression, (global::System.Collections.Generic.Dictionary<global::Godot.StringName, global::Godot.Mesh> Meshes, global::CharacterFaceAnimation? Animation)> faceVariants = variants;
                                global::CharacterFaceExpression oldestFaceShape = variantOrder.Dequeue();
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
            else if (bindShape is null && cardPose is null && wardrobeActions is { } actions && editable && physics is not null)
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
            if (bindShape is not null && physics is not null)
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
                bindShape(
                    updatedCardFields =>
                {
                    bool Changed(int fieldOffset, int fieldByteCount = 1)
                    {
                        var updatedFieldBytes = updatedCardFields.AsSpan(fieldOffset, fieldByteCount);
                        var previousFieldBytes = currentShape.AsSpan(fieldOffset, fieldByteCount);

                        return !updatedFieldBytes.SequenceEqual(previousFieldBytes);
                    }

                    bool faceChanged = Changed(CardEyeProportionOffset, CardEyeProportionCount) || Changed(CardIrisProportionOffset, CardIrisProportionCount) || Changed(0x65e, 2);
                    bool faceLayersChanged = Changed(CardIrisShapeOffset) || Changed(CardEyelidOffset, CardLashSelectionCount) || Changed(CardMoleOffset, CardMoleCount);
                    bool glassesChanged = Changed(CardGlassesOffset);
                    bool headChanged = Changed(CardHeadWidthOffset, 2);
                    bool bodyChanged = Changed(CardWaistOffset, 2) || Changed(0x431, 7);
                    bool hairChanged = Changed(HairLengthOffset, HairPartCount);
                    bool hairPartsChanged = Changed(HairSlotOffset, HairPartCount) || Changed(HairFlipOffset, HairPartCount);
                    if (faceLayersChanged)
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
                    if (glassesChanged && !headChanged)
                    {
                        SelectGlasses(updatedCardFields[CardGlassesOffset], creatorHeadDelta);
                    }
                    if (faceChanged)
                    {
                        RebuildEditorFace(updatedCardFields);
                    }
                    if (!male && (Changed(CardChestOffset) || Changed(CardBodyDetailSizeOffset)))
                    {
                        var updated = ParseModelAsset(bodyName, body, overrides);
                        if (figure < FigureCount)
                        {
                            string suffix = BodyFigureSuffix(figure);
                            int figureSlot = bodyVariant == 0 ? 5 : slot;
                            global::XxModel updatedBaseFigureModel = updated;
                            byte[]? updatedBodyFigureCarrierBytes = ReadBodyFigure(figureSlot, suffix, bodyVariant);
                            updated = CharacterFigure.Apply(updatedBaseFigureModel, updatedBodyFigureCarrierBytes, overrides);
                            global::XxModel updatedChestSurfaceModel = updated;
                            byte[]? updatedSmallChestSurfaceBytes = null;
                            if (updatedCardFields[CardChestOffset] <= SizeMidpoint)
                            {
                                string smallSuffix = suffix + "_S";
                                updatedSmallChestSurfaceBytes = ReadBodyFigure(figureSlot, smallSuffix, bodyVariant);
                            }
                            int updatedChestFigureSlot = figureSlot;
                            string updatedLargeChestSuffix = suffix + "_D";
                            byte[]? updatedLargeChestSurfaceBytes = ReadBodyFigure(updatedChestFigureSlot, updatedLargeChestSuffix, bodyVariant);
                            CharacterFigure.ApplyChestSurface(
                                updatedChestSurfaceModel,
                                updatedSmallChestSurfaceBytes,
                                updatedLargeChestSurfaceBytes,
                                updatedCardFields[CardChestOffset]);
                        }
                        if (slot == 5 || bodyVariant is 0 or 2 or 4)
                        {
                            ApplyBodyDetailUv(updated, updatedCardFields[CardBodyDetailSizeOffset]);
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
                            materialSources: bodyTargets);
                        ReplaceCreatorMeshes(temporary, bodyTargets);
                        temporary.Free();
                    }
                    if (headChanged || bodyChanged || hairChanged || hairPartsChanged)
                    {
                        chest = updatedCardFields[CardChestOffset];
                        waist = updatedCardFields[CardWaistOffset];
                        float width = Proportion(updatedCardFields[CardHeadWidthOffset], MinimumHeadWidth, MaximumHeadWidth);
                        float headLengthScale = Proportion(updatedCardFields[CardHeadLengthOffset], MinimumHeadLength, MaximumHeadLength);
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
                            if (bodyChanged)
                            {
                                global::Godot.Skeleton3D updatedBodySkeleton = bodyRig.Skeleton;
                                int previewClipIndex = model.GetMeta("preview_clip").AsInt32();
                                global::System.Collections.Generic.IReadOnlyDictionary<string, global::Godot.Transform3D> updatedBodyFrames = ReadPreviewRig(previewClipIndex);
                                ApplyCreatorRig(updatedBodySkeleton, updatedBodyFrames);
                            }

                            foreach (var mesh in model.GetChildren().Skip(headAttachmentStart).OfType<MeshInstance3D>().Where(
                                attachmentMesh => attachmentMesh.Skin is null))
                            {
                                mesh.Transform = delta;
                            }

                            if (hairPartsChanged)
                            {
                                for (int hairPartIndex = 0; hairPartIndex < HairPartCount; hairPartIndex++)
                                {
                                    if (Changed(HairSlotOffset + hairPartIndex) || Changed(HairFlipOffset + hairPartIndex))
                                    {
                                        SelectHair(hairPartIndex, updatedCardFields);
                                    }
                                }
                            }
                            if (glassesChanged)
                            {
                                SelectGlasses(updatedCardFields[CardGlassesOffset], delta);
                            }
                            foreach (var (hairPartIndex, part) in creatorHairParts)
                            {
                                byte adjustment = updatedCardFields[HairLengthOffset + hairPartIndex];
                                part.Update(adjustment, delta);
                            }
                            foreach (var update in extraHairUpdates)
                            {
                                update(delta);
                            }
                            RefreshEditorAttachments();
                        });
                        if (!male && bodyChanged && figure < FigureCount)
                        {
                            foreach (var old in model.GetChildren()
                                .OfType<CharacterChestPhysics>()
                                .ToArray())
                            {
                                model.RemoveChild(old);
                                old.QueueFree();
                            }
                            var rest = Frames(skeleton.Root).GroupBy(
                                skeletonFrame => skeletonFrame.Name).ToDictionary(
                                    frameGroup => frameGroup.Key,
                                    frameGroup => frameGroup.First().Transform);
                            bool clothed = previewOutfit is not { BodyVariant: 0 } && slot != 5;
                            var chestFields = updatedCardFields.AsSpan(CardChestOffset, ChestFieldBytes);
                            var fit = new CharacterChestFit(
                                rest,
                                figure,
                                clothed,
                                chestFields);
                            global::Godot.Skeleton3D updatedChestSkeleton = bodyRig.Skeleton;
                            string updatedChestPresetName = $"A00_00_00_{updatedCardFields[CardChestPresetOffset]:D2}.tty";
                            byte[]? updatedChestPresetBytes = ReadModelBytes(
                                Maker,
                                updatedChestPresetName,
                                null,
                                overrides);
                            var replacement = CharacterChestPhysics.Create(
                                updatedChestSkeleton,
                                updatedChestPresetBytes,
                                figure,
                                chest,
                                clothed,
                                fit);
                            if (replacement is not null)
                            {
                                model.AddChild(replacement);
                            }
                        }
                    }
                    RefreshEditorAttachments();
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
                EditorPoses = editorAnimation is null ? [] : CharacterEditorPose.Read(poseBytes!),
                EditorAnimation = editorAnimation,
                SetEditorLookAtCamera = editorAnimation is null || faceController is null ? null : faceController.SetEditorCameraTracking,
                InitialEditorClip = initialClip
            };

            bool ChangeUseCase(int requestedUseCase)
            {
                int requestedOffset = requestedUseCase * WardrobeFile.RecordSize;
                var requested = wardrobe.AsSpan(requestedOffset, WardrobeFile.RecordSize);
                int requestedSlot = BinaryPrimitives.ReadInt32LittleEndian(requested);
                if (requestedSlot != originalOutfitSlot || requested[OutfitSkirtFlagOffset] != originalSkirtFlag)
                {
                    return false;
                }

                recordOffset = requestedOffset;
                colors.UseCase = (WardrobeSlot)requestedUseCase;
                foreach (var choice in legChoices.Values)
                {
                    choice.Colors.UseCase = colors.UseCase;
                }
                SelectLegs(outdoorShoes);
                selectSkirt();
                for (int part = 0; part < Appearance.GarmentPartCount; part++)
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
                    name => (showEffects && CharacterFaceEffects.IsEffectFrame(name)) || FaceFrame(name, prefix, colors) ||
                        (keepLayers && CreatorFaceLayer(name, prefix)),
                    ReplacementFaceVisible);

                bool ReplacementFaceVisible(string name)
                {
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
                global::XxModel attachmentModel = faceModel;
                string faceAttachmentName = prefix + "_N_kao";
                var root = Attachment(attachmentModel, faceAttachmentName);
                CharacterFaceAnimation? animation = null;
                if (conversationClip.HasValue || encounter is not null || bindShape is not null)
                {
                    var animationFrames = Frames(root);
                    int browStyle = cardFields[0x65e];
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
                global::XxModel faceMeshSource = faceModel;
                global::XxFrame faceFrameRoot = root;
                global::Godot.Transform3D faceOriginTransform = head;
                global::CharacterModel.Appearance faceAppearance = colors;
                var isFaceFrameVisible = FaceVisibility(faceModel, keepLayers: bindShape is not null);
                global::System.Collections.Generic.IReadOnlyDictionary<string, global::Godot.Transform3D> faceLocalPose = facePose.Pose;
                global::CharacterRig? faceSkinRig = temporaryRig ?? faceRenderRig;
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
                    skinRigidFrames: bindShape is not null);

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
                attachment.Transform = headDelta;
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

    private static byte[]? ReadBodyFigure(int slot, string suffix, int bodyVariant)
    {
        var assets = Assets.Instance;
        if (slot == 5)
        {
            global::Assets bodyFigureAssets = assets;
            string bodyFigureCarrierName = $"A00_00_O_body{suffix}.sviex";

            return bodyFigureAssets.ReadMember("jg2e04_00_00", bodyFigureCarrierName);
        }

        if (slot is >= 0 and <= 3)
        {
            string[] stems = ["sailor", "huku", "mizugi", "suit"];

            global::Assets outfitFigureAssets = assets;
            global::System.FormattableString outfitFigureNameFormat = $"A00_{bodyVariant:00}_O_{stems[slot]}{suffix}.sviex";
            string outfitFigureCarrierName = FormattableString.Invariant(outfitFigureNameFormat);

            return outfitFigureAssets.ReadMember("jg2p04_00_00",
                outfitFigureCarrierName);
        }

        const string table = "jg2p_00_00_00_00.lst";
        foreach (string pack in assets.MemberPacks("jg2p04_", table))
        {
            if (pack == "jg2p04_00_00" || assets.ReadMember(pack, table) is not { } registryBytes)
            {
                continue;
            }

            foreach (string registryRow in ShiftJis.GetString(registryBytes).Split('\n'))
            {
                var columns = registryRow.TrimEnd('\r').Split('\t');
                if (columns.Length > 5 && int.TryParse(columns[1], out int outfitSlotId) && outfitSlotId == slot)
                {
                    FormattableString carrierFormat = $"A00_{bodyVariant:00}_O_{columns[5]}{suffix}.sviex";
                    string carrierName = FormattableString.Invariant(carrierFormat);
                    if (assets.ReadMember(pack, carrierName) is { } carrier)
                    {
                        return carrier;
                    }
                }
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
        global::Assets lowerEndpointAssets = Assets.Instance;
        string lowerUvCarrierName = small ? "A00_O_tikubi00S_uv.sviex" : normal;
        var from = lowerEndpointAssets.ReadMember(archive, lowerUvCarrierName);
        global::Assets upperEndpointAssets = Assets.Instance;
        string upperUvCarrierName = small ? normal : "A00_O_tikubi00D_uv.sviex";
        var to = upperEndpointAssets.ReadMember(archive, upperUvCarrierName);
        global::XxModel uvTargetModel = model;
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

    private static CharacterFaceExpression? ConversationRestingFace(int personality)
    {
        // Personality selectors 5/6/7/8 feed brow, eyes, openness and mouth
        // (5359A0 / 5372F0); 5343D0 maps the base and registered columns.
        const string registry = "jg2p_00_00_00_00.lst";
        foreach (string pack in Assets.Instance.MemberPacks("jg2p05_", registry))
        {
            var registeredTable = Assets.Instance.ReadMember(pack, registry);
            if (Read(registeredTable, registered: true) is { } face)
            {
                return face;
            }
        }

        byte[]? basePersonalityTableBytes = Assets.Instance.ReadMember("jg2e00_00_00", "jg2e_00_01_00_00.lst");

        return Read(basePersonalityTableBytes, registered: false);

        CharacterFaceExpression? Read(byte[]? personalityTableBytes, bool registered)
        {
            if (personalityTableBytes is null)
            {
                return null;
            }

            foreach (string personalityRow in ShiftJis.GetString(personalityTableBytes).Split('\n'))
            {
                var columns = personalityRow.TrimEnd('\r').Split('\t');
                if (columns.Length < (registered ? 21 : 17) ||
                    !int.TryParse(columns[registered ? 1 : 0], out int personalityId) || personalityId != personality)
                {
                    continue;
                }

                float ReadNumber(int columnIndex, float fallback)
                {
                    return float.TryParse(
                        columns[columnIndex],
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out float parsedNumber) && float.IsFinite(parsedNumber) ? parsedNumber : fallback;
                }

                int eyeColumn = registered ? 11 : 7;
                int restingEyeExpressionIndex = (int)ReadNumber(eyeColumn, 0);
                int eyeOpennessColumn = registered ? 12 : 8;
                float restingEyeOpenness = ReadNumber(eyeOpennessColumn, 9);
                int mouthColumn = registered ? 13 : 9;
                int restingMouthExpressionIndex = (int)ReadNumber(mouthColumn, 0);
                int mouthOpennessColumn = registered ? 16 : 10;
                float restingMouthOpenness = ReadNumber(mouthOpennessColumn, 9);

                int browColumn = registered ? 10 : 6;
                int maximumColumn = registered ? 17 : 11;
                int minimumColumn = registered ? 18 : 12;

                return new(
                    restingEyeExpressionIndex,
                    restingEyeOpenness,
                    restingMouthExpressionIndex,
                    restingMouthOpenness,
                    false)
                {
                    Brow = (int)ReadNumber(browColumn, 0),
                    MouthWidthMaximum = ReadNumber(maximumColumn, DefaultMouthWidthMaximum),
                    MouthWidthMinimum = ReadNumber(minimumColumn, DefaultMouthWidthMinimum),
                };
            }

            return null;
        }
    }

    private static int PreviewClip(int personality, bool editing = false, bool conversation = false)
    {
        var assets = Assets.Instance;
        const string registry = "jg2p_00_00_00_00.lst";
        // The wardrobe opens on selector 4. Its general editing stance is selector 2 plus four.
        int editingClipOffset = editing ? EditingClipOffset : 0;
        foreach (string pack in assets.MemberPacks("jg2p05_", registry))
        {
            var registeredTable = assets.ReadMember(pack, registry);
            int clipColumn = conversation ? 14 : editing ? 8 : 9;
            if (FindClip(registeredTable, 1, clipColumn) is { } registered)
            {
                return registered + editingClipOffset;
            }
        }

        // 449B70 -> 53A2C0(selector 9) uses the conversation idle, not
        // selector 4's wardrobe pose in the unrelated HAE animation file.
        var stockTable = assets.ReadMember("jg2e00_00_00", "jg2e_00_01_00_00.lst");
        int stockColumn = conversation ? 15 : editing ? 3 : 5;

        return (FindClip(stockTable, 0, stockColumn)
            ?? (conversation ? DefaultConversationClip : editing ? 0 : 1)) + editingClipOffset;

        int? FindClip(byte[]? personalityTableBytes, int idColumn, int clipColumn)
        {
            if (personalityTableBytes is null)
            {
                return null;
            }

            foreach (var personalityRow in ShiftJis.GetString(personalityTableBytes).Split('\n'))
            {
                var columns = personalityRow.TrimEnd('\r').Split('\t');
                if (columns.Length > clipColumn && int.TryParse(columns[idColumn], out int personalityId) && personalityId == personality &&
                    int.TryParse(columns[clipColumn], out int clip))
                {
                    int selectedClip = clip + editingClipOffset;
                    if (CharacterPose.IsClipIndex(selectedClip))
                    {
                        return clip;
                    }
                }
            }

            return null;
        }
    }

    private static XxModel ReadModel(
        string pack,
        string name,
        CardModelOverrides? overrides = null)
    {
        var file = ReadModelAsset(
            pack,
            name,
            null,
            overrides);

        return ParseModelAsset(name, file, overrides);
    }

    internal static byte[]? ReadModelBytes(
        string pack,
        string name,
        string? registry,
        CardModelOverrides? overrides)
    {
        return ReadModelAsset(
            pack,
            name,
            registry,
            overrides)?.Bytes;
    }

    private static AssetFile? ReadModelAsset(
        string pack,
        string name,
        string? registry,
        CardModelOverrides? overrides)
    {
        var file = ReadMember(pack);
        if (file is not null || registry is null)
        {
            return file;
        }
        if (overrides is not null)
        {
            var resolved = overrides.ResolveArchive(pack, name);
            if (!resolved.Pack.Equals(pack, StringComparison.OrdinalIgnoreCase) || !resolved.Member.Equals(name, StringComparison.OrdinalIgnoreCase))
                return null;
        }

        foreach (string candidate in Assets.Instance.MemberPacks(registry, name))
        {
            if (ReadMember(candidate) is { } member)
            {
                return member;
            }
        }

        return null;

        AssetFile? ReadMember(string archive)
        {
            if (overrides is not null)
            {
                return overrides.ReadArchive(archive, name);
            }

            return Assets.Instance.ReadMember(archive, name) is { } registeredMemberBytes ? new AssetFile(name, registeredMemberBytes) : null;
        }
    }

    private static XxModel ParseModelAsset(string name, AssetFile? file, CardModelOverrides? overrides)
    {
        var model = ParseModel(name, file?.Bytes, overrides);

        return file!.IsReplacement ? model with
        {
            IsReplacement = true
        } : model;
    }

    internal static XxModel ParseModel(string name, byte[]? modelBytes, CardModelOverrides? overrides = null)
    {
        if (modelBytes is null)
        {
            string missingModelMessage = $"Missing character model '{name}'.";
            throw new InvalidDataException(missingModelMessage);
        }

        try
        {
            return Assets.Instance.ReadModel(modelBytes, overrides, name);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            string modelParseMessage = $"Could not read character model '{name}'. {error.Message}";
            throw new InvalidDataException(modelParseMessage, error);
        }
    }

    internal static HairPart? ReadHair(
        int hairPartIndex,
        byte slot,
        byte flip,
        CardModelOverrides? overrides,
        bool lowDetail = false)
    {
        global::System.FormattableString hairTableNameFormat = $"jg2e_00_02_{hairPartIndex:D2}_00.lst";
        string table = FormattableString.Invariant(hairTableNameFormat);
        if (Assets.Instance.ReadMember("jg2e00_00_00", table) is not { } hairTableBytes)
        {
            return null;
        }

        var rows = ShiftJis.GetString(hairTableBytes).Split('\n');
        if (slot + 1 < rows.Length)
        {
            var stockHairColumns = rows[slot + 1].Split('\t');
            if (stockHairColumns.Length > 3 && stockHairColumns[2].EndsWith(".xx", StringComparison.OrdinalIgnoreCase) &&
                ReadPart(stockHairColumns[1], stockHairColumns[2], stockHairColumns[3]) is { } part)
            {
                return part;
            }
        }
        if (slot == 0)
        {
            return null;
        }

        // Extended slots are registered by the corresponding play archives.
        global::System.FormattableString hairPackPrefixFormat = $"jg2e02_{hairPartIndex:D2}_";
        string group = FormattableString.Invariant(hairPackPrefixFormat);
        const string registry = "jg2p_00_00_00_00.lst";
        foreach (string candidate in Assets.Instance.MemberPacks(group, registry))
        {
            if (Assets.Instance.ReadMember(candidate, registry) is not { } hairRegistryBytes)
            {
                continue;
            }

            foreach (string line in ShiftJis.GetString(hairRegistryBytes).Split('\n'))
            {
                var registeredHairColumns = line.TrimEnd('\r').Split('\t');
                if (registeredHairColumns.Length > 9 && int.TryParse(registeredHairColumns[1], out int hairStyleSlot) && hairStyleSlot == slot &&
                    registeredHairColumns[6].EndsWith(".xx", StringComparison.OrdinalIgnoreCase) && ReadPart(registeredHairColumns[5], registeredHairColumns[6], registeredHairColumns[9]) is { } part)
                {
                    return part;
                }
            }
        }

        return null;

        HairPart? ReadPart(string archive, string template, string motionTemplate)
        {
            string archiveTemplate = archive;
            string archiveDetailSuffix = lowDetail ? "l" : "";
            string pack = archiveTemplate.Replace("%s", archiveDetailSuffix, StringComparison.Ordinal);
            global::System.FormattableString flipSuffixFormat = $"{flip:D2}";
            string flipSuffix = FormattableString.Invariant(flipSuffixFormat);
            string modelPrefix = lowDetail ? "L" : "AS";
            string name = template.Replace("%s", modelPrefix, StringComparison.Ordinal)
                .Replace("%02d", flipSuffix, StringComparison.Ordinal);
            var hair = ReadModelAsset(
                pack,
                name,
                null,
                overrides);
            if (hair is null)
            {
                return null;
            }

            if (lowDetail)
            {
                global::XxModel lowDetailHairModel = ParseModelAsset(name, hair, overrides);

                return new HairPart(lowDetailHairModel, null, null);
            }

            string motionName = motionTemplate.Replace("%s", "", StringComparison.Ordinal).Replace("%02d", flipSuffix, StringComparison.Ordinal);
            byte[]? motion = motionName.EndsWith(".xa", StringComparison.OrdinalIgnoreCase)
                ? (overrides is null ? Assets.Instance.ReadMember(pack, motionName) : overrides.ReadArchive(pack, motionName)?.Bytes)
                : null;

            global::XxModel hairModel = ParseModelAsset(name, hair, overrides);
            byte[]? hairMotionBytes = motion;
            string hairArchive = pack;
            string hairPhysicsName = Path.ChangeExtension(name, ".bps");
            global::BpsModel? hairPhysics = ReadPhysics(
                hairArchive,
                hairPhysicsName,
                null,
                overrides);

            return new HairPart(hairModel, hairMotionBytes, hairPhysics);
        }
    }

    private static XxFrame Attachment(XxModel model, string name)
    {
        var attachment = Frames(model.Root).FirstOrDefault(
            frame => frame.Name == name || (frame.AauTransformParent && frame.Children[0].Name == name));
        if (attachment is not null)
        {
            return attachment;
        }
        string message = $"Missing character attachment '{name}'.";
        throw new InvalidDataException(message);
    }

    internal static IEnumerable<MeshInstance3D> Meshes(Node model)
    {
        foreach (var modelChild in model.GetChildren())
        {
            if (modelChild is MeshInstance3D mesh)
            {
                yield return mesh;
            }
            else if (modelChild is CharacterTongue tongue)
            {
                foreach (var nested in tongue.GetChildren().OfType<MeshInstance3D>())
                {
                    yield return nested;
                }
            }
        }
    }

    internal static IEnumerable<XxFrame> Frames(XxFrame frame)
    {
        yield return frame;
        foreach (var childFrame in frame.Children)
        {
            foreach (var descendant in Frames(childFrame))
            {
                yield return descendant;
            }
        }
    }

    // AA2Play 0x52DBC0: adjust only this global frame, leaving descendant globals intact.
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
            var local = pose is not null && pose.TryGetValue(frame.Name, out var animated) ? animated : frame.Transform;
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

    private readonly record struct CardShadowMaterialKey(Color Color, float Facing, float Blur, bool Receiver);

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
        skinRig?.AddFrames(rootFrame, frames);
        var materials = new Dictionary<(int, bool, bool, byte, XxOutline?, bool, XxHairGloss?, bool, CardShadowMaterialKey?), Material>();
        var visibility = editableMeshes is null ? new Dictionary<XxFrame, bool>() : CharacterMeshVisibility.Resolve(sourceModel, appearance.AppearanceSettings, appearance.UseCase);
        foreach (var frame in Frames(rootFrame))
        {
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
                if (frames.TryGetValue(bone.Name, out var transform) ||
                    (shared is not null && shared.TryGetValue(bone.Name, out transform)))
                {
                    bones[bone.VertexBoneIndex] = transform * bone.Bind;
                    if (closedFrames is not null && closedFrames.TryGetValue(bone.Name, out var closedTransform) &&
                        closedTransform != transform)
                    {
                        (closedBones ??= [])[bone.VertexBoneIndex] = closedTransform * bone.Bind;
                    }
                }
                if (skin is not null && skinRig!.Find(bone.Name) is var skeletonBoneIndex && skeletonBoneIndex >= 0)
                {
                    slots[bone.VertexBoneIndex] = skin.GetBindCount();
                    skin.AddBind(skeletonBoneIndex, bone.Bind);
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
            foreach (var originalSurfaceData in frame.Surfaces)
            {
                var surface = originalSurfaceData;
                if (surface.MaterialIndex < 0)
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

                var outline = native.Color.A == 1 ? surface.Outline : null;
                CardShadowMaterialKey? shadow = null;
                if (surface.HasShadowOverride)
                {
                    bool receivesShadow = frame.ShadowReceiver && surface.ShadowReceiver;
                    surface = surface with
                    {
                        ShadowReceiver = receivesShadow
                    };
                    shadow = new CardShadowMaterialKey(
                        surface.ShadowColor,
                        surface.ShadowFacing,
                        surface.ShadowBlur,
                        receivesShadow);
                }
                var materialKey = (surface.MaterialIndex, frame.Toon, surface.TwoSided, surface.AlphaCutoff,
                    outline, surface.Gloss, surface.SphericalGloss, (surface.Flags & 0x02) != 0, shadow);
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
                            sourceModel.Textures,
                            frame.Toon,
                            surface,
                            outline,
                            glossFrame);
                    }
                    materials.Add(materialKey, material);
                }
                global::Godot.ArrayMesh targetMesh = mesh;
                global::XxSurface sourceSurface = surface;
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
                var instance = new MeshInstance3D
                {
                    Name = frame.Name,
                    Mesh = mesh
                };
                if (frame.Name.Length > FramePartNameOffset)
                {
                    var framePart = frame.Name.AsSpan(FramePartNameOffset);
                    if (IsNudeDetailFrame(framePart, true) || IsNudeDetailFrame(framePart, false))
                    {
                        instance.SetMeta(CharacterDisplaySettings.BodyDetailMetadata, true);
                        instance.Visible = GameSettings.Instance?.GetValue("system", "show_body_detail").AsBool() ?? true;
                    }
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
                        bool bodyDetail = instance.GetMeta(CharacterDisplaySettings.BodyDetailMetadata, false).AsBool();
                        bool showDetail = !bodyDetail || (GameSettings.Instance?.GetValue("system", "show_body_detail").AsBool() ?? true);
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

    internal static void AddSurface(
        ArrayMesh mesh,
        XxSurface surface,
        Dictionary<int, Transform3D> bones,
        Transform3D frame,
        Material material,
        Dictionary<int, int>? slots,
        int fallback,
        XxVertex[]? closed,
        Dictionary<int, Transform3D>? closedBones,
        Transform3D closedFrame)
    {
        if (surface.Vertices.Length == 0 || surface.Indices.Length == 0)
        {
            return;
        }

        var positions = new Vector3[surface.Vertices.Length];
        var normals = new Vector3[positions.Length];
        var uvs = new Vector2[positions.Length];
        var skinIndices = slots is null ? [] : new int[positions.Length * MaximumBoneInfluences];
        var skinWeights = slots is null ? [] : new float[positions.Length * MaximumBoneInfluences];
        bool animateBlink = mesh.GetBlendShapeCount() != 0;
        var closedPositions = animateBlink ? new Vector3[positions.Length] : [];
        var closedNormals = animateBlink ? new Vector3[positions.Length] : [];
        for (int vertexIndex = 0; vertexIndex < positions.Length; vertexIndex++)
        {
            var vertex = surface.Vertices[vertexIndex];
            var closedVertex = closed?[vertexIndex] ?? vertex;
            float total = 0;
            for (int influenceIndex = 0; influenceIndex < MaximumBoneInfluences; influenceIndex++)
            {
                int bone = (byte)(vertex.BoneIndices >> (BoneIndexBits * influenceIndex));
                float influenceWeight = influenceIndex == MaximumBoneInfluences - 1 ? 1 - vertex.Weights.X - vertex.Weights.Y - vertex.Weights.Z : vertex.Weights[influenceIndex];
                if (bone == byte.MaxValue || influenceWeight <= 0)
                {
                    continue;
                }

                if (slots is not null)
                {
                    if (!slots.TryGetValue(bone, out int slot))
                    {
                        continue;
                    }

                    skinIndices[vertexIndex * MaximumBoneInfluences + influenceIndex] = slot;
                    skinWeights[vertexIndex * MaximumBoneInfluences + influenceIndex] = influenceWeight;
                }
                else
                {
                    if (!bones.TryGetValue(bone, out var transform))
                    {
                        continue;
                    }

                    positions[vertexIndex] += (transform * vertex.Position) * influenceWeight;
                    normals[vertexIndex] += (transform.Basis * vertex.Normal) * influenceWeight;
                    if (animateBlink)
                    {
                        var blinkTransform = closedBones?.GetValueOrDefault(bone, transform) ?? transform;
                        closedPositions[vertexIndex] += (blinkTransform * closedVertex.Position) * influenceWeight;
                        closedNormals[vertexIndex] += (blinkTransform.Basis * closedVertex.Normal) * influenceWeight;
                    }
                }
                total += influenceWeight;
            }
            if (slots is not null)
            {
                positions[vertexIndex] = vertex.Position;
                normals[vertexIndex] = vertex.Normal.Normalized();
                if (animateBlink)
                {
                    closedPositions[vertexIndex] = closedVertex.Position;
                    closedNormals[vertexIndex] = closedVertex.Normal.Normalized();
                }
                if (total == 0)
                {
                    skinIndices[vertexIndex * MaximumBoneInfluences] = fallback;
                    skinWeights[vertexIndex * MaximumBoneInfluences] = 1;
                }
                else
                {
                    for (int influenceIndex = 0; influenceIndex < MaximumBoneInfluences; influenceIndex++)
                    {
                        skinWeights[vertexIndex * MaximumBoneInfluences + influenceIndex] /= total;
                    }
                }
            }
            else
            {
                positions[vertexIndex] = total > 0 ? positions[vertexIndex] / total : frame * vertex.Position;
                normals[vertexIndex] = (total > 0 ? normals[vertexIndex] : frame.Basis * vertex.Normal).Normalized();
                if (animateBlink)
                {
                    closedPositions[vertexIndex] = total > 0 ? closedPositions[vertexIndex] / total : closedFrame * closedVertex.Position;
                    closedNormals[vertexIndex] = (total > 0 ? closedNormals[vertexIndex] : closedFrame.Basis * closedVertex.Normal).Normalized();
                }
            }
            uvs[vertexIndex] = vertex.Uv;
        }
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = positions;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        arrays[(int)Mesh.ArrayType.Index] = surface.Indices;
        if (slots is not null)
        {
            arrays[(int)Mesh.ArrayType.Bones] = skinIndices;
            arrays[(int)Mesh.ArrayType.Weights] = skinWeights;
        }
        var shapes = new Godot.Collections.Array<Godot.Collections.Array>();
        if (animateBlink)
        {
            using var shape = new Godot.Collections.Array();
            shape.Resize((int)Mesh.ArrayType.Max);
            shape[(int)Mesh.ArrayType.Vertex] = closedPositions;
            shape[(int)Mesh.ArrayType.Normal] = closedNormals;
            shapes.Add(shape);
        }
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, shapes);
        global::Godot.ArrayMesh targetMesh = mesh;
        int surfaceIndex = mesh.GetSurfaceCount() - 1;
        targetMesh.SurfaceSetMaterial(surfaceIndex, material);
    }

    private static bool ClothingFrame(
        string name,
        string prefix,
        bool male,
        int slot,
        int bodyVariant,
        bool encounter)
    {
        if (encounter && male && name == "S00_O_gomu00")
        {
            return true;
        }

        if (slot <= (male ? LastMaleStockOutfit : LastFemaleStockOutfit))
        {
            return bodyVariant == 1 ? BodyFrame(
                name,
                prefix,
                male,
                slot) || (encounter && male && name is "S00_O_dan0" or "S00_O_dan1" or "S00_O_dan01") :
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
            if (mesh.Name == "S00_O_gomu00")
            {
                mesh.Visible = enabled && CharacterMeshVisibility.Visible(mesh, true);
            }
        }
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
        (male ? part is "dan0" or "dan1" or "dan01" : part is "Smoza00" or "Smoza01");
    }

    private static string LegFrame(bool male, int sock, int shoe)
    {
        if (male)
        {
            return (shoe, sock) switch
            {
                (0, 1) => "kutusita",
                (1, 0) => "AU",
                (1, 1) => "uwabaki",
                (2, 0) => "AK",
                (2, 1) => "kawa",
                (3, 0) => "AS",
                (3, 1) => "shoes",
                _ => "asi",
            };
        }

        string[] socks = ["A", "KO", "KH", "KR", "KC", "KP"];
        if (sock >= socks.Length || shoe >= ShoeSelectionCount || (sock == 0 && shoe == 0))
        {
            return "asi";
        }

        return socks[sock] + " UKSP"[shoe].ToString().Trim();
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

    private sealed class Appearance
    {
        private enum GarmentPart
        {
            None = -1,
            Primary = 0,
            Secondary = 1,
            Tertiary = 2,
            Quaternary = 3,
            Skirt = 4,
            SecondarySkirt = 5,
            Underwear = 6,
            Socks = 7,
            IndoorShoes = 8,
            OutdoorShoes = 9
        }

        private enum ShaderGlossMode
        {
            None = 0,
            Specular = 1,
            Reflection = 2
        }

        internal const int GarmentPartCount = 10;
        private const int OutfitPaletteOffset = 8;
        private const int MaximumPatternId = 999;
        private const float DefaultCutoutThreshold = 0.5f;
        private const float MinimumGlossDeterminant = 0.00001f;
        private const float MinimumGlossPower = 0.001f;
        private const float ChromaticSaturationThreshold = 0.0001f;
        private const float SaturatedGarmentThreshold = 0.8999f;
        private const float NeutralGarmentShade = 45;
        private const float SaturatedGarmentShade = 80;
        private const float GarmentShadowInputMinimum = 30;
        private const float GarmentShadowRange = 150;
        private const float GarmentShadowInputRange = 120;
        private const float RampInputMinimum = 30;
        private const float RampInputMaximum = 235;
        private const float RampValueMinimum = 100;
        private const float RampValueRange = 135;
        private const float RampInputRange = 205;
        private const float NeutralRampByte = 230;
        private const float RampSaturationBase = 0.05f;
        private const float RampSaturationOffset = 0.01f;
        private const float RampSaturationScale = 3.448276f;
        private const float MinimumShadowByte = 20;
        private const float SkinMaximumHueDegrees = 40;
        private const float SkinMaximumSaturation = 0.3f;
        private const float SkinMinimumValueByte = 100;
        private const int DegreesPerRevolution = 360;
        private const int RgbChannels = 3;
        private const int ByteValues = 256;
        private const int AlphaLookupStride = ByteValues * RgbChannels;
        private const int PaletteLookupLimit = 16;
        private const int TanSlotOffset = 0x445;
        private const int TanOpacityOffset = 0x446;
        private const uint DefaultTanColor = 0xff8c4b2a;
        private const float TanShadowRed = 140 / 255f;
        private const float TanShadowGreen = 47 / 255f;
        private static readonly byte[] PngSignature = Convert.FromHexString("89504E470D0A1A0A");
        private const int LipShadeFirstColumn = 108;
        private const int LipShadeLastColumn = 148;
        private const float LipShadeBlend = 0.7f;
        private static readonly int[] SockRampSlots = [0, 1, 3, 2, 4];
        private enum Palette
        {
            None = 0, Skin = 1, Hair = 2, Garment = 3, Iris = 4, Ramp
= 5
        }
        private readonly record struct Pattern(ImageTexture Decal, ImageTexture? Ramp);

        private readonly Dictionary<string, ImageTexture?> _textures = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (AssetFile? AssetSource, Color Tint, ImageTexture? Texture)> _garmentTextures =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, List<Action>>? _garmentUpdates;
        private readonly Color[] _outfit = new Color[GarmentPartCount];
        private Color _skin;
        private Color _hair;
        private Color _glasses;
        private Color _brows;
        private Color _leftEye;
        private Color _rightEye;
        private string _bodyHairTexture;
        private Color _bodyHairTint;
        private string _bodyDetailTexture;
        private float _bodyDetailOpacity;
        private byte _bodyTextureSlot;
        private readonly string _prefix;
        private readonly int _height;
        private readonly int _faceSlot;
        private readonly CharacterSkinTextures _skinTextures;
        private byte _tanSlot;
        private float _tanOpacity;
        private readonly int _iris;
        private readonly int _highlight;
        private readonly int _slot;
        private readonly int _sock;
        private readonly int _shoe;
        private WardrobePatterns.Settings _skirt;
        private WardrobePatterns.Settings _underwear;
        private readonly CardModelOverrides? _overrides;
        private readonly CharacterExternalTextures _externalTextures;
        private readonly bool _outdoorShoes;
        private readonly Dictionary<int, (WardrobePatterns.Settings Style, Pattern? Texture)> _patterns = new();
        private ImageTexture? _hairGloss;
        private bool _hairGlossRead;
        public bool Lipstick
        {
            get;
        }
        public bool KeepLip
        {
            get; set;
        }
        internal CharacterSkinTextures SkinTextures => _skinTextures;
        internal CharacterAppearanceSettings? AppearanceSettings => _overrides?.Appearance;
        internal WardrobeSlot UseCase
        {
            get; set;
        }
        internal bool KeepHiddenMeshes
        {
            get; init;
        }
        private sealed record EditableMesh(CharacterMeshPart Part, bool Original, IReadOnlyList<int> HiddenSurfaces);
        private readonly Dictionary<MeshInstance3D, EditableMesh> _editableMeshes = [];
        private StandardMaterial3D? _hiddenSurfaceMaterial;

        internal void RegisterMeshVisibility(
            MeshInstance3D mesh,
            CharacterMeshPart part,
            bool original,
            IReadOnlyList<int> hiddenSurfaces)
        {
            var binding = new EditableMesh(part, original, hiddenSurfaces);
            _editableMeshes.Add(mesh, binding);
            ApplyMeshVisibility(mesh, binding);
        }

        internal void SetOriginalMeshVisibility(MeshInstance3D mesh, bool original)
        {
            if (_editableMeshes.TryGetValue(mesh, out var binding))
            {
                _editableMeshes[mesh] = binding with
                {
                    Original = original
                };
            }
        }

        internal void RefreshMeshVisibility()
        {
            foreach (var (mesh, binding) in _editableMeshes)
            {
                ApplyMeshVisibility(mesh, binding);
            }
        }

        private void ApplyMeshVisibility(MeshInstance3D mesh, EditableMesh binding)
        {
            var rule = AppearanceSettings?.MeshVisibility?.LastOrDefault(
                rule => rule.UseCase == UseCase && rule.Model.Equals(binding.Part.Model, StringComparison.OrdinalIgnoreCase) && rule.Frame == binding.Part.Path);
            if (rule is not null)
            {
                CharacterMeshVisibility.SetOverride(mesh, rule.Visible);
            }
            else if (mesh.HasMeta("character_mesh_visibility_override"))
            {
                mesh.RemoveMeta("character_mesh_visibility_override");
            }
            mesh.Visible = rule?.Visible ?? binding.Original;
            foreach (int surface in binding.HiddenSurfaces)
            {
                if (rule?.Visible == true)
                {
                    mesh.SetSurfaceOverrideMaterial(surface, null);
                }
                else
                {
                    _hiddenSurfaceMaterial ??= new StandardMaterial3D
                    {
                        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                        AlbedoColor = new Color(1, 1, 1, 0)
                    };
                    mesh.SetSurfaceOverrideMaterial(surface, _hiddenSurfaceMaterial);
                }
            }
        }
        internal CharacterSkinLiquidTextures? SkinLiquid
        {
            get; set;
        }
        private int _lipColor;
        private float _lipOpacity;
        public HashSet<string> FaceLayers
        {
            get;
        }

        public Appearance(
            ReadOnlySpan<byte> card,
            ReadOnlySpan<byte> outfit,
            bool male,
            int height,
            int slot,
            CardModelOverrides? overrides,
            bool outdoorShoes,
            bool editWardrobe)
        {
            _garmentUpdates = editWardrobe ? [] : null;
            _overrides = overrides;
            _externalTextures = CharacterExternalTextures.Read(card, overrides);
            _outdoorShoes = outdoorShoes;
            _prefix = male ? "s00" : "a00";
            _height = male ? height : 0;
            _faceSlot = card[CardFaceSlotOffset];
            _skinTextures = CharacterSkinTextures.Read(male, overrides);
            _tanSlot = card[TanSlotOffset];
            _tanOpacity = card[TanOpacityOffset] * PercentReciprocal;
            _slot = slot;
            _sock = outfit[5];
            _shoe = outfit[outdoorShoes ? 7 : 6];
            _skirt = WardrobePatterns.Read(outfit, skirt: true);
            _underwear = WardrobePatterns.Read(outfit, skirt: false);
            _iris = card[0x452];
            _highlight = card[0x453];
            _skin = ReadColor(card, 0x438);
            FormattableString bodyHairName = $"{_prefix}_02_00_00_{card[0x43c]:D2}.tga";
            _bodyHairTexture = FormattableString.Invariant(bodyHairName);
            _bodyHairTint = ReadColor(card, 0x43e) with
            {
                A = card[0x43d] * PercentReciprocal
            };
            _bodyDetailTexture = _skinTextures.Texture(
                "tikubi_00",
                _height,
                male ? 0 : card[0x442],
                card[0x443]) ?? "";
            float bodyDetailOpacity = card[0x444] * PercentReciprocal;
            _bodyDetailOpacity = Mathf.Min(1, bodyDetailOpacity);
            _bodyTextureSlot = card[CardMosaicOffset];
            _hair = ReadColor(card, 0x686);
            _glasses = ReadColor(card, 0x676);
            _brows = ReadColor(card, 0x660);
            _leftEye = ReadColor(card, 0x664);
            _rightEye = ReadColor(card, 0x668);
            Lipstick = !male && card[0x675] != 0;
            _lipColor = card[0x674];
            float lipOpacity = card[0x675] * PercentReciprocal;
            _lipOpacity = Mathf.Clamp(lipOpacity, 0, 1);
            FaceLayers = [];
            RefreshFaceLayers(card);
            for (int garmentPartIndex = 0; garmentPartIndex < _outfit.Length; garmentPartIndex++)
            {
                int paletteByteOffset = OutfitPaletteOffset + RgbaBytes * garmentPartIndex;
                _outfit[garmentPartIndex] = ReadColor(outfit, paletteByteOffset);
            }
        }

        internal void RefreshFaceLayers(ReadOnlySpan<byte> cardFields)
        {
            FaceLayers.Clear();
            int shape = cardFields[CardIrisShapeOffset];
            int eyelidStyleIndex = _prefix == "s00" ? 0 : cardFields[CardEyelidOffset];
            int upperLash = _prefix == "s00" ? 0 : cardFields[CardUpperLashOffset];
            int lowerLash = _prefix == "s00" ? 0 : cardFields[CardLowerLashOffset];
            FaceLayers.UnionWith([$"meL{shape}", $"meR{shape}", $"mehiL{shape}", $"mehiR{shape}", $"mabuta{eyelidStyleIndex}",
                $"matugeU{upperLash}", $"matugeU{upperLash}t", $"matugeS{lowerLash}"]);
            if (_prefix != "s00")
            {
                string[] moles = ["hokuroLU", "hokuroRU", "hokuroLS", "hokuroRS"];
                for (int moleIndex = 0; moleIndex < moles.Length; moleIndex++)
                {
                    if (cardFields[CardMoleOffset + moleIndex] != 0)
                    {
                        FaceLayers.Add(moles[moleIndex]);
                    }
                }
            }
        }

        internal static readonly int[] PaletteOffsets = [0x438, 0x686, 0x676, 0x660, 0x664, 0x668];
        private readonly Dictionary<int, List<Action>> _paletteUpdates = [];
        private readonly Dictionary<Material, List<Action>> _paletteMaterialUpdates = [];

        internal void ReleasePaletteMaterials(IEnumerable<MeshInstance3D> meshes)
        {
            foreach (var mesh in meshes)
            {
                for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
                {
                    var material = mesh.Mesh.SurfaceGetMaterial(surface);
                    if (!_paletteMaterialUpdates.Remove(material, out var removed))
                    {
                        continue;
                    }
                    foreach (var updates in _paletteUpdates.Values)
                    {
                        updates.RemoveAll(
                            removed.Contains);
                    }
                }
            }
        }
        private readonly List<Action> _lipUpdates = [];
        private readonly List<Action> _mosaicUpdates = [];
        private readonly List<Action> _bodyDetailUpdates = [];

        internal void RefreshSkin()
        {
            _textures.Clear();
            if (_paletteUpdates.TryGetValue(CardSkinColorOffset, out var updates))
            {
                foreach (var update in updates)
                {
                    update();
                }
            }
        }

        public void RefreshPalette(ReadOnlySpan<byte> cardFields)
        {
            byte tanSlot = cardFields[TanSlotOffset];
            float tanOpacity = cardFields[TanOpacityOffset] * PercentReciprocal;
            if (_tanSlot != tanSlot || _tanOpacity != tanOpacity)
            {
                _tanSlot = tanSlot;
                _tanOpacity = tanOpacity;
                RefreshSkin();
            }
            byte mosaic = cardFields[CardMosaicOffset];
            if (_bodyTextureSlot != mosaic)
            {
                _bodyTextureSlot = mosaic;
                foreach (var update in _mosaicUpdates)
                {
                    update();
                }
            }
            string hairTexture = $"{_prefix}_02_00_00_{cardFields[0x43c]:D2}.tga";
            Color hairTint = ReadColor(cardFields, 0x43e) with
            {
                A = cardFields[0x43d] * PercentReciprocal
            };
            string detailTexture = _skinTextures.Texture(
                "tikubi_00",
                _height,
                _prefix == "s00" ? 0 : cardFields[0x442],
                cardFields[0x443]) ?? "";
            float unclampedDetailOpacity = cardFields[0x444] * PercentReciprocal;
            float detailOpacity = Mathf.Min(1, unclampedDetailOpacity);
            bool detailChanged = hairTexture != _bodyHairTexture || hairTint != _bodyHairTint || detailTexture != _bodyDetailTexture || detailOpacity != _bodyDetailOpacity;
            _bodyHairTexture = hairTexture;
            _bodyHairTint = hairTint;
            _bodyDetailTexture = detailTexture;
            _bodyDetailOpacity = detailOpacity;
            if (detailChanged)
            {
                foreach (var update in _bodyDetailUpdates)
                {
                    update();
                }
            }

            Color[] previousPaletteColors = [_skin, _hair, _glasses, _brows, _leftEye, _rightEye];
            int lipColor = cardFields[0x674];
            float unclampedLipOpacity = cardFields[0x675] * PercentReciprocal;
            float opacity = Mathf.Clamp(unclampedLipOpacity, 0, 1);
            if (lipColor != _lipColor || opacity != _lipOpacity)
            {
                _lipColor = lipColor;
                _lipOpacity = opacity;
                foreach (var update in _lipUpdates)
                {
                    update();
                }
            }
            _skin = ReadColor(cardFields, 0x438);
            _hair = ReadColor(cardFields, 0x686);
            _glasses = ReadColor(cardFields, 0x676);
            _brows = ReadColor(cardFields, 0x660);
            _leftEye = ReadColor(cardFields, 0x664);
            _rightEye = ReadColor(cardFields, 0x668);
            for (int paletteIndex = 0; paletteIndex < PaletteOffsets.Length; paletteIndex++)
            {
                if (previousPaletteColors[paletteIndex] != ReadColor(cardFields, PaletteOffsets[paletteIndex]) && _paletteUpdates.TryGetValue(PaletteOffsets[paletteIndex], out var updates))
                {
                    foreach (var update in updates)
                    {
                        update();
                    }
                }
            }
        }

        public void RefreshPart(ReadOnlySpan<byte> outfit, int part)
        {
            if (_garmentUpdates is null || !_garmentUpdates.TryGetValue(part, out var updates))
            {
                return;
            }

            int paletteByteOffset = OutfitPaletteOffset + RgbaBytes * part;
            var tint = ReadColor(outfit, paletteByteOffset);
            var skirt = (GarmentPart)part == GarmentPart.Skirt ? WardrobePatterns.Read(outfit, skirt: true) : _skirt;
            var underwear = (GarmentPart)part == GarmentPart.Underwear ? WardrobePatterns.Read(outfit, skirt: false) : _underwear;
            if (tint == _outfit[part] && skirt == _skirt && underwear == _underwear)
            {
                return;
            }

            _outfit[part] = tint;
            _skirt = skirt;
            _underwear = underwear;
            foreach (var update in updates)
            {
                update();
            }
        }

        public Material Material(
            XxMaterial native,
            Dictionary<string, byte[]> textures,
            bool toon,
            XxSurface surface,
            XxOutline? outline,
            Transform3D glossFrame,
            bool track = true)
        {
            if (CharacterFaceEffects.IsEffectMaterial(native.Name))
            {
                ImageTexture? effectTexture = null;
                if (textures.TryGetValue(native.Texture, out var effectBytes))
                {
                    var replacement = _overrides?.FindTexture(native.Texture);
                    string name = replacement?.Name ?? native.Texture;
                    byte[] effectTextureBytes = replacement?.Bytes ?? effectBytes;
                    effectTexture = Decode(name, effectTextureBytes);
                }

                return CharacterFaceEffects.CreateMaterial(native, effectTexture, surface);
            }
            int separator = native.Name.IndexOf("_M_", StringComparison.Ordinal);
            string part = separator >= 0 ? native.Name[(separator + 3)..] : native.Name;
            if (part is "tikubi_00" or "Kmoza_00")
            {
                bool hair = part == "Kmoza_00";
                global::XxMaterial detailNativeMaterial = native;
                global::System.Collections.Generic.Dictionary<string, byte[]> detailEmbeddedTextures = textures;
                global::XxSurface detailSurface = surface;
                string detailTextureName = hair ? _bodyHairTexture : _bodyDetailTexture;
                global::Godot.Color selectedDetailTint = hair ? _bodyHairTint : new Color(
                    1,
                    1,
                    1,
                    _bodyDetailOpacity);
                var detail = BodyDetailMaterial(
                    detailNativeMaterial,
                    detailEmbeddedTextures,
                    detailSurface,
                    detailTextureName,
                    selectedDetailTint,
                    hair);
                if (track)
                {
                    var properties = surface with
                    {
                        Vertices = [],
                        Indices = []
                    };
                    _bodyDetailUpdates.Add(
                        () =>
                    {
                        string name = hair ? _bodyHairTexture : _bodyDetailTexture;
                        var detailTint = hair ? _bodyHairTint : new Color(
                            1,
                            1,
                            1,
                            _bodyDetailOpacity);
                        using var fresh = BodyDetailMaterial(
                            native,
                            textures,
                            properties,
                            name,
                            detailTint,
                            hair);
                        if (detail is ShaderMaterial shader && fresh is ShaderMaterial updatedDetailShader)
                        {
                            foreach (string shaderParameterName in new[]
                            {
                                "hair_mask",
                                "sharp_hair_mask",
                                "use_sharp_hair_mask",
                                "card_tint",
                                "two_sided"
                            })
                            {
                                global::Godot.ShaderMaterial detailShader = shader;
                                global::Godot.StringName detailParameterName = shaderParameterName;
                                global::Godot.Variant detailParameterValue = updatedDetailShader.GetShaderParameter(shaderParameterName);
                                detailShader.SetShaderParameter(detailParameterName, detailParameterValue);
                            }
                        }
                        else if (detail is StandardMaterial3D standard && fresh is StandardMaterial3D nextStandard)
                        {
                            standard.AlbedoColor = nextStandard.AlbedoColor;
                            standard.AlbedoTexture = nextStandard.AlbedoTexture;
                        }
                    });
                }

                return detail;
            }
            string? skinTexture = _skinTextures.Texture(
                part,
                part == "kao" ? _faceSlot : _height,
                0,
                0);
            (string File, Color Tint, Palette Palette) layer = part switch
            {
                _ when skinTexture is not null => (skinTexture, _skin, Palette.Skin),
                "kami" => ("a00_20_00_00_00.tga", _hair, Palette.Hair),
                "kutibil" => ($"{_prefix}_14_00_00_{_lipColor:D2}.tga", Colors.White, Palette.None),
                "megane_00" when native.Name.StartsWith("AS00_", StringComparison.Ordinal) => ("", _glasses, Palette.None),
                "mayu" => ("", _brows, Palette.None),
                "meL" => ($"{_prefix}_12_00_00_{_iris:D2}.bmp", _leftEye, Palette.Iris),
                "meR" => ($"{_prefix}_12_00_00_{_iris:D2}.bmp", _rightEye, Palette.Iris),
                "mehi" => ($"{_prefix}_13_00_00_{_highlight:D2}.bmp", Colors.White, Palette.None),
                _ => ("", Colors.White, Palette.None),
            };
            AssetFile? external = part switch
            {
                "meL" => _externalTextures.LeftEye,
                "meR" => _externalTextures.RightEye,
                "mehi" => _externalTextures.Highlight,
                _ => null
            };
            var meshReplacement = _overrides?.FindTexture(native.Texture);
            ImageTexture? texture = meshReplacement is not null
                ? Decode(meshReplacement.Name, meshReplacement.Bytes)
                : external is not null
                ? Decode(
                    external.Name,
                    external.Bytes,
                    layer.Palette,
                    layer.Tint)
                : layer.File.Length == 0 ? null : layer.Palette == Palette.Skin
                ? SkinTexture(layer.File, part)
                : ArchiveTexture(
                    MakerTextures,
                    layer.File,
                    layer.Palette,
                    layer.Tint);
            if (part == "Smoza_00" && native.Texture.StartsWith("AS00_03_00_", StringComparison.OrdinalIgnoreCase))
            {
                // AA2Play 0x52D180 uses card+0x469 for this texture family. AAU changes its extension.
                global::System.FormattableString bodyTextureStemFormat = $"AS00_03_00_{_bodyTextureSlot:D2}_00";
                string stem = FormattableString.Invariant(bodyTextureStemFormat);
                string tgaName = stem + ".tga";
                texture = ArchiveTexture(
                    MakerTextures,
                    tgaName,
                    Palette.None,
                    Colors.White);
                if (texture is null)
                {
                    string bmpName = stem + ".bmp";
                    texture = ArchiveTexture(
                        MakerTextures,
                        bmpName,
                        Palette.None,
                        Colors.White);
                }
            }
            Color tint = texture is null || part == "mayu" ? layer.Tint : Colors.White;
            int garment = OutfitColor(part);
            if ((GarmentPart)garment == GarmentPart.IndoorShoes && _outdoorShoes)
            {
                garment = (int)GarmentPart.OutdoorShoes;
            }

            if (garment >= 0)
            {
                tint = _outfit[garment];
                string decal = GarmentDecal(garment);
                if (decal.Length > 0)
                {
                    string garmentDecalName = $"{_prefix}_{decal}.tga";
                    texture = ArchiveTexture(
                        "jg2p03_00_00",
                        garmentDecalName,
                        Palette.Garment,
                        tint);
                }

                if (texture is not null)
                {
                    tint = Colors.White;
                }
            }
            var pattern = _prefix == "a00" && part is "Lo_00" or "sitagi_00" ? ClothingPattern(garment) : null;
            if (pattern is { } patterned)
            {
                texture = patterned.Decal;
                tint = Colors.White;
            }
            if (texture is null && part != "mayu" && textures.TryGetValue(native.Texture, out var raw))
            {
                bool useEmbedded = true;
                if (garment >= 0)
                {
                    string garmentPrefix = "d" + _prefix;
                    useEmbedded = !native.Texture.StartsWith(garmentPrefix, StringComparison.OrdinalIgnoreCase);
                }
                if (useEmbedded)
                {
                    var replacement = _overrides?.FindTexture(native.Texture);
                    string embeddedTextureName = replacement?.Name ?? native.Texture;
                    byte[] embeddedTextureBytes = replacement?.Bytes ?? raw;
                    texture = Decode(embeddedTextureName, embeddedTextureBytes);
                }
            }

            if (texture is not null && layer.Palette == Palette.Skin)
            {
                texture = ApplySkinLiquid(part, texture);
            }

            using var image = texture?.GetImage();
            bool cutout = image?.DetectAlpha() is Image.AlphaMode.Blend or Image.AlphaMode.Bit;
            float cutoff = surface.AlphaCutoff > 0 ? surface.AlphaCutoff / (float)byte.MaxValue : cutout ? DefaultCutoutThreshold : 0f;
            bool cardShadowReceiver = surface.HasShadowOverride && surface.ShadowReceiver;
            Material material = toon && (layer.Palette is Palette.Skin or Palette.Hair || garment >= 0 || cardShadowReceiver)
                ? ToonMaterial(
                    native,
                    texture,
                    tint,
                    layer.Palette,
                    garment,
                    surface,
                    cutoff,
                    pattern,
                    textures,
                    glossFrame,
                    track)
                : new StandardMaterial3D
                {
                    ResourceName = native.Name,
                    AlbedoColor = part == "kutibil" ? new Color(
                        1,
                        1,
                        1,
                        _lipOpacity) : tint == Colors.White && texture is null ? native.Color : tint,
                    AlbedoTexture = texture,
                    TextureFilter = part is "meL" or "meR" or "mehi" || (GarmentPart)garment == GarmentPart.Socks
                        ? BaseMaterial3D.TextureFilterEnum.Linear : BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                    CullMode = surface.TwoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Front,
                    BlendMode = part == "mehi" ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
                    DepthDrawMode = part == "mehi" ? BaseMaterial3D.DepthDrawModeEnum.Disabled : BaseMaterial3D.DepthDrawModeEnum.OpaqueOnly,
                    AlphaScissorThreshold = cutoff,
                    Transparency = part is "mehi" or "kutibil" ? BaseMaterial3D.TransparencyEnum.Alpha
                        : cutout ? BaseMaterial3D.TransparencyEnum.AlphaScissor : BaseMaterial3D.TransparencyEnum.Disabled,
                };

            if (outline is { } edge && (edge.Rate > 0 || edge.Limits.X > 0))
            {
                var pass = new ShaderMaterial
                {
                    Shader = GD.Load<Shader>("res://game/shaders/character_outline.gdshader")
                };
                if (texture is not null && cutoff > 0)
                {
                    pass.SetShaderParameter("decal", texture);
                }

                pass.SetShaderParameter("alpha_cutoff", cutoff);
                bool outlinesEnabled = GameSettings.Instance?.GetValue("system", "show_outlines").AsBool() ?? true;
                pass.SetShaderParameter("outline_enabled", outlinesEnabled);
                pass.SetShaderParameter("edge_color", edge.Color);
                pass.SetShaderParameter("edge_rate", edge.Rate);
                pass.SetShaderParameter("edge_limits", edge.Limits);
                material.NextPass = pass;
            }
            if (track && garment >= 0 && _garmentUpdates is not null)
            {
                if (!_garmentUpdates.TryGetValue(garment, out var updates))
                {
                    global::System.Collections.Generic.Dictionary<int, global::System.Collections.Generic.List<global::System.Action>> garmentUpdateLists = _garmentUpdates;
                    int garmentPartIndex = garment;
                    global::System.Collections.Generic.List<global::System.Action> garmentMaterialUpdates = updates = [];
                    garmentUpdateLists.Add(garmentPartIndex, garmentMaterialUpdates);
                }

                var properties = surface with
                {
                    Vertices = [],
                    Indices = []
                };
                updates.Add(
                    () => RefreshMaterial(
                        material,
                        native,
                        textures,
                        toon,
                        properties,
                        outline,
                        glossFrame));
            }
            if (track && part == "Smoza_00" && _garmentUpdates is not null)
            {
                var properties = surface with
                {
                    Vertices = [],
                    Indices = []
                };
                _mosaicUpdates.Add(
                    () => RefreshMaterial(
                        material,
                        native,
                        textures,
                        toon,
                        properties,
                        outline,
                        glossFrame));
            }
            if (track && part == "kutibil" && _garmentUpdates is not null)
            {
                var properties = surface with
                {
                    Vertices = [],
                    Indices = []
                };
                _lipUpdates.Add(
                    () => RefreshMaterial(
                        material,
                        native,
                        textures,
                        toon,
                        properties,
                        outline,
                        glossFrame));
            }
            if (track && _garmentUpdates is not null)
            {
                int colorOffset = part switch
                {
                    "body_00" or "ude_00" or "ana_00" or "tume_00" or "kao" => 0x438,
                    "kami" => 0x686,
                    "megane_00" => 0x676,
                    "mayu" => 0x660,
                    "meL" => 0x664,
                    "meR" => 0x668,
                    _ => -1
                };
                if (colorOffset >= 0)
                {
                    if (!_paletteUpdates.TryGetValue(colorOffset, out var updates))
                    {
                        global::System.Collections.Generic.Dictionary<int, global::System.Collections.Generic.List<global::System.Action>> paletteUpdateLists = _paletteUpdates;
                        int paletteCardOffset = colorOffset;
                        global::System.Collections.Generic.List<global::System.Action> paletteMaterialUpdates = updates = [];
                        paletteUpdateLists.Add(paletteCardOffset, paletteMaterialUpdates);
                    }

                    var properties = surface with
                    {
                        Vertices = [],
                        Indices = []
                    };
                    Action update = () => RefreshMaterial(
                            material,
                            native,
                            textures,
                            toon,
                            properties,
                            outline,
                            glossFrame);
                    updates.Add(update);
                    if (!_paletteMaterialUpdates.TryGetValue(material, out var materialUpdates))
                    {
                        materialUpdates = [];
                        _paletteMaterialUpdates.Add(material, materialUpdates);
                    }
                    materialUpdates.Add(update);
                }
            }

            return material;
        }

        private static readonly string[] GarmentShaderParameters =
            ["toon_ramp", "base_color", "sharp_decal", "decal", "use_sharp_decal", "alpha_cutoff"];

        private void RefreshMaterial(
            Material currentMaterial,
            XxMaterial native,
            Dictionary<string, byte[]> textures,
            bool toon,
            XxSurface surface,
            XxOutline? outline,
            Transform3D glossFrame)
        {
            using var updated = Material(
                native,
                textures,
                toon,
                surface,
                outline,
                glossFrame,
                track: false);
            if (currentMaterial is ShaderMaterial shader && updated is ShaderMaterial replacement)
            {
                foreach (var parameter in GarmentShaderParameters)
                {
                    global::Godot.ShaderMaterial currentShader = shader;
                    global::Godot.StringName shaderParameterName = parameter;
                    global::Godot.Variant replacementParameterValue = replacement.GetShaderParameter(parameter);
                    currentShader.SetShaderParameter(shaderParameterName, replacementParameterValue);
                }
            }
            else if (currentMaterial is StandardMaterial3D standard && updated is StandardMaterial3D fresh)
            {
                standard.AlbedoColor = fresh.AlbedoColor;
                standard.AlbedoTexture = fresh.AlbedoTexture;
                standard.AlphaScissorThreshold = fresh.AlphaScissorThreshold;
                standard.Transparency = fresh.Transparency;
            }
            currentMaterial.NextPass = updated.NextPass;
        }

        private Material BodyDetailMaterial(
            XxMaterial native,
            Dictionary<string, byte[]> textures,
            XxSurface surface,
            string name,
            Color tint,
            bool hair)
        {
            var texture = ArchiveTexture(
                MakerTextures,
                name,
                Palette.None,
                Colors.White);
            if (texture is null && textures.TryGetValue(native.Texture, out var raw))
            {
                var replacement = _overrides?.FindTexture(native.Texture);
                string embeddedDetailTextureName = replacement?.Name ?? native.Texture;
                byte[] embeddedDetailTextureBytes = replacement?.Bytes ?? raw;
                texture = Decode(embeddedDetailTextureName, embeddedDetailTextureBytes);
            }

            if (hair && texture is not null)
            {
                var material = new ShaderMaterial
                {
                    ResourceName = native.Name,
                    Shader = GD.Load<Shader>("res://game/shaders/character_body_hair.gdshader"),
                };
                material.SetShaderParameter("hair_mask", texture);
                material.SetShaderParameter("sharp_hair_mask", texture);
                global::Godot.ShaderMaterial bodyHairMaterial = material;
                global::Godot.StringName sharpHairMaskParameter = "use_sharp_hair_mask";
                global::Godot.Variant useSharpHairMask = (surface.Flags & 0x02) != 0;
                bodyHairMaterial.SetShaderParameter(sharpHairMaskParameter, useSharpHairMask);
                var cardTint = new Vector4(
                    tint.R,
                    tint.G,
                    tint.B,
                    tint.A);
                material.SetShaderParameter("card_tint", cardTint);
                material.SetShaderParameter("two_sided", surface.TwoSided);

                return material;
            }

            int detailSize = _skinTextures.AtlasSize("tikubi_00");
            if (!hair && texture is not null && detailSize > 0 && (texture.GetWidth() != detailSize || texture.GetHeight() != detailSize))
            {
                using var detailImage = texture.GetImage();
                detailImage.ClearMipmaps();
                detailImage.Resize(detailSize, detailSize, Image.Interpolation.Bilinear);
                detailImage.GenerateMipmaps();
                texture = ImageTexture.CreateFromImage(detailImage);
            }

            if (!hair && texture is not null && SkinLiquid is not null)
            {
                texture = ApplySkinLiquid("tikubi_00", texture, tint.A);
                tint = tint with
                {
                    A = 1
                };
            }

            return new StandardMaterial3D
            {
                ResourceName = native.Name,
                AlbedoColor = texture is null ? Colors.Transparent : tint,
                AlbedoTexture = texture,
                TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                CullMode = surface.TwoSided ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Front,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            };
        }

        private ImageTexture ApplySkinLiquid(string part, ImageTexture texture, float opacity = 1)
        {
            if (SkinLiquid is null)
            {
                return texture;
            }

            var skin = SkinColor(_skin);
            const float minimumShadow = MinimumShadowByte / byte.MaxValue;
            var shadow = skin.S > ChromaticSaturationThreshold ? Color.FromHsv(skin.H, 1, skin.V) : new Color(minimumShadow, minimumShadow, minimumShadow);

            return SkinLiquid.Texture(
                part,
                texture,
                skin,
                shadow,
                opacity);
        }

        private ShaderMaterial ToonMaterial(
            XxMaterial native,
            ImageTexture? texture,
            Color tint,
            Palette palette,
            int garment,
            XxSurface surface,
            float cutoff,
            Pattern? pattern,
            Dictionary<string, byte[]> textures,
            Transform3D glossFrame,
            bool applyGloss)
        {
            var material = new ShaderMaterial
            {
                ResourceName = native.Name,
                Shader = GD.Load<Shader>("res://game/shaders/character_toon.gdshader"),
            };
            var rampPrefix = _prefix == "s00" ? "ss00" : "aa00";
            ImageTexture? ramp = null;
            switch (palette)
            {
                case Palette.Skin:
                    ramp = SkinRamp(material, rampPrefix);
                    break;
                case Palette.Hair:
                    var hairTint = RampFloor(_hair);
                    ramp = ArchiveTexture(
                        MakerTextures,
                        "aa00_20_00_00.bmp",
                        Palette.Ramp,
                        hairTint);
                    break;
                case Palette.None:
                case Palette.Garment:
                case Palette.Iris:
                case Palette.Ramp:
                default:
                    ramp = GarmentOrPatternRamp(pattern, garment, rampPrefix);
                    break;
            }

            if (ramp is not null)
            {
                material.SetShaderParameter("toon_ramp", ramp);
            }

            global::Godot.ShaderMaterial baseColorMaterial = material;
            global::Godot.StringName baseColorParameter = "base_color";
            global::Godot.Color baseColor = tint == Colors.White && texture is null ? native.Color : tint;
            global::Godot.Variant baseColorRgb = Rgb(baseColor);
            baseColorMaterial.SetShaderParameter(baseColorParameter, baseColorRgb);
            bool sharpDecal = pattern is not null || (GarmentPart)garment == GarmentPart.Socks;
            if (texture is not null)
            {
                global::Godot.ShaderMaterial decalMaterial = material;
                global::Godot.StringName decalParameter = sharpDecal ? "sharp_decal" : "decal";
                decalMaterial.SetShaderParameter(decalParameter, texture);
            }

            material.SetShaderParameter("use_sharp_decal", sharpDecal);
            global::Godot.ShaderMaterial diffuseMaterial = material;
            global::Godot.StringName diffuseParameter = "diffuse";
            global::Godot.Variant diffuseRgb = Rgb(native.Color);
            diffuseMaterial.SetShaderParameter(diffuseParameter, diffuseRgb);
            global::Godot.ShaderMaterial ambientMaterial = material;
            global::Godot.StringName ambientParameter = "ambient";
            global::Godot.Variant ambientRgb = Rgb(native.Ambient);
            ambientMaterial.SetShaderParameter(ambientParameter, ambientRgb);
            global::Godot.ShaderMaterial emissiveMaterial = material;
            global::Godot.StringName emissiveParameter = "emissive";
            global::Godot.Variant emissiveRgb = Rgb(native.Emissive);
            emissiveMaterial.SetShaderParameter(emissiveParameter, emissiveRgb);
            material.SetShaderParameter("two_sided", surface.TwoSided);
            material.SetShaderParameter("alpha_cutoff", cutoff);
            var shadowTint = new Vector4(
                surface.ShadowColor.R,
                surface.ShadowColor.G,
                surface.ShadowColor.B,
                surface.ShadowColor.A);
            material.SetShaderParameter("native_shadow_tint", shadowTint);
            material.SetShaderParameter("native_shadow_facing", surface.ShadowFacing);
            if (surface.HasShadowOverride)
            {
                material.SetShaderParameter("has_card_shadow", true);
                material.SetShaderParameter("receive_card_shadow", surface.ShadowReceiver);
                material.SetShaderParameter("card_shadow_blur", surface.ShadowBlur);
            }
            if (applyGloss)
            {
                ApplyGloss(
                    material,
                    native,
                    surface,
                    textures,
                    palette,
                    glossFrame);
            }

            return material;
        }

        private ImageTexture? SkinRamp(ShaderMaterial material, string rampPrefix)
        {
            string rampName = $"{rampPrefix}_00_00_00.bmp";
            var tint = RampFloor(_skin, true);
            var ramp = ArchiveTexture(
                MakerTextures,
                rampName,
                Palette.Ramp,
                tint);
            var shadowTint = new Vector3(100f, 30f, 30f) / (float)byte.MaxValue;
            material.SetShaderParameter("shadow_tint", shadowTint);
            material.SetShaderParameter("skin_lighting", true);

            return ramp;
        }

        private ImageTexture? GarmentOrPatternRamp(Pattern? pattern, int garment, string rampPrefix)
        {
            if (pattern?.Ramp is { } patternRamp)
            {
                return patternRamp;
            }
            if (GarmentRamp(garment) is { } name)
            {
                string rampName = $"{rampPrefix}_{name}.bmp";
                var tint = RampFloor(_outfit[garment], cloth: true);

                return ArchiveTexture(
                    "jg2p03_00_00",
                    rampName,
                    Palette.Ramp,
                    tint);
            }

            return null;
        }

        private void ApplyGloss(
            ShaderMaterial material,
            XxMaterial native,
            XxSurface surface,
            Dictionary<string, byte[]> textures,
            Palette palette,
            Transform3D glossFrame)
        {
            if (!surface.Gloss || string.IsNullOrEmpty(native.Gloss))
            {
                return;
            }

            bool hair = palette == Palette.Hair;
            bool useHairHighlight = native.Gloss.StartsWith("Asp00_20_00_00_00", StringComparison.OrdinalIgnoreCase);
            if (useHairHighlight && !_hairGlossRead)
            {
                _hairGlossRead = true;
                if (_overrides?.FindHairHighlight() is { } replacement)
                {
                    _hairGloss = Decode(replacement.Name, replacement.Bytes);
                }
            }
            var gloss = _overrides?.FindTexture(native.Gloss) is { } glossReplacement ? Decode(glossReplacement.Name, glossReplacement.Bytes) : null;
            gloss ??= useHairHighlight ? _hairGloss : null;
            if (gloss is null && textures.TryGetValue(native.Gloss, out var embedded))
            {
                gloss = Decode(native.Gloss, embedded);
            }

            if (gloss is null)
            {
                return;
            }

            material.SetShaderParameter("gloss_map", gloss);
            bool useSpherical = false;
            XxHairGloss spherical = default;
            if (hair && surface.SphericalGloss is { DotLimit: not 0 } candidate)
            {
                spherical = candidate;
                float determinant = glossFrame.Basis.Determinant();
                useSpherical = MathF.Abs(determinant) > MinimumGlossDeterminant;
            }
            if (useSpherical)
            {
                // HairHighLight centers its projection on a named XX frame plus a local offset.
                glossFrame = glossFrame.TranslatedLocal(spherical.LocalOffset);
                material.SetShaderParameter("gloss_mode", (int)ShaderGlossMode.Reflection);
                global::Godot.ShaderMaterial reflectionMaterial = material;
                global::Godot.StringName glossReferenceParameter = "gloss_reference";
                global::Godot.Variant inverseGlossFrame = glossFrame.AffineInverse();
                reflectionMaterial.SetShaderParameter(glossReferenceParameter, inverseGlossFrame);
                material.SetShaderParameter("gloss_center", glossFrame.Origin);
                global::Godot.ShaderMaterial reflectionUpMaterial = material;
                global::Godot.StringName glossUpParameter = "gloss_up";
                global::Godot.Variant glossUpDirection = glossFrame.Basis.Y.Normalized();
                reflectionUpMaterial.SetShaderParameter(glossUpParameter, glossUpDirection);
                material.SetShaderParameter("gloss_dot_max", spherical.DotLimit);
            }
            else
            {
                material.SetShaderParameter("gloss_mode", (int)ShaderGlossMode.Specular);
                global::Godot.ShaderMaterial specularColorMaterial = material;
                global::Godot.StringName glossColorParameter = "gloss_color";
                global::Godot.Variant specularRgb = Rgb(native.Specular);
                specularColorMaterial.SetShaderParameter(glossColorParameter, specularRgb);
                global::Godot.ShaderMaterial specularPowerMaterial = material;
                global::Godot.StringName glossPowerParameter = "gloss_power";
                global::Godot.Variant specularPower = MathF.Max(native.Power, MinimumGlossPower);
                specularPowerMaterial.SetShaderParameter(glossPowerParameter, specularPower);
                material.SetShaderParameter("gloss_opacity", native.Color.A);
            }
        }

        private string? GarmentRamp(int channel)
        {
            FormattableString name;
            switch (channel)
            {
                case >= (int)GarmentPart.Primary and <= (int)GarmentPart.Quaternary:
                    name = $"40_{_slot:D2}_{channel:D2}";
                    break;
                case (int)GarmentPart.Skirt:
                case (int)GarmentPart.SecondarySkirt:
                    name = $"50_{_slot:D2}_{channel - (int)GarmentPart.Skirt:D2}";
                    break;
                case (int)GarmentPart.Underwear:
                    name = $"80_{_slot:D2}_00";
                    break;
                case (int)GarmentPart.Socks when _prefix == "s00":
                    return "60_00_00";
                case (int)GarmentPart.Socks when _sock is >= 1 and <= MaximumSockSelection:
                    int sockSlot = SockRampSlots[_sock - 1];
                    name = $"60_{sockSlot:D2}_00";
                    break;
                case (int)GarmentPart.IndoorShoes or (int)GarmentPart.OutdoorShoes when _shoe is >= 1 and < ShoeSelectionCount:
                    name = $"70_{_shoe - 1:D2}_{channel - (int)GarmentPart.IndoorShoes:D2}";
                    break;
                default:
                    return null;
            }

            return FormattableString.Invariant(name);
        }

        private static Vector3 Rgb(Color color)
        {
            return new(color.R, color.G, color.B);
        }

        private static Color RampFloor(Color color, bool skin = false, bool cloth = false)
        {
            if (cloth)
            {
                float clothHue = color.H;
                float clothSaturation = color.S;
                float valueByte = color.V * byte.MaxValue;
                float rampBrightness = (RampValueMinimum + (Mathf.Clamp(valueByte, RampInputMinimum, RampInputMaximum) - RampInputMinimum) * RampValueRange / RampInputRange) / byte.MaxValue;

                return Color.FromHsv(clothHue, clothSaturation, rampBrightness);
            }

            if (skin)
            {
                color = SkinColor(color);
            }

            if (color.S <= ChromaticSaturationThreshold)
            {
                const float neutral = NeutralRampByte / byte.MaxValue;

                return new Color(neutral, neutral, neutral);
            }
            float saturation = RampSaturationBase + (color.S - RampSaturationOffset) * RampSaturationScale * RampSaturationBase;

            return Color.FromHsv(color.H, saturation, color.V);
        }

        private string GarmentDecal(int channel)
        {
            FormattableString name;
            switch (channel)
            {
                case <= (int)GarmentPart.Quaternary:
                    name = $"40_00_{_slot:D2}_{channel:D2}";
                    break;
                case (int)GarmentPart.Skirt:
                case (int)GarmentPart.SecondarySkirt:
                    name = $"50_{_slot:D2}_00_{channel - (int)GarmentPart.Skirt:D2}";
                    break;
                case (int)GarmentPart.Underwear:
                    name = $"80_00_{_slot:D2}_00";
                    break;
                case (int)GarmentPart.Socks when _prefix == "s00":
                    return "60_00_00_00";
                case (int)GarmentPart.Socks when _sock is >= 1 and <= MaximumSockSelection:
                    int sockSlot = SockRampSlots[_sock - 1];
                    name = $"60_00_{sockSlot:D2}_00";
                    break;
                case (int)GarmentPart.IndoorShoes or (int)GarmentPart.OutdoorShoes when _shoe is >= 1 and < ShoeSelectionCount:
                    name = $"70_00_{_shoe - 1:D2}_{channel - (int)GarmentPart.IndoorShoes:D2}";
                    break;
                default:
                    return "";
            }

            return FormattableString.Invariant(name);
        }

        private Pattern? ClothingPattern(int garment)
        {
            bool skirt = (GarmentPart)garment == GarmentPart.Skirt;
            var style = skirt ? _skirt : _underwear;
            if (_patterns.TryGetValue(garment, out var cachedPattern) && cachedPattern.Style == style)
            {
                return cachedPattern.Texture;
            }

            Pattern? pattern = null;
            if (style.Id is > 0 and <= MaximumPatternId)
            {
                var decal = style.Id == cachedPattern.Style.Id && style.Hue == cachedPattern.Style.Hue &&
                    style.Lightness == cachedPattern.Style.Lightness ? cachedPattern.Texture?.Decal : null;
                if (decal is null && Assets.Instance.ReadClothingPattern(_slot, style.Id, skirt) is { } patternBytes)
                {
                    using var image = new Image();
                    Error status = patternBytes.AsSpan().StartsWith(PngSignature) ? image.LoadPngFromBuffer(patternBytes) : CharacterBitmap.Load(image, patternBytes);
                    if (status == Error.Ok)
                    {
                        decal = RecolorPattern(
                            image,
                            style.Hue,
                            style.Lightness,
                            ramp: false);
                        decal.ResourceName = $"{(skirt ? "skirt" : "sitagi")}{_slot:D2}/{style.Id:D3}";
                    }
                }
                if (decal is not null)
                {
                    var ramp = style.ShadowHue == cachedPattern.Style.ShadowHue && style.ShadowLightness == cachedPattern.Style.ShadowLightness
                        ? cachedPattern.Texture?.Ramp : null;
                    if (ramp is null && Assets.Instance.ReadMember("jg2p03_00_00", "aa01_01_01_01.tga") is { } template)
                    {
                        using var rampImage = new Image();
                        if (rampImage.LoadTgaFromBuffer(template) == Error.Ok)
                        {
                            ramp = RecolorPattern(
                                rampImage,
                                style.ShadowHue,
                                style.ShadowLightness,
                                ramp: true);
                        }
                    }
                    pattern = new Pattern(decal, ramp);
                }
            }
            _patterns[garment] = (style, pattern);

            return pattern;
        }

        private static ImageTexture RecolorPattern(
            Image image,
            int hue,
            int lightness,
            bool ramp)
        {
            image.Convert(Image.Format.Rgba8);
            var pixels = image.GetData();
            float normalizedLightness = lightness * PercentReciprocal;
            float lightnessOffset = Mathf.Clamp(normalizedLightness, -1, 1);
            // Reuse the hue/lightness transform for repeated colors in the pattern.
            var shades = new Dictionary<uint, uint>();
            for (int pixelByteOffset = 0; pixelByteOffset < pixels.Length; pixelByteOffset += RgbaBytes)
            {
                var pixel = pixels.AsSpan(pixelByteOffset, RgbaBytes);
                uint pixelColorKey = BinaryPrimitives.ReadUInt32LittleEndian(pixel);
                if (!ramp)
                {
                    pixelColorKey &= 0xffffff;
                }

                if (!shades.TryGetValue(pixelColorKey, out uint shade))
                {
                    var sourceColor = Color.Color8(pixel[0], pixel[1], pixel[2]);
                    float hueByte = sourceColor.H * DegreesPerRevolution + 0.5f;
                    float shiftedHueDegrees = MathF.Floor(hueByte) + hue;
                    float degrees = Mathf.PosMod(shiftedHueDegrees, DegreesPerRevolution);
                    float normalizedHue = degrees / DegreesPerRevolution;
                    var color = Color.FromHsv(normalizedHue, sourceColor.S, sourceColor.V);
                    float shift = ramp ? lightnessOffset * pixel[3] / 255f : lightnessOffset;
                    shade = 0xff000000 | ((uint)Lighten(color.B, shift) << 16) |
                        ((uint)Lighten(color.G, shift) << 8) | Lighten(color.R, shift);
                    shades.Add(pixelColorKey, shade);
                }
                BinaryPrimitives.WriteUInt32LittleEndian(pixel, shade);
            }
            global::Godot.Image patternImage = image;
            int imageWidth = image.GetWidth();
            int imageHeight = image.GetHeight();
            patternImage.SetData(
                imageWidth,
                imageHeight,
                false,
                Image.Format.Rgba8,
                pixels);

            return ImageTexture.CreateFromImage(image);

            static byte Lighten(float channel, float shift)
            {
                float roundableChannelByte = channel * 255 + 0.5f;
                float channelByte = MathF.Floor(roundableChannelByte);

                float shifted = channelByte + (shift >= 0 ? byte.MaxValue - channelByte : channelByte) * shift + 0.5f;
                float rounded = MathF.Floor(shifted);

                return (byte)Mathf.Clamp(rounded, 0, byte.MaxValue);
            }
        }

        private ImageTexture? ArchiveTexture(
            string pack,
            string name,
            Palette palette,
            Color tint)
        {
            if (_garmentUpdates is not null && palette != Palette.None)
            {
                string mutableKey = $"{pack}/{name}/{palette}";
                if (_garmentTextures.TryGetValue(mutableKey, out var cached) && cached.Tint == tint)
                {
                    return cached.Texture;
                }

                var textureAsset = _garmentTextures.ContainsKey(mutableKey) ? cached.AssetSource : ReadTextureFile(pack, name);
                var tintedTexture = textureAsset is null ? null : Decode(
                    textureAsset.Name,
                    textureAsset.Bytes,
                    palette,
                    tint);
                if (tintedTexture is not null)
                {
                    tintedTexture.ResourceName = name;
                }

                _garmentTextures[mutableKey] = (textureAsset, tint, tintedTexture);

                return tintedTexture;
            }
            string textureCacheKey = $"{pack}/{name}/{tint.ToHtml()}";
            if (!_textures.TryGetValue(textureCacheKey, out var texture))
            {
                var file = ReadTextureFile(pack, name);
                texture = file is null ? null : Decode(
                    file.Name,
                    file.Bytes,
                    palette,
                    tint);
                if (texture is not null)
                {
                    texture.ResourceName = name;
                }

                _textures.Add(textureCacheKey, texture);
            }

            return texture;
        }

        private AssetFile? ReadTextureFile(string pack, string name)
        {
            if (_overrides?.FindTexture(name) is { } replacement)
            {
                return replacement;
            }

            byte[]? textureBytes;
            if (_overrides is not null)
            {
                var file = _overrides.ReadArchive(pack, name);
                if (file is not null)
                    return file;

                var resolved = _overrides.ResolveArchive(pack, name);
                if (!resolved.Pack.Equals(pack, StringComparison.OrdinalIgnoreCase) || !resolved.Member.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return null;

                textureBytes = null;
            }
            else
            {
                textureBytes = Assets.Instance.ReadGlobalTexture(name) ?? Assets.Instance.ReadMember(pack, name);
            }
            textureBytes ??= pack == "jg2p03_00_00" ? Assets.Instance.ReadRegisteredMember("jg2p03_", name) : null;

            return textureBytes is null ? null : new AssetFile(name, textureBytes);
        }

        private ImageTexture? SkinTexture(string name, string part)
        {
            string skinTextureCacheKey = $"skin/{part}/{name}/{_skin}";
            if (_textures.TryGetValue(skinTextureCacheKey, out var cached))
                return cached;

            var file = ReadTextureFile(MakerTextures, name);
            using var image = file is null ? null : CharacterSkinTextures.DecodeImage(file);
            if (image is null)
                return null;

            image.ClearMipmaps();
            int atlasSizePixels = _skinTextures.AtlasSize(part);
            if (atlasSizePixels > 0 && (image.GetWidth() != atlasSizePixels || image.GetHeight() != atlasSizePixels))
                image.Resize(atlasSizePixels, atlasSizePixels, Image.Interpolation.Bilinear);

            string? tanName = _skinTextures.Tan(part, _tanSlot);
            var tanFile = tanName is null ? null : ReadTextureFile(MakerTextures, tanName);
            using var mask = tanFile is null ? null : CharacterSkinTextures.DecodeImage(tanFile);
            if (mask is null)
            {
                ComposeUnmaskedSkin(image, _skin);
            }
            else if (_tanOpacity == 0)
            {
                Compose(image, Palette.Skin, _skin);
            }
            else
            {
                uint tanColor = _overrides?.CustomTanColor ?? DefaultTanColor;
                var tan = new Color(
                    (byte)(tanColor >> 16) / (float)byte.MaxValue,
                    (byte)(tanColor >> 8) / (float)byte.MaxValue,
                    (byte)tanColor / (float)byte.MaxValue);
                ComposeTan(image, mask, tan);
            }
            if (name.Equals("s00_10_00_00_00.tga", StringComparison.OrdinalIgnoreCase) && Convert.ToHexString(MD5.HashData(file!.Bytes)) == "35DFF3399BA3995947206931D1D76053")
                SoftenLowerLipShade(image);

            image.FixAlphaEdges();
            image.GenerateMipmaps();
            var texture = ImageTexture.CreateFromImage(image);
            texture.ResourceName = name;
            _textures.Add(skinTextureCacheKey, texture);

            return texture;
        }

        private static void ComposeUnmaskedSkin(Image image, Color skin)
        {
            image.Convert(Image.Format.Rgba8);
            skin = SkinColor(skin);
            var pixels = image.GetData();
            for (int pixel = 0; pixel < pixels.Length; pixel += RgbaBytes)
            {
                for (int channel = 0; channel < RgbChannels; channel++)
                {
                    float screenedChannel = 1 - (1 - pixels[pixel + channel] / (float)byte.MaxValue) * (1 - skin[channel]);
                    pixels[pixel + channel] = (byte)Mathf.RoundToInt(screenedChannel * byte.MaxValue);
                }
                pixels[pixel + 3] = byte.MaxValue;
            }
            int width = image.GetWidth();
            int height = image.GetHeight();
            image.SetData(
                width,
                height,
                false,
                Image.Format.Rgba8,
                pixels);
        }

        private void ComposeTan(Image image, Image mask, Color tan)
        {
            var skin = SkinColor(_skin);
            const float minimumShadow = MinimumShadowByte / byte.MaxValue;
            var shadow = skin.S > ChromaticSaturationThreshold ? Color.FromHsv(skin.H, 1, skin.V) : new Color(minimumShadow, minimumShadow, minimumShadow);
            ComposeSkin(
                image,
                mask,
                skin,
                shadow,
                tan,
                _tanOpacity);
        }

        internal static void ComposeLowSkin(Image image, Color skin, float tanStrength)
        {
            float shadowBrightnessByte;
            if (skin.S <= ChromaticSaturationThreshold)
            {
                shadowBrightnessByte = NeutralGarmentShade;
            }
            else if (skin.S >= SaturatedGarmentThreshold)
            {
                shadowBrightnessByte = SaturatedGarmentShade;
            }
            else
            {
                float shade = (skin.V * byte.MaxValue - GarmentShadowInputMinimum) / GarmentShadowInputRange * GarmentShadowRange;
                shadowBrightnessByte = Mathf.Clamp((int)shade, 0, GarmentShadowRange);
            }
            var shadow = Color.FromHsv(skin.H, skin.S, shadowBrightnessByte / byte.MaxValue);
            var tan = new Color(140 / 255f, 75 / 255f, 42 / 255f);
            ComposeSkin(
                image,
                null,
                skin,
                shadow,
                tan,
                tanStrength);
        }

        private static void ComposeSkin(
            Image image,
            Image? mask,
            Color skin,
            Color shadow,
            Color tan,
            float opacity)
        {
            image.ClearMipmaps();
            image.Convert(Image.Format.Rgba8);
            int width = image.GetWidth();
            int height = image.GetHeight();
            if (mask is not null)
            {
                mask.ClearMipmaps();
                mask.Convert(Image.Format.Rgba8);
                if (mask.GetWidth() != width || mask.GetHeight() != height)
                    mask.Resize(width, height, Image.Interpolation.Bilinear);
            }

            var tanShadow = new Color(TanShadowRed, TanShadowGreen, 0);
            var skinLookup = PaletteLookup(Palette.Skin, skin, shadow);
            var tanLookup = PaletteLookup(Palette.Skin, tan, tanShadow);
            var pixels = image.GetData();
            var masks = mask?.GetData();
            for (int pixel = 0; pixel < pixels.Length; pixel += RgbaBytes)
            {
                int alpha = pixels[pixel + 3] * AlphaLookupStride;
                float strength = (masks is null ? 1 : masks[pixel] / (float)byte.MaxValue) * opacity;
                for (int channel = 0; channel < RgbChannels; channel++)
                {
                    int lookupIndex = alpha + pixels[pixel + channel] * RgbChannels + channel;
                    float blendedChannelByte = Mathf.Lerp(skinLookup[lookupIndex], tanLookup[lookupIndex], strength);
                    pixels[pixel + channel] = (byte)Mathf.RoundToInt(blendedChannelByte);
                }
                pixels[pixel + 3] = byte.MaxValue;
            }
            image.SetData(
                width,
                height,
                false,
                Image.Format.Rgba8,
                pixels);
        }

        private static ImageTexture? Decode(
            string name,
            byte[] textureBytes,
            Palette palette = Palette.None,
            Color tint = default)
        {
            var file = new AssetFile(name, textureBytes);
            using var image = CharacterSkinTextures.DecodeImage(file);
            if (image is null)
                return null;

            if (palette != Palette.None)
            {
                Compose(image, palette, tint);
            }

            if (palette == Palette.Skin && name == "s00_10_00_00_00.tga")
            {
                byte[] checksum = MD5.HashData(textureBytes);
                if (Convert.ToHexString(checksum) == "35DFF3399BA3995947206931D1D76053")
                {
                    SoftenLowerLipShade(image);
                }
            }

            image.FixAlphaEdges();
            image.GenerateMipmaps();

            return ImageTexture.CreateFromImage(image);
        }

        private static void SoftenLowerLipShade(Image image)
        {
            // The stock 256px male atlas has a dark band below the mouth seam at rows 206–213.
            // Blend toward the skin above and below it so the seam and card skin color stay intact.
            const int skinAbove = 205;
            const int skinBelow = 214;
            for (int pixelX = LipShadeFirstColumn; pixelX < LipShadeLastColumn; pixelX++)
            {
                var above = image.GetPixel(pixelX, skinAbove);
                var below = image.GetPixel(pixelX, skinBelow);
                for (int pixelY = skinAbove + 1; pixelY < skinBelow; pixelY++)
                {
                    float verticalBlendWeight = (pixelY - skinAbove) / (float)(skinBelow - skinAbove);
                    var skin = above.Lerp(below, verticalBlendWeight);
                    global::Godot.Image faceAtlasImage = image;
                    int targetPixelX = pixelX;
                    int targetPixelY = pixelY;
                    global::Godot.Color softenedPixelColor = image.GetPixel(pixelX, pixelY).Lerp(skin, LipShadeBlend);
                    faceAtlasImage.SetPixel(targetPixelX, targetPixelY, softenedPixelColor);
                }
            }
        }

        private static void Compose(Image image, Palette palette, Color color)
        {
            // The native skin, hair and clothing maps encode details over a palette color.
            image.ClearMipmaps();
            image.Convert(Image.Format.Rgba8);
            var pixels = image.GetData();
            if (palette == Palette.Skin)
            {
                color = SkinColor(color);
            }

            const float minimumShadow = MinimumShadowByte / byte.MaxValue;
            var shadow = color.S > ChromaticSaturationThreshold ? Color.FromHsv(color.H, 1, color.V) : new Color(minimumShadow, minimumShadow, minimumShadow);
            if (palette == Palette.Garment)
            {
                float shadowBrightnessByte;
                if (color.S <= ChromaticSaturationThreshold)
                {
                    shadowBrightnessByte = NeutralGarmentShade;
                }
                else if (color.S >= SaturatedGarmentThreshold)
                {
                    shadowBrightnessByte = SaturatedGarmentShade;
                }
                else
                {
                    float shade = (color.V * byte.MaxValue - GarmentShadowInputMinimum) * GarmentShadowRange / GarmentShadowInputRange;
                    shadowBrightnessByte = Mathf.Clamp(shade, 0, GarmentShadowRange);
                }
                float shadowHue = color.H;
                float shadowSaturation = color.S;
                float shadowBrightness = shadowBrightnessByte / 255;
                shadow = Color.FromHsv(shadowHue, shadowSaturation, shadowBrightness);
                // Alpha encodes shade coverage. Calculate its palette contribution once per channel.
                Span<byte> tint = stackalloc byte[ByteValues * RgbChannels];
                for (int alpha = 0; alpha < ByteValues; alpha++)
                {
                    float coverage = 1 - alpha / 255f;
                    for (int channel = 0; channel < RgbChannels; channel++)
                    {
                        float shade = color[channel] - (1 - shadow[channel]) * coverage;
                        float tintByte = Mathf.Clamp(shade, 0, 1) * byte.MaxValue;
                        tint[alpha * RgbChannels + channel] = (byte)Mathf.RoundToInt(tintByte);
                    }
                }
                for (int pixelByteOffset = 0; pixelByteOffset < pixels.Length; pixelByteOffset += RgbaBytes)
                {
                    int tintLookupOffset = pixels[pixelByteOffset + 3] * 3;
                    int red = pixels[pixelByteOffset] + tint[tintLookupOffset];
                    pixels[pixelByteOffset] = (byte)Math.Min(byte.MaxValue, red);
                    int green = pixels[pixelByteOffset + 1] + tint[tintLookupOffset + 1];
                    pixels[pixelByteOffset + 1] = (byte)Math.Min(byte.MaxValue, green);
                    int blue = pixels[pixelByteOffset + 2] + tint[tintLookupOffset + 2];
                    pixels[pixelByteOffset + 2] = (byte)Math.Min(byte.MaxValue, blue);
                    pixels[pixelByteOffset + 3] = 255;
                }
                global::Godot.Image garmentImage = image;
                int garmentImageWidth = image.GetWidth();
                int garmentImageHeight = image.GetHeight();
                garmentImage.SetData(
                    garmentImageWidth,
                    garmentImageHeight,
                    false,
                    Image.Format.Rgba8,
                    pixels);

                return;
            }
            // The same detail/coverage bytes recur across large atlases. Evaluate the
            // exact native palette equation once for each byte pair, not for every pixel.
            var lookup = PaletteLookup(palette, color, shadow);
            for (int pixelByteOffset = 0; pixelByteOffset < pixels.Length; pixelByteOffset += RgbaBytes)
            {
                int alpha = pixels[pixelByteOffset + 3] * 768;
                pixels[pixelByteOffset] = lookup[alpha + pixels[pixelByteOffset] * 3];
                pixels[pixelByteOffset + 1] = lookup[alpha + pixels[pixelByteOffset + 1] * 3 + 1];
                pixels[pixelByteOffset + 2] = lookup[alpha + pixels[pixelByteOffset + 2] * 3 + 2];
                pixels[pixelByteOffset + 3] = 255;
            }
            global::Godot.Image paletteImage = image;
            int paletteImageWidth = image.GetWidth();
            int paletteImageHeight = image.GetHeight();
            paletteImage.SetData(
                paletteImageWidth,
                paletteImageHeight,
                false,
                Image.Format.Rgba8,
                pixels);
        }

        private readonly record struct PaletteKey(Palette Palette, Color Color, Color Shadow);
        [ThreadStatic]
        private static Dictionary<PaletteKey, byte[]>? _paletteLookups;
        [ThreadStatic]
        private static Queue<PaletteKey>? _paletteLookupOrder;
        private static Dictionary<PaletteKey, byte[]> PaletteLookups => _paletteLookups ??= [];
        private static Queue<PaletteKey> PaletteLookupOrder => _paletteLookupOrder ??= [];

        private static byte[] PaletteLookup(Palette palette, Color color, Color shadow)
        {
            var paletteCacheKey = new PaletteKey(palette, color, shadow);
            if (PaletteLookups.TryGetValue(paletteCacheKey, out var cached))
            {
                return cached;
            }

            var channelLookup = new byte[ByteValues * ByteValues * RgbChannels];
            for (int alpha = 0; alpha < ByteValues; alpha++)
            {
                for (int channel = 0; channel < RgbChannels; channel++)
                {
                    float baseChannel = color[channel];
                    float unclampedTintChannel = baseChannel - (1 - shadow[channel]) * (1 - alpha / 255f);
                    float tinted = Mathf.Clamp(unclampedTintChannel, 0, 1);
                    for (int detailByte = 0; detailByte < ByteValues; detailByte++)
                    {
                        float detail = detailByte / 255f;
                        float composedChannel = palette switch
                        {
                            Palette.Iris => detail * baseChannel,
                            Palette.Ramp => Mathf.Lerp(baseChannel, 1, detail),
                            Palette.Skin => Mathf.Lerp(detail, tinted, baseChannel),
                            Palette.None or Palette.Hair or Palette.Garment => detail + tinted,
                            _ => detail + tinted,
                        };
                        float valueByte = Mathf.Clamp(composedChannel, 0, 1) * byte.MaxValue;
                        channelLookup[alpha * AlphaLookupStride + detailByte * RgbChannels + channel] = (byte)Mathf.RoundToInt(valueByte);
                    }
                }
            }

            PaletteLookups[paletteCacheKey] = channelLookup;
            PaletteLookupOrder.Enqueue(paletteCacheKey);
            while (PaletteLookupOrder.Count > PaletteLookupLimit)
            {
                var oldest = PaletteLookupOrder.Dequeue();
                PaletteLookups.Remove(oldest);
            }

            return channelLookup;
        }

        private static Color SkinColor(Color color)
        {
            float skinHue = Mathf.Clamp(color.H, 0, SkinMaximumHueDegrees / DegreesPerRevolution);
            float skinSaturation = Mathf.Min(color.S, SkinMaximumSaturation);
            float skinBrightness = Mathf.Max(color.V, SkinMinimumValueByte / byte.MaxValue);

            return Color.FromHsv(skinHue, skinSaturation, skinBrightness);
        }

        private static Color ReadColor(ReadOnlySpan<byte> card, int colorByteOffset)
        {
            var colorField = card[colorByteOffset..];
            uint color = BinaryPrimitives.ReadUInt32LittleEndian(colorField);

            float red = (byte)(color >> 16) / 255f;
            float green = (byte)(color >> 8) / 255f;
            float blue = (byte)color / 255f;

            return new Color(red, green, blue);
        }

        private static int OutfitColor(string name)
        {
            return name switch
            {
                "huku_00" => (int)GarmentPart.Primary,
                "huku_01" => (int)GarmentPart.Secondary,
                "huku_02" => (int)GarmentPart.Tertiary,
                "huku_03" => (int)GarmentPart.Quaternary,
                "Lo_00" or "zubon_00" => (int)GarmentPart.Skirt,
                "Lo_01" => (int)GarmentPart.SecondarySkirt,
                "sitagi_00" => (int)GarmentPart.Underwear,
                "kh_00" or "ko_00" or "kr_00" or "kc_00" or "kp_00" or "kutusita_00" => (int)GarmentPart.Socks,
                "kutuU_00" or "kutuS_00" or "kutuK_00" or "kutuP_00" => (int)GarmentPart.IndoorShoes,
                _ => (int)GarmentPart.None,
            };
        }
    }
}
