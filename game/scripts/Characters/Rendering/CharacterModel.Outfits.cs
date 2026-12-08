using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Characters.Rendering.Mmd;
using AAReborn.Content.Original;
using AAReborn.Formats.Original.Models;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Characters.Rendering;

internal static partial class CharacterModel
{
    internal sealed partial class EditorOutfitMeshes : Node3D
    {
        internal static string NodeName(int outfitIndex)
        {
            return $"Outfit{outfitIndex + 1}";
        }
    }

    private readonly record struct OutfitSource(int Index, WardrobeOutfit Outfit, XxModel Body, XxModel? Skirt);
    private sealed record OutfitBuildContext
    {
        public required EncounterClothing.Target Target { get; init; }
        public List<MmdSkirtCloth>? DanceSkirts { get; init; }
        public BpsModel? DanceBody { get; init; }
        public required CharacterPhysics? Physics { get; init; }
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
        public required bool EditWardrobe { get; init; }
        public required CardModelOverrides? Overrides { get; init; }
        public byte[]? CardFields { get; set; }
        public PreparedEncounterModels? Prepared { get; set; }
    }

    private sealed class OutfitGeometry(int index, WardrobeOutfit outfit, Appearance colors)
    {
        public int Index { get; } = index;
        public WardrobeOutfit Outfit { get; set; } = outfit;
        public OutfitGarments StyleGarments { get; set; }
        public Appearance Colors { get; } = colors;
        internal CreatorModelTargets? BodyRuleTargets { get; set; }
        public EditableLegs? VisibleLegs { get; set; }
        public Dictionary<LegChoice, EditableLegs>? LegChoices { get; set; }
        public Action<bool>? SelectLegs { get; set; }
        public Action? SelectSkirt { get; set; }
        public Action? LiftSkirt { get; set; }
        public Action<int>? SelectAccessory { get; set; }
        public bool AnimateSkirt { get; set; }
        public bool HasSkirt { get; set; }
        public Func<EncounterClothing.Target, EncounterClothing.Footwear, EncounterClothing.Garment>? BuildLegs { get; set; }
        public Func<EncounterClothing.Target, int, EncounterClothing.Garment>? BuildSkirt { get; set; }

        public void RefreshPart(int part)
        {
            Colors.RefreshPart(Outfit, part);
            VisibleLegs?.Colors.RefreshPart(Outfit, part);
        }

        public void RefreshVisibility()
        {
            Colors.RefreshMeshVisibility();
            VisibleLegs?.Colors.RefreshMeshVisibility();
        }

        public bool RefreshEntry(AdditionalOutfit entry, bool outdoor)
        {
            var previous = Outfit;
            var garments = entry.Garments ?? StyleGarments;
            if (previous.Garments == garments && previous.Palette == entry.Palette)
                return false;

            Outfit = previous with { Garments = garments, Palette = entry.Palette };
            bool legwearChanged = previous.Socks != garments.Socks || (outdoor ? previous.OutdoorShoes != garments.OutdoorShoes : previous.IndoorShoes != garments.IndoorShoes);
            if (legwearChanged)
                SelectLegs?.Invoke(outdoor);
            if (previous.SkirtLength != garments.SkirtLength)
                SelectSkirt?.Invoke();
            if (previous.Palette != entry.Palette)
                for (int part = 0; part < entry.Palette.Length; part++)
                    if (previous.Palette[part] != entry.Palette[part])
                        RefreshPart(part);

            return legwearChanged;
        }
    }

    private readonly record struct LegChoice(int Socks, int Shoes, bool Outdoor);
    private sealed record EditableLegs(Appearance Colors, List<MeshInstance3D> Meshes);

