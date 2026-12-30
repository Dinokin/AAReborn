using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Campus;
using AAReborn.Rendering.Characters.Shared;
using AAReborn.Settings;
using Godot;
using Godot.Collections;
using FootwearMode = AAReborn.Characters.Appearance.CampusFootwearMode;

namespace AAReborn.Rendering.Characters.LowDetail;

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
    private const string BagFrame = "LP_O_bag00";
    private const float SubtitleClearanceAboveFace = 2.5f;
    private const int SecondaryMotionProcessPriority = 1;
    private readonly List<Node3D> _bagMeshes = [];
    private readonly List<Node3D> _originalMeshes = [];
    private readonly System.Collections.Generic.Dictionary<CampusRing, Node3D> _rings = [];
    private bool _bagVisible;
    private bool _carryingBag;
    private int _gender;
    private CharacterMount _head = null!;
    private float _height;
    private RosterMember _member = null!;
    private CampusRing _ring;
    private int _roomId = -1;
    private int _variant;

    internal bool UsesRosterClock { get; set; }
    internal bool InTree { get; private set; }

    internal bool ActorVisible
    {
        get;
        set
        {
            if (field == value)
                return;

            field = value;
            Visible = value;
        }
    } = true;

    internal Vector3 HeadPosition => _campusModel?.HeadPosition ?? _head.GlobalPosition;
    internal Vector3 SubtitleHeadPosition => HeadPosition + Vector3.Up * SubtitleClearanceAboveFace;

    internal static CampusAvatar Build(RosterMember member, CharacterAppearanceState state, bool outdoorShoes = false, bool controlled = true) => Build(Prepare(member, state), outdoorShoes, controlled);

    internal static CampusAvatar Build(Prepared prepared, bool outdoorShoes = false, bool controlled = true)
    {
        CampusAvatar? avatar = null;

        try
        {
            avatar = new CampusAvatar
            {
                Name = "CampusAvatar",
                _gender = prepared.Gender,
                _ring = controlled ? CampusRing.Player : CampusRing.None,
                _member = prepared.Member,
                _variant = prepared.Variant,
                _height = prepared.HeightScale,
                Appearance = prepared.Appearance,
                UsesOriginal = prepared.Head is not null
            };

            avatar.SetMeta("body_asset", prepared.Body.Source.Model.Name);
            avatar.SetMeta("outfit_index", (int)prepared.Appearance.Outfit);
            avatar.SetMeta("clothing_state", (int)prepared.Appearance.Clothing);

            var rig = new CharacterSkeleton
            {
                Name = "Rig"
            };

            avatar.AddChild(rig);
            AddBones(rig, prepared);
            avatar.AddBody(rig, prepared.Body);
            avatar.ApplyFootwear(outdoorShoes ? FootwearMode.Outdoor : FootwearMode.Indoor);
            avatar._motion = prepared.Motion!;
            avatar._motion.Bind(rig, prepared.RigPrefix);

            var head = new CharacterMount
            {
                Name = "Head",
                BoneName = prepared.RigPrefix + "_N_kao"
            };

            rig.AddChild(head);
            avatar._head = head;
            avatar._headBinding = new CampusMotion.Head(head.GetInstanceId(), head.Bind(rig));

            if (prepared.Head is { } original)
                avatar.AddHead(original);

            return avatar;
        }
        catch
        {
            avatar?.Free();

            throw;
        }
        finally
        {
            prepared.Dispose();
        }
    }

    private void AddHead(PreparedHead prepared)
    {
        Node3D faceNode = StaticBranch(prepared.Face, prepared.Palette, frame => BuildFaceMesh(prepared, frame));
        faceNode.Name = "Face";

        Node3D? glassesNode = null;

        if (prepared.Glasses is { } glasses && faceNode.FindChild("LP_N_megane", owned: false) is Node3D mount)
        {
            glassesNode = StaticBranch(glasses, prepared.Palette);
            mount.AddChild(glassesNode);
        }

        Array<Node> highlights = faceNode.FindChildren("*_O_mehi*", "MeshInstance3D", owned: false);
        CharacterModuleVisuals visuals = _member.ModuleVisuals;
        // Detached roster builds must not update live module state until accepted into the tree.
        faceNode.Ready += () => visuals.Observe(ModuleFacePart.Highlights, highlights.Count > 0);
        visuals.Bind(faceNode, ApplyVisibleFaceParts);
        _head.AddChild(faceNode);

        for (var hairKindIndex = 0; hairKindIndex < prepared.Hair.Length; hairKindIndex++)
        {
            if (prepared.Hair[hairKindIndex] is not { } hair)
                continue;

            Node3D part = StaticBranch(hair, prepared.Palette);
            part.Name = $"Hair{hairKindIndex}";
            _head.AddChild(part);

            // The female navigation update calls KYS after the body and head are posed.
            if (_gender != 0 && hair.Kys is { } descriptor && CampusHairPhysics.Bind(part, descriptor, GetInstanceId()) is { } physics)
                _hairPhysics.Add(physics);
        }

        PrepareHairBindings();

        void ApplyVisibleFaceParts()
        {
            if (glassesNode is not null)
                glassesNode.Visible = visuals.Override(ModuleFacePart.Glasses) != false;

            if (visuals.Override(ModuleFacePart.Highlights) is { } visible)
                foreach (Node3D highlight in highlights)
                    highlight.Visible = visible;
        }
    }

    internal static bool IsProp(string frame) => frame == BagFrame || Ring(frame) != CampusRing.None;

    private static CampusRing Ring(string frame)
    {
        return frame switch
        {
            "LP_O_circle_ao" => CampusRing.Player,
            "LP_O_circle_midori" => CampusRing.Available,
            "LP_O_circle_kiiro" => CampusRing.Busy,
            "LP_O_circle_aka" => CampusRing.Unavailable,
            _ => CampusRing.None
        };
    }

    internal void SetRing(CampusRing ring)
    {
        if (_ring == ring)
            return;

        if (_rings.TryGetValue(_ring, out Node3D? previous))
            previous.Hide();

        _ring = ring;

        if (_rings.TryGetValue(ring, out Node3D? selected))
            selected.Show();
    }

    public override void _EnterTree()
    {
        InTree = true;
    }

    public override void _ExitTree()
    {
        InTree = false;
    }

    public override void _Ready()
    {
        if (UsesRosterClock && GameSettings.Instance.HighPolyCampus && UsesOriginal)
            ReleaseOriginal();
        else if (!UsesOriginal)
            ShowOriginal(false);
        else if (!ActorVisible)
            _head.GetParent<CharacterSkeleton>().SetProcess(false);

        PlayMotion(true);

        // A replacement can enter the tree after skeleton processing. Upload its first pose before drawing.
        if (SamplesOriginal)
            _head.GetParent<CharacterSkeleton>().PublishPose();

        BindHair();

        if (UsesRosterClock)
            SetProcess(false);
        else
            ProcessPriority = SecondaryMotionProcessPriority;
    }

    public override void _Process(double delta)
    {
        uint milliseconds = CampusMotion.ElapsedMilliseconds(ref _motionTimeRemainder, delta);
        CampusMotion.Submit([_bodyMotion], milliseconds);
        GC.KeepAlive(this);
    }

    internal void SetRoomVisible(bool visible)
    {
        if (ActorVisible == visible)
            return;

        ActorVisible = visible;

        if (!UsesOriginal || !InTree)
            return;

        CharacterSkeleton rig = _head.GetParent<CharacterSkeleton>();
        rig.SetProcess(visible);

        if (!visible)
            return;

        ResumeOriginal(rig);
        InitializeHair();
    }

    internal void SetCarryingBag(bool carrying)
    {
        _carryingBag = carrying;
        RefreshBag();
    }

    private void RefreshBag()
    {
        // 50ED60 retains carried state while suppressing the mesh in own changing/shower rooms and karaoke.
        bool bagShouldBeVisible = _carryingBag && _roomId != (int)CampusRoom.Karaoke && _roomId != (int)CampusRoom.MaleLockerRoom + _gender && _roomId != (int)CampusRoom.MaleShower + _gender;

        if (_bagVisible == bagShouldBeVisible)
            return;

        _bagVisible = bagShouldBeVisible;

        foreach (Node3D mesh in _bagMeshes)
            mesh.Visible = bagShouldBeVisible;
    }
}