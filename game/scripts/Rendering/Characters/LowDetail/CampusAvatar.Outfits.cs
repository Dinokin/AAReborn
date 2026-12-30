using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using Godot;
using FootwearMode = AAReborn.Characters.Appearance.CampusFootwearMode;

namespace AAReborn.Rendering.Characters.LowDetail;

public partial class CampusAvatar
{
    private const int HiddenSkirt = -1;
    private const int SocksOnlyShoeSelection = 5;
    private const int AllFootwearModesMask = 15;
    private const int SockGroupStart = 8;
    private const int SockGroupCount = 6;
    private const int AlternateSockSelection = 5;
    private const int AlternateSockGroup = 13;
    private const int ShoeGroupStart = 14;
    private const int ShoeGroupCount = 7;
    private const int AlternateShoeGroup = 20;
    private const int MaximumBodyDetail = 5;

    private static readonly string[] SpineVariants =
    [
        "spin",
        "spinS",
        "spinK",
        "spinB"
    ];

    private static readonly string[] ChestVariants =
    [
        "mune",
        "muneB"
    ];

    private static readonly string[] HipVariants =
    [
        "koshi",
        "koshiS",
        "koshiB",
        "koshiP",
        "pantu",
        "koshiPA",
        "koshiPN"
    ];

    private FootwearMode _footwear;
    private bool _outdoorShoePalette;
    private OutfitFootwear _outfitFootwear = null!;
    private CharacterAppearanceState? _pendingWardrobe;

    internal CharacterAppearanceState Appearance { get; private set; }
    internal bool PreparingWardrobe => _pendingWardrobe.HasValue;
    internal CharacterAppearanceState RequestedAppearance => _pendingWardrobe ?? Appearance;

    internal bool CanReuseAppearance(CharacterAppearanceState appearance) => Appearance == appearance || CanChangeWardrobe(appearance);

    private bool CanChangeWardrobe(CharacterAppearanceState appearance)
    {
        if (Appearance !=
            appearance with
            {
                Skirt = Appearance.Skirt,
                Clothing = Appearance.Clothing
            })
            return false;

        if (CurrentPreparation == Preparation.Detailed)
            return !UsesOriginal && _campusModel is not null && _campusModel.Sources.Matches(_member, appearance.ResolveStyle(_member));

        return !LoadingModel && UsesOriginal && Appearance.Clothing == appearance.Clothing && OriginalSkirt(Appearance, _gender, _member) == OriginalSkirt(appearance, _gender, _member);
    }

    internal bool TryApplyAppearance(CharacterAppearanceState appearance)
    {
        if (Appearance == appearance)
        {
            _pendingWardrobe = null;

            return true;
        }

        if (!CanChangeWardrobe(appearance))
            return false;

        if (Appearance.Clothing != appearance.Clothing || LoadingModel)
        {
            _pendingWardrobe = appearance;

            return true;
        }

        _pendingWardrobe = null;

        if (!UsesOriginal && !_campusModel!.TryChangeClothing(this, appearance))
            return false;

        Appearance = appearance;

        return true;
    }

    internal CharacterModel.PreparedClothing PrepareWardrobe(ModelRequest request)
    {
        using var assets = new Assets.CharacterAssetContext(request.Member);

        return _campusModel!.PrepareBody(request);
    }

    internal void InstallWardrobe(ModelRequest request, CharacterModel.PreparedClothing? prepared)
    {
        using (prepared)
        {
            if (_pendingWardrobe is not { } appearance)
                return;

            // A newer request can return to the current body while the worker is busy.
            if (appearance.Clothing == Appearance.Clothing)
            {
                TryApplyAppearance(appearance);

                return;
            }

            if (appearance.Clothing != request.Appearance.Clothing || appearance.Skirt != request.Appearance.Skirt)
                return;

            _pendingWardrobe = null;

            if (prepared is null || !_campusModel!.TryChangeClothing(this, appearance, prepared))
                return;

            Appearance = appearance;
            SetMeta("clothing_state", (int)appearance.Clothing);
        }
    }

