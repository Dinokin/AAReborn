using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.Campus;
using AAReborn.Settings;
using Godot;
using Godot.Collections;
using Array = System.Array;
using FootwearMode = AAReborn.Content.Original.CampusFootwearMode;

namespace AAReborn.Characters.Rendering.LowDetail;

internal enum CampusRing
{
    None = 0,
    Player = 1,
    Available = 2,
    Busy = 3,
    Unavailable = 4
}

internal sealed record CampusAvatarCheckpoint(CampusMotionCheckpoint Body, CampusAvatar.Gait Gait, CampusGesture? Gesture, float Rate)
{
    internal CampusEyeExpression Eyes { get; init; }
    internal CampusHairCheckpoint[] Hair { get; init; } = [];
}

public partial class CampusAvatar : Node3D
{
    private const int SharedMeshLimit = 2048;
    private const string PlayPack = "jg2p01_00_00";
    private const int HairKindCount = 4;
    private const int SocksOnlyShoeSelection = 5;
    private const float ShortFemaleScale = 0.867f;
    private const float TallFemaleScale = 1.131f;
    private const float MinimumPickHeight = 1;
    private const float BodyPickBottom = 0.16f;
    private const float BodyPickTop = 0.63f;
    private const float BodyPickPadding = 0.10f;
    private const float HeadPickBottom = 0.62f;
    private const float HeadPickPadding = 0.14f;
    private const float SubtitleClearanceAboveFace = 2.5f;
    private const int AllFootwearModesMask = 15;
    private const int SockGroupStart = 8;
    private const int SockGroupCount = 6;
    private const int AlternateSockSelection = 5;
    private const int AlternateSockGroup = 13;
    private const int ShoeGroupStart = 14;
    private const int ShoeGroupCount = 7;
    private const int AlternateShoeGroup = 20;
    private const int MaximumBodyDetail = 5;
    private const int SecondaryMotionProcessPriority = 1;
    private static readonly System.Collections.Generic.Dictionary<StaticGeometry, WeakReference<ArrayMesh>> SharedMeshes = [];
    private static readonly string[] SpineVariants = ["spin", "spinS", "spinK", "spinB"];
    private static readonly string[] ChestVariants = ["mune", "muneB"];
    private static readonly string[] HipVariants = ["koshi", "koshiS", "koshiB", "koshiP", "pantu", "koshiPA", "koshiPN"];
    private readonly List<Node3D> _bagMeshes = [];
    private readonly List<CampusHairPhysics> _hairPhysics = [];
    private readonly System.Collections.Generic.Dictionary<CampusRing, Node3D> _rings = [];
    private float _animationRate = 1;
    private bool _bagVisible;
    private CampusMotion.FrameRequest _bodyMotion;
    private bool _carryingBag;

    private FootwearMode _footwear;
    private Gait _gait;
    private int _gender;
    private CampusGesture? _gesture;
    private CampusHairPhysics.Hair[] _hairBindings = [];
    private CharacterMount _head = null!;
    private CampusMotion.Head _headBinding;

    private CampusMotion _motion = null!;
    private int? _motionActivity;
    private int? _motionPartner;
    private double _motionTimeRemainder;
    private bool _outdoorShoePalette;
    private OutfitFootwear _outfitFootwear = null!;
    private CampusRing _ring;
    private int _roomId = -1;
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

    internal CharacterAppearanceState Appearance { get; private set; }

    internal int BodyAnimationSlot => _motion.CurrentSlot;
    internal bool SamplesOriginal => UsesOriginal && ActorVisible;
    internal ref readonly CampusMotion.FrameRequest BodyMotion => ref _bodyMotion;

    internal float StandingPhaseDegrees
    {
        get => _motion.StandingPhaseDegrees;
        set => _motion.StandingPhaseDegrees = value;
    }

    internal Vector3 HeadPosition => _campusModel?.HeadPosition ?? _head.GlobalPosition;
    internal Vector3 SubtitleHeadPosition => HeadPosition + Vector3.Up * SubtitleClearanceAboveFace;

