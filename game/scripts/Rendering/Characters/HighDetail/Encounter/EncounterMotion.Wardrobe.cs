using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Encounters;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal sealed partial class EncounterMotion
{
    private const int UnderwearControlExcludedStyle = 5;
    private const int BodyRoleDisplayModeCount = (int)BodyRoleDisplayMode.Hidden + 1;
    private const int FootwearModeCount = (int)FootwearMode.RestoreSocks + 1;
    private const int OuterwearModeCount = (int)OuterwearMode.SecondUnderwear + 1;
    private BodyRoleDisplayMode _bodyRoleDisplayMode;
    private bool _outsideFinish;

    internal bool Protection { get; private set; }
    internal bool TranslucentBody => _bodyRoleDisplayMode == BodyRoleDisplayMode.Translucent;

    internal void PreloadOutfit(bool initiator)
    {
        (initiator ? _initiator : _recipient).PreloadOutfit();
    }

    internal void PreloadWardrobe()
    {
        _feminineRole.PreloadOutfit(_style is null);

        if (IsWardrobeControlVisible(EncounterWardrobeControl.PartnerOutfit))
            BodyRole.PreloadOutfit(_style is null);
        else
            BodyRole.CancelPreparation();
    }

    internal void CancelWardrobe()
    {
        _initiator.CancelPreparation();
        _recipient.CancelPreparation();
    }

    internal bool IsWardrobeControlVisible(EncounterWardrobeControl wardrobeControl)
    {
        // 47F9A0 keeps visibility separate from enabled state. The selected female
        // role may change in a same-gender pair, so query it after each role swap.
        bool female = _feminineRole.Member.Gender == 1;

        // DEVIATION: original 47F9A0 limits dress controls by pair and gender; now male pairs can use display and outfit controls. Reason: each actor needs a working clothing control.
        bool visible = wardrobeControl switch
        {
            EncounterWardrobeControl.MaleDisplay => BodyRole.Member.Gender == 0,
            EncounterWardrobeControl.Skirt => female && _feminineRole.HasSkirt,
            EncounterWardrobeControl.Shoes => female,
            EncounterWardrobeControl.Underwear => female,
            EncounterWardrobeControl.Outfit => true,
            // DEVIATION: original uses role swap to retarget Outfit; now female pairs also have a mirrored Outfit button. Reason: direct access to both outfits.
            EncounterWardrobeControl.PartnerOutfit => female && BodyRole.Member.Gender == 1,
            _ => throw new ArgumentOutOfRangeException(nameof(wardrobeControl), wardrobeControl, null)
        };

        if (wardrobeControl == EncounterWardrobeControl.Underwear)
        {
            int roleBit = _feminineRole == _primary ? PrimaryRoleFlag : SecondaryRoleFlag;
            // 47F9A0 clears visibility byte ESP+37 here, not the enabled array
            // beginning at ESP+3C. Available clothing controls remain enabled.
            visible = visible && _feminineRole.Outfit.BodyVariant != (int)ClothingPreviewState.Naked && _feminineRole.WardrobeStyle != UnderwearControlExcludedStyle && ((_style?.HalfDressRoleMask ?? 0) & roleBit) == 0;
        }

        return visible;
    }

    internal WardrobeRequest CaptureWardrobe(EncounterWardrobeControl control)
    {
        Role target = control switch
        {
            EncounterWardrobeControl.PartnerOutfit or EncounterWardrobeControl.MaleDisplay => BodyRole,
            EncounterWardrobeControl.Outfit or EncounterWardrobeControl.Skirt or EncounterWardrobeControl.Shoes or EncounterWardrobeControl.Underwear => _feminineRole,
            _ => throw new ArgumentOutOfRangeException(nameof(control))
        };

        return new WardrobeRequest(target == _initiator, control);
    }

    internal bool TryChangeWardrobe(WardrobeRequest request)
    {
        Role role = request.Initiator ? _initiator : _recipient;

        if (role.WaitingForBody)
            return false;

        CharacterModel.EncounterOutfit outfit = role.Outfit;
        BodyRoleDisplayMode? display = null;
        Role.OutfitStep? step = null;

        switch (request.Control)
        {
            case null:
                if (request.Module.Clothing is { } clothing)
                    outfit = outfit with
                    {
                        BodyVariant = (int)clothing,
                        HideSkirt = clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear or ClothingPreviewState.ReducedUnderwear,
                        SkirtBranch = null
                    };

                if (request.Module.Skirt is { } skirt)
                    outfit = outfit with
                    {
                        SkirtBranch = skirt,
                        HideSkirt = skirt < 0,
                        LiftSkirt = false
                    };

                break;
            case EncounterWardrobeControl.MaleDisplay:
                // 0x47EB50 cycles dressed, bare, translucent and hidden.
                display = (BodyRoleDisplayMode)(((int)_bodyRoleDisplayMode + 1) % BodyRoleDisplayModeCount);

                if (display != BodyRoleDisplayMode.Hidden)
                    outfit = outfit with
                    {
                        BodyVariant = display == BodyRoleDisplayMode.Dressed ? (int)ClothingPreviewState.Dressed : (int)ClothingPreviewState.Naked,
                        CampusBarefoot = false,
                        Socks = display == BodyRoleDisplayMode.Dressed ? null : 0,
                        Shoes = display == BodyRoleDisplayMode.Dressed ? null : 0
                    };

                break;
            case EncounterWardrobeControl.Skirt:
                outfit = outfit with
                {
                    HideSkirt = !outfit.HideSkirt
                };

                break;
            case EncounterWardrobeControl.Shoes:
                PrepareWardrobeFrame();
                role.CycleFootwear();

                return true;
            case EncounterWardrobeControl.Underwear:
                outfit = outfit with
                {
                    BodyVariant = (ClothingPreviewState)outfit.BodyVariant switch
                    {
                        ClothingPreviewState.Dressed => (int)ClothingPreviewState.PartlyUndressed,
                        ClothingPreviewState.PartlyUndressed => (int)ClothingPreviewState.Dressed,
                        ClothingPreviewState.Underwear => (int)ClothingPreviewState.ReducedUnderwear,
                        ClothingPreviewState.ReducedUnderwear => (int)ClothingPreviewState.Underwear,
                        ClothingPreviewState.Naked => (int)ClothingPreviewState.Naked,
                        _ => throw new ArgumentOutOfRangeException(nameof(outfit))
                    }
                };

                break;
            case EncounterWardrobeControl.Outfit:
            case EncounterWardrobeControl.PartnerOutfit:
                step = role.NextOutfit();
                outfit = step.Value.Outfit;

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request));
        }

        if (request.Control is null && role.Outfit == outfit)
            return true;

        if (!role.PrepareBody(outfit))
            return false;

        PrepareWardrobeFrame();
        bool keepsBodyVariant = role.Outfit.BodyVariant == outfit.BodyVariant;

        if (step is { } next)
            role.CycleOutfit(next);
        else
            role.ChangeOutfit(outfit);

        if (display is { } nextDisplay)
        {
            if (nextDisplay != BodyRoleDisplayMode.Hidden && keepsBodyVariant)
                role.ResetLighting();

            _bodyRoleDisplayMode = nextDisplay;
            ApplyBodyRoleDisplay();
        }
        else if (request.Control is null && role == BodyRole)
        {
            ApplyBodyRoleDisplay();
        }

        return true;
    }

    internal void ApplyDisplaySettings()
    {
        _bodyRoleDisplayMode = GameSettings.Instance?.GetValue("system", "boy_transparency_enabled").AsBool() == true ? BodyRoleDisplayMode.Translucent : BodyRoleDisplayMode.Dressed;
        ApplyBodyRoleDisplay();
    }

    internal void ApplyBodyTint()
    {
        if (_bodyRoleDisplayMode == BodyRoleDisplayMode.Translucent)
            BodyRole.ApplyDisplay(true, GameSettings.BoyTransparencyColor());
    }

    private void ApplyBodyRoleDisplay()
    {
        _feminineRole.ApplyDisplay(true, null);
        Color? color = _bodyRoleDisplayMode == BodyRoleDisplayMode.Translucent ? GameSettings.BoyTransparencyColor() : null;
        BodyRole.ApplyDisplay(_bodyRoleDisplayMode != BodyRoleDisplayMode.Hidden, color);
    }

    internal void SetProtection(bool enabled)
    {
        Protection = enabled;
        ApplyPositionAccessories();
    }

    private void PrepareWardrobeFrame()
    {
        ulong frame = Engine.GetProcessFrames() + 1;

        if (_initiator.Simulation is { } initiator)
            initiator.WardrobeFrame = frame;

        if (_recipient.Simulation is { } recipient)
            recipient.WardrobeFrame = frame;
    }

    private void ApplyPositionAccessories()
    {
        var category = (EncounterStyleCategory?)_style?.Category;
        bool vaginal = category is EncounterStyleCategory.Vaginal or EncounterStyleCategory.VaginalClimax;
        bool showCondom = Protection && !_outsideFinish && vaginal;
        // 482F50 enables the female accessory only in the four insertion categories.
        bool showStrapOn = !_outsideFinish && (vaginal || category is EncounterStyleCategory.Anal or EncounterStyleCategory.AnalClimax);
        int accessoryRoleMask = _style?.AccessoryRoleMask ?? 0;
        SetRole(_initiator);
        SetRole(_recipient);

        void SetRole(Role role)
        {
            int roleBit = role == _primary ? PrimaryRoleFlag : SecondaryRoleFlag;
            bool enabled = (accessoryRoleMask & roleBit) != 0 && (role.Member.Gender == 0 ? showCondom : role.IncludesStrapOn && showStrapOn);
            role.SetEncounterAccessory(enabled);
        }
    }

    internal readonly record struct WardrobeRequest(bool Initiator, EncounterWardrobeControl? Control, WardrobeChange Module = default);

    private enum BodyRoleDisplayMode
    {
        Dressed = 0,
        Bare = 1,
        Translucent = 2,
        Hidden = 3
    }

    private enum FootwearMode
    {
        Default = 0,
        KeepSocks = 1,
        RemoveSocks = 2,
        RestoreSocks = 3
    }

    private enum OuterwearMode
    {
        Dressed = 0,
        FirstUnderwear = 1,
        Naked = 2,
        SecondUnderwear = 3
    }
}