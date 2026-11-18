using System.Buffers.Binary;
using System.Text;
using Godot;

internal enum CampusRing
{
    None = 0,
    Player = 1,
    Available = 2,
    Busy = 3,
    Unavailable = 4
}

public partial class CampusAvatar : Node3D
{
    private const string PlayPack = "jg2p01_00_00";
    private const int MaleHeightOffset = 0x429;
    private const int FemaleHeightOffset = 0x42a;
    private const int FemaleFigureOffset = 0x42b;
    private const int BodyDetailOffset = 0x445;
    private const int MaleFaceOffset = 0x448;
    private const int HairKindCount = 4;
    private const int HairSlotOffset = 0x67a;
    private const int HairFlipOffset = 0x682;
    private const int GlassesOffset = 0x66f;
    private const int OutfitSkirtLengthOffset = 4;
    private const int OutfitSockOffset = 5;
    private const int OutfitIndoorShoeOffset = 6;
    private const int OutfitOutdoorShoeOffset = 7;
    private const int OutfitSkirtFlagOffset = 0x4a;
    private const int SocksOnlyShoeSelection = 5;
    private const float ShortFemaleScale = 0.867f;
    private const float TallFemaleScale = 1.131f;
    private const float MinimumPickHeight = 1;
    private const float BodyPickBottom = 0.16f;
    private const float BodyPickTop = 0.63f;
    private const float BodyPickPadding = 0.10f;
    private const float HeadPickBottom = 0.62f;
    private const float HeadPickPadding = 0.14f;
    private const int OutdoorFootwearMask = 2;
    private const int AllFootwearModesMask = 15;
    private const int SockGroupStart = 8;
    private const int SockGroupCount = 6;
    private const int AlternateSockSelection = 5;
    private const int AlternateSockGroup = 13;
    private const int ShoeGroupStart = 14;
    private const int ShoeGroupCount = 7;
    private const int AlternateShoeGroup = 20;
    private const int MaximumBodyDetail = 5;

    private enum FootwearMode
    {
        Indoor = 0,
        Outdoor = 1,
        SocksOnly = 2,
        Barefoot = 3,
    }
    // Native 0x4e0dc0 maps rooms to indoor, outdoor, sock-only or barefoot footwear.
    private static readonly byte[] RoomFootwear =
    [
        1, 1, 1, 1, 2, 2, 3, 3, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 3, 1, 1, 3,
        0, 0, 0, 2, 1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 3, 0,
        0, 0, 0, 2, 1,
    ];
    private readonly AnimationPlayer _motion = new()
    {
        Name = "AnimationPlayer"
    };
    private readonly List<(Node3D Node, int Modes)> _footwearMeshes = [];
    private readonly Dictionary<CampusRing, Node3D> _rings = [];
    private readonly List<Node3D> _bagMeshes = [];
    private bool _carryingBag;
    private int _roomId = -1;
    private int _gender;
    private enum Gait
    {
        Idle = 0,
        Walk = 1,
        Run = 2
    }
    private FootwearMode _footwear;
    private Gait _gait;
    private CampusGesture? _gesture;
    private BoneAttachment3D _head = null!;

    internal IReadOnlyList<CharacterMeshPart> MeshParts { get; private set; } = [];

