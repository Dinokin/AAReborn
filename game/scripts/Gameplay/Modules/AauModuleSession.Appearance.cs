using System.Runtime.CompilerServices;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Formats.AA2U;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Gameplay.Modules;

internal sealed record AauAppearanceWardrobeChange(ClothingPreviewState? Clothing = null, int? Skirt = null);

internal sealed partial class AauModuleSession
{
    private const int NoSkirt = -1;
    private const int LastSkirtBranch = 2;
    private const int ClothingStateCount = (int)ClothingPreviewState.ReducedUnderwear + 1;
    private static readonly ConditionalWeakTable<byte[], IReadOnlyList<AauCardStyle>> CardStyles = new();
    private readonly List<HighDetailAppearance> _highDetailAppearance = [];
    internal bool GustEnabled { get; private set; }

    private sealed class HighDetailAppearance(int seat, Guid character)
    {
        internal int Seat { get; } = seat;
        internal Guid Character { get; } = character;
        internal int Views { get; set; } = 1;
        internal bool DeferredStyle { get; set; }
        internal AauAppearanceWardrobeChange? Wardrobe { get; set; }
    }

    static partial void AddAppearanceOperations(Operations operations)
    {
        operations.Action(AauActionOpcode.SwitchCardStyle, static (invocation, operands) => invocation.Session.SwitchStyle(operands[0].Integer, operands[1].Integer));
        operations.Action(AauActionOpcode.SetClothingState, static (invocation, operands) => invocation.Session.SetClothing(operands[0].Integer, operands[1].Integer, invocation.Signal));
        operations.Action(AauActionOpcode.SetSkirtState, static (invocation, operands) => invocation.Session.SetSkirt(operands[0].Integer, operands[1].Integer));
        operations.Action(AauActionOpcode.SetCum, static (invocation, operands) => invocation.Session.SetFaceVisibility(operands, ModuleFacePart.MouthLiquid));
        operations.Action(AauActionOpcode.SetTears, static (invocation, operands) => invocation.Session.SetFaceVisibility(operands, ModuleFacePart.Tears));
        operations.Action(AauActionOpcode.SetHighlight, static (invocation, operands) => invocation.Session.SetFaceVisibility(operands, ModuleFacePart.Highlights));
        operations.Action(AauActionOpcode.SetGlasses, static (invocation, operands) => invocation.Session.SetFaceVisibility(operands, ModuleFacePart.Glasses));
        operations.Action(AauActionOpcode.SetDecals, static (invocation, operands) => invocation.Session.SetDecals(operands));
        operations.Action(AauActionOpcode.SetGustOfWind, static (invocation, operands) => invocation.Session.SetGust(invocation.Signal.Id, operands[0].Boolean));
        operations.Expression(AauIntegerOpcode.GetCurrentSyle, static (invocation, operands) => new(invocation.Session.CurrentStyle(operands[0].Integer)));
        operations.Expression(AauIntegerOpcode.GetStyle, static (invocation, operands) => new(invocation.Session.FindStyle(operands[0].Integer, operands[1].String)));
        operations.Expression(AauIntegerOpcode.GetCurrentClothes, static (invocation, operands) => new(invocation.Session.CurrentOutfit(operands[0].Integer)));
        operations.Expression(AauIntegerOpcode.GetSkirtState, static (invocation, operands) => new(invocation.Session.CurrentSkirt(operands[0].Integer) ?? NoSkirt));
        operations.Expression(AauBooleanOpcode.GetCum, static (invocation, operands) => new(invocation.Session.FaceVisible(operands[0].Integer, ModuleFacePart.MouthLiquid)));
        operations.Expression(AauBooleanOpcode.GetTears, static (invocation, operands) => new(invocation.Session.FaceVisible(operands[0].Integer, ModuleFacePart.Tears)));
        operations.Expression(AauBooleanOpcode.GetHighlight, static (invocation, operands) => new(invocation.Session.FaceVisible(operands[0].Integer, ModuleFacePart.Highlights)));
        operations.Expression(AauBooleanOpcode.GetGlasses, static (invocation, operands) => new(invocation.Session.FaceVisible(operands[0].Integer, ModuleFacePart.Glasses)));
        operations.Expression(AauIntegerOpcode.GetDecals, static (invocation, operands) => new(invocation.Session.Decals(operands)));
    }