    internal static Preparation CurrentPreparation => GameSettings.Instance.HighPolyCampus ? Preparation.Detailed : Preparation.Original;

    internal void ApplyMotion(CampusActorMotion motion, bool selectGesture = false)
    {
        SetAnimationRate(motion.Rate);

        if (motion.Walking && motion.Running)
            SetRunning(true);
        else
            SetWalking(motion.Walking);

        if (motion.Gesture is { } gesture)
        {
            if (selectGesture || _gesture != gesture)
                PlayGesture(gesture);
        }
        else
        {
            ClearGesture();
        }

        SetEyeExpression(motion.EyeExpression);

        if (_motionActivity != motion.Action)
        {
            SetMeta("activity", motion.Action);
            _motionActivity = motion.Action;
        }

        if (_motionPartner != motion.Partner)
        {
            SetMeta("partner_seat", motion.Partner);
            _motionPartner = motion.Partner;
        }
    }

    internal static CampusAvatar Build(RosterMember member, CharacterAppearanceState state, bool outdoorShoes = false, bool controlled = true) => Build(Prepare(member, state), outdoorShoes, controlled);

    internal static Prepared Prepare(RosterMember member, CharacterAppearanceState state) => Prepare(member, state, state.ResolveStyle(member), CurrentPreparation);

