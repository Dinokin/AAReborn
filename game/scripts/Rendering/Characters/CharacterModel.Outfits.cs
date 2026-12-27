using AAReborn.Characters.Appearance;
using AAReborn.Characters.Appearance.Overrides;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.HighDetail;
using AAReborn.Rendering.Characters.Shared;
using Godot;
using EncounterClothing = AAReborn.Rendering.Characters.HighDetail.Encounter.EncounterClothing;
using OrderedCharacterMesh = AAReborn.Rendering.Characters.Shared.Materials.OrderedCharacterMesh;

namespace AAReborn.Rendering.Characters;

internal static partial class CharacterModel
{
    internal const int MaximumSkirtLength = 2;

    private static readonly CampusFootwearMode[] CampusFootwearModes = Enum.GetValues<CampusFootwearMode>();

    private static OutfitGeometry BuildOutfitGeometry(OutfitBuildContext context, OutfitSource layer, Appearance bodyColors)
    {
        var result = new OutfitGeometry(layer.Outfit, bodyColors)
        {
            HasSkirt = layer.Skirt is not null
        };

        XxModel bodyModel = layer.Body;
        EncounterClothing.Target garmentTarget = context.Target;
        bodyColors.RuleTargets?.Add(result.BodyRuleTargets = CreatorModelTargets.Defer(bodyModel, garmentTarget.Rig));

        if (layer.Skirt is { } skirtModel)
            bodyColors.RuleTargets?.Add(CreatorModelTargets.Defer(skirtModel, garmentTarget.Rig));

        if (context.Poser || bodyColors.KeepHiddenMeshes)
        {
            var meshes = new EditorOutfitMeshes
            {
                Name = EditorOutfitMeshes.NodeName
            };

            garmentTarget.Model.AddChild(meshes);

            garmentTarget = garmentTarget with
            {
                Model = meshes
            };
        }

        // Stock banks have explicit alternate-mesh selections. Custom banks are complete
        // outfit variants: their drawable meshes need not use stock frame or material names.
        // Native draw traversal (60CA00) likewise uses visibility flags, not a name whitelist.
        // The native male initializer also hides the table's accessory subtree.
        // A mod may add meshes below it that are not in the stock name whitelist.
        bool preparedMaleConversation = context.Male && !context.Encounter && context.Conversation && !context.EditWardrobe && layer.Outfit.Style != 3 && context.BodyVariant != 0;
        PreviewVisibility? visibility = null;

        if (!context.Encounter)
        {
            visibility = context.Prepared?.Visibility;

            if (!ReferenceEquals(visibility?.Body, bodyModel))
                visibility = PreviewVisibility.Read(bodyModel, context.Male, bodyColors.Style, context.BodyVariant);
        }

        HashSet<string>? conversationAccessoryFrames = preparedMaleConversation ? visibility!.Accessories : null;
        HashSet<string> hiddenPreviewFrames = visibility?.Hidden ?? [];

        // 50EFD0 binds row 2 to cache slot 5. 50D2F0 also unhides
        // S00_O_dan01 directly when applying conversation clip 50.
        const string conversationAccessoryOverlayName = "S00_O_dan01";
        XxFrame? conversationAccessoryOverlay = preparedMaleConversation ? Frames(bodyModel.Root).FirstOrDefault(static frame => frame.Name == conversationAccessoryOverlayName) : null;

        // Stock selections override authored visibility; custom body meshes retain it.
        if (bodyColors.Style > (context.Male ? LastMaleStockOutfit : LastFemaleStockOutfit))
            foreach (XxFrame frame in Frames(bodyModel.Root))
            {
                if (frame.Hidden)
                    hiddenPreviewFrames.Add(frame.Name);
            }

        HashSet<string> bloodFramesInBody = (context.Encounter || context.Poser) && !context.Male ? CharacterBodyVisibility.BloodFrames(bodyModel.Root) : [];
        string accessoryFrame = context.Prefix + "_O_dan00";

        Func<string, bool> isBodyFrameVisible = ModelVisibility(bodyModel, StockBodyVisible, ReplacementBodyVisible);
        List<MeshInstance3D>? bodyMeshes = preparedMaleConversation ? new List<MeshInstance3D>() : null;
        AddMeshes(garmentTarget.Model, bodyModel, bodyModel.Root, Transform3D.Identity, bodyColors, BodyVisible, context.Rig, skinRig: garmentTarget.Rig, created: bodyMeshes, hiddenMaterials: visibility?.Transparent, skinRigidFrames: context.Poser || bodyColors.KeepHiddenMeshes, preparedMeshes: context.Prepared?.Meshes(bodyModel));
        List<MeshInstance3D>? conversationAccessoryMeshes = null;

        if (bodyMeshes is not null)
            foreach (MeshInstance3D mesh in bodyMeshes)
            {
                string frame = SourceFrame(mesh);

                if (!IsConversationAccessory(frame))
                    continue;

                (conversationAccessoryMeshes ??= []).Add(mesh);

                if (conversationAccessoryOverlay is { } overlay && frame == overlay.Name && !conversationAccessoryFrames!.Contains(frame))
                    mesh.Visible = !overlay.Hidden;
            }

        if (conversationAccessoryMeshes is not null)
        {
            SelectConversationAccessory(context.InitialClip);
            result.SelectAccessory = SelectConversationAccessory;
        }

        SkirtFrames? skirtBranches = null;
        Dictionary<string, Transform3D>? campusLegFrames = null;
        Func<string, bool>? campusLegVisibility = null;
        HashSet<string>? selectedLegs = null;

        if (context.Encounter)
        {
            result.BuildLegs = BuildEncounterLegs;

            if (layer.Skirt is not null)
                result.BuildSkirt = BuildEncounterSkirt;
        }
        else if (context.CampusFootwear)
        {
            result.Footwear = BuildCampusLegs(bodyColors.DisplayOutfit!.Value);
        }
        else if (context.EditWardrobe)
        {
            result.LegChoices = [];
            result.SelectLegs = SelectLegs;
            SelectLegs(context.Outdoor);
        }
        else
        {
            AddLegs(garmentTarget, LegChoice.Resolve(layer.Outfit, context.Outdoor, bodyColors.DisplayOutfit), bodyColors, null);
        }

        if (!context.Encounter && layer.Skirt is { } skirt && bodyColors.DisplayOutfit?.HideSkirt != true)
        {
            int skirtLengthIndex = bodyColors.DisplayOutfit?.LiftSkirt == true ? MaximumSkirtLength : Math.Clamp(bodyColors.DisplayOutfit?.SkirtBranch ?? result.Outfit.SkirtLength, 0, MaximumSkirtLength);

            BuildSkirtGeometry(context.Poser || bodyColors.KeepHiddenMeshes
                ? context with
                {
                    Target = garmentTarget
                }
                : context, skirt, result, skirtLengthIndex);
        }

        return result;

        CampusLegs BuildCampusLegs(EncounterOutfit campus)
        {
            var choices = new Dictionary<LegChoice, List<MeshInstance3D>>(CampusFootwearModes.Length);
            Appearance? indoorColors = null;
            var clothing = (ClothingPreviewState)campus.BodyVariant;
            var footwear = new CampusLegs(layer.Outfit, BuildBranch(LegChoice.Resolve(layer.Outfit, context.Outdoor && campus.Shoes != 0, campus), true));

            foreach (CampusFootwearMode mode in CampusFootwearModes)
            {
                var display = EncounterOutfit.ForCampus(clothing, mode, layer.Outfit, campus.SkirtBranch);
                var choice = LegChoice.Resolve(layer.Outfit, mode == CampusFootwearMode.Outdoor && display.Shoes != 0, display);

                // Initial assembly can fall back to bare legs, but later unsupported switches keep the previous branch.
                if (context.LegSelection.Frames(choice.Socks, choice.Shoes) is not null)
                    footwear.Branches[(int)mode] = choices.TryGetValue(choice, out List<MeshInstance3D>? meshes) ? meshes : BuildBranch(choice, false);
            }

            return footwear;

            List<MeshInstance3D> BuildBranch(LegChoice choice, bool visible)
            {
                Appearance colors = choice.Outdoor ? bodyColors.ForCampusLegs(layer.Outfit, true) : indoorColors ??= bodyColors.ForCampusLegs(layer.Outfit, false);
                var meshes = new List<MeshInstance3D>();
                AddLegs(garmentTarget, choice, colors, meshes);

                foreach (OrderedCharacterMesh mesh in meshes)
                {
                    mesh.CampusFootwear = true;
                    mesh.Visible = visible;
                }

                choices.Add(choice, meshes);

                return meshes;
            }
        }

        EditableLegs? PrepareLegs(bool outdoor)
        {
            WardrobeOutfit selectedOutfit = result.Outfit;
            var legSelectionKey = LegChoice.Resolve(selectedOutfit, outdoor, bodyColors.DisplayOutfit);

            // 5415C0 leaves the previous branch visible for an unsupported combination.
            if (result.VisibleLegs is not null && context.LegSelection.Frames(legSelectionKey.Socks, legSelectionKey.Shoes) is null)
                return null;

            if (result.LegChoices!.TryGetValue(legSelectionKey, out EditableLegs? choice))
                return choice;

            choice = new EditableLegs(new Appearance(context.CardFields, selectedOutfit, context.Male, context.Height, bodyColors.Style, context.Overrides, outdoor, true)
            {
                UseCase = bodyColors.UseCase,
                MosaicAnimation = bodyColors.MosaicAnimation,
                KeepHiddenMeshes = bodyColors.KeepHiddenMeshes,
                TrackPalette = bodyColors.TrackPalette
            }, []);

            choice.Colors.SkinLiquid = bodyColors.SkinLiquid;
            AddLegs(garmentTarget, legSelectionKey, choice.Colors, choice.Meshes);

            result.LegChoices.Add(legSelectionKey, choice);

            return choice;
        }

        bool SelectLegs(bool outdoor)
        {
            WardrobeOutfit selectedOutfit = result.Outfit;
            bool materialsChanged = bodyColors.RefreshFootwearMaterials(selectedOutfit);
            EditableLegs? choice = PrepareLegs(outdoor);

            if (choice is null || ReferenceEquals(choice, result.VisibleLegs))
                return materialsChanged;

            if (result.VisibleLegs is { } previousLegChoice)
                foreach (MeshInstance3D mesh in previousLegChoice.Meshes)
                    mesh.Hide();

            if (choice.PalettePending)
            {
                choice.Colors.RefreshPalette(context.CardFields!, choice.TanPending, context.Target.Model);
                choice.PalettePending = false;
                choice.TanPending = false;
            }

            for (var part = 0; part < WardrobeOutfit.PaletteColorCount; part++)
                choice.Colors.RefreshPart(selectedOutfit, part);

            foreach (MeshInstance3D mesh in choice.Meshes)
                mesh.Visible = true;

            result.VisibleLegs = choice;

            return true;
        }

        EncounterClothing.Garment BuildEncounterLegs(EncounterClothing.Target target, EncounterClothing.Footwear selection)
        {
            var meshes = new List<MeshInstance3D>();
            AddLegs(target, new LegChoice(selection.ResolveSocks(result.Outfit.Socks), selection.Shoes ?? (context.Outdoor ? result.Outfit.OutdoorShoes : result.Outfit.IndoorShoes), context.Outdoor), bodyColors, meshes);

            return new EncounterClothing.Garment(meshes.ToArray());
        }

        EncounterClothing.Garment BuildEncounterSkirt(EncounterClothing.Target target, int branch)
        {
            XxModel skirtModel = layer.Skirt!;
            SkirtFrames skirtFrames = skirtBranches ??= GetSkirtFrames(skirtModel.Root);
            int length = branch < 0 ? Math.Min(result.Outfit.SkirtLength, (byte)MaximumSkirtLength) : branch;
            HashSet<string> selected = skirtFrames.ByLength[length];
            var meshes = new List<MeshInstance3D>();
            AddMeshes(target.Model, skirtModel, skirtModel.Root, Transform3D.Identity, bodyColors, ModelVisibility(skirtModel, SelectedSkirtFrame, SelectedReplacement), context.Rig, skinRig: target.Rig, created: meshes, preparedMeshes: context.Prepared?.Meshes(skirtModel));

            return new EncounterClothing.Garment(meshes.ToArray(), length == MaximumSkirtLength);

            bool SelectedSkirtFrame(string name) => skirtFrames.VisibleAtLength(name, selected);

            bool SelectedReplacement(string name) => !skirtFrames.LengthControlled.Contains(name) || selected.Contains(name);
        }

        void AddLegs(EncounterClothing.Target target, LegChoice choice, Appearance legColors, List<MeshInstance3D>? meshes)
        {
            selectedLegs = context.LegSelection.Frames(choice.Socks, choice.Shoes) ?? context.LegSelection.Frames(0, 0);
            Func<string, bool> legVisibility = campusLegVisibility ?? ModelVisibility(context.Legs, IsSelected, ShowReplacement);
            Dictionary<string, Transform3D> frames = AddMeshes(target.Model, context.Legs, context.Legs.Root, Transform3D.Identity, legColors, legVisibility, context.Rig, skinRig: target.Rig, created: meshes, skinRigidFrames: context.Poser || bodyColors.KeepHiddenMeshes, preparedMeshes: context.Prepared?.Meshes(context.Legs), positionedFrames: campusLegFrames);

            if (context.CampusFootwear)
            {
                campusLegFrames = frames;
                campusLegVisibility = legVisibility;
            }

            bool IsSelected(string name) => selectedLegs?.Contains(name) == true;

            bool ShowReplacement(string name) => IsSelected(name) || !context.LegSelection.Controls(name);
        }

        void SelectConversationAccessory(int clip)
        {
            if (conversationAccessoryMeshes is null)
                return;

            bool visible = clip == ShowThatConversationClip;

            foreach (MeshInstance3D mesh in conversationAccessoryMeshes)
            {
                if (visible || conversationAccessoryFrames!.Contains(SourceFrame(mesh)))
                    mesh.Visible = visible;
            }
        }

        bool StockBodyVisible(string name) => IsBodyFrameEnabled(name) && ClothingFrame(name, context.Prefix, context.Male, bodyColors.Style, context.BodyVariant, context.Encounter);

        bool ReplacementBodyVisible(string name) => IsBodyFrameEnabled(name) && name != accessoryFrame && (context.Encounter || name != WornCondomFrame);

        bool BodyVisible(string name) => (bodyColors.IncludeStrapOn && name == StrapOnFrame) || IsConversationAccessory(name) || isBodyFrameVisible(name);

        bool IsConversationAccessory(string name) => conversationAccessoryFrames?.Contains(name) == true || conversationAccessoryOverlay?.Name == name;

        bool IsBodyFrameEnabled(string name) => !hiddenPreviewFrames.Contains(name) && !bloodFramesInBody.Contains(name);
    }