    internal static CampusAvatar Build(
        RosterMember member,
        bool outdoorShoes = false,
        bool controlled = true,
        int outfitIndex = 0,
        ClothingPreviewState clothingState = ClothingPreviewState.Dressed)
    {
        var card = member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        int cardStart = RosterCard.PreviewLength(card);
        var appearance = card.AsSpan(cardStart);
        var selected = RosterCard.PreviewMember(member);
        var overrides = RosterCard.ModelOverrides(selected);

        bool male = member.Gender == 0;
        string meshPrefix = male ? "LS00" : "LA00";
        string rigPrefix = male ? "LPS" : "LPA";
        int height = appearance[male ? MaleHeightOffset : FemaleHeightOffset];
        int size = male ? height : appearance[FemaleFigureOffset];
        var wardrobe = WardrobeFile.Read(member);
        int outfitOffset = outfitIndex * WardrobeFile.RecordSize;
        var outfit = wardrobe.Slice(outfitOffset, WardrobeFile.RecordSize).ToArray();
        int slot = BinaryPrimitives.ReadInt32LittleEndian(outfit);
        bool undressed = clothingState is ClothingPreviewState.Naked or ClothingPreviewState.Underwear;
        int bodySlot = undressed ? 0 : slot;
        global::System.FormattableString computedFormattable = $"{meshPrefix}_{bodySlot:D2}_{size:D2}_{(int)clothingState:D2}.xx";
        string bodyName = FormattableString.Invariant(computedFormattable);
        var bodyBytes = CharacterModel.ReadModelBytes(
            PlayPack,
            bodyName,
            "jg2p01_",
            overrides);
        if (bodyBytes is null)
        {
            slot = 0;
            global::System.FormattableString computedFormattable13 = $"{meshPrefix}_00_{size:D2}_{(int)clothingState:D2}.xx";
            bodyName = FormattableString.Invariant(computedFormattable13);
            bodyBytes = CharacterModel.ReadModelBytes(
                PlayPack,
                bodyName,
                null,
                overrides);
        }
        var body = CharacterModel.ParseModel(bodyName, bodyBytes, overrides);
        var visibility = CharacterMeshVisibility.Resolve(body, overrides?.Appearance, (WardrobeSlot)outfitIndex);
        var palette = new CampusAvatarMaterials(
            appearance,
            outfit,
            male,
            false,
            overrides);
        var outdoorPalette = new CampusAvatarMaterials(
            appearance,
            outfit,
            male,
            true,
            overrides);
        var avatar = new CampusAvatar
        {
            Name = "CampusAvatar",
            _footwear = outdoorShoes ? FootwearMode.Outdoor : FootwearMode.Indoor,
            _gender = member.Gender
        };
        avatar.MeshParts = CharacterMeshVisibility.Describe(body);
        avatar.AddChild(avatar._motion);
        avatar.SetMeta("body_asset", bodyName);
        avatar.SetMeta("clothing_state", (int)clothingState);
        try
        {
            bool skirt = !undressed && !male && (slot is 0 or 3 || slot >= 4 && outfit[OutfitSkirtFlagOffset] != 0);
            bool naked = clothingState == ClothingPreviewState.Naked;
            int socks = naked ? 0 : outfit[OutfitSockOffset];
            int indoorShoes = naked ? 0 : outfit[OutfitIndoorShoeOffset];
            int outdoorShoeSelection = naked ? 0 : outfit[OutfitOutdoorShoeOffset];
            int socksOnlyShoes = naked ? 0 : SocksOnlyShoeSelection;
            global::System.FormattableString computedFormattable2 = $"jg2pl_00_{member.Gender:D2}_00_03.lst";
            string table = FormattableString.Invariant(computedFormattable2);
            var groups = ReadFrameGroups(table, overrides);
            // Native 0x50ec80 selects the active outfit's two shoe types, socks only or bare feet.
            var hidden = new[]
            {
                HiddenBodyFrames(
                    body.Root,
                    rigPrefix,
                    member.Gender,
                    socks,
                    indoorShoes,
                    skirt,
                    outfit[OutfitSkirtLengthOffset],
                    appearance[BodyDetailOffset],
                    groups),
                HiddenBodyFrames(
                    body.Root,
                    rigPrefix,
                    member.Gender,
                    socks,
                    outdoorShoeSelection,
                    skirt,
                    outfit[OutfitSkirtLengthOffset],
                    appearance[BodyDetailOffset],
                    groups),
                HiddenBodyFrames(
                    body.Root,
                    rigPrefix,
                    member.Gender,
                    socks,
                    socksOnlyShoes,
                    skirt,
                    outfit[OutfitSkirtLengthOffset],
                    appearance[BodyDetailOffset],
                    groups),
                HiddenBodyFrames(
                    body.Root,
                    rigPrefix,
                    member.Gender,
                    0,
                    0,
                    skirt,
                    outfit[OutfitSkirtLengthOffset],
                    appearance[BodyDetailOffset],
                    groups),
            };
            var rig = new Skeleton3D
            {
                Name = "Rig"
            };
            avatar.AddChild(rig);
            float scale = !male && height == 0 ? ShortFemaleScale : !male && height == 2 ? TallFemaleScale : 1f;
            avatar.AddBody(
                rig,
                body,
                palette,
                outdoorPalette,
                hidden,
                rigPrefix,
                scale,
                visibility);
            global::CampusAvatar receiverAvatar = avatar;
            global::CampusRing computedRing = controlled ? CampusRing.Player : CampusRing.None;
            receiverAvatar.SetRing(computedRing);

            string headName = rigPrefix + "_N_kao";
            global::System.FormattableString computedFormattable3 = $"{meshPrefix}_10_{(male ? appearance[MaleFaceOffset] : 0):D2}_00.xx";
            string faceName = FormattableString.Invariant(computedFormattable3);
            string computedName = faceName;
            string? computedRegistry = male ? "jg2p01_" : null;
            var faceBytes = CharacterModel.ReadModelBytes(
                PlayPack,
                computedName,
                computedRegistry,
                overrides);
            if (faceBytes is null)
            {
                faceName = $"{meshPrefix}_10_00_00.xx";
                faceBytes = CharacterModel.ReadModelBytes(
                    PlayPack,
                    faceName,
                    null,
                    overrides);
            }
            var face = CharacterModel.ParseModel(faceName, faceBytes, overrides);
            palette.SetFaceModel(faceName);
            if (rig.FindBone(headName) < 0)
            {
                string computedMessage4 = $"Missing campus avatar attachment '{headName}'.";
                throw new InvalidDataException(computedMessage4);
            }

            var head = new BoneAttachment3D
            {
                Name = "Head",
                BoneName = headName
            };
            rig.AddChild(head);
            avatar._head = head;
            global::XxModel computedModel = face;
            global::XxFrame computedFrame = FindFrame(face, headName);
            var faceNode = StaticBranch(
                computedModel,
                computedFrame,
                palette,
                true);
            faceNode.Name = "Face";
            head.AddChild(faceNode);
            for (int kind = 0; kind < HairKindCount; kind++)
            {
                byte hairSlot = appearance[HairSlotOffset + kind];
                byte hairFlip = appearance[HairFlipOffset + kind];
                if (overrides?.ExtraHair(kind) is { Count: > 0 } extras)
                {
                    // AA2Play replaces its single low-poly mesh for this kind on each load.
                    var extra = extras[^1];
                    hairSlot = extra.Slot;
                    hairFlip = extra.Flip;
                }

                if (CharacterModel.ReadHair(
                    kind,
                    hairSlot,
                    hairFlip,
                    overrides,
                    lowDetail: true) is not { Model: var hair })
                {
                    continue;
                }

                var root = FindFrame(hair, "LP_NP_kami");
                var part = StaticBranch(
                    hair,
                    root,
                    palette,
                    true);
                part.Name = $"Hair{kind}";
                head.AddChild(part);
            }
            if (appearance[GlassesOffset] > 0 && faceNode.FindChild("LP_N_megane", owned: false) is Node3D mount)
            {
                global::System.FormattableString computedFormattable4 = $"L00_3{appearance[GlassesOffset] - 1}_00_00.xx";
                string glassesName = FormattableString.Invariant(computedFormattable4);
                if (CharacterModel.ReadModelBytes(
                    PlayPack,
                    glassesName,
                    "jg2p01_",
                    overrides) is { } glassesBytes)
                {
                    var glasses = CharacterModel.ParseModel(glassesName, glassesBytes, overrides);
                    global::Godot.Node3D receiverMount = mount;
                    global::XxModel computedModel12 = glasses;
                    global::XxFrame computedFrame3 = FindFrame(glasses, "LP_N_megane");
                    global::Godot.Node computedNode = StaticBranch(
                        computedModel12,
                        computedFrame3,
                        palette,
                        true);
                    receiverMount.AddChild(computedNode);
                }
            }

            FormattableString motionFile;
            if (male)
            {
                motionFile = $"LS00_00_{size:D2}_00.xa";
            }
            else
            {
                motionFile = $"LA00_00_00_{size:D2}.xa";
            }
            string motionName = FormattableString.Invariant(motionFile);
            var motion = CharacterModel.ReadModelBytes(
                PlayPack,
                motionName,
                null,
                overrides);
            if (motion is null)
            {
                string message = $"Missing campus avatar animation '{motionName}'.";
                throw new InvalidDataException(message);
            }
            global::Godot.AnimationPlayer receiverMotion = avatar._motion;
            global::Godot.StringName computedName2 = "";
            byte[] computedBytes4 = motion;
            global::Godot.Skeleton3D computedRig4 = rig;
            bool computedFemale = !male;
            global::Godot.AnimationLibrary computedLibrary = CampusMotion.Read(
                computedBytes4,
                computedRig4,
                computedFemale,
                member.Personality,
                height);
            receiverMotion.AddAnimationLibrary(computedName2, computedLibrary);

            avatar.MeshParts = CharacterMeshVisibility.Capture(avatar.MeshParts, avatar);

            return avatar;
        }
        catch
        {
            avatar.Free();
            throw;
        }
    }