    private static OutfitGeometry BuildOutfitGeometry(OutfitBuildContext context, OutfitSource layer, Appearance bodyColors, List<CharacterMeshPart> meshParts)
    {
        var result = new OutfitGeometry(layer.Index, layer.Outfit, bodyColors) { HasSkirt = layer.Skirt is not null };
        var bodyModel = layer.Body;
        var bodyParts = CharacterMeshVisibility.Describe(bodyModel, layer.Index);
        var legParts = CharacterMeshVisibility.Describe(context.Legs, layer.Index);
        var skirtParts = layer.Skirt is null || !context.Encounter && bodyColors.DisplayOutfit?.HideSkirt == true ? null : CharacterMeshVisibility.Describe(layer.Skirt, layer.Index);
        meshParts.AddRange(bodyParts);
        meshParts.AddRange(legParts);
        if (skirtParts is not null)
            meshParts.AddRange(skirtParts);

        var garmentTarget = context.Target.ForOutfit(layer.Index);
        bodyColors.RuleTargets?.Add(result.BodyRuleTargets = CreatorModelTargets.Defer(bodyModel, garmentTarget.Rig));
        if (layer.Skirt is { } skirtModel)
            bodyColors.RuleTargets?.Add(CreatorModelTargets.Defer(skirtModel, garmentTarget.Rig));

        if (bodyColors.KeepHiddenMeshes)
        {
            var meshes = new EditorOutfitMeshes { Name = EditorOutfitMeshes.NodeName(layer.Index) };
            garmentTarget.Model.AddChild(meshes);
            garmentTarget = garmentTarget with { Model = meshes };
        }
        // Stock banks have explicit alternate-mesh selections. Custom banks are complete
        // outfit variants: their drawable meshes need not use stock frame or material names.
        // Native draw traversal (60CA00) likewise uses visibility flags, not a name whitelist.
        // The native male initializer also hides the table's accessory subtree.
        // A mod may add meshes below it that are not in the stock name whitelist.
        var preparedMaleConversation = context.Male && !context.Encounter && context.Conversation && !context.EditWardrobe && layer.Outfit.Style != 3 && context.BodyVariant != 0;
        var conversationAccessoryFrames = preparedMaleConversation ? new HashSet<string>(StringComparer.Ordinal) : null;
        HashSet<string> hiddenPreviewFrames;
        if (!context.Encounter)
        {
            var hideAccessory = !context.Male || (bodyColors.Style != 3 && context.BodyVariant != 0);
            // DEVIATION: original AA2Edit hides the skin cover when editing the mosaic texture (0x504AD0); now the naked preview hides it too. Reason: the overlapping skin covers the mosaic in Forward+.
            var showStockFemaleMosaic = !context.Male && bodyColors.Style == NakedFemaleOutfitSlot && HasStockFemaleMosaic(bodyModel);
            var hiddenBranches = OriginalBodyVisibility.HiddenFrames(context.Male, hideAccessory, showStockFemaleMosaic);
            hiddenPreviewFrames = CharacterBodyVisibility.HiddenPreviewFrames(bodyModel.Root, hiddenBranches, conversationAccessoryFrames);
        }
        else
        {
            hiddenPreviewFrames = [];
        }

        // 50EFD0 binds row 2 to cache slot 5. 50D2F0 also unhides
        // S00_O_dan01 directly when applying conversation clip 50.
        const string conversationAccessoryOverlayName = "S00_O_dan01";
        var conversationAccessoryOverlay = preparedMaleConversation
            ? Frames(bodyModel.Root).FirstOrDefault(static frame => frame.Name == conversationAccessoryOverlayName)
            : null;
        // Stock selections override authored visibility; custom body meshes retain it.
        if (bodyColors.Style > (context.Male ? LastMaleStockOutfit : LastFemaleStockOutfit))
            foreach (var frame in Frames(bodyModel.Root))
                if (frame.Hidden)
                    hiddenPreviewFrames.Add(frame.Name);

        var bloodFramesInBody = context.Encounter && !context.Male ? CharacterBodyVisibility.BloodFrames(bodyModel.Root) : [];
        var accessoryFrame = context.Prefix + "_O_dan00";

        var isBodyFrameVisible = ModelVisibility(bodyModel, StockBodyVisible, ReplacementBodyVisible);
        var bodyMeshes = preparedMaleConversation ? new List<MeshInstance3D>() : null;
        IReadOnlySet<string>? hiddenBodyMaterials = !context.Encounter ? OriginalBodyVisibility.TransparentMaterials(context.Male) : null;
        AddMeshes(garmentTarget.Model, bodyModel, bodyModel.Root, Transform3D.Identity, bodyColors, BodyVisible, context.Rig,
            skinRig: garmentTarget.Rig, created: bodyMeshes, hiddenMaterials: hiddenBodyMaterials, editableMeshes: bodyParts, skinRigidFrames: context.DanceSkirts is not null || bodyColors.KeepHiddenMeshes || layer.Index > 0, preparedMeshes: context.Prepared?.Meshes(bodyModel));
        var conversationAccessoryMeshes = bodyMeshes?.Where(mesh => IsConversationAccessory(mesh.GetMeta(CreatorSourceFrameMetadata).AsString())).ToArray();
        if (conversationAccessoryMeshes is { Length: > 0 })
        {
            if (conversationAccessoryOverlay is { } overlay && !conversationAccessoryFrames!.Contains(overlay.Name))
                foreach (var mesh in conversationAccessoryMeshes.Where(mesh => mesh.GetMeta(CreatorSourceFrameMetadata).AsString() == overlay.Name))
                    mesh.Visible = CharacterMeshVisibility.Visible(mesh, !overlay.Hidden);
            SelectConversationAccessory(context.InitialClip);
            result.SelectAccessory = SelectConversationAccessory;
        }

        SkirtFrames? skirtBranches = null;
        BpsModel? skirtCarrier = null;
        bool skirtCarrierRead = false;
        if (context.Encounter)
        {
            result.BuildLegs = BuildEncounterLegs;
            if (layer.Skirt is not null)
                result.BuildSkirt = BuildEncounterSkirt;
        }
        else if (context.EditWardrobe)
        {
            result.LegChoices = [];
            result.SelectLegs = SelectLegs;
            SelectLegs(context.Outdoor);
        }
        else
        {
            var display = bodyColors.DisplayOutfit;
            var socks = display?.Socks ?? layer.Outfit.Socks;
            var shoes = display?.Shoes ?? (context.Outdoor ? layer.Outfit.OutdoorShoes : layer.Outfit.IndoorShoes);
            AddLegs(garmentTarget, new(socks, shoes, context.Outdoor), bodyColors, null);
        }
        if (!context.Encounter && layer.Skirt is { } skirt && bodyColors.DisplayOutfit?.HideSkirt != true)
        {
            var skirtFrames = GetSkirtFrames(skirt.Root);
            var branches = skirtFrames.ByLength;
            var skirtLengthIndex = bodyColors.DisplayOutfit?.LiftSkirt == true ? MaximumSkirtLength : Math.Clamp(bodyColors.DisplayOutfit?.SkirtBranch ?? result.Outfit.SkirtLength, 0, MaximumSkirtLength);
            var selectedBranch = branches[skirtLengthIndex];
            var skirtVisibility = ModelVisibility(skirt, SelectedSkirtFrame, SelectedReplacement);
            var conversationSkirt = !context.EditWardrobe && context.Conversation && branches[MaximumSkirtLength].Count > 0;
            var buildVisibility = skirtVisibility;
            if (context.EditWardrobe)
                buildVisibility = ModelVisibility(skirt, EditableSkirtFrame);
            else if (conversationSkirt)
                buildVisibility = ModelVisibility(skirt, ConversationSkirtFrame);

            var meshes = new List<MeshInstance3D>();
            AddMeshes(garmentTarget.Model, skirt, skirt.Root, Transform3D.Identity, bodyColors, buildVisibility, context.Rig,
                skinRig: garmentTarget.Rig, created: meshes, editableMeshes: skirtParts, skinRigidFrames: context.DanceSkirts is not null || bodyColors.KeepHiddenMeshes || layer.Index > 0, preparedMeshes: context.Prepared?.Meshes(skirt));
            if (meshes.Count > 0)
            {
                if (context.DanceSkirts is { } skirts)
                {
                    if (context.DanceBody is { } body && ReadSkirtPhysics() is { } carrier && MmdSkirtCloth.Create(garmentTarget.Rig, meshes, carrier, body) is { } cloth)
                    {
                        garmentTarget.Model.AddChild(cloth);
                        skirts.Add(cloth);
                    }
                }
                else
                {
                    context.Physics?.AddAccessoryCarrier(garmentTarget.Rig, ReadSkirtPhysics(), true, true);
                }

                result.AnimateSkirt = context.Conversation;

                if (context.EditWardrobe)
                {
                    result.SelectSkirt = SelectWardrobeSkirt;
                    SelectWardrobeSkirt();
                }
                else if (conversationSkirt)
                {
                    SelectSkirtBranch(skirtLengthIndex);
                    result.LiftSkirt = () => SelectSkirtBranch(MaximumSkirtLength);
                }
            }

            bool SelectedSkirtFrame(string name)
            {
                return skirtFrames.VisibleAtLength(name, selectedBranch);
            }

            bool EditableSkirtFrame(string name)
            {
                return skirtFrames.LengthControlled.Contains(name) || skirtFrames.Shared.Contains(name);
            }

            bool ConversationSkirtFrame(string name)
            {
                return SelectedSkirtFrame(name) || branches[MaximumSkirtLength].Contains(name);
            }

            bool SelectedReplacement(string name)
            {
                return !skirtFrames.LengthControlled.Contains(name) || selectedBranch.Contains(name);
            }

            void SelectWardrobeSkirt()
            {
                SelectSkirtBranch(Math.Min(result.Outfit.SkirtLength, (byte)MaximumSkirtLength));
            }

            void SelectSkirtBranch(int branch)
            {
                selectedBranch = (uint)branch < branches.Length ? branches[branch] : [];
                foreach (var mesh in meshes)
                {
                    var original = skirtVisibility(mesh.GetMeta(CreatorSourceFrameMetadata).AsString());
                    bodyColors.SetOriginalMeshVisibility(mesh, original);
                    mesh.Visible = CharacterMeshVisibility.Visible(mesh, original);
                }
            }
        }

        return result;

        void SelectLegs(bool outdoor)
        {
            var selectedOutfit = result.Outfit;
            bodyColors.RefreshFootwearMaterials(selectedOutfit);
            var legSelectionKey = new LegChoice(bodyColors.DisplayOutfit?.Socks ?? selectedOutfit.Socks, bodyColors.DisplayOutfit?.Shoes ?? (outdoor ? selectedOutfit.OutdoorShoes : selectedOutfit.IndoorShoes), outdoor);
            // 5415C0 leaves the previous branch visible for an unsupported combination.
            if (result.VisibleLegs is not null && context.LegSelection.Frames(legSelectionKey.Socks, legSelectionKey.Shoes) is null)
                return;

            if (!result.LegChoices!.TryGetValue(legSelectionKey, out var choice))
            {
                choice = new(new Appearance(context.CardFields, selectedOutfit, context.Male, context.Height, bodyColors.Style, context.Overrides, outdoor, true)
                {
                    SharedSkin = bodyColors.SharedSkin ?? bodyColors,
                    UseCase = bodyColors.UseCase,
                    MosaicAnimation = bodyColors.MosaicAnimation,
                    KeepHiddenMeshes = bodyColors.KeepHiddenMeshes
                }, []);
                choice.Colors.SkinLiquid = bodyColors.SkinLiquid;
                AddLegs(garmentTarget, legSelectionKey, choice.Colors, choice.Meshes);
                result.LegChoices.Add(legSelectionKey, choice);
            }

            if (ReferenceEquals(choice, result.VisibleLegs))
                return;

            if (result.VisibleLegs is { } previousLegChoice)
                foreach (var mesh in previousLegChoice.Meshes)
                    mesh.Hide();

            for (int part = 0; part < WardrobeOutfit.PaletteColorCount; part++)
                choice.Colors.RefreshPart(selectedOutfit, part);

            if (choice.Colors.KeepHiddenMeshes)
                choice.Colors.RefreshMeshVisibility();
            else
                foreach (var mesh in choice.Meshes)
                    mesh.Visible = CharacterMeshVisibility.Visible(mesh, true);

            result.VisibleLegs = choice;
        }

        EncounterClothing.Garment BuildEncounterLegs(EncounterClothing.Target target, EncounterClothing.Footwear selection)
        {
            var meshes = new List<MeshInstance3D>();
            AddLegs(target, new(selection.ResolveSocks(result.Outfit.Socks), selection.Shoes ?? (context.Outdoor ? result.Outfit.OutdoorShoes : result.Outfit.IndoorShoes), context.Outdoor), bodyColors, meshes);

            return new(meshes.ToArray());
        }

        EncounterClothing.Garment BuildEncounterSkirt(EncounterClothing.Target target, int branch)
        {
            var skirtModel = layer.Skirt!;
            var skirtFrames = skirtBranches ??= GetSkirtFrames(skirtModel.Root);
            var selected = skirtFrames.ByLength[branch < 0 ? Math.Min(result.Outfit.SkirtLength, (byte)MaximumSkirtLength) : branch];
            var meshes = new List<MeshInstance3D>();
            AddMeshes(target.Model, skirtModel, skirtModel.Root, Transform3D.Identity, bodyColors, ModelVisibility(skirtModel, SelectedSkirtFrame, SelectedReplacement), context.Rig, skinRig: target.Rig, created: meshes, editableMeshes: skirtParts, skinRigidFrames: layer.Index > 0, preparedMeshes: context.Prepared?.Meshes(skirtModel));
            if (meshes.Count == 0)
                return new([]);

            if (!skirtCarrierRead)
            {
                skirtCarrier = ReadSkirtPhysics();
                skirtCarrierRead = true;
            }

            return new(meshes.ToArray(), skirtCarrier is null ? [] : [new(layer.Index, skirtCarrier)]);

            bool SelectedSkirtFrame(string name)
            {
                return skirtFrames.VisibleAtLength(name, selected);
            }

            bool SelectedReplacement(string name)
            {
                return !skirtFrames.LengthControlled.Contains(name) || selected.Contains(name);
            }
        }

        void AddLegs(EncounterClothing.Target target, LegChoice choice, Appearance legColors, List<MeshInstance3D>? meshes)
        {
            var names = context.LegSelection.Frames(choice.Socks, choice.Shoes) ?? context.LegSelection.Frames(0, 0);

            var legVisibility = ModelVisibility(context.Legs, IsSelected, ShowReplacement);
            AddMeshes(target.Model, context.Legs, context.Legs.Root, Transform3D.Identity, legColors, legVisibility, context.Rig, skinRig: target.Rig, created: meshes, editableMeshes: legParts, skinRigidFrames: context.DanceSkirts is not null || bodyColors.KeepHiddenMeshes || layer.Index > 0, preparedMeshes: context.Prepared?.Meshes(context.Legs));

            bool IsSelected(string name)
            {
                return names?.Contains(name) == true;
            }

            bool ShowReplacement(string name)
            {
                return IsSelected(name) || !context.LegSelection.Controls(name);
            }
        }

        void SelectConversationAccessory(int clip)
        {
            if (conversationAccessoryMeshes is null)
                return;

            var visible = clip == ShowThatConversationClip;
            foreach (var mesh in conversationAccessoryMeshes)
                if (visible || conversationAccessoryFrames!.Contains(mesh.GetMeta(CreatorSourceFrameMetadata).AsString()))
                    mesh.Visible = CharacterMeshVisibility.Visible(mesh, visible);
        }

        bool StockBodyVisible(string name)
        {
            return IsBodyFrameEnabled(name) && ClothingFrame(name, context.Prefix, context.Male, bodyColors.Style, context.BodyVariant, context.Encounter);
        }

        bool ReplacementBodyVisible(string name)
        {
            return IsBodyFrameEnabled(name) && name != accessoryFrame && (context.Encounter || name != WornCondomFrame);
        }

        bool BodyVisible(string name)
        {
            return (bodyColors.IncludeStrapOn && name == StrapOnFrame) || IsConversationAccessory(name) || isBodyFrameVisible(name);
        }

        bool IsConversationAccessory(string name)
        {
            return conversationAccessoryFrames?.Contains(name) == true || conversationAccessoryOverlay?.Name == name;
        }

        bool IsBodyFrameEnabled(string name)
        {
            return !hiddenPreviewFrames.Contains(name) && !bloodFramesInBody.Contains(name);
        }

        BpsModel? ReadSkirtPhysics()
        {
            var name = FormattableString.Invariant($"A02_{bodyColors.Style:D2}_00_01.bps");
            return ReadPhysics(bodyColors.Style == 0 ? Maker : Clothing, name, "jg2p01_", context.Overrides);
        }
    }
}