    private static void BuildSkirtGeometry(OutfitBuildContext context, XxModel skirt, OutfitGeometry result, int skirtLengthIndex)
    {
        EncounterClothing.Target garmentTarget = context.Target;
        Appearance bodyColors = result.Colors;
        SkirtFrames skirtFrames = GetSkirtFrames(skirt.Root);
        HashSet<string>[] branches = skirtFrames.ByLength;
        HashSet<string> selectedBranch = branches[skirtLengthIndex];
        Func<string, bool> skirtVisibility = ModelVisibility(skirt, SelectedSkirtFrame, SelectedReplacement);
        bool conversationSkirt = !context.EditWardrobe && context.Conversation && branches[MaximumSkirtLength].Count > 0;
        Func<string, bool> buildVisibility = skirtVisibility;

        if (context.EditWardrobe)
            buildVisibility = ModelVisibility(skirt, EditableSkirtFrame);
        else if (conversationSkirt)
            buildVisibility = ModelVisibility(skirt, ConversationSkirtFrame);

        var meshes = new List<MeshInstance3D>();
        AddMeshes(garmentTarget.Model, skirt, skirt.Root, Transform3D.Identity, bodyColors, buildVisibility, context.Rig, skinRig: garmentTarget.Rig, created: meshes, skinRigidFrames: context.Poser || bodyColors.KeepHiddenMeshes, preparedMeshes: context.Prepared?.Meshes(skirt));

        if (meshes.Count > 0)
        {
            result.SkirtMeshes = meshes;
            result.AnimateSkirt = context.Conversation;
            result.SkirtLength = skirtLengthIndex;

            if (context.EditWardrobe)
            {
                result.SelectSkirt = SelectWardrobeSkirt;
                SelectWardrobeSkirt();
            }
            else if (context.Conversation)
            {
                result.SelectConversationSkirt = SelectSkirtBranch;

                if (conversationSkirt)
                {
                    SelectSkirtBranch(skirtLengthIndex);
                    result.HasLiftedSkirt = true;
                }
            }
        }

        bool SelectedSkirtFrame(string name) => skirtFrames.VisibleAtLength(name, selectedBranch);

        bool EditableSkirtFrame(string name) => skirtFrames.LengthControlled.Contains(name) || skirtFrames.Shared.Contains(name);

        bool ConversationSkirtFrame(string name) => SelectedSkirtFrame(name) || branches[MaximumSkirtLength].Contains(name);

        bool SelectedReplacement(string name) => !skirtFrames.LengthControlled.Contains(name) || selectedBranch.Contains(name);

        void SelectWardrobeSkirt()
        {
            SelectSkirtBranch(Math.Min(result.Outfit.SkirtLength, (byte)MaximumSkirtLength));
        }

        void SelectSkirtBranch(int branch)
        {
            if (branch >= 0)
                selectedBranch = branches[branch];

            foreach (MeshInstance3D mesh in meshes)
            {
                bool original = branch >= 0 && skirtVisibility(SourceFrame(mesh));
                mesh.Visible = original;
            }
        }
    }