    internal void SetRing(CampusRing ring)
    {
        foreach (var (type, mesh) in _rings)
        {
            bool original = type == ring;
            mesh.Visible = CharacterMeshVisibility.Visible(mesh, original);
        }
    }

    public override void _Ready()
    {
        PlayMotion();
        _motion.Advance(0);
    }

    internal float PickDistance(Vector3 origin, Vector3 direction)
    {
        var feet = GlobalPosition;
        var head = _head.GlobalPosition;
        float height = feet.DistanceTo(head);
        if (height < MinimumPickHeight)
        {
            return float.PositiveInfinity;
        }

        // Use the current rig pose so the hit area tracks walking, sitting and turning.
        global::Godot.Vector3 computedBottom = feet.Lerp(head, BodyPickBottom);
        global::Godot.Vector3 computedTop = feet.Lerp(head, BodyPickTop);
        float computedPadding = height * BodyPickPadding;
        float computedA = Hit(computedBottom, computedTop, computedPadding);
        global::Godot.Vector3 computedBottom2 = feet.Lerp(head, HeadPickBottom);
        global::Godot.Vector3 computedTop2 = head;
        float computedPadding2 = height * HeadPickPadding;
        float computedB = Hit(computedBottom2, computedTop2, computedPadding2);

        return Mathf.Min(computedA,
            computedB);

        float Hit(Vector3 bottom, Vector3 top, float padding)
        {
            var margin = Vector3.One * padding;
            var min = bottom.Min(top) - margin;
            var max = bottom.Max(top) + margin;
            float enter = 0;
            float exit = float.PositiveInfinity;
            for (int axis = 0; axis < 3; axis++)
            {
                if (Mathf.IsZeroApprox(direction[axis]))
                {
                    if (origin[axis] < min[axis] || origin[axis] > max[axis])
                    {
                        return float.PositiveInfinity;
                    }

                    continue;
                }
                float near = (min[axis] - origin[axis]) / direction[axis];
                float far = (max[axis] - origin[axis]) / direction[axis];
                float computedA3 = enter;
                float computedB3 = Mathf.Min(near, far);
                enter = Mathf.Max(computedA3, computedB3);
                float computedA4 = exit;
                float computedB4 = Mathf.Max(near, far);
                exit = Mathf.Min(computedA4, computedB4);
                if (enter > exit)
                {
                    return float.PositiveInfinity;
                }
            }

            return enter;
        }
    }

