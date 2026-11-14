using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Godot;

internal static partial class CharacterModel
{
    private const string Maker = "jg2e01_00_00";
    private const string MakerTextures = "jg2e03_00_00";
    private const string Clothing = "jg2p01_00_00";
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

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

    internal static Node3D BuildThumbnail(CharacterCard selected, int kind, CharacterLightingBinding? lighting)
    {
        if (kind == -2)
        {
            return Build(
                selected,
                0,
                false,
                true,
                out _,
                null,
                out _,
                lighting: lighting);
        }

        var member = selected.Member;
        var bytes = member.NativeCard!;
        var fields = bytes.AsSpan(RosterCard.PreviewLength(bytes));
        var outfit = WardrobeFile.Read(member).Slice(0, WardrobeFile.RecordSize);
        var colors = new Appearance(
            fields,
            outfit,
            member.Gender == 0,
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
            var head = new Transform3D(Basis.Identity, new Vector3(0, 18, 0));
            string prefix = member.Gender == 0 ? "S00" : "A00";
            string faceName = $"{prefix}_10_{fields[0x448]:00}_00.xx";
            var face = ParseModel(faceName, ReadModelBytes(
                Maker,
                faceName,
                "jg2e01_",
                null));
            var faceRoot = Attachment(face, prefix + "_N_kao");
            var facePose = CharacterAppearanceMotion.ApplyFace(
                Frames(faceRoot),
                ReadModelBytes(
                    Maker,
                    Path.ChangeExtension(faceName, ".xa"),
                    "jg2e01_",
                    null),
                Assets.Instance.ReadMember(Maker, member.Gender == 0 ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa"),
                fields,
                out _,
                out _,
                null);
            AddMeshes(
                model,
                face,
                faceRoot,
                head,
                colors,
                name => FaceFrame(name, prefix, colors),
                pose: facePose);
            if (kind >= 0 && ReadHair(
                kind,
                fields[0x67a + kind],
                0,
                null) is { } hair)
            {
                var root = Attachment(hair.Model, "AS00_N_kami");
                var pose = CharacterAppearanceMotion.AdjustHair(Frames(root), hair.Motion, fields[0x67e + kind]);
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

            return model;
        }
        catch { model.Free(); throw; }
    }

    public static Node3D Build(
        CharacterCard selected,
        int useCase,
        bool outdoorShoes,
        bool editingPose,
        out WardrobeActions? wardrobeActions,
        int? conversationClip,
        out Action<int, CharacterFaceExpression?>? changeConversationPose,
        EncounterBinding? encounter = null,
        Action<Action<float, float, double>>? bindFaceAnimation = null,
        Action<Action<Func<int, Vector3?>?>>? bindGazeTarget = null,
        CharacterLightingBinding? lighting = null,
        Action<Action<byte[]>>? bindPalette = null,
        EncounterOutfit? previewOutfit = null,
        Action<Action<byte[]>>? bindShape = null,
        CardRenderPose? cardPose = null)
    {
        wardrobeActions = null;
        changeConversationPose = null;
        var member = selected.Member;
        byte[] card = member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        int start = RosterCard.PreviewLength(card);
        var appearance = card.AsSpan(start);
        var overrides = RosterCard.ModelOverrides(selected);
        bool male = member.Gender == 0;
        string sex = male ? "S" : "A";
        string prefix = sex + "00";
        int height = appearance[male ? 0x429 : 0x42a];
        int figure = appearance[0x42b];
        var outfit = WardrobeFile.Read(member).Slice(useCase * WardrobeFile.RecordSize, WardrobeFile.RecordSize);
        int slot = BinaryPrimitives.ReadInt32LittleEndian(outfit);
        int faceSlot = appearance[0x448];
        string skeletonName = FormattableString.Invariant($"{prefix}_00_{height:D2}_00h.xx");
        var skeleton = ReadModel(Maker, skeletonName, overrides: overrides);
        var poseName = FormattableString.Invariant($"H{sex}E00_00_{height:D2}_00.xa");
        var poseBytes = encounter is null ? ReadModelBytes(
            Maker,
            poseName,
            null,
            overrides) : null;
        byte[]? dialoguePoses = conversationClip.HasValue
            ? ReadModelBytes(
                Clothing,
                FormattableString.Invariant($"H{sex}K00_00_{height:D2}_00.xa"),
                null,
                overrides)
            : null;
        int personality = appearance[0x41d];
        int chest = appearance[0x42f];
        int waist = appearance[0x42e];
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
                throw new InvalidDataException($"Missing card animation pose {clip} in {poseName}.");
            }

            if (!male && figure <= 2)
            {
                ApplyChestSize(
                    skeleton.Root,
                    pose ??= new(StringComparer.Ordinal),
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
            string bodyName = FormattableString.Invariant($"{prefix}_{slot:D2}_{height:D2}_{bodyVariant:D2}.xx");
            var body = ReadModelBytes(
                bodyArchive,
                bodyName,
                "jg2p01_",
                overrides);
            if (body is null)
            {
                slot = 0;
                bodyName = FormattableString.Invariant($"{prefix}_00_{height:D2}_{bodyVariant:D2}.xx");
                body = ReadModelBytes(
                    bodyArchive,
                    bodyName,
                    "jg2p01_",
                    overrides);
            }
            var bodyModel = ParseModel(bodyName, body);
            var legs = ReadModel(Maker, FormattableString.Invariant($"{sex}01_00_{height:D2}_00.xx"), overrides: overrides);
            if (!male && figure <= 2)
            {
                if (physics is not null)
                {
                    physics.AddCarrier(bodyRig, ReadPhysics(
                        Maker,
                        FormattableString.Invariant($"A00_00_{figure:D2}_00.bps"),
                        null,
                        overrides));
                    string tty = FormattableString.Invariant($"A00_00_00_{appearance[0x437]:D2}.tty");
                    bool clothed = previewOutfit is not { BodyVariant: 0 } && slot != 5;
                    var rest = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
                    foreach (var frame in Frames(skeleton.Root))
                    {
                        rest.TryAdd(frame.Name, frame.Transform);
                    }

                    var fit = new CharacterChestFit(
                        rest,
                        figure,
                        clothed,
                        appearance.Slice(0x42f, 8));
                    var chestPhysics = CharacterChestPhysics.Create(
                        bodyRig.Skeleton,
                        ReadModelBytes(
                            Maker,
                            tty,
                            null,
                            overrides),
                        figure,
                        chest,
                        clothed,
                        fit);
                    if (chestPhysics is not null)
                    {
                        model.AddChild(chestPhysics);
                    }
                }

                string suffix = figure == 0 ? "_ho" : figure == 2 ? "_de" : "";
                int figureSlot = bodyVariant == 0 ? 5 : slot;
                bodyModel = CharacterFigure.Apply(bodyModel, ReadBodyFigure(figureSlot, suffix, bodyVariant));
                int chestSize = appearance[0x42f];
                CharacterFigure.ApplyChestSurface(
                    bodyModel,
                    chestSize <= 50 ? ReadBodyFigure(figureSlot, suffix + "_S", bodyVariant) : null,
                    ReadBodyFigure(figureSlot, suffix + "_D", bodyVariant),
                    chestSize);
                legs = CharacterFigure.Apply(legs, Assets.Instance.ReadMember("jg2e04_00_00", $"A01_00_O_body{suffix}.sviex"));
            }
            if (!male && (slot == 5 || bodyVariant is 0 or 2 or 4))
            {
                ApplyBodyDetailUv(bodyModel, appearance[0x430]);
            }

            var colors = new Appearance(
                appearance,
                outfit,
                male,
                height,
                slot,
                overrides,
                outdoorShoes,
                member.Wardrobe is not null);
            colors.KeepLip = bindShape is not null || cardPose is not null;
            // Stock banks have explicit alternate-mesh selections. Custom banks are complete
            // outfit variants: their drawable meshes need not use stock frame or material names.
            // Native draw traversal (60CA00) likewise uses visibility flags, not a name whitelist.
            // The native male initializer also hides the table's accessory subtree.
            // A mod may add meshes below it that are not in the stock name whitelist.
            var hiddenPreviewFrames = encounter is null ? CharacterBodyVisibility.HiddenPreviewFrames(bodyModel.Root, male,
                hideAccessory: !male || (slot != 3 && bodyVariant != 0)) : [];
            AddMeshes(
                model,
                bodyModel,
                bodyModel.Root,
                Transform3D.Identity,
                colors,
                name => !hiddenPreviewFrames.Contains(name) && ClothingFrame(
                    name,
                    prefix,
                    male,
                    slot,
                    bodyVariant),
                rig,
                skinRig: bodyRig,
                hiddenMaterials: encounter is null ? CharacterBodyVisibility.TransparentPreviewMaterials(male) : null);

            var wardrobe = encounter is null ? member.Wardrobe : null;
            int recordOffset = useCase * WardrobeFile.RecordSize;
            var legChoices = new Dictionary<(int Socks, int Shoes, bool Outdoor), (Appearance Colors, List<MeshInstance3D> Meshes)>();
            (Appearance Colors, List<MeshInstance3D> Meshes)? visibleLegs = null;
            var characterFields = wardrobe is null ? null : appearance.ToArray();
            if (wardrobe is null)
            {
                AddLegs(
                    displayOutfit?.Socks ?? outfit[5],
                    displayOutfit?.Shoes ?? outfit[outdoorShoes ? 7 : 6],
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
                var names = CharacterLegSelection.Frames(
                    legs.Root,
                    male,
                    socks,
                    shoes)
                    ?? CharacterLegSelection.Frames(
                        legs.Root,
                        male,
                        0,
                        0);
                if (names is null)
                {
                    return;
                }

                AddMeshes(
                    model,
                    legs,
                    legs.Root,
                    Transform3D.Identity,
                    legColors,
                    names.Contains,
                    rig,
                    skinRig: bodyRig,
                    created: meshes);
            }

            void SelectLegs(bool outdoor)
            {
                var record = wardrobe.AsSpan(recordOffset, WardrobeFile.RecordSize);
                var key = (displayOutfit?.Socks ?? (int)record[5], displayOutfit?.Shoes ?? (int)record[outdoor ? 7 : 6], outdoor);
                // 5415C0 leaves the previous branch visible for an unsupported combination.
                if (visibleLegs is not null && CharacterLegSelection.Frames(
                    legs.Root,
                    male,
                    key.Item1,
                    key.Item2) is null)
                {
                    return;
                }

                if (!legChoices.TryGetValue(key, out var choice))
                {
                    choice = (new Appearance(
                        characterFields,
                        record,
                        male,
                        height,
                        slot,
                        overrides,
                        outdoor,
                        editWardrobe: true), []);
                    AddLegs(
                        key.Item1,
                        key.Item2,
                        choice.Colors,
                        choice.Meshes);
                    legChoices.Add(key, choice);
                }
                if (visibleLegs is { } previous)
                {
                    foreach (var mesh in previous.Meshes)
                    {
                        mesh.Hide();
                    }
                }

                for (int part = 7; part <= 9; part++)
                {
                    choice.Colors.RefreshPart(record, part);
                }

                foreach (var mesh in choice.Meshes)
                {
                    mesh.Show();
                }

                visibleLegs = choice;
            }

            Action selectSkirt = static () => { };
            model.SetMeta("encounter_skirt_available", false);
            if (!male && bodyVariant != 0 &&
                (slot is 0 or 3 || slot >= 4 && outfit[0x4a] != 0))
            {
                string skirtName = FormattableString.Invariant($"A02_{slot:D2}_00_{figure:D2}.xx");
                if (ReadModelBytes(
                    slot == 0 ? Maker : Clothing,
                    skirtName,
                    "jg2p01_",
                    overrides) is { } skirtBytes)
                {
                    model.SetMeta("encounter_skirt_available", true);
                    if (displayOutfit?.HideSkirt != true)
                    {
                        var skirt = ParseModel(skirtName, skirtBytes);
                        var branches = SkirtBranches(skirt.Root);
                        int length = displayOutfit?.LiftSkirt == true ? 2 : Math.Min(outfit[4], (byte)2);
                        var meshes = new List<MeshInstance3D>();
                        AddMeshes(
                            model,
                            skirt,
                            skirt.Root,
                            Transform3D.Identity,
                            colors,
                            name => wardrobe is null ? branches[length].Contains(name) : branches.Any(
                                branch => branch.Contains(name)),
                            rig,
                            skinRig: bodyRig,
                            created: meshes);
                        if (meshes.Count > 0)
                        {
                            string bps = FormattableString.Invariant($"A02_{slot:D2}_00_01.bps");
                            physics?.AddCarrier(
                                bodyRig,
                                ReadPhysics(
                                    slot == 0 ? Maker : Clothing,
                                    bps,
                                    "jg2p01_",
                                    overrides),
                                floorGravity: true,
                                tuneMotion: true);
                            if (wardrobe is not null)
                            {
                                selectSkirt = () =>
                                {
                                    var visible = branches[Math.Min(wardrobe[recordOffset + 4], (byte)2)];
                                    foreach (var mesh in meshes)
                                    {
                                        mesh.Visible = visible.Contains(mesh.Name.ToString());
                                    }
                                };
                                selectSkirt();
                            }
                        }
                    }
                }
            }

            bindPalette?.Invoke(
                fields =>
            {
                colors.RefreshPalette(fields);
                if (characterFields is not null)
                {
                    foreach (int offset in Appearance.PaletteOffsets)
                    {
                        fields.AsSpan(offset, 4).CopyTo(characterFields.AsSpan(offset, 4));
                    }
                }

                foreach (var choice in legChoices.Values)
                {
                    choice.Colors.RefreshPalette(fields);
                }

                foreach (var shadows in model.GetChildren().OfType<CharacterShadows>())
                {
                    shadows.RefreshAppearance();
                }
            });

            if (wardrobe is not null)
            {
                wardrobeActions = new WardrobeActions(
                    part =>
                {
                    var record = wardrobe.AsSpan(recordOffset, WardrobeFile.RecordSize);
                    colors.RefreshPart(record, part);
                    visibleLegs?.Colors.RefreshPart(record, part);
                },
                    SelectLegs,
                    selectSkirt);
            }

            if (!rig.TryGetValue("a01_J_Neck_03", out var head))
            {
                throw new InvalidDataException("Character skeleton is missing its head attachment.");
            }

            int headAttachmentStart = model.GetChildCount();
            float headWidth = Proportion(appearance[0x42c], 0.95f, 1.14f);
            float headLength = Proportion(appearance[0x42d], 0.90f, 1.10f);
            head *= new Transform3D(Basis.FromScale(new Vector3(headWidth, headWidth * headLength, headWidth)), Vector3.Zero);
            string faceName = FormattableString.Invariant($"{prefix}_10_{faceSlot:D2}_00.xx");
            var faceBytes = ReadModelBytes(
                Maker,
                faceName,
                "jg2e01_",
                overrides);
            var face = ParseModel(faceName, faceBytes);
            byte[]? faceMotion = ReadModelBytes(
                Maker,
                Path.ChangeExtension(faceName, ".xa"),
                "jg2e01_",
                overrides);
            byte[]? faceEdit = Assets.Instance.ReadMember(Maker, male ? "SEditFaceParts01.xa" : "AEditFaceParts02.xa");
            var faceMeshes = conversationClip.HasValue ? new List<MeshInstance3D>() : null;
            var faceRenderRig = faceMeshes is not null ? new CharacterRig(model, "FaceRig") : null;
            var creatorFaceMeshes = bindShape is null ? null : new List<MeshInstance3D>();
            var faceRig = BuildFace(
                model,
                face,
                appearance,
                cardPose?.Face,
                faceMeshes ?? creatorFaceMeshes,
                out var activeFaceAnimation);
            CharacterConversationFace? faceController = null;
            if (faceRenderRig is not null && faceMeshes is not null)
            {
                var eyeData = ReadModelBytes(
                    Maker,
                    Path.ChangeExtension(faceName, ".eyes"),
                    "jg2e01_",
                    overrides);
                var neckData = ReadModelBytes(
                    Maker,
                    male ? "s00_00_00_00.neck" : "a00_00_00_00.neck",
                    null,
                    overrides);
                var gaze = eyeData is not null && neckData is not null
                    ? new CharacterConversationGaze(CharacterConversationGaze.ReadEyes(eyeData),
                        CharacterConversationGaze.ReadNeck(neckData)) : null;
                var routingBytes = Assets.Instance.ReadMember("jg2e00_00_00", "jg2_EyeNeck.lst");
                faceController = new(
                    model,
                    faceRenderRig.Skeleton,
                    bodyRig.Skeleton,
                    faceMeshes,
                    gaze,
                    routingBytes is null ? null : CharacterConversationGaze.ReadRouting(routingBytes),
                    CharacterConversationGaze.ReadLookTargets(ReadModelBytes(
                        Maker,
                        Path.ChangeExtension(faceName, ".dat"),
                        "jg2e01_",
                        overrides)),
                    CharacterConversationGaze.ReadLookTargets(ReadModelBytes(
                        Maker,
                        "LookTarget_00.dat",
                        null,
                        overrides)));
                bindGazeTarget?.Invoke(
                    target => faceController.OtherCharacterFrame = target);
            }

            var creatorHairUpdates = new Dictionary<int, Action<byte, Transform3D>>();
            for (int kind = 0; kind < 4; kind++)
            {
                if (ReadHair(
                    kind,
                    appearance[0x67a + kind],
                    appearance[0x682 + kind],
                    overrides) is not { } hair)
                {
                    continue;
                }

                var hairRoot = Attachment(hair.Model, "AS00_N_kami");
                var hairPose = CharacterAppearanceMotion.AdjustHair(Frames(hairRoot), hair.Motion, appearance[0x67e + kind]);
                var hairRig = hair.Physics is null ? null : new CharacterRig(model, $"HairRig{kind}");
                AddMeshes(
                    model,
                    hair.Model,
                    hairRoot,
                    head,
                    colors,
                    name => name.StartsWith("A00_O_kami", StringComparison.Ordinal),
                    pose: hairPose,
                    skinRig: hairRig);
                if (hairRig is not null)
                {
                    physics?.AddCarrier(
                        hairRig,
                        hair.Physics,
                        floorGravity: true,
                        tuneMotion: true);
                }

                if (bindShape is not null)
                {
                    var targets = model.GetChildren()
                        .OfType<MeshInstance3D>()
                        .Where(
                            m => Frames(hairRoot).Any(
                                f => f.Name == m.Name.ToString()))
                        .ToDictionary(
                            m => m.Name.ToString());
                    creatorHairUpdates[kind] = (value, delta) =>
                    {
                        var adjusted = CharacterAppearanceMotion.AdjustHair(Frames(hairRoot), hair.Motion, value);
                        if (hairRig is not null)
                        {
                            ApplyCreatorRig(hairRig.Skeleton, FrameTransforms(hairRoot, delta * head, pose: adjusted));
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
                                mesh.Transform = delta;
                            }
                        }
                    };
                }
            }
            if (appearance[0x66f] > 0 && faceRig.TryGetValue("AS00_N_megane", out var glassesAnchor))
            {
                string glassesName = FormattableString.Invariant($"AS00_3{appearance[0x66f] - 1}_00_00.xx");
                if (ReadModelBytes(
                    Maker,
                    glassesName,
                    "jg2e01_",
                    overrides) is { } glassesBytes)
                {
                    var glasses = ReadModel(Maker, glassesName, glassesBytes);
                    AddMeshes(
                        model,
                        glasses,
                        Attachment(glasses, "AS00_N_megane"),
                        glassesAnchor,
                        colors,
                        name => name.Contains("_O_", StringComparison.Ordinal));
                }
            }
            if (!model.GetChildren().Any(
                child => child is MeshInstance3D))
            {
                throw new InvalidDataException("No drawable character meshes were found.");
            }

            if (encounter is { } animated)
            {
                animated.Bind(bodyRig.Skeleton, model.GetChildren()
                    .Skip(headAttachmentStart)
                    .OfType<Node3D>()
                    .ToArray(),
                    rig["a01_J_Neck_03"]);
            }
            else if (faceMeshes is not null)
            {
                var bodyAnimation = dialoguePoses is not null && physics is not null
                    ? CharacterConversationAnimation.Create(
                        model,
                        bodyRig.Skeleton,
                        model.GetChildren()
                            .Skip(headAttachmentStart)
                            .OfType<Node3D>()
                            .ToArray(),
                        rig["a01_J_Neck_03"],
                        dialoguePoses,
                        initialClip,
                        samples =>
                        {
                            if (!male && figure <= 2)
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
                        },
                        constraints: faceController is null ? null : faceController.ConstrainNeck,
                        rebuildPhysics: physics.RebuildForPose)
                    : null;
                byte[] faceCard = appearance.ToArray();
                CharacterFaceExpression? activeFace = null;
                var eyeTransition = new CharacterExpressionTransition();
                var mouthTransition = new CharacterExpressionTransition();
                var browTransition = new CharacterExpressionTransition();
                double faceClock = 0;
                bindFaceAnimation?.Invoke(
                    (eyes, mouth, delta) =>
                {
                    faceClock += Math.Max(0, delta) * 1000;
                    faceController?.Apply(
                        eyes,
                        mouth,
                        delta,
                        activeFaceAnimation,
                        eyeTransition.Sample(faceClock).Progress,
                        mouthTransition.Sample(faceClock).Progress,
                        browTransition.Sample(faceClock).Progress);
                });
                var variants = new Dictionary<CharacterFaceExpression,
                    (Dictionary<StringName, Mesh> Meshes, CharacterFaceAnimation? Animation)>();
                var variantOrder = new Queue<CharacterFaceExpression>();
                changeConversationPose = (clip, state) =>
                {
                    if (CharacterPose.IsClipIndex(clip))
                    {
                        bodyAnimation?.SelectClip(clip);
                    }

                    if (state is not { } expression)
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
                        PreviousEyes = eyeTransition.Sample(faceClock).Previous,
                        PreviousMouth = mouthTransition.Sample(faceClock).Previous,
                        PreviousBrow = browTransition.Sample(faceClock).Previous,
                    };
                    if (!variants.TryGetValue(shape, out var variant))
                    {
                        var temporary = new Node3D();
                        try
                        {
                            var generated = new List<MeshInstance3D>();
                            BuildFace(
                                temporary,
                                ParseModel(faceName, faceBytes),
                                faceCard,
                                shape,
                                generated,
                                out var animation,
                                new CharacterRig(temporary, "FaceRig"));
                            variant = (generated.ToDictionary(
                                mesh => mesh.Name,
                                mesh => mesh.Mesh), animation);
                            variants.Add(shape, variant);
                            variantOrder.Enqueue(shape);
                            if (variantOrder.Count > 32)
                            {
                                variants.Remove(variantOrder.Dequeue());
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
                    activeFaceAnimation?.Apply(9, 0);
                    faceController?.Select(expression);
                    activeFace = expression;
                };
                // Before the first spoken line (notably while choosing an
                // interruption), use the personality's original resting face.
                if (conversationClip is < 0 && ConversationRestingFace(personality) is { } restingFace)
                {
                    changeConversationPose(-1, restingFace);
                }
            }
            else if (cardPose is null && wardrobeActions is { } actions && editable && physics is not null)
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
                    m => m.Name.ToString());
                var bodyTargets = model.GetChildren()
                    .OfType<MeshInstance3D>()
                    .Where(
                        m => Frames(bodyModel.Root).Any(
                            f => f.Name == m.Name.ToString()))
                    .ToDictionary(
                        m => m.Name.ToString());
                var attachments = model.GetChildren()
                    .Skip(headAttachmentStart)
                    .OfType<Node3D>()
                    .ToArray();
                var headBase = head;
                bindShape(
                    fields =>
                {
                    bool Changed(int offset, int length = 1)
                    {
                        return !fields.AsSpan(offset, length).SequenceEqual(currentShape.AsSpan(offset, length));
                    }

                    bool faceChanged = Changed(0x449, 9) || Changed(0x65f);
                    bool headChanged = Changed(0x42c, 2);
                    bool bodyChanged = Changed(0x42e, 2) || Changed(0x431, 7);
                    bool hairChanged = Changed(0x67e, 4);
                    if (faceChanged)
                    {
                        using var temporary = new Node3D();
                        BuildFace(
                            temporary,
                            face,
                            fields,
                            null,
                            null,
                            out _,
                            materialSources: faceTargets);
                        ReplaceCreatorMeshes(temporary, faceTargets);
                        temporary.Free();
                    }
                    if (!male && (Changed(0x42f) || Changed(0x430)))
                    {
                        var updated = ParseModel(bodyName, body);
                        if (figure <= 2)
                        {
                            string suffix = figure == 0 ? "_ho" : figure == 2 ? "_de" : "";
                            int figureSlot = bodyVariant == 0 ? 5 : slot;
                            updated = CharacterFigure.Apply(updated, ReadBodyFigure(figureSlot, suffix, bodyVariant));
                            CharacterFigure.ApplyChestSurface(
                                updated,
                                fields[0x42f] <= 50 ? ReadBodyFigure(figureSlot, suffix + "_S", bodyVariant) : null,
                                ReadBodyFigure(figureSlot, suffix + "_D", bodyVariant),
                                fields[0x42f]);
                        }
                        if (slot == 5 || bodyVariant is 0 or 2 or 4)
                        {
                            ApplyBodyDetailUv(updated, fields[0x430]);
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
                    if (headChanged || bodyChanged || hairChanged)
                    {
                        chest = fields[0x42f];
                        waist = fields[0x42e];
                        float width = Proportion(fields[0x42c], .95f, 1.14f), length = Proportion(fields[0x42d], .90f, 1.10f);
                        var newHead = rig["a01_J_Neck_03"] * new Transform3D(Basis.FromScale(new(width, width * length, width)), Vector3.Zero);
                        var delta = newHead * headBase.AffineInverse();
                        physics.RebuildForPose(
                            () =>
                        {
                            if (bodyChanged)
                            {
                                ApplyCreatorRig(bodyRig.Skeleton, ReadPreviewRig(model.GetMeta("preview_clip").AsInt32()));
                            }

                            foreach (var mesh in attachments.OfType<MeshInstance3D>().Where(
                                m => m.Skin is null))
                            {
                                mesh.Transform = delta;
                            }

                            foreach (var (kind, update) in creatorHairUpdates)
                            {
                                update(fields[0x67e + kind], delta);
                            }
                        });
                        if (!male && bodyChanged && figure <= 2)
                        {
                            foreach (var old in model.GetChildren()
                                .OfType<CharacterChestPhysics>()
                                .ToArray())
                            {
                                model.RemoveChild(old);
                                old.QueueFree();
                            }
                            var rest = Frames(skeleton.Root).GroupBy(
                                f => f.Name).ToDictionary(
                                    g => g.Key,
                                    g => g.First().Transform);
                            bool clothed = previewOutfit is not { BodyVariant: 0 } && slot != 5;
                            var fit = new CharacterChestFit(
                                rest,
                                figure,
                                clothed,
                                fields.AsSpan(0x42f, 8));
                            var replacement = CharacterChestPhysics.Create(
                                bodyRig.Skeleton,
                                ReadModelBytes(
                                    Maker,
                                    $"A00_00_00_{fields[0x437]:D2}.tty",
                                    null,
                                    overrides),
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
                    currentShape = fields.ToArray();
                });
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
            model.AddChild(new CharacterShadows
            {
                Name = "CharacterShadows"
            });

            return model;

            Dictionary<string, Transform3D> BuildFace(
                Node3D target,
                XxModel source,
                ReadOnlySpan<byte> fields,
                CharacterFaceExpression? expression,
                List<MeshInstance3D>? created,
                out CharacterFaceAnimation? animation,
                CharacterRig? temporaryRig = null,
                IReadOnlyDictionary<string, MeshInstance3D>? materialSources = null)
            {
                var root = Attachment(source, prefix + "_N_kao");
                animation = conversationClip.HasValue ? CharacterAppearanceMotion.ReadFaceAnimation(
                    Frames(root),
                    faceMotion,
                    fields[0x65e],
                    expression ?? new(
                        0,
                        9,
                        0,
                        0,
                        false)) : null;
                var facePose = CharacterAppearanceMotion.ApplyFace(
                    Frames(root),
                    faceMotion,
                    faceEdit,
                    fields,
                    out var blink,
                    out var brow,
                    expression);
                Dictionary<string, Transform3D>? closedPose = brow is { } closedBrow
                    ? new(facePose, StringComparer.Ordinal)
                    {
                        [CharacterAppearanceMotion.BrowBone] = closedBrow
                    } : null;

                return AddMeshes(
                    target,
                    source,
                    root,
                    head,
                    colors,
                    name =>
                    (conversationClip.HasValue && CharacterFaceEffects.IsEffectFrame(name)) || FaceFrame(name, prefix, colors),
                    pose: facePose,
                    skinRig: temporaryRig ?? faceRenderRig,
                    blink: blink,
                    closedPose: closedPose,
                    created: created,
                    faceAnimation: animation,
                    materialSources: materialSources);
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
                        hair.SetBonePose(bone, headDelta * hair.GetBoneRest(bone));
                    }
                }
            }
            else if (attachment is MeshInstance3D { Skin: null })
            {
                attachment.Transform = headDelta;
            }
        }
    }

    private static void ApplyChestSize(
        XxFrame skeleton,
        Dictionary<string, Transform3D> pose,
        int figure,
        int size)
    {
        var frames = new Dictionary<string, Transform3D>(StringComparer.Ordinal);
        foreach (var frame in Frames(skeleton))
        {
            frames.TryAdd(frame.Name, frame.Transform);
        }

        // The dressed rig interpolates the TTY endpoints on either side of the neutral setting.
        string suffix = figure == 0 ? "s" : figure == 2 ? "d" : "";
        bool upperHalf = size > 50;
        float weight = (Math.Min(size, 100) - (upperHalf ? 50 : 0)) * 0.02f;
        foreach (char side in "LR")
        {
            string endpoint = $"AP_N_mune{side}";
            Blend(
                $"a01_J_Mune{side}_01",
                endpoint,
                "01",
                suffix);
            Blend(
                $"a01_J_Mune{side}_02",
                endpoint,
                "02",
                "s");
            Blend(
                $"a01_J_Chiku{side}_01",
                endpoint + "T",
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
                pose[bone] = from.InterpolateWith(to, weight);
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
            overrides) is not { } bytes)
        {
            return null;
        }

        try
        {
            return BpsModel.Read(bytes);
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            GD.PushWarning($"Could not load character physics '{name}'. {error.Message}");

            return null;
        }
    }

    private static byte[]? ReadBodyFigure(int slot, string suffix, int bodyVariant)
    {
        var assets = Assets.Instance;
        if (slot == 5)
        {
            return assets.ReadMember("jg2e04_00_00", $"A00_00_O_body{suffix}.sviex");
        }

        if (slot is >= 0 and <= 3)
        {
            string[] stems = ["sailor", "huku", "mizugi", "suit"];

            return assets.ReadMember("jg2p04_00_00",
                FormattableString.Invariant($"A00_{bodyVariant:00}_O_{stems[slot]}{suffix}.sviex"));
        }

        const string table = "jg2p_00_00_00_00.lst";
        foreach (string pack in assets.MemberPacks("jg2p04_", table))
        {
            if (pack == "jg2p04_00_00" || assets.ReadMember(pack, table) is not { } data)
            {
                continue;
            }

            foreach (string row in ShiftJis.GetString(data).Split('\n'))
            {
                var columns = row.TrimEnd('\r').Split('\t');
                if (columns.Length > 5 && int.TryParse(columns[1], out int id) && id == slot &&
                    assets.ReadMember(pack,
                        FormattableString.Invariant($"A00_{bodyVariant:00}_O_{columns[5]}{suffix}.sviex")) is { } carrier)
                {
                    return carrier;
                }
            }
        }

        return null;
    }

    private static void ApplyBodyDetailUv(XxModel model, byte size)
    {
        const string archive = "jg2e04_00_00";
        const string normal = "A00_O_tikubi00_uv.sviex";
        bool small = size < 50;
        var from = Assets.Instance.ReadMember(archive, small ? "A00_O_tikubi00S_uv.sviex" : normal);
        var to = Assets.Instance.ReadMember(archive, small ? normal : "A00_O_tikubi00D_uv.sviex");
        CharacterFigure.ApplyChestSurface(
            model,
            from,
            to,
            small ? size : Math.Min(size - 50, 50),
            blendNormals: false);
    }

    private static CharacterFaceExpression? ConversationRestingFace(int personality)
    {
        // Personality selectors 5/6/7/8 feed brow, eyes, openness and mouth
        // (5359A0 / 5372F0); 5343D0 maps the base and registered columns.
        const string registry = "jg2p_00_00_00_00.lst";
        foreach (string pack in Assets.Instance.MemberPacks("jg2p05_", registry))
        {
            if (Read(Assets.Instance.ReadMember(pack, registry), registered: true) is { } face)
            {
                return face;
            }
        }

        return Read(Assets.Instance.ReadMember("jg2e00_00_00", "jg2e_00_01_00_00.lst"), registered: false);

        CharacterFaceExpression? Read(byte[]? bytes, bool registered)
        {
            if (bytes is null)
            {
                return null;
            }

            foreach (string row in ShiftJis.GetString(bytes).Split('\n'))
            {
                var columns = row.TrimEnd('\r').Split('\t');
                if (columns.Length < (registered ? 21 : 17) ||
                    !int.TryParse(columns[registered ? 1 : 0], out int id) || id != personality)
                {
                    continue;
                }

                float Number(int column, float fallback)
                {
                    return float.TryParse(
                        columns[column],
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out float value) && float.IsFinite(value) ? value : fallback;
                }

                return new(
                    (int)Number(registered ? 11 : 7, 0),
                    Number(registered ? 12 : 8, 9),
                    (int)Number(registered ? 13 : 9, 0),
                    Number(registered ? 16 : 10, 9),
                    false)
                {
                    Brow = (int)Number(registered ? 10 : 6, 0),
                    MouthWidthMaximum = Number(registered ? 17 : 11, 1.2f),
                    MouthWidthMinimum = Number(registered ? 18 : 12, 0.8f),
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
        int offset = editing ? 4 : 0;
        foreach (string pack in assets.MemberPacks("jg2p05_", registry))
        {
            if (FindClip(assets.ReadMember(pack, registry), 1, conversation ? 14 : editing ? 8 : 9) is { } registered)
            {
                return registered + offset;
            }
        }

        // 449B70 -> 53A2C0(selector 9) uses the conversation idle, not
        // selector 4's wardrobe pose in the unrelated HAE animation file.
        return (FindClip(assets.ReadMember("jg2e00_00_00", "jg2e_00_01_00_00.lst"), 0, conversation ? 15 : editing ? 3 : 5)
            ?? (conversation ? 59 : editing ? 0 : 1)) + offset;

        int? FindClip(byte[]? bytes, int idColumn, int clipColumn)
        {
            if (bytes is null)
            {
                return null;
            }

            foreach (var row in ShiftJis.GetString(bytes).Split('\n'))
            {
                var columns = row.TrimEnd('\r').Split('\t');
                if (columns.Length > clipColumn && int.TryParse(columns[idColumn], out int index) && index == personality &&
                    int.TryParse(columns[clipColumn], out int clip) && CharacterPose.IsClipIndex(clip + offset))
                {
                    return clip;
                }
            }

            return null;
        }
    }

    private static XxModel ReadModel(
        string pack,
        string name,
        byte[]? data = null,
        string? registry = null,
        CardModelOverrides? overrides = null)
    {
        return ParseModel(name, data ?? ReadModelBytes(
            pack,
            name,
            registry,
            overrides));
    }

    internal static byte[]? ReadModelBytes(
        string pack,
        string name,
        string? registry,
        CardModelOverrides? overrides)
    {
        var assets = Assets.Instance;
        var data = overrides?.Find(pack, name) ?? assets.ReadMember(pack, name);
        if (data is not null || registry is null)
        {
            return data;
        }

        foreach (string candidate in assets.MemberPacks(registry, name))
        {
            if ((overrides?.Find(candidate, name) ?? assets.ReadMember(candidate, name)) is { } bytes)
            {
                return bytes;
            }
        }

        return null;
    }

    internal static XxModel ParseModel(string name, byte[]? data)
    {
        if (data is null)
        {
            throw new InvalidDataException($"Missing character model '{name}'.");
        }

        try
        {
            return XxModel.Read(data) with
            {
                Name = name
            };
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            throw new InvalidDataException($"Could not read character model '{name}'. {error.Message}", error);
        }
    }

    internal static (XxModel Model, byte[]? Motion, BpsModel? Physics)? ReadHair(
        int kind,
        byte slot,
        byte flip,
        CardModelOverrides? overrides,
        bool lowDetail = false)
    {
        string table = FormattableString.Invariant($"jg2e_00_02_{kind:D2}_00.lst");
        if (Assets.Instance.ReadMember("jg2e00_00_00", table) is not { } bytes)
        {
            return null;
        }

        var rows = ShiftJis.GetString(bytes).Split('\n');
        if (slot + 1 < rows.Length)
        {
            var row = rows[slot + 1].Split('\t');
            if (row.Length > 3 && row[2].EndsWith(".xx", StringComparison.OrdinalIgnoreCase) &&
                ReadPart(row[1], row[2], row[3]) is { } part)
            {
                return part;
            }
        }
        if (slot == 0)
        {
            return null;
        }

        // Extended slots are registered by the corresponding play archives.
        string group = FormattableString.Invariant($"jg2e02_{kind:D2}_");
        const string registry = "jg2p_00_00_00_00.lst";
        foreach (string candidate in Assets.Instance.MemberPacks(group, registry))
        {
            if (Assets.Instance.ReadMember(candidate, registry) is not { } list)
            {
                continue;
            }

            foreach (string line in ShiftJis.GetString(list).Split('\n'))
            {
                var row = line.TrimEnd('\r').Split('\t');
                if (row.Length > 9 && int.TryParse(row[1], out int id) && id == slot &&
                    row[6].EndsWith(".xx", StringComparison.OrdinalIgnoreCase) && ReadPart(row[5], row[6], row[9]) is { } part)
                {
                    return part;
                }
            }
        }

        return null;

        (XxModel Model, byte[]? Motion, BpsModel? Physics)? ReadPart(string archive, string template, string motionTemplate)
        {
            string pack = archive.Replace("%s", lowDetail ? "l" : "", StringComparison.Ordinal);
            string flipSuffix = FormattableString.Invariant($"{flip:D2}");
            string name = template.Replace("%s", lowDetail ? "L" : "AS", StringComparison.Ordinal)
                .Replace("%02d", flipSuffix, StringComparison.Ordinal);
            byte[]? hair = overrides?.Find(pack, name) ?? Assets.Instance.ReadMember(pack, name);
            if (hair is null)
            {
                return null;
            }

            if (lowDetail)
            {
                return (ParseModel(name, hair), null, null);
            }

            string motionName = motionTemplate.Replace("%s", "", StringComparison.Ordinal).Replace("%02d", flipSuffix, StringComparison.Ordinal);
            byte[]? motion = motionName.EndsWith(".xa", StringComparison.OrdinalIgnoreCase)
                ? overrides?.Find(pack, motionName) ?? Assets.Instance.ReadMember(pack, motionName)
                : null;

            return (ParseModel(name, hair), motion, ReadPhysics(
                pack,
                Path.ChangeExtension(name, ".bps"),
                null,
                overrides));
        }
    }

    private static XxFrame Attachment(XxModel model, string name)
    {
        return Frames(model.Root).FirstOrDefault(
            frame => frame.Name == name)
        ?? throw new InvalidDataException($"Missing character attachment '{name}'.");
    }

    internal static IEnumerable<XxFrame> Frames(XxFrame frame)
    {
        yield return frame;
        foreach (var child in frame.Children)
        {
            foreach (var descendant in Frames(child))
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
        int value)
    {
        const string bone = "a01_J_Spin_010";
        if (male || figure is < 0 or > 2 || !frames.TryGetValue(bone, out var frame))
        {
            return;
        }

        float[] lowX = [0.85f, 0.80f, 0.75f], highX = [1.20f, 1.18f, 1.10f];
        var scale = new Vector3(Proportion((byte)Math.Clamp(value, 0, 100), lowX[figure], highX[figure]), 1,
            Proportion((byte)Math.Clamp(value, 0, 100), 0.75f, figure == 0 ? 1.10f : 1f));
        frames[bone] = frame * new Transform3D(Basis.FromScale(scale), Vector3.Zero);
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

        void Register(XxFrame frame, Transform3D parent, bool isRoot)
        {
            var local = pose is not null && pose.TryGetValue(frame.Name, out var animated) ? animated : frame.Transform;
            var transform = shared is not null && shared.TryGetValue(frame.Name, out var source)
                ? source : isRoot ? parent : parent * local;
            frames.TryAdd(frame.Name, transform);
            foreach (var child in frame.Children)
            {
                Register(child, transform, false);
            }
        }
    }

    private static Dictionary<string, Transform3D> AddMeshes(
        Node3D model,
        XxModel source,
        XxFrame start,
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
        IReadOnlySet<string>? hiddenMaterials = null)
    {
        var frames = FrameTransforms(
            start,
            origin,
            shared,
            pose);
        var closedFrames = closedPose is null ? null : FrameTransforms(
            start,
            origin,
            shared,
            closedPose);
        skinRig?.AddFrames(start, frames);
        var materials = new Dictionary<(int, bool, bool, byte, XxOutline?, bool, XxHairGloss?, bool), Material>();
        foreach (var frame in Frames(start))
        {
            if (frame.Surfaces.Length == 0 || !visible(frame.Name))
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
            Skin? skin = skinRig is not null && (frame.Bones.Length != 0 || faceAnimation is not null) ? new Skin() : null;
            foreach (var bone in frame.Bones)
            {
                if (frames.TryGetValue(bone.Name, out var transform) ||
                    (shared is not null && shared.TryGetValue(bone.Name, out transform)))
                {
                    bones[bone.Index] = transform * bone.Bind;
                    if (closedFrames is not null && closedFrames.TryGetValue(bone.Name, out var closedTransform) &&
                        closedTransform != transform)
                    {
                        (closedBones ??= [])[bone.Index] = closedTransform * bone.Bind;
                    }
                }
                if (skin is not null && skinRig!.Find(bone.Name) is var index && index >= 0)
                {
                    slots[bone.Index] = skin.GetBindCount();
                    skin.AddBind(index, bone.Bind);
                }
            }
            if (skin?.GetBindCount() == 0 && faceAnimation is null)
            {
                skin = null;
            }

            if (skin is not null)
            {
                skin.AddBind(skinRig!.Find(frame.Name), Transform3D.Identity);
            }

            if (closed is not null || closedBones is not null || closedFrame != openFrame)
            {
                mesh.BlendShapeMode = Mesh.BlendShapeMode.Normalized;
                mesh.AddBlendShape("Blink");
            }
            foreach (var surface in frame.Surfaces)
            {
                if (surface.MaterialIndex < 0)
                {
                    continue;
                }

                var native = source.Materials[surface.MaterialIndex];
                if (hiddenMaterials?.Contains(native.Name) == true)
                {
                    continue;
                }

                var outline = appearance.Outline(
                    source.Name,
                    frame.Name,
                    native,
                    surface);
                var materialKey = (surface.MaterialIndex, frame.Toon, surface.TwoSided, surface.AlphaCutoff,
                    outline, surface.Gloss, surface.SphericalGloss, (surface.Flags & 0x02) != 0);
                if (!materials.TryGetValue(materialKey, out var material))
                {
                    var glossFrame = surface.SphericalGloss is { } gloss
                        ? frames.GetValueOrDefault(gloss.ReferenceFrame, origin) : Transform3D.Identity;
                    material = materialSources is not null && materialSources.TryGetValue(frame.Name, out var existing) &&
                        mesh.GetSurfaceCount() < existing.Mesh.GetSurfaceCount()
                        ? existing.Mesh.SurfaceGetMaterial(mesh.GetSurfaceCount())
                        : appearance.Material(
                            native,
                            source.Textures,
                            frame.Toon,
                            surface,
                            outline,
                            glossFrame);
                    materials.Add(materialKey, material);
                }
                AddSurface(
                    mesh,
                    surface,
                    bones,
                    openFrame,
                    material,
                    skin is null ? null : slots,
                    skin is null ? 0 : skin.GetBindCount() - 1,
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
                if (skin is not null)
                {
                    instance.Skin = skin;
                    instance.Skeleton = new NodePath($"../{skinRig!.Skeleton.Name}");
                }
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
                            var brow = Frames(start).First(
                                bone => bone.Name == CharacterAppearanceMotion.BrowBone);
                            local[CharacterAppearanceMotion.BrowBone] = faceAnimation.GetBrowPose(openness,
                                local.GetValueOrDefault(CharacterAppearanceMotion.BrowBone, brow.Transform));
                        }
                        var sample = FrameTransforms(
                            start,
                            origin,
                            shared,
                            local);

                        return (frame.Bones.Where(
                            bone => sample.ContainsKey(bone.Name)).ToDictionary(
                                bone => bone.Index,
                                bone => sample[bone.Name] * bone.Bind), sample[frame.Name]);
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
        var skinIndices = slots is null ? [] : new int[positions.Length * 4];
        var skinWeights = slots is null ? [] : new float[positions.Length * 4];
        bool animateBlink = mesh.GetBlendShapeCount() != 0;
        var closedPositions = animateBlink ? new Vector3[positions.Length] : [];
        var closedNormals = animateBlink ? new Vector3[positions.Length] : [];
        for (int i = 0; i < positions.Length; i++)
        {
            var vertex = surface.Vertices[i];
            var closedVertex = closed?[i] ?? vertex;
            float total = 0;
            for (int j = 0; j < 4; j++)
            {
                int bone = (byte)(vertex.BoneIndices >> (8 * j));
                float weight = j == 3 ? 1 - vertex.Weights.X - vertex.Weights.Y - vertex.Weights.Z : vertex.Weights[j];
                if (bone == byte.MaxValue || weight <= 0)
                {
                    continue;
                }

                if (slots is not null)
                {
                    if (!slots.TryGetValue(bone, out int slot))
                    {
                        continue;
                    }

                    skinIndices[i * 4 + j] = slot;
                    skinWeights[i * 4 + j] = weight;
                }
                else
                {
                    if (!bones.TryGetValue(bone, out var transform))
                    {
                        continue;
                    }

                    positions[i] += (transform * vertex.Position) * weight;
                    normals[i] += (transform.Basis * vertex.Normal) * weight;
                    if (animateBlink)
                    {
                        var blinkTransform = closedBones?.GetValueOrDefault(bone, transform) ?? transform;
                        closedPositions[i] += (blinkTransform * closedVertex.Position) * weight;
                        closedNormals[i] += (blinkTransform.Basis * closedVertex.Normal) * weight;
                    }
                }
                total += weight;
            }
            if (slots is not null)
            {
                positions[i] = vertex.Position;
                normals[i] = vertex.Normal.Normalized();
                if (animateBlink)
                {
                    closedPositions[i] = closedVertex.Position;
                    closedNormals[i] = closedVertex.Normal.Normalized();
                }
                if (total == 0)
                {
                    skinIndices[i * 4] = fallback;
                    skinWeights[i * 4] = 1;
                }
                else
                {
                    for (int j = 0; j < 4; j++)
                    {
                        skinWeights[i * 4 + j] /= total;
                    }
                }
            }
            else
            {
                positions[i] = total > 0 ? positions[i] / total : frame * vertex.Position;
                normals[i] = (total > 0 ? normals[i] : frame.Basis * vertex.Normal).Normalized();
                if (animateBlink)
                {
                    closedPositions[i] = total > 0 ? closedPositions[i] / total : closedFrame * closedVertex.Position;
                    closedNormals[i] = (total > 0 ? closedNormals[i] : closedFrame.Basis * closedVertex.Normal).Normalized();
                }
            }
            uvs[i] = vertex.Uv;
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
        mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
    }

    private static bool ClothingFrame(
        string name,
        string prefix,
        bool male,
        int slot,
        int bodyVariant)
    {
        if (slot <= (male ? 3 : 7))
        {
            return bodyVariant == 1 ? BodyFrame(
                name,
                prefix,
                male,
                slot) :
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

    private static bool BodyFrame(
        string name,
        string prefix,
        bool male,
        int slot)
    {
        if (male && slot == 0)
        {
            return name is "S00_O_body00" or "S00_O_huku00" or "S00_O_huku01" or "S00_O_huku01U"
                or "S00_O_zubon00" or "A00_O_button00";
        }

        if (!male && slot == 0)
        {
            return name is "A00_O_body00" or "A00_O_sailor00" or "A00_O_sailor00U" or "A00_O_eri00"
                or "A00_O_eri00U" or "A00_O_ribon00" or "A00_O_pantu00";
        }

        if (!male && slot == 3)
        {
            return name is "A00_O_bura00" or "A00_O_suit00" or "A00_O_suit00U" or "A00_O_button00"
                or "A00_O_pantu00" or "A00_O_KP00";
        }

        if (!male && slot == 4)
        {
            return name is "A00_O_body00" or "A00_O_blazer00" or "A00_O_blazer01" or "A00_O_shirt00"
                or "A00_O_eri00" or "A00_O_eri00U" or "A00_O_button00" or "A00_O_ribon00" or "A00_O_pantu00";
        }

        if (!male && slot == 6)
        {
            return name is "A00_O_bura00" or "A00_O_pantu00";
        }

        if (!male && slot == 7)
        {
            return name is "A00_O_body00" or "A00_O_vest00" or "A00_O_vest00U" or "A00_O_button00" or "A00_O_necktie00"
                or "A00_O_pantu00" or "A00_O_pantu00U";
        }

        if (!name.StartsWith(prefix + "_O_", StringComparison.Ordinal))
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
        if (!name.StartsWith(prefix + "_O_", StringComparison.Ordinal))
        {
            return false;
        }

        var part = name.AsSpan(6);
        bool bodyDetail = GameSettings.Instance?.GetValue("system", "show_body_detail").AsBool() ?? true;
        if (!bodyDetail && IsNudeDetailFrame(part, male))
        {
            return false;
        }

        if (bodyVariant == 0)
        {
            return BodyFrame(
                name,
                prefix,
                male,
                male ? 3 : 5);
        }

        return BodyFrame(
            name,
            prefix,
            male,
            slot) || part is "bura00" or "bura00U" or "pantu00U" or
            "tikubi00" or "Kmoza00" or "Kmoza01" or "KP00" || part.StartsWith("body", StringComparison.Ordinal) ||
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
        if (sock >= socks.Length || shoe >= 5 || (sock == 0 && shoe == 0))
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
        if (!name.StartsWith(prefix + "_O_", StringComparison.Ordinal))
        {
            return false;
        }

        var part = name[6..];

        return part is "kao" or "kutinaka" or "ha" or "sirome" or "mayu" or "mayuline" or "mimi" or "mimiL" or "mimiR"
            || appearance.FaceLayers.Contains(part)
            || (part == "kutibil" && (appearance.Lipstick || appearance.KeepLip));
    }

    private static float Proportion(byte value, float lower, float upper)
    {
        return value <= 50 ? Mathf.Lerp(lower, 1, value * 0.02f) : Mathf.Lerp(1, upper, (value - 50) * 0.02f);
    }

    private sealed class Appearance
    {
        private enum Palette
        {
            None, Skin, Hair, Garment, Iris, Ramp
        }
        private readonly record struct Pattern(ImageTexture Decal, ImageTexture? Ramp);

        private readonly Dictionary<string, ImageTexture?> _textures = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (byte[]? Source, Color Tint, ImageTexture? Texture)> _garmentTextures =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, List<Action>>? _garmentUpdates;
        private readonly Color[] _outfit = new Color[10];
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
        private readonly byte _bodyTextureSlot;
        private readonly string _prefix;
        private readonly int _height;
        private readonly int _iris;
        private readonly int _highlight;
        private readonly int _slot;
        private readonly int _sock;
        private readonly int _shoe;
        private WardrobePatterns.Settings _skirt;
        private WardrobePatterns.Settings _underwear;
        private readonly CardModelOverrides? _overrides;
        private readonly bool _outdoorShoes;
        private readonly Dictionary<int, (WardrobePatterns.Settings Style, Pattern? Texture)> _patterns = new();
        private ImageTexture? _hairGloss;
        private bool _hairGlossRead;
        private readonly bool _showOutlines = GameSettings.Instance?.GetValue("system", "show_outlines").AsBool() ?? true;
        public bool Lipstick
        {
            get;
        }
        public bool KeepLip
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
            _outdoorShoes = outdoorShoes;
            _prefix = male ? "s00" : "a00";
            _height = male ? height : 0;
            _slot = slot;
            _sock = outfit[5];
            _shoe = outfit[outdoorShoes ? 7 : 6];
            _skirt = WardrobePatterns.Read(outfit, skirt: true);
            _underwear = WardrobePatterns.Read(outfit, skirt: false);
            _iris = card[0x452];
            _highlight = card[0x453];
            _skin = ReadColor(card, 0x438);
            _bodyHairTexture = FormattableString.Invariant($"{_prefix}_02_00_00_{card[0x43c]:D2}.tga");
            _bodyHairTint = ReadColor(card, 0x43e) with
            {
                A = card[0x43d] * 0.01f
            };
            _bodyDetailTexture = FormattableString.Invariant($"{_prefix}_01_{(male ? 0 : card[0x442]):D2}_00_{card[0x443]:D2}.tga");
            _bodyDetailOpacity = Mathf.Min(1, card[0x444] * 0.01f);
            _bodyTextureSlot = card[0x447];
            _hair = ReadColor(card, 0x686);
            _glasses = ReadColor(card, 0x676);
            _brows = ReadColor(card, 0x660);
            _leftEye = ReadColor(card, 0x664);
            _rightEye = ReadColor(card, 0x668);
            Lipstick = !male && card[0x675] != 0;
            _lipColor = card[0x674];
            _lipOpacity = Mathf.Clamp(card[0x675] * 0.01f, 0, 1);
            int shape = card[0x44e];
            int eyelid = male ? 0 : card[0x66c];
            int upperLash = male ? 0 : card[0x66d];
            int lowerLash = male ? 0 : card[0x66e];
            FaceLayers = [$"meL{shape}", $"meR{shape}", $"mehiL{shape}", $"mehiR{shape}", $"mabuta{eyelid}",
                $"matugeU{upperLash}", $"matugeU{upperLash}t", $"matugeS{lowerLash}"];
            if (!male)
            {
                string[] moles = ["hokuroLU", "hokuroRU", "hokuroLS", "hokuroRS"];
                for (int i = 0; i < moles.Length; i++)
                {
                    if (card[0x670 + i] != 0)
                    {
                        FaceLayers.Add(moles[i]);
                    }
                }
            }
            for (int i = 0; i < _outfit.Length; i++)
            {
                _outfit[i] = ReadColor(outfit, 8 + 4 * i);
            }
        }

        internal static readonly int[] PaletteOffsets = [0x438, 0x686, 0x676, 0x660, 0x664, 0x668];
        private readonly Dictionary<int, List<Action>> _paletteUpdates = [];
        private readonly List<Action> _lipUpdates = [];
        private readonly List<Action> _bodyDetailUpdates = [];

        public void RefreshPalette(ReadOnlySpan<byte> fields)
        {
            string hairTexture = $"{_prefix}_02_00_00_{fields[0x43c]:D2}.tga";
            Color hairTint = ReadColor(fields, 0x43e) with
            {
                A = fields[0x43d] * .01f
            };
            string detailTexture = $"{_prefix}_01_{(_prefix == "s00" ? 0 : fields[0x442]):D2}_00_{fields[0x443]:D2}.tga";
            float detailOpacity = Mathf.Min(1, fields[0x444] * .01f);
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

            Color[] previous = [_skin, _hair, _glasses, _brows, _leftEye, _rightEye];
            int lipColor = fields[0x674];
            float opacity = Mathf.Clamp(fields[0x675] * 0.01f, 0, 1);
            if (lipColor != _lipColor || opacity != _lipOpacity)
            {
                _lipColor = lipColor;
                _lipOpacity = opacity;
                foreach (var update in _lipUpdates)
                {
                    update();
                }
            }
            _skin = ReadColor(fields, 0x438);
            _hair = ReadColor(fields, 0x686);
            _glasses = ReadColor(fields, 0x676);
            _brows = ReadColor(fields, 0x660);
            _leftEye = ReadColor(fields, 0x664);
            _rightEye = ReadColor(fields, 0x668);
            for (int i = 0; i < PaletteOffsets.Length; i++)
            {
                if (previous[i] != ReadColor(fields, PaletteOffsets[i]) && _paletteUpdates.TryGetValue(PaletteOffsets[i], out var updates))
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

            var tint = ReadColor(outfit, 8 + 4 * part);
            var skirt = part == 4 ? WardrobePatterns.Read(outfit, skirt: true) : _skirt;
            var underwear = part == 6 ? WardrobePatterns.Read(outfit, skirt: false) : _underwear;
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

        public XxOutline? Outline(
            string model,
            string frame,
            XxMaterial material,
            XxSurface surface)
        {
            if (!_showOutlines || material.Color.A != 1 || surface.Outline is not { } outline)
            {
                return null;
            }

            return _overrides?.Outline(
                model,
                frame,
                material.Name,
                outline) ?? outline;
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
                var effectTexture = textures.TryGetValue(native.Texture, out var effectBytes)
                    ? Decode(native.Texture, _overrides?.FindTexture(native.Texture) ?? effectBytes) : null;

                return CharacterFaceEffects.CreateMaterial(native, effectTexture, surface);
            }
            int separator = native.Name.IndexOf("_M_", StringComparison.Ordinal);
            string part = separator >= 0 ? native.Name[(separator + 3)..] : native.Name;
            if (part is "tikubi_00" or "Kmoza_00")
            {
                bool hair = part == "Kmoza_00";
                var detail = BodyDetailMaterial(
                    native,
                    textures,
                    surface,
                    hair ? _bodyHairTexture : _bodyDetailTexture,
                    hair ? _bodyHairTint : new Color(
                        1,
                        1,
                        1,
                        _bodyDetailOpacity),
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
                        using var fresh = BodyDetailMaterial(
                            native,
                            textures,
                            properties,
                            hair ? _bodyHairTexture : _bodyDetailTexture,
                            hair ? _bodyHairTint : new Color(
                                1,
                                1,
                                1,
                                _bodyDetailOpacity),
                            hair);
                        if (detail is ShaderMaterial shader && fresh is ShaderMaterial next)
                        {
                            foreach (string key in new[]
                            {
                                "hair_mask",
                                "sharp_hair_mask",
                                "use_sharp_hair_mask",
                                "card_tint",
                                "two_sided"
                            })
                            {
                                shader.SetShaderParameter(key, next.GetShaderParameter(key));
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
            (string File, Color Tint, Palette Palette) layer = part switch
            {
                "body_00" => ($"{_prefix}_00_00_{_height:D2}_00.tga", _skin, Palette.Skin),
                "ude_00" => ($"{_prefix}_00_00_{_height:D2}_01.tga", _skin, Palette.Skin),
                // Native female material table jg2p_00_01_00_02 rows0/1, column6.
                // Mods also use this skin atlas for thigh/body companion surfaces.
                "ana_00" when _prefix == "a00" => ("a00_00_00_00_02.tga", _skin, Palette.Skin),
                "tume_00" => (_prefix == "s00" ? $"s00_00_00_{_height:D2}_02.tga" : "a00_00_00_00_03.tga", _skin, Palette.Skin),
                "kao" => ($"{_prefix}_10_00_00_00.tga", _skin, Palette.Skin),
                "kami" => ("a00_20_00_00_00.tga", _hair, Palette.Hair),
                "kutibil" => ($"{_prefix}_14_00_00_{_lipColor:D2}.tga", Colors.White, Palette.None),
                "megane_00" when native.Name.StartsWith("AS00_", StringComparison.Ordinal) => ("", _glasses, Palette.None),
                "mayu" => ("", _brows, Palette.None),
                "meL" => ($"{_prefix}_12_00_00_{_iris:D2}.bmp", _leftEye, Palette.Iris),
                "meR" => ($"{_prefix}_12_00_00_{_iris:D2}.bmp", _rightEye, Palette.Iris),
                "mehi" => ($"{_prefix}_13_00_00_{_highlight:D2}.bmp", Colors.White, Palette.None),
                _ => ("", Colors.White, Palette.None),
            };
            ImageTexture? texture = layer.File.Length == 0 ? null :
                ArchiveTexture(
                    MakerTextures,
                    layer.File,
                    layer.Palette,
                    layer.Tint);
            if (part == "Smoza_00" && native.Texture.StartsWith("AS00_03_00_", StringComparison.OrdinalIgnoreCase))
            {
                // AA2Play 0x52D180 uses card+0x469 for this texture family. AAU changes its extension.
                string stem = FormattableString.Invariant($"AS00_03_00_{_bodyTextureSlot:D2}_00");
                texture = ArchiveTexture(
                    MakerTextures,
                    stem + ".tga",
                    Palette.None,
                    Colors.White)
                    ?? ArchiveTexture(
                        MakerTextures,
                        stem + ".bmp",
                        Palette.None,
                        Colors.White);
            }
            Color tint = texture is null ? layer.Tint : Colors.White;
            int garment = OutfitColor(part);
            if (garment == 8 && _outdoorShoes)
            {
                garment = 9;
            }

            if (garment >= 0)
            {
                tint = _outfit[garment];
                string decal = GarmentDecal(garment);
                if (decal.Length > 0)
                {
                    texture = ArchiveTexture(
                        "jg2p03_00_00",
                        $"{_prefix}_{decal}.tga",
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
            if (texture is null && part != "mayu" && textures.TryGetValue(native.Texture, out var raw) &&
                !(garment >= 0 && native.Texture.StartsWith("d" + _prefix, StringComparison.OrdinalIgnoreCase)))
            {
                texture = Decode(native.Texture, _overrides?.FindTexture(native.Texture) ?? raw);
            }

            using var image = texture?.GetImage();
            bool cutout = image?.DetectAlpha() is Image.AlphaMode.Blend or Image.AlphaMode.Bit;
            float cutoff = surface.AlphaCutoff > 0 ? surface.AlphaCutoff / 255f : cutout ? 0.5f : 0f;
            Material material = toon && (layer.Palette is Palette.Skin or Palette.Hair || garment >= 0)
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
                    TextureFilter = part is "meL" or "meR" or "mehi" || garment == 7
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
                pass.SetShaderParameter("edge_color", edge.Color);
                pass.SetShaderParameter("edge_rate", edge.Rate);
                pass.SetShaderParameter("edge_limits", edge.Limits);
                material.NextPass = pass;
            }
            if (track && garment >= 0 && _garmentUpdates is not null)
            {
                if (!_garmentUpdates.TryGetValue(garment, out var updates))
                {
                    _garmentUpdates.Add(garment, updates = []);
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
                        _paletteUpdates.Add(colorOffset, updates = []);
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
            }

            return material;
        }

        private static readonly string[] GarmentShaderParameters =
            ["toon_ramp", "base_color", "sharp_decal", "decal", "use_sharp_decal", "alpha_cutoff"];

        private void RefreshMaterial(
            Material current,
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
            if (current is ShaderMaterial shader && updated is ShaderMaterial replacement)
            {
                foreach (var parameter in GarmentShaderParameters)
                {
                    shader.SetShaderParameter(parameter, replacement.GetShaderParameter(parameter));
                }
            }
            else if (current is StandardMaterial3D standard && updated is StandardMaterial3D fresh)
            {
                standard.AlbedoColor = fresh.AlbedoColor;
                standard.AlbedoTexture = fresh.AlbedoTexture;
                standard.AlphaScissorThreshold = fresh.AlphaScissorThreshold;
                standard.Transparency = fresh.Transparency;
            }
            current.NextPass = updated.NextPass;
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
                texture = Decode(native.Texture, _overrides?.FindTexture(native.Texture) ?? raw);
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
                material.SetShaderParameter("use_sharp_hair_mask", (surface.Flags & 0x02) != 0);
                material.SetShaderParameter("card_tint", new Vector4(
                    tint.R,
                    tint.G,
                    tint.B,
                    tint.A));
                material.SetShaderParameter("two_sided", surface.TwoSided);

                return material;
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
            if (palette == Palette.Skin)
            {
                ramp = ArchiveTexture(
                    MakerTextures,
                    $"{rampPrefix}_00_00_00.bmp",
                    Palette.Ramp,
                    RampFloor(_skin, true));
                material.SetShaderParameter("shadow_tint", new Vector3(100f, 30f, 30f) / 255f);
                material.SetShaderParameter("skin_lighting", true);
            }
            else if (palette == Palette.Hair)
            {
                ramp = ArchiveTexture(
                    MakerTextures,
                    "aa00_20_00_00.bmp",
                    Palette.Ramp,
                    RampFloor(_hair));
            }
            else if (pattern?.Ramp is { } patternRamp)
            {
                ramp = patternRamp;
            }
            else if (GarmentRamp(garment) is { } name)
            {
                ramp = ArchiveTexture(
                    "jg2p03_00_00",
                    $"{rampPrefix}_{name}.bmp",
                    Palette.Ramp,
                    RampFloor(_outfit[garment], cloth: true));
            }

            if (ramp is not null)
            {
                material.SetShaderParameter("toon_ramp", ramp);
            }

            material.SetShaderParameter("base_color", Rgb(tint == Colors.White && texture is null ? native.Color : tint));
            bool sharpDecal = pattern is not null || garment == 7;
            if (texture is not null)
            {
                material.SetShaderParameter(sharpDecal ? "sharp_decal" : "decal", texture);
            }

            material.SetShaderParameter("use_sharp_decal", sharpDecal);
            material.SetShaderParameter("diffuse", Rgb(native.Color));
            material.SetShaderParameter("ambient", Rgb(native.Ambient));
            material.SetShaderParameter("emissive", Rgb(native.Emissive));
            material.SetShaderParameter("two_sided", surface.TwoSided);
            material.SetShaderParameter("alpha_cutoff", cutoff);
            material.SetShaderParameter("native_shadow_tint", new Vector4(
                surface.ShadowColor.R,
                surface.ShadowColor.G,
                surface.ShadowColor.B,
                surface.ShadowColor.A));
            material.SetShaderParameter("native_shadow_facing", surface.ShadowFacing);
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
                if (_overrides?.FindHairHighlight() is { } bytes)
                {
                    _hairGloss = Decode("hair-highlight.bmp", bytes);
                }
            }
            var gloss = _overrides?.FindTexture(native.Gloss) is { } replacement ? Decode(native.Gloss, replacement) : null;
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
            if (hair && surface.SphericalGloss is { DotLimit: not 0 } spherical &&
                MathF.Abs(glossFrame.Basis.Determinant()) > 0.00001f)
            {
                // HairHighLight centers its projection on a named XX frame plus a local offset.
                glossFrame = glossFrame.TranslatedLocal(spherical.Offset);
                material.SetShaderParameter("gloss_mode", 2);
                material.SetShaderParameter("gloss_reference", glossFrame.AffineInverse());
                material.SetShaderParameter("gloss_center", glossFrame.Origin);
                material.SetShaderParameter("gloss_up", glossFrame.Basis.Y.Normalized());
                material.SetShaderParameter("gloss_dot_max", spherical.DotLimit);
            }
            else
            {
                material.SetShaderParameter("gloss_mode", 1);
                material.SetShaderParameter("gloss_color", Rgb(native.Specular));
                material.SetShaderParameter("gloss_power", MathF.Max(native.Power, 0.001f));
                material.SetShaderParameter("gloss_opacity", native.Color.A);
            }
        }

        private string? GarmentRamp(int channel)
        {
            return channel switch
            {
                >= 0 and <= 3 => FormattableString.Invariant($"40_{_slot:D2}_{channel:D2}"),
                4 or 5 => FormattableString.Invariant($"50_{_slot:D2}_{channel - 4:D2}"),
                6 => FormattableString.Invariant($"80_{_slot:D2}_00"),
                7 when _prefix == "s00" => "60_00_00",
                7 when _sock is >= 1 and <= 5 => FormattableString.Invariant($"60_{new[]
                {
                    0,
                    1,
                    3,
                    2,
                    4
                }[_sock - 1]:D2}_00"),
                8 or 9 when _shoe is >= 1 and <= 4 => FormattableString.Invariant($"70_{_shoe - 1:D2}_{channel - 8:D2}"),
                _ => null,
            };
        }

        private static Vector3 Rgb(Color color)
        {
            return new(color.R, color.G, color.B);
        }

        private static Color RampFloor(Color color, bool skin = false, bool cloth = false)
        {
            if (cloth)
            {
                return Color.FromHsv(color.H, color.S, (100 + (Mathf.Clamp(color.V * 255, 30, 235) - 30) * 135 / 205) / 255);
            }

            if (skin)
            {
                color = SkinColor(color);
            }

            return color.S <= 0.0001f
                ? new Color(230f / 255, 230f / 255, 230f / 255)
                : Color.FromHsv(color.H, 0.05f + (color.S - 0.01f) * 3.448276f * 0.05f, color.V);
        }

        private string GarmentDecal(int channel)
        {
            return channel switch
            {
                <= 3 => FormattableString.Invariant($"40_00_{_slot:D2}_{channel:D2}"),
                4 or 5 => FormattableString.Invariant($"50_{_slot:D2}_00_{channel - 4:D2}"),
                6 => FormattableString.Invariant($"80_00_{_slot:D2}_00"),
                7 when _prefix == "s00" => "60_00_00_00",
                7 when _sock is >= 1 and <= 5 => FormattableString.Invariant($"60_00_{new[]
                {
                    0,
                    1,
                    3,
                    2,
                    4
                }[_sock - 1]:D2}_00"),
                8 or 9 when _shoe is >= 1 and <= 4 => FormattableString.Invariant($"70_00_{_shoe - 1:D2}_{channel - 8:D2}"),
                _ => "",
            };
        }

        private Pattern? ClothingPattern(int garment)
        {
            bool skirt = garment == 4;
            var style = skirt ? _skirt : _underwear;
            if (_patterns.TryGetValue(garment, out var previous) && previous.Style == style)
            {
                return previous.Texture;
            }

            Pattern? pattern = null;
            if (style.Id is > 0 and <= 999)
            {
                var decal = style.Id == previous.Style.Id && style.Hue == previous.Style.Hue &&
                    style.Lightness == previous.Style.Lightness ? previous.Texture?.Decal : null;
                if (decal is null && Assets.Instance.ReadClothingPattern(_slot, style.Id, skirt) is { } bytes)
                {
                    using var image = new Image();
                    if (CharacterBitmap.Load(image, bytes) == Error.Ok)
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
                    var ramp = style.ShadowHue == previous.Style.ShadowHue && style.ShadowLightness == previous.Style.ShadowLightness
                        ? previous.Texture?.Ramp : null;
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
            float lightnessOffset = Mathf.Clamp(lightness * 0.01f, -1, 1);
            // Reuse the hue/lightness transform for repeated colors in the pattern.
            var shades = new Dictionary<uint, uint>();
            for (int i = 0; i < pixels.Length; i += 4)
            {
                var pixel = pixels.AsSpan(i, 4);
                uint key = BinaryPrimitives.ReadUInt32LittleEndian(pixel);
                if (!ramp)
                {
                    key &= 0xffffff;
                }

                if (!shades.TryGetValue(key, out uint shade))
                {
                    var source = Color.Color8(pixel[0], pixel[1], pixel[2]);
                    float degrees = Mathf.PosMod(MathF.Floor(source.H * 360 + 0.5f) + hue, 360);
                    var color = Color.FromHsv(degrees / 360, source.S, source.V);
                    float shift = ramp ? lightnessOffset * pixel[3] / 255f : lightnessOffset;
                    shade = 0xff000000 | ((uint)Lighten(color.B, shift) << 16) |
                        ((uint)Lighten(color.G, shift) << 8) | Lighten(color.R, shift);
                    shades.Add(key, shade);
                }
                BinaryPrimitives.WriteUInt32LittleEndian(pixel, shade);
            }
            image.SetData(
                image.GetWidth(),
                image.GetHeight(),
                false,
                Image.Format.Rgba8,
                pixels);

            return ImageTexture.CreateFromImage(image);

            static byte Lighten(float channel, float shift)
            {
                float value = MathF.Floor(channel * 255 + 0.5f);

                return (byte)Mathf.Clamp(MathF.Floor(value + (shift >= 0 ? 255 - value : value) * shift + 0.5f), 0, 255);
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

                var source = _garmentTextures.ContainsKey(mutableKey) ? cached.Source : ReadTextureBytes(pack, name);
                var result = source is null ? null : Decode(
                    name,
                    source,
                    palette,
                    tint);
                if (result is not null)
                {
                    result.ResourceName = name;
                }

                _garmentTextures[mutableKey] = (source, tint, result);

                return result;
            }
            string key = $"{pack}/{name}/{tint.ToHtml()}";
            if (!_textures.TryGetValue(key, out var texture))
            {
                byte[]? bytes = ReadTextureBytes(pack, name);
                texture = bytes is null ? null : Decode(
                    name,
                    bytes,
                    palette,
                    tint);
                if (texture is not null)
                {
                    texture.ResourceName = name;
                }

                _textures.Add(key, texture);
            }

            return texture;
        }

        private byte[]? ReadTextureBytes(string pack, string name)
        {
            return _overrides?.Find(pack, name) ?? Assets.Instance.ReadMember(pack, name) ??
            (pack == "jg2p03_00_00" ? Assets.Instance.ReadRegisteredMember("jg2p03_", name) : null);
        }

        private static ImageTexture? Decode(
            string name,
            byte[] bytes,
            Palette palette = Palette.None,
            Color tint = default)
        {
            string extension = Path.GetExtension(name).ToLowerInvariant();
            if (extension == ".bmp" && bytes.Length >= 54 && bytes[0] == 0 && bytes[1] == 0)
            {
                bytes = (byte[])bytes.Clone();
                bytes[0] = (byte)'B';
                bytes[1] = (byte)'M';
            }
            using var image = new Image();
            var result = extension switch
            {
                ".bmp" => CharacterBitmap.Load(image, bytes),
                ".tga" => image.LoadTgaFromBuffer(bytes),
                ".png" => image.LoadPngFromBuffer(bytes),
                ".dds" => CharacterDds.Load(image, bytes),
                _ => Error.FileUnrecognized,
            };
            if (result != Error.Ok)
            {
                return null;
            }

            if (palette != Palette.None)
            {
                Compose(image, palette, tint);
            }

            if (palette == Palette.Skin && name == "s00_10_00_00_00.tga" &&
                Convert.ToHexString(MD5.HashData(bytes)) == "35DFF3399BA3995947206931D1D76053")
            {
                SoftenLowerLipShade(image);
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
            for (int x = 108; x < 148; x++)
            {
                var above = image.GetPixel(x, skinAbove);
                var below = image.GetPixel(x, skinBelow);
                for (int y = skinAbove + 1; y < skinBelow; y++)
                {
                    var skin = above.Lerp(below, (y - skinAbove) / (float)(skinBelow - skinAbove));
                    image.SetPixel(x, y, image.GetPixel(x, y).Lerp(skin, 0.7f));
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

            var shadow = color.S > 0.0001f ? Color.FromHsv(color.H, 1, color.V) : new Color(20f / 255, 20f / 255, 20f / 255);
            if (palette == Palette.Garment)
            {
                float value = color.S <= 0.0001f ? 45 : color.S >= 0.8999f ? 80
                    : Mathf.Clamp((color.V * 255 - 30) * 150 / 120, 0, 150);
                shadow = Color.FromHsv(color.H, color.S, value / 255);
                // Alpha encodes shade coverage. Calculate its palette contribution once per channel.
                Span<byte> tint = stackalloc byte[256 * 3];
                for (int alpha = 0; alpha < 256; alpha++)
                {
                    float coverage = 1 - alpha / 255f;
                    for (int channel = 0; channel < 3; channel++)
                    {
                        tint[alpha * 3 + channel] = (byte)Mathf.RoundToInt(
                            Mathf.Clamp(color[channel] - (1 - shadow[channel]) * coverage, 0, 1) * 255);
                    }
                }
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    int offset = pixels[i + 3] * 3;
                    pixels[i] = (byte)Math.Min(255, pixels[i] + tint[offset]);
                    pixels[i + 1] = (byte)Math.Min(255, pixels[i + 1] + tint[offset + 1]);
                    pixels[i + 2] = (byte)Math.Min(255, pixels[i + 2] + tint[offset + 2]);
                    pixels[i + 3] = 255;
                }
                image.SetData(
                    image.GetWidth(),
                    image.GetHeight(),
                    false,
                    Image.Format.Rgba8,
                    pixels);

                return;
            }
            // The same detail/coverage bytes recur across large atlases. Evaluate the
            // exact native palette equation once for each byte pair, not for every pixel.
            var lookup = PaletteLookup(palette, color, shadow);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int alpha = pixels[i + 3] * 768;
                pixels[i] = lookup[alpha + pixels[i] * 3];
                pixels[i + 1] = lookup[alpha + pixels[i + 1] * 3 + 1];
                pixels[i + 2] = lookup[alpha + pixels[i + 2] * 3 + 2];
                pixels[i + 3] = 255;
            }
            image.SetData(
                image.GetWidth(),
                image.GetHeight(),
                false,
                Image.Format.Rgba8,
                pixels);
        }

        private static readonly Dictionary<(Palette, Color), byte[]> PaletteLookups = [];
        private static readonly Queue<(Palette, Color)> PaletteLookupOrder = [];

        private static byte[] PaletteLookup(Palette palette, Color color, Color shadow)
        {
            var key = (palette, color);
            if (PaletteLookups.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var result = new byte[256 * 256 * 3];
            for (int alpha = 0; alpha < 256; alpha++)
            {
                for (int channel = 0; channel < 3; channel++)
                {
                    float c = color[channel];
                    float tinted = Mathf.Clamp(c - (1 - shadow[channel]) * (1 - alpha / 255f), 0, 1);
                    for (int detailByte = 0; detailByte < 256; detailByte++)
                    {
                        float detail = detailByte / 255f;
                        float value = palette switch
                        {
                            Palette.Iris => detail * c,
                            Palette.Ramp => Mathf.Lerp(c, 1, detail),
                            Palette.Skin => Mathf.Lerp(detail, tinted, c),
                            _ => detail + tinted,
                        };
                        result[alpha * 768 + detailByte * 3 + channel] = (byte)Mathf.RoundToInt(Mathf.Clamp(value, 0, 1) * 255);
                    }
                }
            }

            PaletteLookups[key] = result;
            PaletteLookupOrder.Enqueue(key);
            while (PaletteLookupOrder.Count > 16)
            {
                PaletteLookups.Remove(PaletteLookupOrder.Dequeue());
            }

            return result;
        }

        private static Color SkinColor(Color color)
        {
            return Color.FromHsv(Mathf.Clamp(color.H, 0, 40f / 360), Mathf.Min(color.S, 0.3f), Mathf.Max(color.V, 100f / 255));
        }

        private static Color ReadColor(ReadOnlySpan<byte> card, int offset)
        {
            uint color = BinaryPrimitives.ReadUInt32LittleEndian(card[offset..]);

            return new Color((byte)(color >> 16) / 255f, (byte)(color >> 8) / 255f, (byte)color / 255f);
        }

        private static int OutfitColor(string name)
        {
            return name switch
            {
                "huku_00" => 0,
                "huku_01" => 1,
                "huku_02" => 2,
                "huku_03" => 3,
                "Lo_00" or "zubon_00" => 4,
                "Lo_01" => 5,
                "sitagi_00" => 6,
                "kh_00" or "ko_00" or "kr_00" or "kc_00" or "kp_00" or "kutusita_00" => 7,
                "kutuU_00" or "kutuS_00" or "kutuK_00" or "kutuP_00" => 8,
                _ => -1,
            };
        }
    }
}