    internal sealed record PreviewVisibility(XxModel Body, HashSet<string> Hidden, HashSet<string>? Accessories, HashSet<string> Transparent)
    {
        internal static PreviewVisibility Read(XxModel body, bool male, int style, int bodyVariant)
        {
            bool hideAccessory = !male || (style != 3 && bodyVariant != 0);
            // The naked preview hides the mosaic skin cover to avoid overlapping meshes in Forward+.
            bool showStockFemaleMosaic = !male && style == NakedFemaleOutfitSlot && HasStockFemaleMosaic(body);
            IEnumerable<OriginalBodyVisibility.Branch> branches = OriginalBodyVisibility.HiddenFrames(male, hideAccessory, showStockFemaleMosaic);
            HashSet<string>? accessories = male ? new HashSet<string>(StringComparer.Ordinal) : null;
            HashSet<string> hidden = CharacterBodyVisibility.HiddenPreviewFrames(body.Root, branches, accessories);

            return new PreviewVisibility(body, hidden, accessories, OriginalBodyVisibility.TransparentMaterials(male));
        }
    }

    internal sealed partial class EditorOutfitMeshes : Node3D
    {
        internal const string NodeName = "Outfit";
    }

    private readonly record struct OutfitSource(WardrobeOutfit Outfit, XxModel Body, XxModel? Skirt);