    internal void SetWalking(bool walking)
    {
        global::CampusAvatar.Gait computedGait = walking ? Gait.Walk : Gait.Idle;
        SetGait(computedGait);
    }

    internal void SetRunning(bool running)
    {
        global::CampusAvatar.Gait computedGait2 = running ? Gait.Run : Gait.Idle;
        SetGait(computedGait2);
    }

    internal CampusControllerMotion ControllerMotion
    {
        get
        {
            bool walking = _gesture is null && _gait != Gait.Idle;
            bool running = _gesture is null && _gait == Gait.Run;
            float rate = (float)_motion.SpeedScale;

            return new(walking, running, rate);
        }
    }

    internal void SetAnimationRate(float rate)
    {
        _motion.SpeedScale = rate;
    }

    internal double GestureDuration(CampusGesture gesture)
    {
        string name = CampusMotion.GestureName(gesture);

        return _motion.HasAnimation(name) ? _motion.GetAnimation(name).Length : 0;
    }

    internal void PlayGesture(CampusGesture gesture)
    {
        if (_gesture == gesture)

            return;

        string name = CampusMotion.GestureName(gesture);
        if (!_motion.HasAnimation(name))
        {
            return;
        }

        _gesture = gesture;
        _gait = Gait.Idle;
        if (_motion.IsInsideTree())
        {
            PlayMotion();
        }
    }