    internal static Prepared Prepare(RosterMember member, CharacterAppearanceState state, AauMemberAppearance? style, Preparation mode)
    {
        using var assetContext = new Assets.CharacterAssetContext(member);
        var selection = new OutfitSelection(member, state, style, mode);
        ReadOnlySpan<byte> appearance = selection.Fields;
        CardModelOverrides? overrides = selection.Overrides;
        int gender = selection.Gender;
        bool male = gender == 0;
        string rigPrefix = selection.RigPrefix;
        OutfitBody body = selection.ReadBody(mode);
        var cardPalette = new CampusAvatarMaterials.CardPalette(appearance, gender, overrides, selection.Parts);

        if (mode != Preparation.Detailed)
            cardPalette.ReadExternalTextures(appearance);

        string? armTexture = mode == Preparation.Detailed ? null : cardPalette.ArmSkinTexture(body.Model);
        var palette = new CampusAvatarMaterials(cardPalette, body.Outfit, false, armTexture);
        CampusAvatarMaterials? outdoor = mode == Preparation.Detailed ? null : new CampusAvatarMaterials(cardPalette, body.Outfit, true, armTexture);
        var preparedBody = new PreparedBody(body, palette, outdoor);
        string headName = rigPrefix + "_N_kao";

        try
        {
            foreach (BodyMesh mesh in body.Meshes)
            {
                CampusAvatarMaterials colors = mesh.Visibility.OutdoorShoePalette == true ? outdoor! : palette;
                colors.Prepare(body.Model, mesh.Frame);
            }

            HashSet<string> boneNames = body.FrameNames;

            if (!boneNames.Contains(headName))
            {
                var missingHeadAttachmentMessage = $"Missing campus avatar attachment '{headName}'.";

                throw new InvalidDataException(missingHeadAttachmentMessage);
            }

            // Ignore invalid animation track names.
            boneNames.RemoveWhere(InvalidBoneName);

            return new Prepared
            {
                Member = member,
                Variant = selection.Variant,
                Appearance = state,
                Gender = gender,
                RigPrefix = rigPrefix,
                HeightScale = !male && selection.Height == 0 ? ShortFemaleScale : !male && selection.Height == 2 ? TallFemaleScale : 1f,
                Body = preparedBody,
                Head = mode == Preparation.Detailed ? null : ReadHead(),
                Motion = mode == Preparation.RestoreOriginal ? null : ReadMotion()
            };
        }
        catch
        {
            preparedBody.Dispose();

            throw;
        }

        PreparedHead ReadHead()
        {
            ReadOnlySpan<byte> appearance = selection.Fields;
            string meshPrefix = selection.MeshPrefix;
            FormattableString faceAssetFormat = $"{meshPrefix}_10_{(male ? appearance[OriginalCardFields.Face] : 0):D2}_00.xx";
            string faceName = FormattableString.Invariant(faceAssetFormat);
            string faceAssetName = faceName;
            string? faceArchivePrefix = male ? "jg2p01_" : null;
            byte[]? faceBytes = CharacterModel.ReadModelBytes(PlayPack, faceAssetName, faceArchivePrefix, overrides);

            if (faceBytes is null)
            {
                faceName = $"{meshPrefix}_10_00_00.xx";
                faceArchivePrefix = null;
                faceBytes = CharacterModel.ReadModelBytes(PlayPack, faceName, null, overrides);
            }

            XxModel face = CharacterModel.ParseModel(faceName, faceBytes, overrides);
            palette.SetFaceModel(faceName);
            HeadPart facePart = PrepareHeadPart(face, headName, palette);
            byte[]? faceAnimation = CharacterModel.ReadModelBytes(PlayPack, Path.ChangeExtension(faceName, ".xa"), faceArchivePrefix, overrides);
            var hairParts = new HeadPart?[HairKindCount];

            for (var hairKindIndex = 0; hairKindIndex < HairKindCount; hairKindIndex++)
            {
                var hairKey = CharacterModel.HairKey.FromCard(appearance, hairKindIndex);

                if (overrides?.ExtraHair(hairKindIndex) is { Count: > 0 } extras)
                {
                    // AA2Play replaces its single low-poly mesh for this kind on each load.
                    AauExtraHair extra = extras[^1];
                    hairKey = CharacterModel.HairKey.FromPiece(hairKindIndex, extra);
                }

                if (CharacterModel.ReadHair(hairKey, overrides, true) is not { Model: var hair } hairPart)
                    continue;

                hairParts[hairKindIndex] = PrepareHeadPart(hair, "LP_NP_kami", palette, hairPart.Kys);
            }

            HeadPart? glassesPart = null;

            if (appearance[OriginalCardFields.Glasses] > 0 && CharacterModel.Frames(facePart.Frame).Skip(1).Any(IsGlassesMount))
            {
                FormattableString glassesAssetFormat = $"L00_3{appearance[OriginalCardFields.Glasses] - 1}_00_00.xx";
                string glassesName = FormattableString.Invariant(glassesAssetFormat);

                if (CharacterModel.ReadModelBytes(PlayPack, glassesName, "jg2p01_", overrides) is { } glassesBytes)
                {
                    XxModel glasses = CharacterModel.ParseModel(glassesName, glassesBytes, overrides);
                    glassesPart = PrepareHeadPart(glasses, "LP_N_megane", palette);
                }
            }

            return new PreparedHead(facePart, ReadFaceShapes(facePart, faceAnimation), hairParts, glassesPart, palette);
        }

        CampusMotion ReadMotion()
        {
            string motionName = MotionAssetName(male, selection.Variant);
            byte[]? motion = overrides is null ? Assets.Instance.ReadSharedMember(PlayPack, motionName) : CharacterModel.ReadModelBytes(PlayPack, motionName, null, overrides);

            if (motion is null)
            {
                var message = $"Missing campus avatar animation '{motionName}'.";

                throw new InvalidDataException(message);
            }

            return CampusMotion.Read(motion, body.FrameNames, member, selection.Height);
        }

        static bool IsGlassesMount(XxFrame frame) => frame.Name == "LP_N_megane";

        static bool InvalidBoneName(string name) => name.Length == 0 || name.AsSpan().IndexOfAny(':', '/') >= 0;
    }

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
        visuals.Observe(ModuleFacePart.Highlights, highlights.Count > 0);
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