    private sealed record OutfitBuildContext
    {
        public required EncounterClothing.Target Target { get; set; }
        public bool Poser { get; init; }
        public required Dictionary<string, Transform3D> Rig { get; init; }
        public required XxModel Legs { get; init; }
        public required CharacterLegSelection LegSelection { get; init; }
        public required string Prefix { get; init; }
        public required bool Male { get; init; }
        public required bool Outdoor { get; init; }
        public required int Height { get; init; }
        public required int BodyVariant { get; init; }
        public required int InitialClip { get; init; }
        public required bool Conversation { get; init; }
        public required bool Encounter { get; init; }
        public bool CampusFootwear { get; init; }
        public required bool EditWardrobe { get; init; }
        public required CardModelOverrides? Overrides { get; init; }
        public byte[]? CardFields { get; set; }
        public PreparedEncounterModels? Prepared { get; set; }
    }

    private sealed class OutfitGeometry(WardrobeOutfit outfit, Appearance colors)
    {
        public WardrobeOutfit Outfit { get; set; } = outfit;
        public Appearance Colors { get; } = colors;
        internal CreatorModelTargets? BodyRuleTargets { get; set; }
        public EditableLegs? VisibleLegs { get; set; }
        public Dictionary<LegChoice, EditableLegs>? LegChoices { get; set; }
        public Func<bool, bool>? SelectLegs { get; set; }
        public CampusLegs? Footwear { get; set; }
        public Action? SelectSkirt { get; set; }
        public bool HasLiftedSkirt { get; set; }
        public int SkirtLength { get; set; }
        public Action<int>? SelectConversationSkirt { get; set; }
        public Action<int>? SelectAccessory { get; set; }
        public List<MeshInstance3D>? SkirtMeshes { get; set; }
        public bool AnimateSkirt { get; set; }
        public bool HasSkirt { get; set; }
        public Func<EncounterClothing.Target, EncounterClothing.Footwear, EncounterClothing.Garment>? BuildLegs { get; set; }
        public Func<EncounterClothing.Target, int, EncounterClothing.Garment>? BuildSkirt { get; set; }