    internal void ClearGesture()
    {
        if (_gesture is null)
        {
            return;
        }

        _gesture = null;
        if (_motion.IsInsideTree())
        {
            PlayMotion();
        }
    }

    private void SetGait(Gait gait)
    {
        if (_gait == gait)
        {
            return;
        }

        _gait = gait;
        if (gait != Gait.Idle)
        {
            _gesture = null;
        }

        if (_motion.IsInsideTree())
        {
            PlayMotion();
        }
    }

    internal void SetRoomFootwear(int roomId)
    {
        _roomId = roomId;
        RefreshBag();
        FootwearMode footwear = (uint)roomId < RoomFootwear.Length ? (FootwearMode)RoomFootwear[roomId] : FootwearMode.Indoor;
        if (_footwear == footwear)
        {
            return;
        }

        _footwear = footwear;
        foreach (var (node, modes) in _footwearMeshes)
        {
            node.Visible = (modes & (1 << (int)footwear)) != 0;
        }
    }

    internal void SetCarryingBag(bool carrying)
    {
        _carryingBag = carrying;
        RefreshBag();
    }

    private void RefreshBag()
    {
        // 50ED60 retains carried state while suppressing the mesh in own changing/shower rooms and karaoke.
        bool visible = _carryingBag && _roomId != (int)CampusRoom.Karaoke && _roomId != (int)CampusRoom.MaleLockerRoom + _gender && _roomId != (int)CampusRoom.MaleShower + _gender;
        foreach (var mesh in _bagMeshes)
        {
            mesh.Visible = CharacterMeshVisibility.Visible(mesh, visible);
        }
    }

    private void PlayMotion()
    {
        string name = _gait switch
        {
            Gait.Run when _motion.HasAnimation("run") => "run",
            Gait.Run or Gait.Walk => "walk",
            Gait.Idle when _gesture is { } idleGesture => CampusMotion.GestureName(idleGesture),
            Gait.Idle => "idle",
            _ when _gesture is { } gesture => CampusMotion.GestureName(gesture),
            _ => "idle",
        };
        _motion.Play(name);
    }

    private static XxFrame FindFrame(XxModel model, string name)
    {
        var frame = CharacterModel.Frames(model.Root).FirstOrDefault(
            frame => frame.Name == name || (frame.AauTransformParent && frame.Children[0].Name == name));
        if (frame is null)
        {
            string message = $"Missing campus avatar attachment '{name}' in '{model.Name}'.";
            throw new InvalidDataException(message);
        }

        return frame;
    }