        void ApplyVisibleFaceParts()
        {
            if (glassesNode is not null)
                glassesNode.Visible = visuals.Override(ModuleFacePart.Glasses) != false;

            if (visuals.Override(ModuleFacePart.Highlights) is { } visible)
                foreach (Node3D highlight in highlights)
                    highlight.Visible = visible;
        }
    }

    private static HeadPart PrepareHeadPart(XxModel model, string name, CampusAvatarMaterials palette, byte[]? kys = null)
    {
        XxFrame root = FindFrame(model, name);

        foreach (XxFrame frame in CharacterModel.Frames(root))
            palette.Prepare(model, frame);

        return new HeadPart(model, root, kys);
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
        BindHair();

        if (UsesRosterClock)
            SetProcess(false);
        else
            ProcessPriority = SecondaryMotionProcessPriority;
    }

    private void BindHair()
    {
        if (_hairPhysics.Count == 0)
        {
            _bodyMotion = _motion.Request(_animationRate, _headBinding, []);

            return;
        }

        _hairBindings = GC.AllocateArray<CampusHairPhysics.Hair>(_hairPhysics.Count, true);

        for (var index = 0; index < _hairBindings.Length; index++)
            _hairBindings[index] = _hairPhysics[index].Binding();

        if (ActorVisible)
            InitializeHair();

        _bodyMotion = _motion.Request(_animationRate, _headBinding, _hairBindings);
    }

    private void InitializeHair()
    {
        foreach (CampusHairPhysics physics in _hairPhysics)
            physics.Initialize();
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

    private void ResumeOriginal(CharacterSkeleton rig)
    {
        // The clock advanced without the rig. Place the head before seeding hair at its new world position.
        CampusMotion.SamplePoses([_motion.Request(_animationRate, _headBinding, [])]);
        rig.PublishPose();
    }

    internal void KeepStandingPhase(CampusAvatar previous)
    {
        _motion.KeepStandingPhase(previous._motion);
    }

    internal CampusAvatarCheckpoint CaptureCheckpoint()
    {
        return new CampusAvatarCheckpoint(_motion.CaptureCheckpoint(), _gait, _gesture, _animationRate)
        {
            Eyes = _eyeExpression,
            Hair = _bodyMotion.HairCount == 0 || !ActorVisible ? [] : _hairPhysics.Select(physics => physics.CaptureCheckpoint()).ToArray()
        };
    }

    internal void RestoreCheckpoint(CampusAvatarCheckpoint checkpoint)
    {
        _gait = checkpoint.Gait;
        _gesture = checkpoint.Gesture;
        SetAnimationRate(checkpoint.Rate);
        SetEyeExpression(checkpoint.Eyes);
        bool sample = SamplesOriginal;
        _motion.RestoreCheckpoint(checkpoint.Body, !sample);

        if (!sample)
            return;

        _head.GetParent<CharacterSkeleton>().PublishPose();

        if (_hairPhysics.Count != checkpoint.Hair.Length)
            return;

        for (var index = 0; index < _hairPhysics.Count; index++)
            _hairPhysics[index].RestoreCheckpoint(checkpoint.Hair[index]);
    }

    internal static float PickDistance(Vector3 origin, Vector3 direction, Vector3 feet, Vector3 head)
    {
        float height = feet.DistanceTo(head);

        if (height < MinimumPickHeight)
            return float.PositiveInfinity;

        // Use the current rig pose so the hit area tracks walking, sitting and turning.
        Vector3 bodyPickBottomGlobal = feet.Lerp(head, BodyPickBottom);
        Vector3 bodyPickTopGlobal = feet.Lerp(head, BodyPickTop);
        float bodyPickMargin = height * BodyPickPadding;
        float bodyRayEntryDistance = Hit(bodyPickBottomGlobal, bodyPickTopGlobal, bodyPickMargin);
        Vector3 headPickBottomGlobal = feet.Lerp(head, HeadPickBottom);
        float headPickMargin = height * HeadPickPadding;
        float headRayEntryDistance = Hit(headPickBottomGlobal, head, headPickMargin);

        return Mathf.Min(bodyRayEntryDistance, headRayEntryDistance);

        float Hit(Vector3 bottom, Vector3 top, float padding)
        {
            Vector3 margin = Vector3.One * padding;
            Vector3 min = bottom.Min(top) - margin;
            Vector3 max = bottom.Max(top) + margin;
            float enter = 0;
            float exit = float.PositiveInfinity;

            for (var coordinateAxisIndex = 0; coordinateAxisIndex < 3; coordinateAxisIndex++)
            {
                if (Mathf.IsZeroApprox(direction[coordinateAxisIndex]))
                {
                    if (origin[coordinateAxisIndex] < min[coordinateAxisIndex] || origin[coordinateAxisIndex] > max[coordinateAxisIndex])
                        return float.PositiveInfinity;

                    continue;
                }

                float near = (min[coordinateAxisIndex] - origin[coordinateAxisIndex]) / direction[coordinateAxisIndex];
                float far = (max[coordinateAxisIndex] - origin[coordinateAxisIndex]) / direction[coordinateAxisIndex];
                float previousRayEntry = enter;
                float slabEntry = Mathf.Min(near, far);
                enter = Mathf.Max(previousRayEntry, slabEntry);
                float previousRayExit = exit;
                float slabExit = Mathf.Max(near, far);
                exit = Mathf.Min(previousRayExit, slabExit);

                if (enter > exit)
                    return float.PositiveInfinity;
            }

            return enter;
        }
    }

    internal void SetWalking(bool walking)
    {
        Gait requestedGait = walking ? Gait.Walk : Gait.Idle;
        SetGait(requestedGait);
    }

    internal void SetRunning(bool running)
    {
        Gait requestedGait = running ? Gait.Run : Gait.Idle;
        SetGait(requestedGait);
    }

    internal bool HasGesture(CampusGesture gesture) => GestureDuration(gesture) > 0;

    internal void SetAnimationRate(float rate)
    {
        _animationRate = rate;

        _bodyMotion = _bodyMotion with
        {
            Rate = rate
        };
    }

    internal double GestureDuration(CampusGesture gesture) => _motion.GestureDuration(gesture);

    internal static double ReadGestureDuration(RosterMember member, CampusGesture gesture)
    {
        if (member.ModelCard is not { } card)
            return 0;

        Span<byte> appearance = card.AsSpan(RosterCard.PreviewLength(card));
        bool male = member.ModelGender == 0;
        int motionVariant = male ? RosterCard.ReadCampusBodyVariantField(appearance, false) : appearance[OriginalCardFields.Figure];
        string motionName = MotionAssetName(male, motionVariant);
        var overrides = CardModelOverrides.FromMember(member);

        return CampusMotion.ReadGestureDuration(CharacterModel.ReadModelBytes(PlayPack, motionName, null, overrides), gesture);
    }

    private static string MotionAssetName(bool male, int bodyVariant) => male ? FormattableString.Invariant($"LS00_00_{bodyVariant:D2}_00.xa") : FormattableString.Invariant($"LA00_00_00_{bodyVariant:D2}.xa");

    internal void PlayGesture(CampusGesture gesture)
    {
        if (!HasGesture(gesture))
            return;

        _gesture = gesture;
        _gait = Gait.Idle;

        if (IsInsideTree())
            PlayMotion();
    }

    internal void ClearGesture()
    {
        SetEyeExpression(CampusEyeExpression.Neutral);

        if (_gesture is null)
            return;

        _gesture = null;

        if (IsInsideTree())
            PlayMotion();
    }

    private void SetGait(Gait gait)
    {
        if (_gait == gait)
            return;

        _gait = gait;
        SetEyeExpression(CampusEyeExpression.Neutral);

        if (gait != Gait.Idle)
            _gesture = null;

        if (IsInsideTree())
            PlayMotion();
    }

    internal void SetRoomFootwear(int roomId)
    {
        _roomId = roomId;
        RefreshBag();
        FootwearMode footwear = OriginalCampusAvatarTables.FootwearInRoom(roomId);

        if (_footwear == footwear)
            return;

        ApplyFootwear(footwear);
    }

    private void ApplyFootwear(FootwearMode footwear)
    {
        _footwear = footwear;

        if (footwear <= FootwearMode.Outdoor)
            _outdoorShoePalette = footwear == FootwearMode.Outdoor;

        if (!UsesOriginal)
            return;

        _outfitFootwear.Select(footwear);

        foreach (FootwearMesh mesh in _outfitFootwear.Meshes)
            mesh.MeshRoot.Visible = mesh.Visibility.Visible(footwear, _outfitFootwear.Shoes, _outdoorShoePalette);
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

    private void PlayMotion(bool initial = false)
    {
        int slot = _gait switch
        {
            Gait.Run => _motion.Locomotion.Running,
            Gait.Walk => _motion.Locomotion.Walking,
            Gait.Idle when _gesture is { } gesture => (int)gesture,
            Gait.Idle => _motion.Locomotion.Standing,
            _ => throw new InvalidOperationException($"Unknown campus gait '{_gait}'.")
        };

        if (!_motion.Select(slot) && !initial)
            return;

        if (SamplesOriginal)
            CampusMotion.Submit([_motion.Request(_animationRate, _headBinding, [])], 0);
        else
            CampusMotion.AdvanceClocks([_motion.Request(_animationRate, UsesOriginal ? _headBinding : default, [])], 0);

        GC.KeepAlive(this);
    }

    private static XxFrame FindFrame(XxModel model, string name)
    {
        // AA2Play attaches from the named source frame, below any AAU transform parent.
        XxFrame? frame = CharacterModel.Frames(model.Root).FirstOrDefault(frame => frame.Name == name);

        if (frame is null)
        {
            var message = $"Missing campus avatar attachment '{name}' in '{model.Name}'.";

            throw new InvalidDataException(message);
        }

        return frame;
    }

    private static Node3D StaticBranch(HeadPart part, CampusAvatarMaterials palette, Func<XxFrame, MeshInstance3D>? buildMesh = null)
    {
        return BuildFrame(part.Frame, true);

        Node3D BuildFrame(XxFrame frame, bool isAttachment)
        {
            Node3D frameNode = frame.Surfaces.Length == 0 ? new Node3D() : buildMesh?.Invoke(frame) ?? Mesh(part.Model, frame, palette);
            frameNode.Name = frame.Name;
            frameNode.Transform = isAttachment ? Transform3D.Identity : frame.Transform;

            foreach (XxFrame childFrame in frame.Children)
                frameNode.AddChild(BuildFrame(childFrame, false));

            return frameNode;
        }
    }

    private static MeshInstance3D Mesh(XxModel model, XxFrame frame, CampusAvatarMaterials palette, MeshBones bones = default)
    {
        var instance = new CharacterSurface
        {
            Name = frame.Name
        };

        if (bones.Slots is null && frame.Surfaces is [{ MaterialIndex: >= 0, Vertices.Length: > 0, Indices.Length: > 0 } surface])
        {
            instance.Mesh = StaticMesh(surface);
            instance.MaterialOverride = palette.Get(model, model.Materials[surface.MaterialIndex], surface);
        }
        else
        {
            instance.Mesh = BuildStaticMesh(model, frame, palette, bones);
        }

        if (frame.Name.StartsWith("LP_O_circle_", StringComparison.Ordinal))
            instance.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;

        return instance;
    }

    private static ArrayMesh StaticMesh(XxSurface surface)
    {
        var key = new StaticGeometry(Digest(MemoryMarshal.AsBytes(surface.Vertices.AsSpan())), Digest(MemoryMarshal.AsBytes(surface.Indices.AsSpan())));

        if (SharedMeshes.TryGetValue(key, out WeakReference<ArrayMesh>? entry) && entry.TryGetTarget(out ArrayMesh? cached) && IsInstanceValid(cached))
            return cached;

        var mesh = new ArrayMesh();
        CharacterModel.AddSurface(mesh, surface, null, Transform3D.Identity, null, null, 0, null, null, Transform3D.Identity);

        if (SharedMeshes.Count >= SharedMeshLimit)
            SharedMeshes.Clear();

        SharedMeshes[key] = new WeakReference<ArrayMesh>(mesh);

        return mesh;

        static Vector256<byte> Digest(ReadOnlySpan<byte> bytes)
        {
            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(bytes, digest);

            return MemoryMarshal.Read<Vector256<byte>>(digest);
        }
    }

    private static ArrayMesh BuildStaticMesh(XxModel model, XxFrame frame, CampusAvatarMaterials palette, MeshBones bones = default)
    {
        var mesh = new ArrayMesh();

        foreach (XxSurface surface in frame.Surfaces)
        {
            if (surface.MaterialIndex < 0)
                continue;

            Material material = palette.Get(model, model.Materials[surface.MaterialIndex], surface);
            CharacterModel.AddSurface(mesh, surface, null, Transform3D.Identity, material, bones.Slots, bones.Fallback, null, null, Transform3D.Identity);
        }

        return mesh;
    }

    private static BodyVisibility[] BodyModes(BodyFrameSelection body, int socks, int[] shoes)
    {
        var hidden = body.Frames.Where(static name => name is "LP_O_karadaatari" or "LP_O_circle_murasaki").ToHashSet(StringComparer.Ordinal);

        int[] sockGroupIds = Enumerable.Range(SockGroupStart, SockGroupCount).Where(Available).ToArray();
        int requestedSockGroupId = socks + SockGroupStart;
        int sockGroup = SelectGroup(sockGroupIds, requestedSockGroupId, hidden);
        int[] shoeGroups = Enumerable.Range(ShoeGroupStart, ShoeGroupCount).Where(Available).ToArray();

        // Native body switch 0x5484a0 applies the variant groups in the low-model part table.
        int detail = Math.Clamp(body.Detail, 0, MaximumBodyDetail);
        ReadOnlySpan<int> spinByDetail = [0, 1, 1, 2, 3, 1];
        ReadOnlySpan<int> hipByDetail = [0, 1, 1, 2, 2, 1];
        int preferredSpine = spinByDetail[detail];
        SelectVariant(SpineVariants, preferredSpine, 0);
        int preferredMuneVariantIndex = detail == 0 ? 0 : 1;
        SelectVariant(ChestVariants, preferredMuneVariantIndex, 0);

        if (body.Gender == 1 && sockGroup == AlternateSockGroup)
        {
            int preferredAlternateHipVariantIndex = detail == 0 ? 5 : 6;
            SelectVariant(HipVariants, preferredAlternateHipVariantIndex, 5);
            string visibleAlternateHipFrameName = body.PartPrefix + "koshiP";
            hidden.Remove(visibleAlternateHipFrameName);
        }
        else
        {
            SelectVariant(HipVariants, hipByDetail[detail], 0);
            string visiblePantuFrameName = body.PartPrefix + "pantu";
            hidden.Remove(visiblePantuFrameName);
        }

        if (body.Gender == 1)
        {
            if (body.SkirtLength != SkirtLength.Long)
            {
                IEnumerable<string> longSkirtFrameNames = [body.PartPrefix + "sa_l", body.PartPrefix + "sa_lU"];
                hidden.UnionWith(longSkirtFrameNames);
            }

            if (body.SkirtLength != SkirtLength.Standard)
            {
                IEnumerable<string> shortSkirtFrameNames = [body.PartPrefix + "sa_s", body.PartPrefix + "sa_sU"];
                hidden.UnionWith(shortSkirtFrameNames);
            }
        }

        return Array.ConvertAll(shoes, ShoeVisibility);

        BodyVisibility ShoeVisibility(int selected)
        {
            int shoeGroup = socks == AlternateSockSelection && sockGroup == AlternateSockGroup && selected == SocksOnlyShoeSelection && shoeGroups.Contains(AlternateShoeGroup) ? AlternateShoeGroup : ShoeGroupStart + selected;
            var hiddenShoes = new HashSet<string>(StringComparer.Ordinal);
            bool validShoeRequest = selected <= SocksOnlyShoeSelection;
            int active = SelectGroup(shoeGroups, validShoeRequest ? shoeGroup : ShoeGroupStart, hiddenShoes);

            return new BodyVisibility(hidden, hiddenShoes, validShoeRequest && active == shoeGroup);
        }

        bool Available(int group) => body.Groups.TryGetValue(group, out string[]? names) && names.Length > 0 && names.All(body.Frames.Contains);

        int SelectGroup(int[] available, int requested, HashSet<string> hiddenFrames)
        {
            if (available.Length == 0)
                return -1;

            int active = available.Contains(requested) ? requested : available[0];

            foreach (int group in available)
                hiddenFrames.UnionWith(body.Groups[group]);

            hiddenFrames.ExceptWith(body.Groups[active]);

            return active;
        }

        void SelectVariant(string[] variants, int preferred, int fallback)
        {
            IEnumerable<string> variantFrameNames = variants.Select(variant => body.PartPrefix + variant);
            hidden.UnionWith(variantFrameNames);
            string preferredFrame = body.PartPrefix + variants[preferred];
            string visibleVariantFrameName = body.PartPrefix + variants[body.Frames.Contains(preferredFrame) ? preferred : fallback];
            hidden.Remove(visibleVariantFrameName);
        }
    }

    internal enum Preparation
    {
        Original,
        Detailed,
        RestoreOriginal
    }

    private readonly record struct StaticGeometry(Vector256<byte> Vertices, Vector256<byte> Indices);

    private readonly record struct BodyFrameSelection(HashSet<string> Frames, System.Collections.Generic.Dictionary<int, string[]> Groups, string PartPrefix, int Gender)
    {
        internal SkirtLength? SkirtLength { get; init; }
        internal int Detail { get; init; }
    }

    private sealed record BodyVisibility(HashSet<string> HiddenBody, HashSet<string> HiddenShoes, bool RequestedShoesAvailable);

    internal readonly record struct FootwearVisibility(int RoomModes, int ShoeModes, bool? OutdoorShoePalette = null)
    {
        internal bool Visible(FootwearMode room, FootwearMode shoes, bool outdoorPalette) => (RoomModes & (1 << (int)room)) != 0 && (ShoeModes & (1 << (int)shoes)) != 0 && (OutdoorShoePalette is null || OutdoorShoePalette == outdoorPalette);
    }

    private readonly record struct FootwearMesh(Node3D MeshRoot, FootwearVisibility Visibility);
    internal readonly record struct BodyMesh(XxFrame Frame, FootwearVisibility Visibility);

    internal sealed record OutfitBody(XxModel Model, WardrobeOutfit Outfit, List<BodyMesh> Meshes, int SupportedShoeModes)
    {
        internal required HashSet<string> FrameNames { get; init; }
    }

    internal sealed record PreparedBody(OutfitBody Source, CampusAvatarMaterials Palette, CampusAvatarMaterials? OutdoorPalette) : IDisposable
    {
        public void Dispose()
        {
            Palette.Dispose();
            OutdoorPalette?.Dispose();
        }
    }

    internal sealed record HeadPart(XxModel Model, XxFrame Frame, byte[]? Kys);

    internal sealed record PreparedHead(HeadPart Face, System.Collections.Generic.Dictionary<string, FaceShapes> FaceMorphs, HeadPart?[] Hair, HeadPart? Glasses, CampusAvatarMaterials Palette);

    internal sealed class Prepared : IDisposable
    {
        internal required CharacterAppearanceState Appearance { get; init; }
        internal required RosterMember Member { get; init; }
        internal required int Variant { get; init; }
        internal required int Gender { get; init; }
        internal required string RigPrefix { get; init; }
        internal required float HeightScale { get; init; }
        internal required PreparedBody Body { get; init; }
        internal required PreparedHead? Head { get; init; }
        internal required CampusMotion? Motion { get; set; }

        public void Dispose()
        {
            Body.Dispose();

            Motion = null;
        }
    }

    private sealed class OutfitFootwear(int supportedModes)
    {
        internal readonly List<FootwearMesh> Meshes = [];
        internal FootwearMode Shoes { get; private set; } = FootwearMode.Indoor;

        internal void Select(FootwearMode room)
        {
            // Native 0x549ba0 keeps the current shoe pair when the requested pair is missing.
            if ((supportedModes & (1 << (int)room)) != 0)
                Shoes = room;
        }
    }

    internal enum Gait
    {
        Idle = 0,
        Walk = 1,
        Run = 2
    }

    private readonly record struct MeshBones(System.Collections.Generic.Dictionary<int, int>? Slots, int Fallback);
}