        public void RefreshPart(int part)
        {
            Colors.RefreshPart(Outfit, part);
            VisibleLegs?.Colors.RefreshPart(Outfit, part);
        }
    }

    private readonly record struct LegChoice(int Socks, int Shoes, bool Outdoor)
    {
        internal static LegChoice Resolve(WardrobeOutfit outfit, bool outdoor, EncounterOutfit? display) => new(display?.Socks ?? outfit.Socks, display?.Shoes ?? (outdoor ? outfit.OutdoorShoes : outfit.IndoorShoes), outdoor);
    }

    internal sealed class CampusLegs(WardrobeOutfit outfit, List<MeshInstance3D> visible)
    {
        internal readonly List<MeshInstance3D>?[] Branches = new List<MeshInstance3D>?[CampusFootwearModes.Length];
        internal WardrobeOutfit Outfit { get; } = outfit;

        internal void Select(CampusFootwearMode mode)
        {
            if (Branches[(int)mode] is not { } next || ReferenceEquals(visible, next))
                return;

            foreach (MeshInstance3D mesh in visible)
                mesh.Hide();

            foreach (MeshInstance3D mesh in next)
                mesh.Show();

            visible = next;
        }
    }

    private sealed record EditableLegs(Appearance Colors, List<MeshInstance3D> Meshes)
    {
        internal bool PalettePending { get; set; }
        internal bool TanPending { get; set; }
    }