    partial void RestoreAppearance(int seat, int style)
    {
        if (_game.ModuleMemberAt(seat) is not { } member)
            return;

        member.SetAauAppearance(null);
        member.ModuleVisuals.ResetOverrides();
        if (style != 0 && !SelectStyle(member, style))
            _members[seat].Style = 0;
    }

    internal void BeginHighDetailAppearance(int seat)
    {
        if (_game.ModuleMemberAt(seat) is not { } member)
            return;

        var current = HighDetailAt(seat);
        if (current?.Character == member.CharacterId)
        {
            current.Views++;
            return;
        }

        if (current is not null)
            _highDetailAppearance.Remove(current);

        _highDetailAppearance.Add(new(seat, member.CharacterId));
    }

    internal void EndHighDetailAppearance(int seat)
    {
        if (HighDetailAt(seat) is not { } current || --current.Views > 0)
            return;

        _highDetailAppearance.Remove(current);
        if (_highDetailAppearance.Count == 0)
            GustEnabled = false;

        if (current.DeferredStyle && _game.ModuleMemberAt(seat)?.CharacterId == current.Character)
            _game.Social.SchoolDay?.RefreshAppearance(seat);
    }

    internal int HighDetailConversationSeat(int slot)
    {
        return (uint)slot < _highDetailAppearance.Count ? _highDetailAppearance[slot].Seat : -1;
    }

    internal AauAppearanceWardrobeChange? TakeHighDetailWardrobe(int seat, Guid? character = null)
    {
        if (HighDetailAt(seat) is not { Wardrobe: { } changed } appearance ||
            character.HasValue && character.Value != appearance.Character || _game.ModuleMemberAt(seat)?.CharacterId != appearance.Character)
            return null;

        appearance.Wardrobe = null;

        return changed;
    }

    private HighDetailAppearance? HighDetailAt(int seat)
    {
        foreach (var appearance in _highDetailAppearance)
            if (appearance.Seat == seat)
                return appearance;

        return null;
    }

    private void SwitchStyle(int seat, int index)
    {
        if (_game.ModuleMemberAt(seat) is not { } member || !_members.TryGetValue(seat, out var state))
            return;

        var previous = member.ActiveAauAppearance;
        if (!SelectStyle(member, index))
            return;

        state.Style = index;
        if (HighDetailAt(seat) is { } presented && presented.Character == member.CharacterId)
        {
            _game.Social.SchoolDay?.DeferStyle(seat, previous);
            presented.DeferredStyle = true;
        }
        else
        {
            _game.Social.SchoolDay?.RefreshAppearance(seat);
        }
    }