    private void AddBody(
        Skeleton3D rig,
        XxModel body,
        CampusAvatarMaterials palette,
        CampusAvatarMaterials outdoorPalette,
        HashSet<string>[] hidden,
        string rigPrefix,
        float heightScale,
        IReadOnlyDictionary<XxFrame, bool> visibility)
    {
        string heightRoot = rigPrefix + "_N_zentai";
        var frames = new List<XxFrame>();
        AddBones(body.Root, -1, true);
        for (int index = 0; index < frames.Count; index++)
        {
            var frame = frames[index];
            if (frame.Surfaces.Length == 0)
            {
                continue;
            }

            int modes = 0;
            for (int mode = 0; mode < hidden.Length; mode++)
            {
                if (!hidden[mode].Contains(frame.Name))
                {
                    modes |= 1 << mode;
                }
            }
            if (visibility.TryGetValue(frame, out bool editedVisibility))
            {
                modes = editedVisibility ? AllFootwearModesMask : 0;
            }

            // The same shoe geometry can have distinct indoor and outdoor card colors.
            if ((modes & OutdoorFootwearMask) != 0)
            {
                string footPrefix = rigPrefix + "_O_foot_";
                if (frame.Name.StartsWith(footPrefix, StringComparison.Ordinal))
                {
                    AddBodyFrame(
                        frame,
                        index,
                        outdoorPalette,
                        OutdoorFootwearMask,
                        "Outdoor");
                    modes &= ~OutdoorFootwearMask;
                }
            }
            if (modes != 0)
            {
                AddBodyFrame(
                    frame,
                    index,
                    palette,
                    modes,
                    "");
            }
        }

        void AddBodyFrame(
            XxFrame frame,
            int index,
            CampusAvatarMaterials colors,
            int modes,
            string suffix)
        {
            Node3D instance;
            if (frame.Bones.Length == 0)
            {
                var mount = new BoneAttachment3D
                {
                    Name = frame.Name + suffix + "Mount",
                    BoneName = frame.Name
                };
                rig.AddChild(mount);
                global::Godot.BoneAttachment3D receiverMount2 = mount;
                global::Godot.Node computedNode2 = Mesh(body, frame, colors);
                receiverMount2.AddChild(computedNode2);
                instance = mount;
            }
            else
            {
                var skin = new Skin();
                var slots = new Dictionary<int, int>();
                foreach (var bone in frame.Bones)
                {
                    int target = rig.FindBone(bone.Name);
                    if (target >= 0)
                    {
                        slots[bone.Index] = skin.GetBindCount();
                        skin.AddBind(target, bone.Bind);
                    }
                }
                int fallback = skin.GetBindCount();
                skin.AddBind(index, Transform3D.Identity);
                var mesh = Mesh(
                    body,
                    frame,
                    colors,
                    slots,
                    fallback);
                mesh.Name = frame.Name + suffix;
                mesh.Skin = skin;
                mesh.Skeleton = new NodePath("..");
                rig.AddChild(mesh);
                instance = mesh;
            }
            var part = MeshParts.First(
                part => ReferenceEquals(part.Frame, frame));
            CharacterMeshVisibility.Tag(instance, part);
            var ring = frame.Name switch
            {
                "LP_O_circle_ao" => CampusRing.Player,
                "LP_O_circle_midori" => CampusRing.Available,
                "LP_O_circle_kiiro" => CampusRing.Busy,
                "LP_O_circle_aka" => CampusRing.Unavailable,
                _ => CampusRing.None,
            };
            if (visibility.TryGetValue(frame, out bool editedVisibility))
            {
                CharacterMeshVisibility.SetOverride(instance, editedVisibility);
            }
            if (frame.Name == "LP_O_bag00")
            {
                _bagMeshes.Add(instance);
                instance.Visible = CharacterMeshVisibility.Visible(instance, false);

                return;
            }
            if (ring != CampusRing.None)
            {
                _rings[ring] = instance;

                return;
            }
            if (modes == AllFootwearModesMask)
            {
                return;
            }

            var footwearMesh = (Node: instance, Modes: modes);
            _footwearMeshes.Add(footwearMesh);
            instance.Visible = (modes & (1 << (int)_footwear)) != 0;
        }

        void AddBones(XxFrame frame, int parent, bool modelRoot)
        {
            int index = frames.Count;
            frames.Add(frame);
            rig.AddBone(frame.Name);
            rig.SetBoneParent(index, parent);
            var rest = modelRoot && !frame.AauTransformParent ? Transform3D.Identity : frame.Transform;
            if (frame.Name == heightRoot)
            {
                var scale = Vector3.One * heightScale;
                rest.Basis = Basis.FromScale(scale);
            }

            rig.SetBoneRest(index, rest);
            rig.SetBonePose(index, rest);
            foreach (var child in frame.Children)
            {
                bool originalRoot = modelRoot && frame.AauTransformParent;
                AddBones(child, index, originalRoot);
            }
        }
    }