    internal sealed class PreparedClothing(Node3D staging, Func<bool> install) : IDisposable
    {
        public void Dispose()
        {
            staging.Free();
        }

        internal bool Install() => install();
    }

    internal sealed record WardrobeActions(Action<int> UpdateMaterial, Func<bool, bool> UpdateLegs, Action UpdateSkirt, Action<bool>? UpdatePose = null);

    internal enum WardrobePreviewMode
    {
        ReadOnly,
        Edit,
        KeepEditPose,
        Neutral,
        Catalog,
        Poser
    }

    internal readonly record struct EncounterOutfit(int BodyVariant, bool LiftSkirt, bool HideSkirt = false, int? Socks = null, int? Shoes = null)
    {
        internal int? SkirtBranch { get; init; }
        internal bool CampusBarefoot { get; init; }

        internal static EncounterOutfit? ForPreview(ClothingPreviewState clothing)
        {
            if (clothing == ClothingPreviewState.Dressed)
                return null;

            bool hideSkirt = clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear;

            return new EncounterOutfit((int)clothing, false, hideSkirt, clothing == ClothingPreviewState.Naked ? 0 : null, hideSkirt ? 0 : null);
        }

        internal static EncounterOutfit ForCampus(ClothingPreviewState clothing, CampusFootwearMode footwear, WardrobeOutfit outfit, int? skirtBranch)
        {
            bool barefoot = clothing == ClothingPreviewState.Naked || footwear == CampusFootwearMode.Barefoot;

            // 50D7D0 and 491C20 retain integrated socks in the high-detail model.
            return new EncounterOutfit((int)clothing, false, skirtBranch == -1 || clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear or ClothingPreviewState.ReducedUnderwear, barefoot && outfit.Socks != OriginalLegSelection.IntegratedSockSelection ? 0 : null, barefoot || footwear == CampusFootwearMode.SocksOnly ? 0 : null)
            {
                SkirtBranch = skirtBranch,
                CampusBarefoot = barefoot
            };
        }
    }

    internal readonly record struct ConversationClothing(ClothingPreviewState State, CampusFootwearMode Footwear, bool? HideSkirt, int? SkirtBranch = null)
    {
        internal EncounterOutfit Resolve(WardrobeOutfit wardrobe)
        {
            var outfit = EncounterOutfit.ForCampus(State, Footwear, wardrobe, SkirtBranch);

            return outfit with
            {
                HideSkirt = HideSkirt ?? outfit.HideSkirt
            };
        }
    }
}