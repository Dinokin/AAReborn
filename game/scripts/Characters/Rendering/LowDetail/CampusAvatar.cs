using AAReborn.Content.Original;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.Campus;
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
    private static readonly string[] SpineVariants = ["spin", "spinS", "spinK", "spinB"];
    private static readonly string[] ChestVariants = ["mune", "muneB"];
    private static readonly string[] HipVariants = ["koshi", "koshiS", "koshiB", "koshiP", "pantu", "koshiPA", "koshiPN"];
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

    private readonly record struct BodyFrameSelection(HashSet<string> Frames, Dictionary<int, string[]> Groups, string PartPrefix, int Gender)
    {
        internal int? SkirtLength { get; init; }
        internal int Detail { get; init; }
    }

    private sealed record BodyVisibility(HashSet<string> HiddenBody, HashSet<string> HiddenShoes, bool RequestedShoesAvailable);

    internal readonly record struct FootwearVisibility(int RoomModes, int ShoeModes, bool? OutdoorShoePalette = null)
    {
        internal bool Visible(FootwearMode room, FootwearMode shoes, bool outdoorPalette)
        {
            return (RoomModes & (1 << (int)room)) != 0 && (ShoeModes & (1 << (int)shoes)) != 0 && (OutdoorShoePalette is null || OutdoorShoePalette == outdoorPalette);
        }
    }

    private readonly record struct FootwearMesh(Node3D MeshRoot, FootwearVisibility Visibility);
    internal readonly record struct BodyMesh(XxFrame Frame, CharacterMeshPart? Part, FootwearVisibility Visibility, bool? VisibilityOverride);

    internal sealed record OutfitBody(XxModel Model, WardrobeOutfit Outfit, List<BodyMesh> Meshes, int SupportedShoeModes)
    {
        internal required int OutfitIndex { get; init; }
        internal required HashSet<string> FrameNames { get; init; }
    }

    internal sealed record PreparedBody(OutfitBody Source, CampusAvatarMaterials Palette, CampusAvatarMaterials OutdoorPalette) : IDisposable
    {
        public void Dispose()
        {
            Palette.Dispose();
            OutdoorPalette.Dispose();
        }
    }

    internal sealed record HeadPart(XxModel Model, XxFrame Frame, byte[]? Kys);

    internal sealed class Prepared : IDisposable
    {
        internal required CharacterAppearanceState Appearance { get; init; }
        internal required int Gender { get; init; }
        internal required string RigPrefix { get; init; }
        internal required float HeightScale { get; init; }
        internal required List<PreparedBody> Bodies { get; init; }
        internal required HeadPart Face { get; init; }
        internal required Dictionary<string, FaceShapes> FaceMorphs { get; init; }
        internal required HeadPart?[] Hair { get; init; }
        internal HeadPart? Glasses { get; init; }
        internal required CharacterModuleVisuals ModuleVisuals { get; init; }
        internal CampusAvatarMaterials Palette => Bodies[0].Palette;
        internal required CampusMotion? Motion { get; set; }

        public void Dispose()
        {
            foreach (var body in Bodies)
                body.Dispose();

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

    private CampusMotion _motion = null!;
    private readonly List<OutfitFootwear> _outfitFootwear = [];
    private readonly Dictionary<CampusRing, Node3D> _rings = [];
    private readonly List<Node3D> _bagMeshes = [];
    private readonly List<CampusHairPhysics> _hairPhysics = [];
    private double _motionTimeRemainder;
    internal bool UsesRosterClock { get; set; }
    private float _animationRate = 1;
    private bool _carryingBag;
    private int _roomId = -1;
    private int _gender;

    internal enum Gait
    {
        Idle = 0,
        Walk = 1,
        Run = 2
    }

    private FootwearMode _footwear;
    private bool _outdoorShoePalette;
    private Gait _gait;
    private CampusGesture? _gesture;
    private int? _motionActivity;
    private int? _motionPartner;
    private BoneAttachment3D _head = null!;

    internal CharacterAppearanceState Appearance { get; private init; }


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

    internal static CampusAvatar Build(RosterMember member, CharacterAppearanceState state, bool outdoorShoes = false, bool controlled = true)
    {
        return Build(Prepare(member, state), outdoorShoes, controlled);
    }

    internal static Prepared Prepare(RosterMember member, CharacterAppearanceState state)
    {
        return Prepare(member, state, state.ResolveStyle(member));
    }

    internal static Prepared Prepare(RosterMember member, CharacterAppearanceState state, AauMemberAppearance? style)
    {
        using var assetContext = new Assets.CharacterAssetContext(member);
        var selection = new OutfitSelection(member, state, style);
        var appearance = selection.Fields;
        var hairSlots = member.HairForStyle(style);
        var overrides = selection.Overrides;
        var gender = selection.Gender;
        bool male = gender == 0;
        var rigPrefix = selection.RigPrefix;
        var meshPrefix = selection.MeshPrefix;
        var bodies = selection.ReadBodies();
        var preparedBodies = new List<PreparedBody>(bodies.Count);
        var cardPalette = new CampusAvatarMaterials.CardPalette(appearance, gender, overrides, selection.Parts);
        try
        {
            foreach (var body in bodies)
            {
                var armTexture = cardPalette.ArmSkinTexture(body.Model);
                var indoor = new CampusAvatarMaterials(cardPalette, body.Outfit, false, armTexture);
                var outdoor = new CampusAvatarMaterials(cardPalette, body.Outfit, true, armTexture);
                preparedBodies.Add(new(body, indoor, outdoor));
                foreach (var mesh in body.Meshes)
                {
                    var colors = mesh.Visibility.OutdoorShoePalette == true ? outdoor : indoor;
                    colors.Prepare(body.Model, mesh.Frame);
                }
            }

            var palette = preparedBodies[0].Palette;
            var headName = rigPrefix + "_N_kao";
            FormattableString faceAssetFormat = $"{meshPrefix}_10_{(male ? appearance[OriginalCardFields.Face] : 0):D2}_00.xx";
            var faceName = FormattableString.Invariant(faceAssetFormat);
            var faceAssetName = faceName;
            var faceArchivePrefix = male ? "jg2p01_" : null;
            var faceBytes = CharacterModel.ReadModelBytes(PlayPack, faceAssetName, faceArchivePrefix, overrides);
            if (faceBytes is null)
            {
                faceName = $"{meshPrefix}_10_00_00.xx";
                faceArchivePrefix = null;
                faceBytes = CharacterModel.ReadModelBytes(PlayPack, faceName, null, overrides);
            }

            var face = CharacterModel.ParseModel(faceName, faceBytes, overrides);
            CharacterModel.ApplyFaceHairMask(face.Root, overrides?.Appearance?.VisibleThroughHair ?? FaceThroughHair.None);
            palette.SetFaceModel(faceName);
            var boneNames = bodies[0].FrameNames;
            if (!boneNames.Contains(headName))
            {
                var missingHeadAttachmentMessage = $"Missing campus avatar attachment '{headName}'.";
                throw new InvalidDataException(missingHeadAttachmentMessage);
            }

            for (int index = 1; index < bodies.Count; index++)
                if (bodies[index].Meshes.Count > 0)
                    boneNames.UnionWith(bodies[index].FrameNames);

            // Skeleton3D rejects empty names and NodePath separators.
            boneNames.RemoveWhere(InvalidBoneName);

            var facePart = PrepareHeadPart(face, headName, palette);
            var faceAnimation = CharacterModel.ReadModelBytes(PlayPack, Path.ChangeExtension(faceName, ".xa"), faceArchivePrefix, overrides);
            var hairParts = new HeadPart?[HairKindCount];
            for (var hairKindIndex = 0; hairKindIndex < HairKindCount; hairKindIndex++)
            {
                var hairKey = CharacterModel.HairKey.FromCard(appearance, hairSlots, hairKindIndex);
                if (overrides?.ExtraHair(hairKindIndex) is { Count: > 0 } extras)
                {
                    // AA2Play replaces its single low-poly mesh for this kind on each load.
                    var extra = extras[^1];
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
                var glassesName = FormattableString.Invariant(glassesAssetFormat);
                if (CharacterModel.ReadModelBytes(PlayPack, glassesName, "jg2p01_", overrides) is { } glassesBytes)
                {
                    var glasses = CharacterModel.ParseModel(glassesName, glassesBytes, overrides);
                    glassesPart = PrepareHeadPart(glasses, "LP_N_megane", palette);
                }
            }

            var motionName = MotionAssetName(male, selection.Variant);
            var motion = CharacterModel.ReadModelBytes(PlayPack, motionName, null, overrides);
            if (motion is null)
            {
                var message = $"Missing campus avatar animation '{motionName}'.";
                throw new InvalidDataException(message);
            }

            return new Prepared
            {
                Appearance = state,
                Gender = gender,
                RigPrefix = rigPrefix,
                HeightScale = !male && selection.Height == 0 ? ShortFemaleScale : !male && selection.Height == 2 ? TallFemaleScale : 1f,
                Bodies = preparedBodies,
                Face = facePart,
                FaceMorphs = ReadFaceShapes(facePart, faceAnimation),
                Hair = hairParts,
                Glasses = glassesPart,
                ModuleVisuals = member.ModuleVisuals,
                Motion = CampusMotion.Read(motion, boneNames, member, selection.Height),
            };
        }
        catch
        {
            foreach (var body in preparedBodies)
                body.Dispose();

            throw;
        }

        static bool IsGlassesMount(XxFrame frame)
        {
            return frame.Name == "LP_N_megane";
        }

        static bool InvalidBoneName(string name)
        {
            return name.Length == 0 || name.AsSpan().IndexOfAny(':', '/') >= 0;
        }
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
                Appearance = prepared.Appearance,
            };
            avatar.SetMeta("body_asset", prepared.Bodies[0].Source.Model.Name);
            avatar.SetMeta("outfit_index", (int)prepared.Appearance.Outfit);
            avatar.SetMeta("clothing_state", (int)prepared.Appearance.Clothing);

            var rig = new Skeleton3D
            {
                Name = "Rig",
            };
            avatar.AddChild(rig);
            var outfitBones = avatar.AddBodies(rig, prepared);
            avatar.ApplyFootwear(outdoorShoes ? FootwearMode.Outdoor : FootwearMode.Indoor);
            avatar._motion = prepared.Motion!;
            avatar._motion.Bind(rig, prepared.RigPrefix, outfitBones);
            avatar.SetRing(controlled ? CampusRing.Player : CampusRing.None);

            var head = new BoneAttachment3D
            {
                Name = "Head",
                BoneName = prepared.RigPrefix + "_N_kao",
            };
            rig.AddChild(head);
            avatar._head = head;
            var faceNode = StaticBranch(prepared.Face, prepared.Palette, frame => avatar.BuildFaceMesh(prepared, frame));
            faceNode.Name = "Face";
            head.AddChild(faceNode);
            for (var hairKindIndex = 0; hairKindIndex < prepared.Hair.Length; hairKindIndex++)
            {
                if (prepared.Hair[hairKindIndex] is not { } hair)
                    continue;

                var part = StaticBranch(hair, prepared.Palette);
                part.Name = $"Hair{hairKindIndex}";
                head.AddChild(part);
                // The female navigation update calls KYS after the body and head are posed.
                if (prepared.Gender != 0 && hair.Kys is { } descriptor && CampusHairPhysics.Bind(part, descriptor) is { } physics)
                    avatar._hairPhysics.Add(physics);
            }

            Node3D? glassesNode = null;
            if (prepared.Glasses is { } glasses && faceNode.FindChild("LP_N_megane", owned: false) is Node3D mount)
            {
                glassesNode = StaticBranch(glasses, prepared.Palette);
                mount.AddChild(glassesNode);
            }

            var highlights = faceNode.FindChildren("*_O_mehi*", "MeshInstance3D", owned: false);
            var visuals = prepared.ModuleVisuals;
            visuals.Observe(ModuleFacePart.Highlights, highlights.Count > 0);
            visuals.Bind(avatar, ApplyVisibleFaceParts);


            return avatar;

            void ApplyVisibleFaceParts()
            {
                if (glassesNode is not null)
                    glassesNode.Visible = visuals.Override(ModuleFacePart.Glasses) != false;

                if (visuals.Override(ModuleFacePart.Highlights) is { } visible)
                    foreach (Node3D highlight in highlights)
                        highlight.Visible = visible;
            }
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

    private static HeadPart PrepareHeadPart(XxModel model, string name, CampusAvatarMaterials palette, byte[]? kys = null)
    {
        var root = FindFrame(model, name);
        foreach (var frame in CharacterModel.Frames(root))
            palette.Prepare(model, frame);

        return new HeadPart(model, root, kys);
    }

    internal void SetRing(CampusRing ring)
    {
        foreach (var (ringType, mesh) in _rings)
        {
            var original = ringType == ring;
            mesh.Visible = CharacterMeshVisibility.Visible(mesh, original);
        }
    }

    public override void _Ready()
    {
        PlayMotion();
        AdvanceBodyMotion(0);
        foreach (var physics in _hairPhysics)
            physics.Initialize();

        ProcessPriority = SecondaryMotionProcessPriority;
    }

    public override void _Process(double delta)
    {
        if (UsesRosterClock)
            return;

        _motionTimeRemainder += delta * 1000;
        var milliseconds = (uint)_motionTimeRemainder;
        _motionTimeRemainder -= milliseconds;
        AdvanceBodyMotion(milliseconds);
        AdvanceHairMotion(milliseconds);
    }

    internal void AdvanceHairMotion(uint elapsedMilliseconds)
    {
        foreach (var physics in _hairPhysics)
            physics.Step(elapsedMilliseconds);
    }

    internal int BodyAnimationSlot => _motion.CurrentSlot;

    internal float StandingPhaseDegrees
    {
        get => _motion.StandingPhaseDegrees;
        set => _motion.StandingPhaseDegrees = value;
    }

    internal void AdvanceBodyMotion(uint elapsedMilliseconds)
    {
        _motion.Advance(elapsedMilliseconds, _animationRate);
        // Godot's deferred attachment update would leave KYS a frame behind the body.
        _head.OnSkeletonUpdate();
    }

    internal void KeepStandingPhase(CampusAvatar previous)
    {
        _motion.KeepStandingPhase(previous._motion);
    }

    internal CampusAvatarCheckpoint CaptureCheckpoint()
    {
        return new(_motion.CaptureCheckpoint(), _gait, _gesture, _animationRate)
        {
            Eyes = _eyeExpression,
            Hair = _hairPhysics.Select(physics => physics.CaptureCheckpoint()).ToArray()
        };
    }

    internal void RestoreCheckpoint(CampusAvatarCheckpoint checkpoint)
    {
        _gait = checkpoint.Gait;
        _gesture = checkpoint.Gesture;
        _animationRate = checkpoint.Rate;
        SetEyeExpression(checkpoint.Eyes);
        _motion.RestoreCheckpoint(checkpoint.Body);
        _head.OnSkeletonUpdate();
        if (_hairPhysics.Count != checkpoint.Hair.Length)
            return;

        for (int index = 0; index < _hairPhysics.Count; index++)
            _hairPhysics[index].RestoreCheckpoint(checkpoint.Hair[index]);
    }

    internal Vector3 SubtitleHeadPosition => _head.GlobalPosition + Vector3.Up * SubtitleClearanceAboveFace;

    internal float PickDistance(Vector3 origin, Vector3 direction)
    {
        var feet = GlobalPosition;
        var head = _head.GlobalPosition;
        var height = feet.DistanceTo(head);
        if (height < MinimumPickHeight) return float.PositiveInfinity;

        // Use the current rig pose so the hit area tracks walking, sitting and turning.
        var bodyPickBottomGlobal = feet.Lerp(head, BodyPickBottom);
        var bodyPickTopGlobal = feet.Lerp(head, BodyPickTop);
        var bodyPickMargin = height * BodyPickPadding;
        var bodyRayEntryDistance = Hit(bodyPickBottomGlobal, bodyPickTopGlobal, bodyPickMargin);
        var headPickBottomGlobal = feet.Lerp(head, HeadPickBottom);
        var headPickMargin = height * HeadPickPadding;
        var headRayEntryDistance = Hit(headPickBottomGlobal, head, headPickMargin);

        return Mathf.Min(bodyRayEntryDistance,
            headRayEntryDistance);

        float Hit(Vector3 bottom, Vector3 top, float padding)
        {
            var margin = Vector3.One * padding;
            var min = bottom.Min(top) - margin;
            var max = bottom.Max(top) + margin;
            float enter = 0;
            var exit = float.PositiveInfinity;
            for (var coordinateAxisIndex = 0; coordinateAxisIndex < 3; coordinateAxisIndex++)
            {
                if (Mathf.IsZeroApprox(direction[coordinateAxisIndex]))
                {
                    if (origin[coordinateAxisIndex] < min[coordinateAxisIndex] || origin[coordinateAxisIndex] > max[coordinateAxisIndex])
                        return float.PositiveInfinity;

                    continue;
                }

                var near = (min[coordinateAxisIndex] - origin[coordinateAxisIndex]) / direction[coordinateAxisIndex];
                var far = (max[coordinateAxisIndex] - origin[coordinateAxisIndex]) / direction[coordinateAxisIndex];
                var previousRayEntry = enter;
                var slabEntry = Mathf.Min(near, far);
                enter = Mathf.Max(previousRayEntry, slabEntry);
                var previousRayExit = exit;
                var slabExit = Mathf.Max(near, far);
                exit = Mathf.Min(previousRayExit, slabExit);
                if (enter > exit)
                    return float.PositiveInfinity;
            }

            return enter;
        }
    }

    internal void SetWalking(bool walking)
    {
        var requestedGait = walking ? Gait.Walk : Gait.Idle;
        SetGait(requestedGait);
    }

    internal void SetRunning(bool running)
    {
        var requestedGait = running ? Gait.Run : Gait.Idle;
        SetGait(requestedGait);
    }

    internal bool HasGesture(CampusGesture gesture)
    {
        return GestureDuration(gesture) > 0;
    }

    internal void SetAnimationRate(float rate)
    {
        _animationRate = rate;
    }

    internal double GestureDuration(CampusGesture gesture)
    {
        return _motion.GestureDuration(gesture);
    }

    internal static double ReadGestureDuration(RosterMember member, CampusGesture gesture)
    {
        if (member.ModelCard is not { } card)
            return 0;

        var appearance = card.AsSpan(RosterCard.PreviewLength(card));
        var male = member.ModelGender == 0;
        var motionVariant = male ? RosterCard.ReadCampusBodyVariantField(appearance, false) : appearance[OriginalCardFields.Figure];
        var motionName = MotionAssetName(male, motionVariant);
        var overrides = CardModelOverrides.FromMember(member);

        return CampusMotion.ReadGestureDuration(CharacterModel.ReadModelBytes(PlayPack, motionName, null, overrides), gesture);
    }

    private static string MotionAssetName(bool male, int bodyVariant)
    {
        return male ? FormattableString.Invariant($"LS00_00_{bodyVariant:D2}_00.xa") : FormattableString.Invariant($"LA00_00_00_{bodyVariant:D2}.xa");
    }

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
        var footwear = OriginalCampusAvatarTables.FootwearInRoom(roomId);
        if (_footwear == footwear)
            return;

        ApplyFootwear(footwear);
    }

    private void ApplyFootwear(FootwearMode footwear)
    {
        _footwear = footwear;
        if (footwear <= FootwearMode.Outdoor)
            _outdoorShoePalette = footwear == FootwearMode.Outdoor;

        foreach (var outfit in _outfitFootwear)
        {
            outfit.Select(footwear);
            foreach (var mesh in outfit.Meshes)
                mesh.MeshRoot.Visible = mesh.Visibility.Visible(footwear, outfit.Shoes, _outdoorShoePalette);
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
        var bagShouldBeVisible = _carryingBag && _roomId != (int)CampusRoom.Karaoke && _roomId != (int)CampusRoom.MaleLockerRoom + _gender && _roomId != (int)CampusRoom.MaleShower + _gender;
        foreach (var mesh in _bagMeshes) mesh.Visible = CharacterMeshVisibility.Visible(mesh, bagShouldBeVisible);
    }

    private void PlayMotion()
    {
        var slot = _gait switch
        {
            Gait.Run => _motion.Locomotion.Running,
            Gait.Walk => _motion.Locomotion.Walking,
            Gait.Idle when _gesture is { } gesture => (int)gesture,
            Gait.Idle => _motion.Locomotion.Standing,
            _ => throw new InvalidOperationException($"Unknown campus gait '{_gait}'."),
        };
        if (_motion.Select(slot))
            AdvanceBodyMotion(0);
    }

    private static XxFrame FindFrame(XxModel model, string name)
    {
        // AA2Play attaches from the named source frame, below any AAU transform parent.
        var frame = CharacterModel.Frames(model.Root).FirstOrDefault(frame => frame.Name == name);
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
            var frameNode = frame.Surfaces.Length == 0 ? new Node3D() : buildMesh?.Invoke(frame) ?? Mesh(part.Model, frame, palette);
            frameNode.Name = frame.Name;
            frameNode.Transform = isAttachment ? Transform3D.Identity : frame.Transform;
            foreach (var childFrame in frame.Children)
                frameNode.AddChild(BuildFrame(childFrame, false));

            return frameNode;
        }
    }

    private readonly record struct MeshBones(Dictionary<int, int>? Slots, int Fallback);

    private static MeshInstance3D Mesh(XxModel model, XxFrame frame, CampusAvatarMaterials palette, MeshBones bones = default)
    {
        var instance = new MeshInstance3D
        {
            Name = frame.Name,
            Mesh = BuildStaticMesh(model, frame, palette, bones),
        };
        if (frame.Name.StartsWith("LP_O_circle_", StringComparison.Ordinal))
            instance.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;

        return instance;
    }

    private static ArrayMesh BuildStaticMesh(XxModel model, XxFrame frame, CampusAvatarMaterials palette, MeshBones bones = default)
    {
        var mesh = new ArrayMesh();
        var noTransforms = new Dictionary<int, Transform3D>();
        foreach (var surface in frame.Surfaces)
        {
            if (surface.MaterialIndex < 0)
                continue;

            var material = palette.Get(model, model.Materials[surface.MaterialIndex], surface);
            CharacterModel.AddSurface(mesh, surface, noTransforms, Transform3D.Identity, material, bones.Slots, bones.Fallback, null, null, Transform3D.Identity);
        }

        return mesh;
    }

    private static BodyVisibility HiddenBodyFrames(BodyFrameSelection body, int socks, int shoes)
    {
        var hidden = body.Frames
            .Where(static name => name is "LP_O_karadaatari" or "LP_O_circle_murasaki")
            .ToHashSet(StringComparer.Ordinal);

        var sockGroupIds = Enumerable.Range(SockGroupStart, SockGroupCount);
        var requestedSockGroupId = socks + SockGroupStart;
        var sockGroup = SelectGroup(sockGroupIds, requestedSockGroupId, hidden);
        var shoeGroup = socks == AlternateSockSelection && sockGroup == AlternateSockGroup && shoes == SocksOnlyShoeSelection && Available(AlternateShoeGroup) ? AlternateShoeGroup : ShoeGroupStart + shoes;
        var shoeGroupIds = Enumerable.Range(ShoeGroupStart, ShoeGroupCount);
        var hiddenShoes = new HashSet<string>(StringComparer.Ordinal);
        var validShoeRequest = shoes <= SocksOnlyShoeSelection;
        var selectedShoeGroup = SelectGroup(shoeGroupIds, validShoeRequest ? shoeGroup : ShoeGroupStart, hiddenShoes);

        // Native body switch 0x5484a0 applies the variant groups in the low-model part table.
        int detail = Math.Clamp(body.Detail, 0, MaximumBodyDetail);
        ReadOnlySpan<int> spinByDetail = [0, 1, 1, 2, 3, 1];
        ReadOnlySpan<int> hipByDetail = [0, 1, 1, 2, 2, 1];
        var preferredSpine = spinByDetail[detail];
        SelectVariant(SpineVariants, preferredSpine, 0);
        var preferredMuneVariantIndex = detail == 0 ? 0 : 1;
        SelectVariant(ChestVariants, preferredMuneVariantIndex, 0);
        if (body.Gender == 1 && sockGroup == AlternateSockGroup)
        {
            var preferredAlternateHipVariantIndex = detail == 0 ? 5 : 6;
            SelectVariant(HipVariants, preferredAlternateHipVariantIndex, 5);
            var visibleAlternateHipFrameName = body.PartPrefix + "koshiP";
            hidden.Remove(visibleAlternateHipFrameName);
        }
        else
        {
            SelectVariant(HipVariants, hipByDetail[detail], 0);
            var visiblePantuFrameName = body.PartPrefix + "pantu";
            hidden.Remove(visiblePantuFrameName);
        }

        if (body.Gender == 1)
        {
            if (body.SkirtLength is null or 1)
            {
                IEnumerable<string> longSkirtFrameNames = [body.PartPrefix + "sa_l", body.PartPrefix + "sa_lU"];
                hidden.UnionWith(longSkirtFrameNames);
            }

            if (body.SkirtLength != 1)
            {
                IEnumerable<string> shortSkirtFrameNames = [body.PartPrefix + "sa_s", body.PartPrefix + "sa_sU"];
                hidden.UnionWith(shortSkirtFrameNames);
            }
        }

        return new BodyVisibility(hidden, hiddenShoes, validShoeRequest && selectedShoeGroup == shoeGroup);

        bool Available(int group)
        {
            return body.Groups.TryGetValue(group, out var names) && names.Length > 0 && names.All(
                body.Frames.Contains);
        }

        int SelectGroup(IEnumerable<int> groupIds, int requested, HashSet<string> hiddenFrames)
        {
            var available = groupIds.Where(
                Available).ToArray();
            if (available.Length == 0)
                return -1;

            var active = available.Contains(requested) ? requested : available[0];
            foreach (var group in available)
                hiddenFrames.UnionWith(body.Groups[group]);

            hiddenFrames.ExceptWith(body.Groups[active]);

            return active;
        }

        void SelectVariant(string[] variants, int preferred, int fallback)
        {
            var variantFrameNames = variants.Select(variant => body.PartPrefix + variant);
            hidden.UnionWith(variantFrameNames);
            var preferredFrame = body.PartPrefix + variants[preferred];
            var visibleVariantFrameName = body.PartPrefix + variants[body.Frames.Contains(preferredFrame) ? preferred : fallback];
            hidden.Remove(visibleVariantFrameName);
        }
    }
}