    private static Node3D StaticBranch(
        XxModel model,
        XxFrame frame,
        CampusAvatarMaterials palette,
        bool attachmentRoot = false)
    {
        Node3D node = frame.Surfaces.Length == 0 ? new Node3D() : Mesh(model, frame, palette);
        node.Name = frame.Name;
        node.Transform = attachmentRoot && !frame.AauTransformParent ? Transform3D.Identity : frame.Transform;
        foreach (var child in frame.Children)
        {
            global::Godot.Node3D receiverNode = node;
            bool originalRoot = attachmentRoot && frame.AauTransformParent;
            global::Godot.Node computedNode3 = StaticBranch(
                model,
                child,
                palette,
                originalRoot);
            receiverNode.AddChild(computedNode3);
        }

        return node;
    }

    private static MeshInstance3D Mesh(
        XxModel model,
        XxFrame frame,
        CampusAvatarMaterials palette,
        Dictionary<int, int>? slots = null,
        int fallback = 0)
    {
        var mesh = new ArrayMesh();
        var noTransforms = new Dictionary<int, Transform3D>();
        foreach (var surface in frame.Surfaces)
        {
            if (surface.MaterialIndex < 0)
            {
                continue;
            }

            var material = palette.Get(model, model.Materials[surface.MaterialIndex], surface);
            CharacterModel.AddSurface(
                mesh,
                surface,
                noTransforms,
                Transform3D.Identity,
                material,
                slots,
                fallback,
                null,
                null,
                Transform3D.Identity);
        }
        var instance = new MeshInstance3D
        {
            Name = frame.Name,
            Mesh = mesh
        };
        if (frame.Name.StartsWith("LP_O_circle_", StringComparison.Ordinal))
        {
            instance.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }

        return instance;
    }