    internal void SetRoomFootwear(int roomId)
    {
        _roomId = roomId;
        RefreshBag();
        FootwearMode footwear = OriginalCampusFootwear.ForRoom(roomId);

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

    private static SkirtLength? OriginalSkirt(CharacterAppearanceState appearance, int gender, RosterMember member, WardrobeOutfit? outfit = null)
    {
        if (gender == 0 || appearance.Clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear || appearance.Skirt == HiddenSkirt)
            return null;

        // The original campus model shares the long mesh with the raised skirt.
        int length = appearance.Skirt ?? (outfit ?? appearance.ReadOutfit(member)).SkirtLength;

        return length == (int)SkirtLength.Standard ? SkirtLength.Standard : SkirtLength.Long;
    }

    private static SkirtLength? ResolveSkirt(WardrobeOutfit outfit, CharacterModel.EncounterOutfit clothing, int gender)
    {
        if (gender == 0 || clothing.HideSkirt)
            return null;

        var length = (SkirtLength)(clothing.SkirtBranch ?? outfit.SkirtLength);

        return length == SkirtLength.Long || outfit.HasSkirt(gender) ? length : null;
    }

    private static FootwearVisibility SelectFootwear(string frame, BodyVisibility[] modes)
    {
        var roomModes = 0;
        var shoeModes = 0;

        for (var mode = 0; mode < modes.Length; mode++)
        {
            if (!modes[mode].HiddenBody.Contains(frame))
                roomModes |= 1 << mode;

            if (!modes[mode].HiddenShoes.Contains(frame))
                shoeModes |= 1 << mode;
        }

        return new FootwearVisibility(roomModes, shoeModes);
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

        ReadOnlySpan<int> spinByDetail =
        [
            0,
            1,
            1,
            2,
            3,
            1
        ];

        ReadOnlySpan<int> hipByDetail =
        [
            0,
            1,
            1,
            2,
            2,
            1
        ];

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
                IEnumerable<string> longSkirtFrameNames =
                [
                    body.PartPrefix + "sa_l",
                    body.PartPrefix + "sa_lU"
                ];

                hidden.UnionWith(longSkirtFrameNames);
            }

            if (body.SkirtLength != SkirtLength.Standard)
            {
                IEnumerable<string> shortSkirtFrameNames =
                [
                    body.PartPrefix + "sa_s",
                    body.PartPrefix + "sa_sU"
                ];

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

    internal enum SkirtLength : byte
    {
        Long = 0,
        Standard = 1,
        Raised = 2
    }

    private readonly record struct BodyFrameSelection(HashSet<string> Frames, Dictionary<int, string[]> Groups, string PartPrefix, int Gender)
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

    private sealed class OutfitSelection
    {
        private readonly ReadOnlyMemory<byte> _fields;
        private readonly RosterMember _member;
        private readonly CharacterAppearanceState _state;

        internal OutfitSelection(RosterMember member, CharacterAppearanceState state, AauMemberAppearance? style, Preparation preparation)
        {
            _member = member;

            _state = state with
            {
                Style = style,
                UseStoredStyle = true
            };

            byte[] card = style?.NativeCard ?? member.NativeCard ?? throw new InvalidDataException("Character card data is missing.");
            _fields = card.AsMemory(RosterCard.PreviewLength(card));
            Overrides = CardModelOverrides.FromMember(member, style);
            Gender = style is null ? member.Gender : RosterCard.CardGender(card);
            Height = RosterCard.ReadCampusBodyVariantField(Fields, Gender != 0);
            Variant = Gender == 0 ? Height : Fields[OriginalCardFields.Figure];
            Parts = OriginalCampusAvatarTables.ReadParts(Gender, Overrides, preparation != Preparation.Detailed);
        }

        internal ReadOnlySpan<byte> Fields => _fields.Span;
        internal CardModelOverrides? Overrides { get; }
        internal OriginalCampusAvatarTables.PartsTable Parts { get; }
        internal int Gender { get; }
        internal int Height { get; }
        internal int Variant { get; }
        internal string MeshPrefix => Gender == 0 ? "LS00" : "LA00";
        internal string RigPrefix => Gender == 0 ? "LPS" : "LPA";

        internal OutfitBody ReadBody(Preparation preparation)
        {
            WardrobeOutfit outfit = _state.ReadOutfit(_member);
            bool undressed = _state.Clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear;
            string name = BodyName(undressed ? 0 : outfit.Style);
            XxModel? model = ReadModel(name, "jg2p01_");

            if (model is null)
            {
                name = BodyName(0);
                model = ReadModel(name, null);

                if (model is null)
                    throw new InvalidDataException($"Missing character model '{name}'.");
            }

            if (preparation == Preparation.Detailed)
            {
                // DEVIATION: AA2 renders the whole low-detail model. High-detail mode only needs its source rig, bag and selection rings.
                var props = new List<BodyMesh>();
                var boneNames = new HashSet<string>(StringComparer.Ordinal);

                foreach (XxFrame frame in CharacterModel.Frames(model.Root))
                {
                    boneNames.Add(frame.Name);

                    if (frame.Surfaces.Length != 0 && IsProp(frame.Name))
                        props.Add(new BodyMesh(frame, default));
                }

                return new OutfitBody(model, outfit, props, 0)
                {
                    FrameNames = boneNames
                };
            }

            XxFrame[] frames = CharacterModel.Frames(model.Root).ToArray();
            var names = frames.Select(static frame => frame.Name).ToHashSet(StringComparer.Ordinal);

            var selection = new BodyFrameSelection(names, Parts.FrameGroups!, RigPrefix + "_O_", Gender)
            {
                SkirtLength = OriginalSkirt(_state, Gender, _member, outfit),
                Detail = Fields[OriginalCardFields.TanType]
            };

            bool naked = _state.Clothing == ClothingPreviewState.Naked;
            int socks = naked ? 0 : outfit.Socks;
            int indoor = naked ? 0 : outfit.IndoorShoes;
            int outdoor = naked ? 0 : outfit.OutdoorShoes;
            int socksOnly = naked ? 0 : SocksOnlyShoeSelection;

            BodyVisibility[] modes = socks == 0
                ? BodyModes(selection, socks, [
                    indoor,
                    outdoor,
                    socksOnly,
                    0
                ])
                :
                [
                    .. BodyModes(selection, socks, [
                        indoor,
                        outdoor,
                        socksOnly
                    ]),
                    BodyModes(selection, 0, [0])[0]
                ];

            var supportedModes = 0;

            for (var mode = 0; mode < modes.Length; mode++)
            {
                if (modes[mode].RequestedShoesAvailable)
                    supportedModes |= 1 << mode;
            }

            var meshes = new List<BodyMesh>(frames.Length);
            string footPrefix = RigPrefix + "_O_foot_";

            foreach (XxFrame frame in frames)
            {
                if (frame.Surfaces.Length > 0 && (preparation != Preparation.RestoreOriginal || !IsProp(frame.Name)))
                    AddFrame(frame);
            }

            return new OutfitBody(model, outfit, meshes, supportedModes)
            {
                FrameNames = names
            };

            void AddFrame(XxFrame frame)
            {
                string frameName = frame.Name;
                FootwearVisibility visibility = SelectFootwear(frameName, modes);

                if (visibility.RoomModes != 0 && visibility.ShoeModes != 0)
                {
                    if (frameName.StartsWith(footPrefix, StringComparison.Ordinal))
                    {
                        meshes.Add(new BodyMesh(frame, visibility with
                        {
                            OutdoorShoePalette = true
                        }));

                        visibility = visibility with
                        {
                            OutdoorShoePalette = false
                        };
                    }

                    meshes.Add(new BodyMesh(frame, visibility));
                }
            }

            XxModel? ReadModel(string name, string? registry)
            {
                byte[]? bytes = CharacterModel.ReadModelBytes(PlayPack, name, registry, Overrides);
                XxModel? model = bytes is null ? null : CharacterModel.ParseModel(name, bytes, Overrides);

                return model;
            }
        }

        private string BodyName(int style) => FormattableString.Invariant($"{MeshPrefix}_{style:D2}_{Variant:D2}_{(int)_state.Clothing:D2}.xx");
    }
}