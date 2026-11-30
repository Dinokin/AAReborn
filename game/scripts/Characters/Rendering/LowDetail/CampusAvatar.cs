using AAReborn.Content.Original;
using Godot;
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

    private sealed record BodyVisibility(HashSet<string> HiddenBody, HashSet<string> HiddenShoes, bool RequestedShoesAvailable);

    internal readonly record struct FootwearVisibility(int RoomModes, int ShoeModes, bool? OutdoorShoePalette = null);

    private readonly record struct FootwearMesh(Node3D MeshRoot, FootwearVisibility Visibility);

    internal readonly record struct BodyMesh(XxFrame Frame, int BoneIndex, FootwearVisibility Visibility, bool? VisibilityOverride);

    internal sealed record HeadPart(XxModel Model, XxFrame Frame, byte[]? Kys);

    internal sealed class Prepared : IDisposable
    {
        internal required CharacterAppearanceState Appearance { get; init; }
        internal required int Gender { get; init; }
        internal required string RigPrefix { get; init; }
        internal required float HeightScale { get; init; }
        internal required XxModel Body { get; init; }
        internal required IReadOnlyList<BodyMesh> BodyMeshes { get; init; }
        internal required int SupportedShoeModes { get; init; }
        internal required HeadPart Face { get; init; }
        internal required Dictionary<string, FaceShapes> FaceMorphs { get; init; }
        internal required HeadPart?[] Hair { get; init; }
        internal HeadPart? Glasses { get; init; }
        internal required CharacterModuleVisuals ModuleVisuals { get; init; }
        internal required CampusAvatarMaterials Palette { get; init; }
        internal required CampusAvatarMaterials OutdoorPalette { get; init; }
        internal required CampusMotion? Motion { get; set; }

        public void Dispose()
        {
            Palette.Dispose();
            OutdoorPalette.Dispose();
            Motion = null;
        }
    }

    private CampusMotion _motion = null!;
    private readonly List<FootwearMesh> _footwearMeshes = [];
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
    private FootwearMode _shoeMode = FootwearMode.Indoor;
    private int _supportedShoeModes;
    private bool _outdoorShoePalette;
    private Gait _gait;
    private CampusGesture? _gesture;
    private BoneAttachment3D _head = null!;

    internal CharacterAppearanceState Appearance { get; private init; }

    internal IReadOnlyList<CharacterMeshPart> MeshParts { get; private set; } = [];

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
        SetMeta("activity", motion.Action);
        SetMeta("partner_seat", motion.Partner);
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
        var card = style?.NativeCard ?? member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
        var cardStart = RosterCard.PreviewLength(card);
        var appearance = card.AsSpan(cardStart);
        var overrides = CardModelOverrides.FromMember(member, style);

        var gender = style is null ? member.Gender : RosterCard.CardGender(card);
        var male = gender == 0;
        var meshPrefix = male ? "LS00" : "LA00";
        var rigPrefix = male ? "LPS" : "LPA";
        var height = RosterCard.ReadCampusBodyVariantField(appearance, !male);
        var bodyVariantIndex = male ? height : appearance[OriginalCardFields.Figure];
        var outfit = (state with { Style = style, UseStoredStyle = true }).ReadOutfit(member);
        var clothingState = state.Clothing;
        var slot = outfit.Style;
        var undressed = clothingState is ClothingPreviewState.Naked or ClothingPreviewState.Underwear;
        var bodySlot = undressed ? 0 : slot;
        FormattableString bodyAssetFormat = $"{meshPrefix}_{bodySlot:D2}_{bodyVariantIndex:D2}_{(int)clothingState:D2}.xx";
        var bodyName = FormattableString.Invariant(bodyAssetFormat);
        var bodyBytes = CharacterModel.ReadModelBytes(PlayPack, bodyName, "jg2p01_", overrides);
        if (bodyBytes is null)
        {
            slot = 0;
            FormattableString fallbackBodyAssetFormat = $"{meshPrefix}_00_{bodyVariantIndex:D2}_{(int)clothingState:D2}.xx";
            bodyName = FormattableString.Invariant(fallbackBodyAssetFormat);
            bodyBytes = CharacterModel.ReadModelBytes(PlayPack, bodyName, null, overrides);
        }

        var body = CharacterModel.ParseModel(bodyName, bodyBytes, overrides);
        var visibility = CharacterMeshVisibility.Resolve(body, overrides?.Appearance, state.Outfit);
        var palette = new CampusAvatarMaterials(appearance, outfit, male, false, overrides);
        var outdoorPalette = new CampusAvatarMaterials(appearance, outfit, male, true, overrides);
        try
        {
            palette.SetBodyModel(body);
            outdoorPalette.SetBodyModel(body);
            var skirt = state.Skirt != -1 && !undressed && !male && (slot is 0 or 3 || (slot >= 4 && outfit.SkirtFlag != 0));
            var naked = clothingState == ClothingPreviewState.Naked;
            var socks = naked ? 0 : outfit.Socks;
            var indoorShoes = naked ? 0 : outfit.IndoorShoes;
            var outdoorShoeSelection = naked ? 0 : outfit.OutdoorShoes;
            var socksOnlyShoes = naked ? 0 : SocksOnlyShoeSelection;
            FormattableString frameGroupTableFormat = $"jg2pl_00_{gender:D2}_00_03.lst";
            var table = FormattableString.Invariant(frameGroupTableFormat);
            var groups = OriginalCampusAvatarTables.ReadFrameGroups(table, overrides);
            // Native 0x50ec80 selects the active outfit's two shoe types, socks only or bare feet.
            var hidden = new[]
            {
                HiddenBodyFrames(body.Root, rigPrefix, gender, socks, indoorShoes, skirt, outfit.SkirtLength, appearance[OriginalCardFields.TanType], groups),
                HiddenBodyFrames(body.Root, rigPrefix, gender, socks, outdoorShoeSelection, skirt, outfit.SkirtLength, appearance[OriginalCardFields.TanType], groups),
                HiddenBodyFrames(body.Root, rigPrefix, gender, socks, socksOnlyShoes, skirt, outfit.SkirtLength, appearance[OriginalCardFields.TanType], groups),
                HiddenBodyFrames(body.Root, rigPrefix, gender, 0, 0, skirt, outfit.SkirtLength, appearance[OriginalCardFields.TanType], groups),
            };
            var supportedShoeModes = 0;
            for (var modeIndex = 0; modeIndex < hidden.Length; modeIndex++)
                if (hidden[modeIndex].RequestedShoesAvailable)
                    supportedShoeModes |= 1 << modeIndex;

            var frames = CharacterModel.Frames(body.Root).ToArray();
            var bodyMeshes = VisibleBodyMeshes(frames, hidden, visibility, rigPrefix + "_O_foot_");
            foreach (var mesh in bodyMeshes)
            {
                var colors = mesh.Visibility.OutdoorShoePalette == true ? outdoorPalette : palette;
                colors.Prepare(body, mesh.Frame);
            }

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
            palette.SetFaceModel(faceName);
            var boneNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var frame in frames)
                // Skeleton3D rejects empty names and NodePath separators.
                if (frame.Name.Length != 0 && frame.Name.IndexOfAny([':', '/']) < 0)
                    boneNames.Add(frame.Name);

            if (!boneNames.Contains(headName))
            {
                var missingHeadAttachmentMessage = $"Missing campus avatar attachment '{headName}'.";
                throw new InvalidDataException(missingHeadAttachmentMessage);
            }

            var facePart = PrepareHeadPart(face, headName, palette);
            var faceAnimation = CharacterModel.ReadModelBytes(PlayPack, Path.ChangeExtension(faceName, ".xa"), faceArchivePrefix, overrides);
            var hairParts = new HeadPart?[HairKindCount];
            for (var hairKindIndex = 0; hairKindIndex < HairKindCount; hairKindIndex++)
            {
                var hairSlot = appearance[OriginalCardFields.Hair0 + hairKindIndex];
                var hairFlip = appearance[OriginalCardFields.HairFlip0 + hairKindIndex];
                if (overrides?.ExtraHair(hairKindIndex) is { Count: > 0 } extras)
                {
                    // AA2Play replaces its single low-poly mesh for this kind on each load.
                    var extra = extras[^1];
                    hairSlot = extra.Slot;
                    hairFlip = extra.Flip;
                }

                if (CharacterModel.ReadHair(hairKindIndex, hairSlot, hairFlip, overrides, true) is not { Model: var hair } hairPart)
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

            var motionName = MotionAssetName(male, bodyVariantIndex);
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
                HeightScale = !male && height == 0 ? ShortFemaleScale : !male && height == 2 ? TallFemaleScale : 1f,
                Body = body,
                BodyMeshes = bodyMeshes,
                SupportedShoeModes = supportedShoeModes,
                Face = facePart,
                FaceMorphs = ReadFaceShapes(facePart, faceAnimation),
                Hair = hairParts,
                Glasses = glassesPart,
                ModuleVisuals = member.ModuleVisuals,
                Palette = palette,
                OutdoorPalette = outdoorPalette,
                Motion = CampusMotion.Read(motion, boneNames, member, height),
            };
        }
        catch
        {
            palette.Dispose();
            outdoorPalette.Dispose();
            throw;
        }

        static bool IsGlassesMount(XxFrame frame)
        {
            return frame.Name == "LP_N_megane";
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
                _supportedShoeModes = prepared.SupportedShoeModes,
                Appearance = prepared.Appearance,
                MeshParts = CharacterMeshVisibility.Describe(prepared.Body),
            };
            avatar.SetMeta("body_asset", prepared.Body.Name);
            avatar.SetMeta("outfit_index", (int)prepared.Appearance.Outfit);
            avatar.SetMeta("clothing_state", (int)prepared.Appearance.Clothing);
            avatar.ApplyFootwear(outdoorShoes ? FootwearMode.Outdoor : FootwearMode.Indoor);

            var rig = new Skeleton3D
            {
                Name = "Rig",
            };
            avatar.AddChild(rig);
            avatar.AddBody(rig, prepared);
            avatar._motion = prepared.Motion!;
            avatar._motion.Bind(rig, prepared.RigPrefix);
            prepared.Motion = null;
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

            avatar.MeshParts = CharacterMeshVisibility.Capture(avatar.MeshParts, avatar);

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
        // Native 0x549ba0 keeps the current shoe pair when the requested pair is missing.
        if ((_supportedShoeModes & (1 << (int)footwear)) != 0)
            _shoeMode = footwear;
        if (footwear <= FootwearMode.Outdoor)
            _outdoorShoePalette = footwear == FootwearMode.Outdoor;

        foreach (var mesh in _footwearMeshes)
            mesh.MeshRoot.Visible = IsFootwearVisible(mesh.Visibility);
    }

    private bool IsFootwearVisible(FootwearVisibility visibility)
    {
        return (visibility.RoomModes & (1 << (int)_footwear)) != 0 &&
               (visibility.ShoeModes & (1 << (int)_shoeMode)) != 0 &&
               (visibility.OutdoorShoePalette is null || visibility.OutdoorShoePalette == _outdoorShoePalette);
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

    private static IReadOnlyList<BodyMesh> VisibleBodyMeshes(XxFrame[] frames, BodyVisibility[] hidden, IReadOnlyDictionary<XxFrame, bool> visibility, string footPrefix)
    {
        var meshes = new List<BodyMesh>();
        for (var skeletonBoneIndex = 0; skeletonBoneIndex < frames.Length; skeletonBoneIndex++)
        {
            var frame = frames[skeletonBoneIndex];
            if (frame.Surfaces.Length == 0) continue;

            var roomVisibilityMask = 0;
            var shoeVisibilityMask = 0;
            for (var footwearModeIndex = 0; footwearModeIndex < hidden.Length; footwearModeIndex++)
            {
                var modeMask = 1 << footwearModeIndex;
                if (!hidden[footwearModeIndex].HiddenBody.Contains(frame.Name))
                    roomVisibilityMask |= modeMask;
                if (!hidden[footwearModeIndex].HiddenShoes.Contains(frame.Name))
                    shoeVisibilityMask |= modeMask;
            }

            bool? visibilityOverride = null;
            if (visibility.TryGetValue(frame, out var editedVisibility))
            {
                visibilityOverride = editedVisibility;
                roomVisibilityMask = editedVisibility ? AllFootwearModesMask : 0;
                shoeVisibilityMask = AllFootwearModesMask;
            }

            if (roomVisibilityMask == 0 || shoeVisibilityMask == 0)
                continue;

            // The same shoe geometry can have distinct indoor and outdoor card colors.
            var usesShoePalette = frame.Name.StartsWith(footPrefix, StringComparison.Ordinal);
            if (usesShoePalette)
                meshes.Add(new BodyMesh(frame, skeletonBoneIndex, new FootwearVisibility(roomVisibilityMask, shoeVisibilityMask, true), visibilityOverride));

            meshes.Add(new BodyMesh(frame, skeletonBoneIndex, new FootwearVisibility(roomVisibilityMask, shoeVisibilityMask, usesShoePalette ? false : null), visibilityOverride));
        }

        return meshes;
    }

    private void AddBody(Skeleton3D rig, Prepared prepared)
    {
        var heightRoot = prepared.RigPrefix + "_N_zentai";
        var nextBoneIndex = 0;
        AddBones(prepared.Body.Root, -1, true);
        foreach (var mesh in prepared.BodyMeshes)
            AddBodyFrame(mesh);

        return;

        void AddBodyFrame(BodyMesh bodyMesh)
        {
            var (frame, frameBoneIndex, meshVisibility, visibilityOverride) = bodyMesh;
            var colors = meshVisibility.OutdoorShoePalette == true ? prepared.OutdoorPalette : prepared.Palette;
            var suffix = meshVisibility.OutdoorShoePalette == true ? "Outdoor" : "";
            Node3D instance;
            if (frame.Bones.Length == 0)
            {
                var mount = new BoneAttachment3D
                {
                    Name = frame.Name + suffix + "Mount",
                    BoneName = frame.Name
                };
                rig.AddChild(mount);
                mount.AddChild(Mesh(prepared.Body, frame, colors));
                instance = mount;
            }
            else
            {
                var skin = new Skin();
                var slots = new Dictionary<int, int>();
                foreach (var bone in frame.Bones)
                {
                    var skeletonBoneIndex = rig.FindBone(bone.Name);
                    if (skeletonBoneIndex >= 0)
                    {
                        slots[bone.VertexBoneIndex] = skin.GetBindCount();
                        skin.AddBind(skeletonBoneIndex, bone.Bind);
                    }
                }

                var fallback = skin.GetBindCount();
                skin.AddBind(frameBoneIndex, Transform3D.Identity);
                var mesh = Mesh(prepared.Body, frame, colors, new MeshBones(slots, fallback));
                mesh.Name = frame.Name + suffix;
                mesh.Skin = skin;
                mesh.Skeleton = new NodePath("..");
                rig.AddChild(mesh);
                instance = mesh;
            }

            var part = MeshParts.First(part => ReferenceEquals(part.Frame, frame));
            CharacterMeshVisibility.Tag(instance, part);
            var ring = frame.Name switch
            {
                "LP_O_circle_ao" => CampusRing.Player,
                "LP_O_circle_midori" => CampusRing.Available,
                "LP_O_circle_kiiro" => CampusRing.Busy,
                "LP_O_circle_aka" => CampusRing.Unavailable,
                _ => CampusRing.None,
            };
            if (visibilityOverride is { } editedVisibility)
                CharacterMeshVisibility.SetOverride(instance, editedVisibility);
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

            if (meshVisibility.RoomModes == AllFootwearModesMask && meshVisibility.ShoeModes == AllFootwearModesMask && meshVisibility.OutdoorShoePalette is null)
                return;

            _footwearMeshes.Add(new FootwearMesh(instance, meshVisibility));
            instance.Visible = IsFootwearVisible(meshVisibility);
        }

        void AddBones(XxFrame frame, int parentBoneIndex, bool modelRoot)
        {
            var boneIndex = nextBoneIndex++;
            rig.AddBone(frame.Name);
            rig.SetBoneParent(boneIndex, parentBoneIndex);
            var rest = modelRoot && !frame.AauTransformParent ? Transform3D.Identity : frame.Transform;
            if (frame.Name == heightRoot)
            {
                var scale = Vector3.One * prepared.HeightScale;
                rest.Basis = Basis.FromScale(scale);
            }

            rig.SetBoneRest(boneIndex, rest);
            rig.SetBonePose(boneIndex, rest);
            foreach (var childFrame in frame.Children)
            {
                var originalRoot = modelRoot && frame.AauTransformParent;
                AddBones(childFrame, boneIndex, originalRoot);
            }
        }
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

    private static BodyVisibility HiddenBodyFrames(XxFrame root, string rigPrefix, int gender, int socks, int shoes, bool skirt, int skirtLength, int detail, Dictionary<int, string[]> groups)
    {
        var frames = CharacterModel.Frames(root)
            .Select(static frame => frame.Name)
            .ToHashSet(StringComparer.Ordinal);

        var hidden = frames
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
        var part = rigPrefix + "_O_";
        detail = Math.Clamp(detail, 0, MaximumBodyDetail);
        int[] spinByDetail = [0, 1, 1, 2, 3, 1];
        int[] hipByDetail = [0, 1, 1, 2, 2, 1];
        string[] spineVariants = ["spin", "spinS", "spinK", "spinB"];
        var preferredSpine = spinByDetail[detail];
        SelectVariant(spineVariants, preferredSpine, 0);
        string[] muneFrameVariants = ["mune", "muneB"];
        var preferredMuneVariantIndex = detail == 0 ? 0 : 1;
        SelectVariant(muneFrameVariants, preferredMuneVariantIndex, 0);
        string[] hips = ["koshi", "koshiS", "koshiB", "koshiP", "pantu", "koshiPA", "koshiPN"];
        if (gender == 1 && sockGroup == AlternateSockGroup)
        {
            var preferredAlternateHipVariantIndex = detail == 0 ? 5 : 6;
            SelectVariant(hips, preferredAlternateHipVariantIndex, 5);
            var visibleAlternateHipFrameName = part + "koshiP";
            hidden.Remove(visibleAlternateHipFrameName);
        }
        else
        {
            SelectVariant(hips, hipByDetail[detail], 0);
            var visiblePantuFrameName = part + "pantu";
            hidden.Remove(visiblePantuFrameName);
        }

        if (gender == 1)
        {
            if (!skirt || skirtLength == 1)
            {
                IEnumerable<string> longSkirtFrameNames = [part + "sa_l", part + "sa_lU"];
                hidden.UnionWith(longSkirtFrameNames);
            }

            if (!skirt || skirtLength != 1)
            {
                IEnumerable<string> shortSkirtFrameNames = [part + "sa_s", part + "sa_sU"];
                hidden.UnionWith(shortSkirtFrameNames);
            }
        }

        return new BodyVisibility(hidden, hiddenShoes, validShoeRequest && selectedShoeGroup == shoeGroup);

        bool Available(int group)
        {
            return groups.TryGetValue(group, out var names) && names.Length > 0 && names.All(
                frames.Contains);
        }

        int SelectGroup(IEnumerable<int> groupIds, int requested, HashSet<string> hiddenFrames)
        {
            var available = groupIds.Where(
                Available).ToArray();
            if (available.Length == 0) return -1;

            var active = available.Contains(requested) ? requested : available[0];
            foreach (var group in available) hiddenFrames.UnionWith(groups[group]);

            hiddenFrames.ExceptWith(groups[active]);

            return active;
        }

        void SelectVariant(string[] variants, int preferred, int fallback)
        {
            var variantFrameNames = variants.Select(variant => part + variant);
            hidden.UnionWith(variantFrameNames);
            var preferredFrame = part + variants[preferred];
            var visibleVariantFrameName = part + variants[frames.Contains(preferredFrame) ? preferred : fallback];
            hidden.Remove(visibleVariantFrameName);
        }
    }
}