    private static bool SelectStyle(RosterMember member, int index)
    {
        if (member.NativeCard is not { } card)
            return false;

        var styles = Styles(member);
        if ((uint)index >= styles.Count)
            return false;

        try
        {
            var style = styles[index];
            byte[] presentation = style.ProjectNative(card);
            // DEVIATION: original copies the style into live native character data; now keep a separate presentation card. Reason: save the canonical card and authored styles intact.
            member.SetAauAppearance(new(index, presentation, InheritsNativeFields: style.NativeData.Length == 0));

            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private int CurrentStyle(int seat)
    {
        return _members.GetValueOrDefault(seat)?.Style ?? 0;
    }

    private int FindStyle(int seat, string name)
    {
        if (_game.ModuleMemberAt(seat) is not { } member)
            return 0;

        var styles = Styles(member);
        for (int index = 0; index < styles.Count; index++)
            if (styles[index].Name == name)
                return index;

        return 0;
    }

    private static IReadOnlyList<AauCardStyle> Styles(RosterMember member)
    {
        return (member.ImportedCardData ?? member.NativeCard) is { } card ? CardStyles.GetValue(card, AauCardMetadata.ReadStyles) : [];
    }

    private int CurrentOutfit(int seat)
    {
        if (_game.ModuleMemberAt(seat) is null)
            return -1;

        return _game.Social.SchoolDay?.Outfit(seat) ?? (int)WardrobeSlot.Uniform;
    }

    private void SetClothing(int seat, int clothing, AauTriggerEvent signal)
    {
        int state = clothing % ClothingStateCount;
        if (_game.ModuleMemberAt(seat) is null || state < 0)
            return;

        if (signal.Context is AauHighDetailContext initializing && initializing.Seat == seat)
        {
            initializing.Clothing = state;
        }
        else
        {
            var clothingState = (ClothingPreviewState)state;
            if (_game.Social.SchoolDay is { } schoolDay && schoolDay.HasStudent(seat))
                schoolDay.SetClothingState(seat, clothingState, fromModule: true);

            if (HighDetailAt(seat) is { } appearance)
                appearance.Wardrobe = new(clothingState);
        }
    }

    private void SetSkirt(int seat, int branch)
    {
        if (CurrentSkirt(seat) is null)
            return;

        int effectiveBranch = (uint)branch <= LastSkirtBranch ? branch : NoSkirt;
        _game.Social.SchoolDay!.SetSkirtState(seat, effectiveBranch);
        if (HighDetailAt(seat) is { } appearance)
            appearance.Wardrobe = (appearance.Wardrobe ?? new()) with { Skirt = effectiveBranch };
    }

    private int? CurrentSkirt(int seat)
    {
        if (_game.ModuleMemberAt(seat) is not { ModelGender: 1 } member || _game.Social.SchoolDay is not { } schoolDay || !schoolDay.HasStudent(seat))
            return null;

        var appearance = schoolDay.Appearance(seat);
        if (appearance.Clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear or ClothingPreviewState.ReducedUnderwear)
            return null;

        var outfit = appearance.ReadOutfit(member);
        if (outfit.Style is not (0 or 3) && (outfit.Style < 4 || outfit.SkirtFlag == 0))
            return null;

        return appearance.Skirt ?? Math.Min((int)outfit.SkirtLength, LastSkirtBranch);
    }

    private void SetFaceVisibility(AauValue[] operands, ModuleFacePart part)
    {
        if (_game.ModuleMemberAt(operands[0].Integer) is { } member && (part != ModuleFacePart.MouthLiquid || member.ModelGender == 1))
            member.ModuleVisuals.Show(part, operands[1].Boolean);
    }

    private bool FaceVisible(int seat, ModuleFacePart part)
    {
        if (_game.ModuleMemberAt(seat) is not { } member)
            return false;

        if (part == ModuleFacePart.Glasses)
            return member.ModelCard is { } card && RosterCard.NativeFields(card)[OriginalCardFields.Glasses] != 0 && member.ModuleVisuals.Override(part) != false;

        return member.ModuleVisuals.Shown(part);
    }

    private void SetDecals(AauValue[] operands)
    {
        if (HighDetailAt(operands[0].Integer) is null || _game.ModuleMemberAt(operands[0].Integer) is not { } member ||
            (uint)operands[1].Integer > (int)CharacterLiquidRegion.Head || (uint)operands[2].Integer > 3)
            return;

        var region = (CharacterLiquidRegion)operands[1].Integer;
        byte tier = (byte)operands[2].Integer;
        member.ModuleVisuals.Decals.SetTier(region, tier);
        member.ModuleVisuals.ActiveDecals?.SetTier(region, tier);
    }

    private int Decals(AauValue[] operands)
    {
        if (HighDetailAt(operands[0].Integer) is null || _game.ModuleMemberAt(operands[0].Integer) is not { } member || (uint)operands[1].Integer > (int)CharacterLiquidRegion.Head)
            return -1;

        return (member.ModuleVisuals.ActiveDecals ?? member.ModuleVisuals.Decals)[(CharacterLiquidRegion)operands[1].Integer];
    }

    private void SetGust(AauEventId eventId, bool enabled)
    {
        if (eventId is AauEventId.HighDetailInitializing or AauEventId.PlayerConversationLine or AauEventId.PlayerConversationState)
            GustEnabled = enabled;
    }
}