    private static HashSet<string> HiddenBodyFrames(
        XxFrame root,
        string rigPrefix,
        int gender,
        int socks,
        int shoes,
        bool skirt,
        int skirtLength,
        int detail,
        Dictionary<int, string[]> groups)
    {
        var frames = CharacterModel.Frames(root)
            .Select(
                frame => frame.Name)
            .ToHashSet(StringComparer.Ordinal);
        var hidden = frames.Where(
            name => name is "LP_O_karadaatari" or "LP_O_circle_murasaki")
            .ToHashSet(StringComparer.Ordinal);
        global::System.Collections.Generic.IEnumerable<int> computedGroupIds = Enumerable.Range(SockGroupStart, SockGroupCount);
        int computedRequested = socks + SockGroupStart;
        int sockGroup = SelectGroup(computedGroupIds, computedRequested);
        int shoeGroup = socks == AlternateSockSelection && sockGroup == AlternateSockGroup && shoes == SocksOnlyShoeSelection && Available(AlternateShoeGroup) ? AlternateShoeGroup : ShoeGroupStart + shoes;
        global::System.Collections.Generic.IEnumerable<int> computedGroupIds2 = Enumerable.Range(ShoeGroupStart, ShoeGroupCount);
        SelectGroup(computedGroupIds2, shoeGroup);

        // Native body switch 0x5484a0 applies the variant groups in the low-model part table.
        string part = rigPrefix + "_O_";
        detail = Math.Clamp(detail, 0, MaximumBodyDetail);
        int[] spinByDetail = [0, 1, 1, 2, 3, 1];
        int[] hipByDetail = [0, 1, 1, 2, 2, 1];
        string[] spineVariants = ["spin", "spinS", "spinK", "spinB"];
        int preferredSpine = spinByDetail[detail];
        SelectVariant(spineVariants, preferredSpine, 0);
        string[] computedVariants = ["mune", "muneB"];
        int computedPreferred = detail == 0 ? 0 : 1;
        SelectVariant(computedVariants, computedPreferred, 0);
        string[] hips = ["koshi", "koshiS", "koshiB", "koshiP", "pantu", "koshiPA", "koshiPN"];
        if (gender == 1 && sockGroup == AlternateSockGroup)
        {
            string[] computedVariants2 = hips;
            int computedPreferred2 = detail == 0 ? 5 : 6;
            SelectVariant(computedVariants2, computedPreferred2, 5);
            global::System.Collections.Generic.HashSet<string> receiverHidden = hidden;
            string computedItem = part + "koshiP";
            receiverHidden.Remove(computedItem);
        }
        else
        {
            SelectVariant(hips, hipByDetail[detail], 0);
            global::System.Collections.Generic.HashSet<string> receiverHidden2 = hidden;
            string computedItem2 = part + "pantu";
            receiverHidden2.Remove(computedItem2);
        }
        if (gender == 1)
        {
            if (!skirt || skirtLength == 1)
            {
                global::System.Collections.Generic.HashSet<string> receiverHidden3 = hidden;
                global::System.Collections.Generic.IEnumerable<string> computedOther = [part + "sa_l", part + "sa_lU"];
                receiverHidden3.UnionWith(computedOther);
            }

            if (!skirt || skirtLength != 1)
            {
                global::System.Collections.Generic.HashSet<string> receiverHidden4 = hidden;
                global::System.Collections.Generic.IEnumerable<string> computedOther2 = [part + "sa_s", part + "sa_sU"];
                receiverHidden4.UnionWith(computedOther2);
            }
        }

        return hidden;

        bool Available(int group)
        {
            return groups.TryGetValue(group, out var names) && names.Length > 0 && names.All(
                frames.Contains);
        }

        int SelectGroup(IEnumerable<int> groupIds, int requested)
        {
            var available = groupIds.Where(
                Available).ToArray();
            if (available.Length == 0)
            {
                return -1;
            }

            int active = available.Contains(requested) ? requested : available[0];
            foreach (int group in available)
            {
                hidden.UnionWith(groups[group]);
            }

            hidden.ExceptWith(groups[active]);

            return active;
        }

        void SelectVariant(string[] variants, int preferred, int fallback)
        {
            global::System.Collections.Generic.HashSet<string> receiverHidden5 = hidden;
            global::System.Collections.Generic.IEnumerable<string> computedOther3 = variants.Select(
                variant => part + variant);
            receiverHidden5.UnionWith(
                computedOther3);
            global::System.Collections.Generic.HashSet<string> receiverHidden6 = hidden;
            string preferredFrame = part + variants[preferred];
            string computedItem3 = part + variants[frames.Contains(preferredFrame) ? preferred : fallback];
            receiverHidden6.Remove(computedItem3);
        }
    }

    private static Dictionary<int, string[]> ReadFrameGroups(string name, CardModelOverrides? overrides)
    {
        var bytes = overrides is null ? Assets.Instance.ReadMember("jg2p00_00_00", name) : overrides.ReadArchive("jg2p00_00_00", name)?.Bytes;
        if (bytes is null)
        {
            string message = $"Missing campus avatar frame table '{name}'.";
            throw new InvalidDataException(message);
        }
        var groups = new Dictionary<int, string[]>();
        foreach (var row in Encoding.ASCII.GetString(bytes).Split('\n'))
        {
            var columns = row.TrimEnd('\r', '\0').Split('\t');
            if (columns.Length > 1 && int.TryParse(columns[0], out int group))
            {
                groups[group] = columns.Skip(1)
                    .Where(
                        column => column is not ("" or "0"))
                    .ToArray();
            }
        }

        return groups;
    }
}
