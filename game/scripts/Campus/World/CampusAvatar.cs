using System.Buffers.Binary;
using System.Text;
using Godot;

internal enum CampusRing
{
    None, Player, Available, Busy, Unavailable
}

public partial class CampusAvatar : Node3D
{
    private const string PlayPack = "jg2p01_00_00";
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
        Idle, Walk, Run
    }
    private int _footwear;
    private Gait _gait;
    private CampusGesture? _gesture;
    private BoneAttachment3D _head = null!;

    internal static CampusAvatar Build(
        RosterMember member,
        bool outdoorShoes = false,
        bool controlled = true,
        int outfitIndex = 0)
    {
        var card = member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        int cardStart = RosterCard.PreviewLength(card);
        var appearance = card.AsSpan(cardStart);
        var selected = RosterCard.PreviewMember(member);
        var overrides = RosterCard.ModelOverrides(selected);

        bool male = member.Gender == 0;
        string meshPrefix = male ? "LS00" : "LA00";
        string rigPrefix = male ? "LPS" : "LPA";
        int height = appearance[male ? 0x429 : 0x42a];
        int size = male ? height : appearance[0x42b];
        var outfit = WardrobeFile.Read(member)
            .Slice(outfitIndex * WardrobeFile.RecordSize, WardrobeFile.RecordSize)
            .ToArray();
        int slot = BinaryPrimitives.ReadInt32LittleEndian(outfit);
        string bodyName = FormattableString.Invariant($"{meshPrefix}_{slot:D2}_{size:D2}_01.xx");
        var bodyBytes = CharacterModel.ReadModelBytes(
            PlayPack,
            bodyName,
            "jg2p01_",
            overrides);
        if (bodyBytes is null)
        {
            slot = 0;
            bodyName = FormattableString.Invariant($"{meshPrefix}_00_{size:D2}_01.xx");
            bodyBytes = CharacterModel.ReadModelBytes(
                PlayPack,
                bodyName,
                null,
                overrides);
        }
        var body = CharacterModel.ParseModel(bodyName, bodyBytes);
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
            _footwear = outdoorShoes ? 1 : 0,
            _gender = member.Gender
        };
        avatar.AddChild(avatar._motion);
        avatar.SetMeta("body_asset", bodyName);
        try
        {
            bool skirt = !male && (slot is 0 or 3 || slot >= 4 && outfit[0x4a] != 0);
            string table = FormattableString.Invariant($"jg2pl_00_{member.Gender:D2}_00_03.lst");
            var groups = ReadFrameGroups(table);
            // Native 0x50ec80 selects the active outfit's two shoe types, socks only or bare feet.
            var hidden = new[]
            {
                HiddenBodyFrames(
                    body.Root,
                    rigPrefix,
                    member.Gender,
                    outfit[5],
                    outfit[6],
                    skirt,
                    outfit[4],
                    appearance[0x445],
                    groups),
                HiddenBodyFrames(
                    body.Root,
                    rigPrefix,
                    member.Gender,
                    outfit[5],
                    outfit[7],
                    skirt,
                    outfit[4],
                    appearance[0x445],
                    groups),
                HiddenBodyFrames(
                    body.Root,
                    rigPrefix,
                    member.Gender,
                    outfit[5],
                    5,
                    skirt,
                    outfit[4],
                    appearance[0x445],
                    groups),
                HiddenBodyFrames(
                    body.Root,
                    rigPrefix,
                    member.Gender,
                    0,
                    0,
                    skirt,
                    outfit[4],
                    appearance[0x445],
                    groups),
            };
            var rig = new Skeleton3D
            {
                Name = "Rig"
            };
            avatar.AddChild(rig);
            float scale = !male && height == 0 ? 0.867f : !male && height == 2 ? 1.131f : 1f;
            avatar.AddBody(
                rig,
                body,
                palette,
                outdoorPalette,
                hidden,
                rigPrefix,
                scale);
            avatar.SetRing(controlled ? CampusRing.Player : CampusRing.None);

            string headName = rigPrefix + "_N_kao";
            string faceName = FormattableString.Invariant($"{meshPrefix}_10_{(male ? appearance[0x448] : 0):D2}_00.xx");
            var faceBytes = CharacterModel.ReadModelBytes(
                PlayPack,
                faceName,
                male ? "jg2p01_" : null,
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
            var face = CharacterModel.ParseModel(faceName, faceBytes);
            if (rig.FindBone(headName) < 0)
            {
                throw new InvalidDataException($"Missing campus avatar attachment '{headName}'.");
            }

            var head = new BoneAttachment3D
            {
                Name = "Head",
                BoneName = headName
            };
            rig.AddChild(head);
            avatar._head = head;
            var faceNode = StaticBranch(
                face,
                FindFrame(face, headName),
                palette,
                true);
            faceNode.Name = "Face";
            head.AddChild(faceNode);
            for (int kind = 0; kind < 4; kind++)
            {
                if (CharacterModel.ReadHair(
                    kind,
                    appearance[0x67a + kind],
                    appearance[0x682 + kind],
                    overrides,
                    lowDetail: true) is not { Model: var hair })
                {
                    continue;
                }

                var part = StaticBranch(
                    hair,
                    FindFrame(hair, "LP_NP_kami"),
                    palette,
                    true);
                part.Name = $"Hair{kind}";
                head.AddChild(part);
            }
            if (appearance[0x66f] > 0 && faceNode.FindChild("LP_N_megane", owned: false) is Node3D mount)
            {
                string glassesName = FormattableString.Invariant($"L00_3{appearance[0x66f] - 1}_00_00.xx");
                if (CharacterModel.ReadModelBytes(
                    PlayPack,
                    glassesName,
                    "jg2p01_",
                    overrides) is { } glassesBytes)
                {
                    var glasses = CharacterModel.ParseModel(glassesName, glassesBytes);
                    mount.AddChild(StaticBranch(
                        glasses,
                        FindFrame(glasses, "LP_N_megane"),
                        palette,
                        true));
                }
            }

            string motionName = male ? FormattableString.Invariant($"LS00_00_{size:D2}_00.xa")
                : FormattableString.Invariant($"LA00_00_00_{size:D2}.xa");
            var motion = CharacterModel.ReadModelBytes(
                PlayPack,
                motionName,
                null,
                overrides)
                ?? throw new InvalidDataException($"Missing campus avatar animation '{motionName}'.");
            avatar._motion.AddAnimationLibrary("", CampusMotion.Read(
                motion,
                rig,
                !male,
                member.Personality,
                height));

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
            mesh.Visible = type == ring;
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
        if (height < 1)
        {
            return float.PositiveInfinity;
        }

        // Use the current rig pose so the hit area tracks walking, sitting and turning.
        return Mathf.Min(Hit(feet.Lerp(head, 0.16f), feet.Lerp(head, 0.63f), height * 0.10f),
            Hit(feet.Lerp(head, 0.62f), head, height * 0.14f));

        float Hit(Vector3 bottom, Vector3 top, float padding)
        {
            var margin = Vector3.One * padding;
            var min = bottom.Min(top) - margin;
            var max = bottom.Max(top) + margin;
            float enter = 0, exit = float.PositiveInfinity;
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
                enter = Mathf.Max(enter, Mathf.Min(near, far));
                exit = Mathf.Min(exit, Mathf.Max(near, far));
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
        SetGait(walking ? Gait.Walk : Gait.Idle);
    }

    internal void SetRunning(bool running)
    {
        SetGait(running ? Gait.Run : Gait.Idle);
    }

    internal (bool Walking, bool Running, float Rate) ControllerMotion
    {
        get
        {
            return (_gesture is null && _gait != Gait.Idle, _gesture is null && _gait == Gait.Run, (float)_motion.SpeedScale);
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
        if (_gesture == gesture || !_motion.HasAnimation(CampusMotion.GestureName(gesture)))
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
        int footwear = (uint)roomId < RoomFootwear.Length ? RoomFootwear[roomId] : 0;
        if (_footwear == footwear)
        {
            return;
        }

        _footwear = footwear;
        foreach (var (node, modes) in _footwearMeshes)
        {
            node.Visible = (modes & (1 << footwear)) != 0;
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
        bool visible = _carryingBag && _roomId != 40 && _roomId != 4 + _gender && _roomId != 6 + _gender;
        foreach (var mesh in _bagMeshes)
        {
            mesh.Visible = visible;
        }
    }

    private void PlayMotion()
    {
        string name = _gait switch
        {
            Gait.Run when _motion.HasAnimation("run") => "run",
            Gait.Run or Gait.Walk => "walk",
            _ when _gesture is { } gesture => CampusMotion.GestureName(gesture),
            _ => "idle",
        };
        _motion.Play(name);
    }

    private static XxFrame FindFrame(XxModel model, string name)
    {
        return CharacterModel.Frames(model.Root).FirstOrDefault(
            frame => frame.Name == name)
        ?? throw new InvalidDataException($"Missing campus avatar attachment '{name}' in '{model.Name}'.");
    }

    private void AddBody(
        Skeleton3D rig,
        XxModel body,
        CampusAvatarMaterials palette,
        CampusAvatarMaterials outdoorPalette,
        HashSet<string>[] hidden,
        string rigPrefix,
        float heightScale)
    {
        string heightRoot = rigPrefix + "_N_zentai";
        var frames = new List<XxFrame>();
        AddBones(body.Root, -1);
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

            // The same shoe geometry can have distinct indoor and outdoor card colors.
            if ((modes & 2) != 0 && frame.Name.StartsWith(rigPrefix + "_O_foot_", StringComparison.Ordinal))
            {
                AddBodyFrame(
                    frame,
                    index,
                    outdoorPalette,
                    2,
                    "Outdoor");
                modes &= ~2;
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
                mount.AddChild(Mesh(body, frame, colors));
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
            var ring = frame.Name switch
            {
                "LP_O_circle_ao" => CampusRing.Player,
                "LP_O_circle_midori" => CampusRing.Available,
                "LP_O_circle_kiiro" => CampusRing.Busy,
                "LP_O_circle_aka" => CampusRing.Unavailable,
                _ => CampusRing.None,
            };
            if (frame.Name == "LP_O_bag00")
            {
                _bagMeshes.Add(instance);
                instance.Visible = false;

                return;
            }
            if (ring != CampusRing.None)
            {
                _rings[ring] = instance;

                return;
            }
            if (modes == 15)
            {
                return;
            }

            _footwearMeshes.Add((instance, modes));
            instance.Visible = (modes & (1 << _footwear)) != 0;
        }

        void AddBones(XxFrame frame, int parent)
        {
            int index = frames.Count;
            frames.Add(frame);
            rig.AddBone(frame.Name);
            rig.SetBoneParent(index, parent);
            var rest = parent < 0 ? Transform3D.Identity : frame.Transform;
            if (frame.Name == heightRoot)
            {
                rest.Basis = Basis.FromScale(Vector3.One * heightScale);
            }

            rig.SetBoneRest(index, rest);
            rig.SetBonePose(index, rest);
            foreach (var child in frame.Children)
            {
                AddBones(child, index);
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
        node.Transform = attachmentRoot ? Transform3D.Identity : frame.Transform;
        foreach (var child in frame.Children)
        {
            node.AddChild(StaticBranch(model, child, palette));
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
        int sockGroup = SelectGroup(Enumerable.Range(8, 6), socks + 8);
        int shoeGroup = socks == 5 && sockGroup == 13 && shoes == 5 && Available(20) ? 20 : 14 + shoes;
        SelectGroup(Enumerable.Range(14, 7), shoeGroup);

        // Native body switch 0x5484a0 applies the variant groups in the low-model part table.
        string part = rigPrefix + "_O_";
        detail = Math.Clamp(detail, 0, 5);
        int[] spinByDetail = [0, 1, 1, 2, 3, 1];
        int[] hipByDetail = [0, 1, 1, 2, 2, 1];
        SelectVariant(["spin", "spinS", "spinK", "spinB"], spinByDetail[detail], 0);
        SelectVariant(["mune", "muneB"], detail == 0 ? 0 : 1, 0);
        string[] hips = ["koshi", "koshiS", "koshiB", "koshiP", "pantu", "koshiPA", "koshiPN"];
        if (gender == 1 && sockGroup == 13)
        {
            SelectVariant(hips, detail == 0 ? 5 : 6, 5);
            hidden.Remove(part + "koshiP");
        }
        else
        {
            SelectVariant(hips, hipByDetail[detail], 0);
            hidden.Remove(part + "pantu");
        }
        if (gender == 1)
        {
            if (!skirt || skirtLength == 1)
            {
                hidden.UnionWith([part + "sa_l", part + "sa_lU"]);
            }

            if (!skirt || skirtLength != 1)
            {
                hidden.UnionWith([part + "sa_s", part + "sa_sU"]);
            }
        }

        return hidden;

        bool Available(int group)
        {
            return groups.TryGetValue(group, out var names) && names.Length > 0 && names.All(frames.Contains);
        }

        int SelectGroup(IEnumerable<int> groupIds, int requested)
        {
            var available = groupIds.Where(Available).ToArray();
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
            hidden.UnionWith(
                variants.Select(
                    variant => part + variant));
            hidden.Remove(part + variants[frames.Contains(part + variants[preferred]) ? preferred : fallback]);
        }
    }

    private static Dictionary<int, string[]> ReadFrameGroups(string name)
    {
        var bytes = Assets.Instance.ReadMember("jg2p00_00_00", name)
            ?? throw new InvalidDataException($"Missing campus avatar frame table '{name}'.");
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
