using System.Buffers.Binary;
using System.Text;
using Godot;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Encounters;
using AAReborn.Modules.Compatibility.AA2U;
using AAReborn.Rendering;
using AAReborn.Settings;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed class EncounterMotion
{
    internal sealed record ParticipantModel(RosterMember Member, CharacterLightingBinding? Lighting, AauModuleRuntime.AppearanceActor? Appearance);

    private enum BodyRoleDisplayMode
    {
        Dressed = 0,
        Bare = 1,
        Translucent = 2,
        Hidden = 3,
    }

    internal enum BodyVariant
    {
        Naked = 0,
        Dressed = 1,
        ReducedDressed = 2,
        Underwear = 3,
        ReducedUnderwear = 4,
    }

    private enum FootwearMode
    {
        Default = 0,
        KeepSocks = 1,
        RemoveSocks = 2,
        RestoreSocks = 3,
    }

    private enum OuterwearMode
    {
        Dressed = 0,
        FirstUnderwear = 1,
        Naked = 2,
        SecondUnderwear = 3,
    }

    private const int TableCodePage = 932;
    private const int PrimaryRoleFlag = 1;
    private const int SecondaryRoleFlag = 2;
    private const int DefaultMotionHeight = 1;
    private const int StyleArchiveOffset = 4;
    private const int LoopMotionSlotCount = 6;
    private const int ActionVoiceMotionIndex = 1;
    private const int FirstVariationSlotOffset = 2;
    private const int SecondVariationSlotOffset = 4;
    private const int CompletionMotionIndex = 2;
    private const int RecoveryMotionIndex = 5;
    private const int FirstEndingVariationOffset = 1;
    private const int SecondEndingVariationOffset = 2;
    private const char VaginalPart = '膣';
    private const int UnderwearControlExcludedStyle = 5;
    private const int BodyRoleDisplayModeCount = (int)BodyRoleDisplayMode.Hidden + 1;
    private const int FootwearModeCount = (int)FootwearMode.RestoreSocks + 1;
    private const int OuterwearModeCount = (int)OuterwearMode.SecondUnderwear + 1;
    private const int FilenameMinimumColumns = 3;
    private const int IntroMinimumColumns = 20;
    private const int FirstIntroPersonalityColumn = 6;
    private const int FaceOnlyClip = -1;

    private const string Archive = "jg2p09_02_00";
    private const string Tables = "jg2p09_00_00";
    private const string Neck = "a01_J_Neck_03";
    private const int HeightCardOffset = 0x42a;
    private const int MaximumHeight = 2;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(TableCodePage)!;

    private readonly Role _initiator;
    private readonly Role _recipient;
    private Role _primary;
    private Role _feminineRole;
    private bool _rolesSwapped;
    private BodyRoleDisplayMode _bodyRoleDisplayMode;
    private EncounterStyle? _style;
    private bool _protection;
    private bool _outsideFinish;

    private EncounterMotion(Role primary, Role secondary, bool initiatorPrimary)
    {
        // The two participants share a physics world, so their BPS groups need separate layers.
        secondary.UseUpperCollisionLayers();
        _primary = primary;
        _feminineRole = secondary;
        _initiator = initiatorPrimary ? primary : secondary;
        _recipient = initiatorPrimary ? secondary : primary;
        IntroMotionSlot = primary.Slot;
    }

    internal Node3D Initiator
    {
        get
        {
            return _initiator.Model;
        }
    }

    // 0x483310 selects role 0 even when both participants use female models.
    private Role BodyRole => _feminineRole == _initiator ? _recipient : _initiator;

    internal Node3D Recipient
    {
        get
        {
            return _recipient.Model;
        }
    }

    internal int IntroMotionSlot
    {
        get; private set;
    }
    internal double Duration
    {
        get
        {
            if (_style is { Category: >= (int)EncounterStyleCategory.CaressClimax })
            {
                var secondary = _primary == _initiator ? _recipient : _initiator;

                return _primary.EndFrame < secondary.EndFrame ? double.PositiveInfinity : _primary.Duration;
            }

            return Math.Max(_initiator.Duration, _recipient.Duration);
        }
    }

    internal bool InitiatorIsPrimary
    {
        get
        {
            return _primary == _initiator;
        }
    }

    internal bool PrimaryActionBoundary
    {
        get
        {
            return _primary.ActionBoundary;
        }
    }

    internal bool PrimarySoundBoundary => _primary.SoundBoundary;
    internal bool PrimarySlapBoundary => _primary.SlapBoundary;

    internal void AnimateFace(
        bool initiator,
        CharacterFaceExpression expression,
        float eyes,
        float mouth,
        double delta)
    {
        var role = initiator ? _initiator : _recipient;
        role.AnimateFace(
            expression,
            eyes,
            mouth,
            delta);
    }

    internal void ShowMouthLiquid(bool initiator)
    {
        var role = initiator ? _initiator : _recipient;
        role.ShowMouthLiquid();
    }

    internal void RememberOralFinishes(CampusEncounterSession session)
    {
        _initiator.RestoreMouthLiquidOnReload = session.Initiator.Oral != 0;
        _recipient.RestoreMouthLiquidOnReload = session.Recipient.Oral != 0;
    }

    internal static EncounterMotion Build(
        ParticipantModel initiator,
        ParticipantModel recipient,
        CampusEncounterRoute route = CampusEncounterRoute.Invitation,
        int useCase = 0)
    {
        if (initiator.Member.Gender is not (0 or 1) || recipient.Member.Gender is not (0 or 1) ||
            initiator.Member.Gender == 0 && recipient.Member.Gender == 0)
        {
            throw new InvalidDataException("The original detailed encounter requires a female participant.");
        }

        // The original selector orders mixed pairs with the female character in the U role (0x48DEE0).
        bool initiatorPrimary = recipient.Member.Gender == 1;
        var primary = initiatorPrimary ? initiator : recipient;
        var secondary = initiatorPrimary ? recipient : initiator;
        var intro = LoadIntro(primary.Member, secondary.Member, initiator.Member.Gender, route);
        var primaryRole = new Role(primary, useCase, intro.PrimaryMotion, intro.PrimaryOutfit);
        try
        {
            var secondaryRole = new Role(secondary, useCase, intro.SecondaryMotion, intro.SecondaryOutfit);
            var encounter = new EncounterMotion(primaryRole, secondaryRole, initiatorPrimary);
            encounter.ApplyDisplaySettings(true);

            return encounter;
        }
        catch
        {
            primaryRole.Despawn();
            primaryRole.Model.Free();
            throw;
        }
    }

    internal void DespawnModels()
    {
        _initiator.Despawn();
        _recipient.Despawn();
    }

    private static IntroPlayback LoadIntro(RosterMember primary, RosterMember secondary, int initiatorGender, CampusEncounterRoute route)
    {
        var (stem, heightMask) = ReadFilename("【導入】");
        var intro = SelectIntro(initiatorGender, secondary, primary.Gender == secondary.Gender, route);
        // 0x4815B0 orders the height digits by the animation roles.
        int primaryHeight = (heightMask & PrimaryRoleFlag) == 0 ? DefaultMotionHeight : Height(primary);
        int secondaryHeight = (heightMask & SecondaryRoleFlag) == 0 ? DefaultMotionHeight : Height(secondary);
        string suffix = FormattableString.Invariant($"{stem}{primaryHeight}{secondaryHeight}.xa");

        return new(Motion.Read(Archive, "S" + suffix, intro.Slot), Motion.Read(Archive, "U" + suffix, intro.Slot),
            new(BodyVariant: (int)BodyVariant.Dressed, LiftSkirt: intro.LiftSkirt),
            new(BodyVariant: (int)(intro.HalfDress ? BodyVariant.ReducedDressed : BodyVariant.Dressed), LiftSkirt: intro.LiftSkirt));
    }

    internal void SwapIntro(CampusEncounterRoute route)
    {
        var other = Opposite(_primary);
        // The swap restarts the intro selector, which restores the mixed pair's physical order at 0x48DF25.
        var primary = _primary.Member.Gender != other.Member.Gender ? _primary : other;
        var secondary = Opposite(primary);
        var intro = LoadIntro(primary.Member, secondary.Member, _initiator.Member.Gender, route);
        SetPairMotion(primary, new(intro.PrimaryMotion), intro.PrimaryOutfit, secondary, new(intro.SecondaryMotion), intro.SecondaryOutfit);
        IntroMotionSlot = primary.Slot;
        CompleteRoleSwap();
    }

    internal void SwapDuringTerminal()
    {
        // The branch at 0x47EF31 reloads playback only for intro and ordinary modes.
        _primary = Opposite(_primary);
        CompleteRoleSwap();
    }

    private void CompleteRoleSwap()
    {
        _rolesSwapped = !_rolesSwapped;
        if (_initiator.Member.Gender == _recipient.Member.Gender)
            _feminineRole = Opposite(_feminineRole);

        ApplyBodyRoleDisplay();
        ApplyProtection();
    }

    private Role Opposite(Role role)
    {
        return role == _initiator ? _recipient : _initiator;
    }

    internal bool PreviewInitiatorIsPrimary(EncounterStyle style, bool swapRoles)
    {
        return SelectPositionRoles(style, swapRoles).Primary == _initiator;
    }

    private PositionRoles SelectPositionRoles(EncounterStyle style, bool swapRoles)
    {
        bool swap = swapRoles != _rolesSwapped;
        bool mixed = _initiator.Member.Gender != _recipient.Member.Gender;
        var primary = swap ? Opposite(_primary) : _primary;
        var feminine = swap && !mixed ? Opposite(_feminineRole) : _feminineRole;
        // The swap exchanges the native role codes independently of the models' gender.
        var roleOne = swapRoles && mixed ? Opposite(feminine) : feminine;
        if (style.ForcedPrimaryGender is { } role && (primary == roleOne) != (role == 1))
            primary = Opposite(primary);

        return new(primary, Opposite(primary), feminine);
    }

    private readonly record struct PositionRoles(Role Primary, Role Secondary, Role Feminine);

    private sealed record IntroPlayback(Motion PrimaryMotion, Motion SecondaryMotion, CharacterModel.EncounterOutfit PrimaryOutfit, CharacterModel.EncounterOutfit SecondaryOutfit);

    internal void StartPosition(
        EncounterStyle style,
        int? slot = null,
        bool swapRoles = false,
        float fadeSeconds = 0,
        bool initiatorExperienced = true,
        bool recipientExperienced = true)
    {
        var roles = SelectPositionRoles(style, swapRoles);
        var primary = roles.Primary;
        var secondary = roles.Secondary;

        var actSlots = OriginalEncounterCatalog.LoadMotionSlots("【行為】", Assets.Instance.ReadMember);
        int motionSlot = slot ?? actSlots[0];
        global::System.FormattableString positionArchiveFormat = $"jg2p09_{style.Category + StyleArchiveOffset:00}_00";
        string archive = FormattableString.Invariant(positionArchiveFormat);
        global::System.FormattableString positionMotionNameFormat = $"{style.Stem}_{Height(primary.Member)}{Height(secondary.Member)}.xa";
        string suffix = FormattableString.Invariant(positionMotionNameFormat);
        string primaryMotionMember = "S" + suffix;
        var primaryMotion = ReadPosition(primaryMotionMember);
        string secondaryMotionMember = "U" + suffix;
        var secondaryMotion = ReadPosition(secondaryMotionMember, primaryMotion);
        global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Role preparedPrimaryRole = primary;
        global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.MotionSet primaryMotionSet = primaryMotion;
        global::AAReborn.Characters.Rendering.CharacterModel.EncounterOutfit primaryPositionOutfit = Outfit(primary, PrimaryRoleFlag, style);
        global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Role preparedSecondaryRole = secondary;
        global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.MotionSet secondaryMotionSet = secondaryMotion;
        global::AAReborn.Characters.Rendering.CharacterModel.EncounterOutfit secondaryPositionOutfit = Outfit(secondary, SecondaryRoleFlag, style);
        SetPairMotion(
            preparedPrimaryRole,
            primaryMotionSet,
            primaryPositionOutfit,
            preparedSecondaryRole,
            secondaryMotionSet,
            secondaryPositionOutfit,
            fadeSeconds);
        if (style.Category is (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax)
        {
            bool primaryExperienced = primary == _initiator ? initiatorExperienced : recipientExperienced;
            bool secondaryExperienced = secondary == _initiator ? initiatorExperienced : recipientExperienced;
            if (primary.Member.Gender == 1 && !primaryExperienced && style.Parts(primary: true).Contains(VaginalPart))
            {
                primary.ShowBlood();
            }
            if (secondary.Member.Gender == 1 && !secondaryExperienced && style.Parts(primary: false).Contains(VaginalPart))
            {
                secondary.ShowBlood();
            }
        }

        _feminineRole = roles.Feminine;
        _rolesSwapped = swapRoles;
        _style = style;
        _outsideFinish = false;
        ApplyBodyRoleDisplay();
        ApplyProtection();

        MotionSet ReadPosition(string member, MotionSet? primaryTiming = null)
        {
            var motionBytes = Motion.ReadMember(archive, member);
            var primaryKeyframeWindow = style.Category >= (int)EncounterStyleCategory.CaressClimax ? primaryTiming?.Main : null;
            var main = Motion.Read(
                motionBytes,
                member,
                motionSlot,
                primaryKeyframeWindow);
            if (style.Category >= (int)EncounterStyleCategory.CaressClimax)
            {
                var endingSlots = OriginalEncounterCatalog.LoadMotionSlots("【絶頂】", Assets.Instance.ReadMember);
                int endingIndex = Array.IndexOf(endingSlots, motionSlot);
                if (endingIndex == CompletionMotionIndex)
                {
                    // 4967D0 force-restarts this clip even when its XA loop flag is clear.
                    main = main with
                    {
                        Cycles = 0
                    };
                }
                if (endingIndex is not (CompletionMotionIndex or RecoveryMotionIndex))
                {
                    return new(main);
                }

                int firstSlot = endingSlots[endingIndex + FirstEndingVariationOffset];
                int secondSlot = endingSlots[endingIndex + SecondEndingVariationOffset];
                var firstEndingVariation = primaryTiming is not null && primaryTiming.FirstVariation is null ? null : Motion.ReadVariation(motionBytes, member, firstSlot);
                var secondEndingVariation = primaryTiming is not null && primaryTiming.SecondVariation is null ? null : Motion.ReadVariation(motionBytes, member, secondSlot);

                return new(main, firstEndingVariation, secondEndingVariation);
            }

            var sequence = new LoopSequence(main, actSlots[ActionVoiceMotionIndex]);
            int currentClipSlot = motionSlot;
            while (!sequence.Clips.ContainsKey(currentClipSlot))
            {
                var clip = currentClipSlot == motionSlot ? main : Motion.Read(motionBytes, member, currentClipSlot);
                int actSlotIndex = Array.IndexOf(actSlots, currentClipSlot);
                bool variations = actSlotIndex is 0 or 1 && actSlots.Length == LoopMotionSlotCount;
                global::System.Collections.Generic.Dictionary<int, global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.MotionSet> sequenceClipSets = sequence.Clips;
                int sequenceClipSlot = currentClipSlot;
                global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Motion mainMotion = clip;
                global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Motion? firstVariationMotion = null;
                if (variations)
                {
                    int firstVariationSlot = actSlots[actSlotIndex + FirstVariationSlotOffset];
                    firstVariationMotion = Motion.ReadVariation(motionBytes, member, firstVariationSlot);
                }
                global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Motion? secondVariationMotion = null;
                if (variations)
                {
                    int secondVariationSlot = actSlots[actSlotIndex + SecondVariationSlotOffset];
                    secondVariationMotion = Motion.ReadVariation(motionBytes, member, secondVariationSlot);
                }
                global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.MotionSet sequenceMotionSet = new(
                    mainMotion,
                    firstVariationMotion,
                    secondVariationMotion,
                    sequence);
                sequenceClipSets.Add(sequenceClipSlot, sequenceMotionSet);
                if (clip.Cycles == 0 || clip.NextSlot is not { } nextClipSlot)
                {
                    break;
                }

                currentClipSlot = nextClipSlot;
            }

            return sequence.Clips[motionSlot];
        }

        static CharacterModel.EncounterOutfit Outfit(Role role, int roleBit, EncounterStyle style)
        {
            bool female = role.Member.Gender == 1;
            int body = role.Outfit.BodyVariant;
            // 0x4818F0 promotes a female role from 1/3 to 2/4 once and keeps the new body for later positions.
            if (female && (style.HalfDressRoleMask & roleBit) != 0 && body is (int)BodyVariant.Dressed or (int)BodyVariant.Underwear)
            {
                body++;
            }

            return role.Outfit with
            {
                BodyVariant = body,
                LiftSkirt = female && (style.SkirtLiftRoleMask & roleBit) != 0
            };
        }
    }

    internal void StartOutsideFinish(int slot)
    {
        _outsideFinish = true;
        ApplyProtection();
        var primary = _primary;
        var secondary = primary == _initiator ? _recipient : _initiator;
        if (primary == _feminineRole)
        {
            (primary, secondary) = (secondary, primary);
        }

        var (stem, heightMask) = ReadFilename("【ブッカケ】");
        int primaryHeight = (heightMask & PrimaryRoleFlag) == 0 ? DefaultMotionHeight : Height(primary.Member);
        int secondaryHeight = (heightMask & SecondaryRoleFlag) == 0 ? DefaultMotionHeight : Height(secondary.Member);
        // 0x481770 attaches the same XA to both role rigs.
        global::System.FormattableString outsideFinishNameFormat = $"{stem}{primaryHeight}{secondaryHeight}.xa";
        string member = FormattableString.Invariant(outsideFinishNameFormat);
        global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Motion outsideFinishMotion = Motion.Read("jg2p09_03_00", member, slot);
        var motions = new MotionSet(outsideFinishMotion);
        SetPairMotion(
            primary,
            motions,
            primary.Outfit,
            secondary,
            motions,
            secondary.Outfit);
        ApplyBodyRoleDisplay();
    }

    private void SetPairMotion(
        Role primary,
        MotionSet primaryMotion,
        CharacterModel.EncounterOutfit primaryOutfit,
        Role secondary,
        MotionSet secondaryMotion,
        CharacterModel.EncounterOutfit secondaryOutfit,
        float fadeSeconds = 0)
    {
        var preparedPrimary = primary.Prepare(primaryMotion, primaryOutfit);
        Prepared preparedSecondary;
        try
        {
            preparedSecondary = secondary.Prepare(secondaryMotion, secondaryOutfit);
        }
        catch
        {
            if (preparedPrimary.Visual.Model.GetParent() is null)
            {
                preparedPrimary.Visual.Model.Free();
            }

            throw;
        }
        primary.Commit(preparedPrimary, fadeSeconds);
        secondary.Commit(preparedSecondary, fadeSeconds);
        primary.ResetLoopSequence(primaryMotion.Sequence);
        secondary.ResetLoopSequence(secondaryMotion.Sequence);
        _primary = primary;
        Sample(0);
    }

    internal EncounterWardrobeState WardrobeState(EncounterWardrobeControl wardrobeControl)
    {
        // 47F9A0 keeps visibility separate from enabled state. The selected female
        // role may change in a same-gender pair, so query it after each role swap.
        bool female = _feminineRole.Member.Gender == 1;
        bool visible = wardrobeControl switch
        {
            EncounterWardrobeControl.MaleDisplay => _initiator.Member.Gender != _recipient.Member.Gender,
            EncounterWardrobeControl.Skirt => female && _feminineRole.HasSkirt,
            EncounterWardrobeControl.Shoes => female,
            EncounterWardrobeControl.Underwear => female,
            EncounterWardrobeControl.Outfit => female,
            _ => throw new ArgumentOutOfRangeException(nameof(wardrobeControl), wardrobeControl, null),
        };
        if (wardrobeControl == EncounterWardrobeControl.Underwear)
        {
            int roleBit = _feminineRole == _primary ? PrimaryRoleFlag : SecondaryRoleFlag;
            // 47F9A0 clears visibility byte ESP+37 here, not the enabled array
            // beginning at ESP+3C. Available clothing controls remain enabled.
            visible = visible && _feminineRole.Outfit.BodyVariant != (int)BodyVariant.Naked && _feminineRole.WardrobeStyle != UnderwearControlExcludedStyle &&
                ((_style?.HalfDressRoleMask ?? 0) & roleBit) == 0;
        }

        return new(visible, true);
    }

    internal void ChangeWardrobe(EncounterWardrobeControl wardrobeControl)
    {
        if (WardrobeState(wardrobeControl) is not { Visible: true, Enabled: true })
        {
            return;
        }

        if (wardrobeControl == EncounterWardrobeControl.MaleDisplay)
        {
            var bodyRole = BodyRole;
            var nextDisplayMode = (BodyRoleDisplayMode)(((int)_bodyRoleDisplayMode + 1) % BodyRoleDisplayModeCount);
            int nextBodyVariant = nextDisplayMode == BodyRoleDisplayMode.Dressed ? (int)BodyVariant.Dressed : (int)BodyVariant.Naked;
            bool keepsBodyVariant = bodyRole.Outfit.BodyVariant == nextBodyVariant;
            // 0x47EB50 cycles dressed, bare, translucent and hidden.
            if (nextDisplayMode != BodyRoleDisplayMode.Hidden)
            {
                var displayOutfit = bodyRole.Outfit with
                {
                    BodyVariant = nextBodyVariant,
                    Socks = nextDisplayMode == BodyRoleDisplayMode.Dressed ? null : 0,
                    Shoes = nextDisplayMode == BodyRoleDisplayMode.Dressed ? null : 0,
                };
                bodyRole.ChangeOutfit(displayOutfit);
            }

            if (nextDisplayMode != BodyRoleDisplayMode.Hidden && keepsBodyVariant)
                bodyRole.ResetLighting();

            _bodyRoleDisplayMode = nextDisplayMode;
            ApplyBodyRoleDisplay();

            return;
        }

        var female = _feminineRole;
        var outfit = female.Outfit;
        switch (wardrobeControl)
        {
            case EncounterWardrobeControl.Skirt:
                outfit = outfit with
                {
                    HideSkirt = !outfit.HideSkirt
                };
                break;
            case EncounterWardrobeControl.Shoes:
                female.CycleFootwear();

                return;
            case EncounterWardrobeControl.Underwear:
                outfit = outfit with
                {
                    BodyVariant = (BodyVariant)outfit.BodyVariant switch
                    {
                        BodyVariant.Dressed => (int)BodyVariant.ReducedDressed,
                        BodyVariant.ReducedDressed => (int)BodyVariant.Dressed,
                        BodyVariant.Underwear => (int)BodyVariant.ReducedUnderwear,
                        BodyVariant.ReducedUnderwear => (int)BodyVariant.Underwear,
                        BodyVariant.Naked => (int)BodyVariant.Naked,
                        _ => (int)BodyVariant.Naked
                    }
                };
                break;
            case EncounterWardrobeControl.Outfit:
                female.CycleOutfit();

                return;
            case EncounterWardrobeControl.MaleDisplay:
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(wardrobeControl), wardrobeControl, null);
        }
        female.ChangeOutfit(outfit);
    }

    internal Vector3? FocusPoint(CameraFocusPoint point, bool initiatorFirst)
    {
        var role = initiatorFirst ? _initiator : _recipient;
        if (role.Member.Gender != 1)
        {
            role = role == _initiator ? _recipient : _initiator;
        }

        return ReadFocusPoint(role, point);
    }

    internal Vector3? ParticipantFocusPoint(CameraFocusPoint point, bool initiator)
    {
        var role = initiator ? _initiator : _recipient;
        if (!role.DisplayVisible)
        {
            return null;
        }

        return ReadFocusPoint(role, point);
    }

    private static Vector3? ReadFocusPoint(Role role, CameraFocusPoint point)
    {
        const int FirstFrameColumn = 1;
        string table = role.Member.Gender == 0 ? "jg2p_00_00_00_00.lst" : "jg2p_00_01_00_00.lst";
        byte[]? focusTableBytes = Assets.Instance.ReadMember("jg2e00_00_00", table);
        if (focusTableBytes is null)
        {
            return null;
        }

        var focusFrameColumns = ShiftJis.GetString(focusTableBytes).Split('\n').Select(
            line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).FirstOrDefault(
            columns => columns.Length > (int)CameraFocusPoint.Pelvis + FirstFrameColumn && columns[0] == "0");
        if (focusFrameColumns is null)
        {
            return null;
        }

        string frame = focusFrameColumns[(int)point + FirstFrameColumn];
        // 47FFF0 uses the first three cached frames and these local offsets.
        var localFocusOffset = point switch
        {
            CameraFocusPoint.Head => new Vector3(0, 1, 0),
            CameraFocusPoint.Chest => new Vector3(0, 0.5f, 0.5f),
            CameraFocusPoint.Pelvis => new Vector3(0, -0.5f, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(point), point, null),
        };
        foreach (var rig in role.Model.FindChildren(
            "*",
            nameof(Skeleton3D),
            true,
            false).OfType<Skeleton3D>())
        {
            int bone = rig.FindBone(frame);
            if (bone >= 0)
            {
                var position = rig.GetBoneGlobalPose(bone) * localFocusOffset;

                return rig.ToGlobal(position);
            }
        }

        return null;
    }

    internal void ApplyDisplaySettings(bool resetMode)
    {
        if (resetMode)
            _bodyRoleDisplayMode = GameSettings.Instance?.GetValue("system", "boy_transparency_enabled").AsBool() == true ? BodyRoleDisplayMode.Translucent : BodyRoleDisplayMode.Dressed;

        ApplyBodyRoleDisplay();
    }

    private void ApplyBodyRoleDisplay()
    {
        _feminineRole.ApplyDisplay(true, null);
        Color? color = _bodyRoleDisplayMode == BodyRoleDisplayMode.Translucent ? GameSettings.BoyTransparencyColor() : null;
        BodyRole.ApplyDisplay(_bodyRoleDisplayMode != BodyRoleDisplayMode.Hidden, color);
    }

    internal void SetProtection(bool enabled)
    {
        _protection = enabled;
        ApplyProtection();
    }

    private void ApplyProtection()
    {
        bool shouldWearCondom = _protection && !_outsideFinish && _style?.Category is (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax;
        int accessoryRoleMask = _style?.AccessoryRoleMask ?? 0;
        SetRole(_initiator);
        SetRole(_recipient);

        void SetRole(Role role)
        {
            int roleBit = role == _primary ? PrimaryRoleFlag : SecondaryRoleFlag;
            bool enabled = shouldWearCondom && role.Member.Gender == 0 && (accessoryRoleMask & roleBit) != 0;
            role.SetWornCondom(enabled);
        }
    }

    internal void Sample(double elapsed)
    {
        if (_style is { Category: >= (int)EncounterStyleCategory.CaressClimax })
        {
            _primary.SampleCurrent(elapsed);
            var secondary = _primary == _initiator ? _recipient : _initiator;
            secondary.SampleMatching(_primary);

            return;
        }

        _initiator.SampleCurrent(elapsed);
        _recipient.SampleCurrent(elapsed);
    }

    internal void SampleLoop(double elapsed, float variation, float axis)
    {
        variation = Mathf.Clamp(variation, 0, 1);
        axis = Mathf.Clamp(axis, 0, 1);
        // 0x495820 blends the two variation tracks in sequence using clip-relative frames.
        float firstWeight = variation * axis;
        float secondWeight = variation * (1 - axis);
        if (_style is { Category: >= (int)EncounterStyleCategory.CaressClimax })
        {
            _primary.SampleLoop(elapsed, firstWeight, secondWeight);
            var secondary = _primary == _initiator ? _recipient : _initiator;
            secondary.SampleMatching(_primary);

            return;
        }

        _initiator.SampleLoop(elapsed, firstWeight, secondWeight);
        _recipient.SampleLoop(elapsed, firstWeight, secondWeight);
    }

    internal bool HasRecoveryVariations
    {
        get
        {
            return _primary.HasRecoveryVariations;
        }
    }

    internal float RecoveryVariationDuration(bool useSecondVariation)
    {
        return _primary.VariationDuration(useSecondVariation);
    }

    internal void SampleRecovery(
        double elapsed,
        double variationElapsed,
        bool useSecondVariation,
        float variationWeight)
    {
        float frame = _primary.VariationFrame(variationElapsed, useSecondVariation);
        float firstWeight = useSecondVariation ? 0 : variationWeight;
        float secondWeight = useSecondVariation ? variationWeight : 0;
        _primary.Sample(
            elapsed,
            firstWeight,
            secondWeight,
            frame);
        var secondary = _primary == _initiator ? _recipient : _initiator;
        secondary.SampleMatching(_primary);
    }

    private static int Height(RosterMember member)
    {
        if (member.NativeCard is not { } card)
        {
            throw new InvalidDataException("Encounter character card data is missing.");
        }

        int heightByteOffset = RosterCard.PreviewLength(card) + HeightCardOffset;
        if ((uint)heightByteOffset >= card.Length || card[heightByteOffset] > MaximumHeight)
        {
            throw new InvalidDataException("Encounter character height has no original intro animation.");
        }

        return card[heightByteOffset];
    }

    private readonly record struct MotionFilename(string Stem, int HeightRoleMask);

    private static MotionFilename ReadFilename(string section)
    {
        foreach (string[] filenameColumns in ReadTable("H_FileName.lst"))
        {
            if (filenameColumns.Length >= FilenameMinimumColumns && filenameColumns[0] == section && filenameColumns[1].Length > 0 && int.TryParse(filenameColumns[2], out int mask))
            {
                return new(filenameColumns[1], mask);
            }
        }
        string missingFilenameMessage = $"The original encounter filename '{section}' is missing.";
        throw new InvalidDataException(missingFilenameMessage);
    }

    private readonly record struct Intro(int Slot, bool HalfDress, bool LiftSkirt);

    private static Intro SelectIntro(
        int initiatorGender,
        RosterMember secondary,
        bool femalePair,
        CampusEncounterRoute route)
    {
        int personalityGroup = Assets.Instance.Personalities.MotionGroup(secondary.Personality);
        bool forced = route is CampusEncounterRoute.Forced or CampusEncounterRoute.ForcedByLovedOne;
        bool rut = GameSettings.Instance?.GetValue("additional", "everyone_in_mood").AsBool() ?? false;
        int highest = -1;
        var candidates = new List<Intro>();
        foreach (string[] introColumns in ReadTable("H_Intro.lst"))
        {
            // 0x48DEE0 checks the recipient's motion group, force/interest flags and initiating gender.
            // Scene flags at +0x50/+0x60 and extra saved character conditions remain unset here.
            if (introColumns.Length < IntroMinimumColumns || introColumns[2] is not ("着" or "半") || introColumns[FirstIntroPersonalityColumn + personalityGroup] == "0" ||
                !Matches(introColumns[11], forced) ||
                (introColumns[12] != "-" && introColumns[12] != (initiatorGender == 0 ? "男" : "女")) ||
                !Matches(introColumns[13], rut) || !Matches(introColumns[14], false) || introColumns[15] != "-" ||
                !Matches(introColumns[16], femalePair) || introColumns[17] != "-" || introColumns[18] != "-" ||
                !int.TryParse(introColumns[19], out int priority) || priority < highest ||
                !int.TryParse(introColumns[0], out int slot) || !CharacterPose.IsClipIndex(slot))
            {
                continue;
            }

            if (priority > highest)
            {
                candidates.Clear();
                highest = priority;
            }
            global::System.Collections.Generic.List<global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Intro> introCandidates = candidates;
            int introClipSlot = slot;
            bool usesHalfDress = introColumns[2] == "半";
            bool liftsSkirt = introColumns[3] == "1";
            global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Intro introCandidate = new(introClipSlot, usesHalfDress, liftsSkirt);
            introCandidates.Add(introCandidate);
        }
        if (candidates.Count == 0)
        {
            throw new InvalidDataException("No original encounter intro matches the pair and route.");
        }

        return candidates[Random.Shared.Next(candidates.Count)];

        static bool Matches(string conditionField, bool conditionValue)
        {
            return conditionField == "-" || conditionField == (conditionValue ? "1" : "0");
        }
    }

    private static IEnumerable<string[]> ReadTable(string member)
    {
        var tableBytes = Assets.Instance.ReadMember(Tables, member) ??
            throw new FileNotFoundException($"Original encounter table '{member}' is missing.", member);
        string text = ShiftJis.GetString(tableBytes);
        using var rows = new StringReader(text);
        while (rows.ReadLine() is { } tableRow)
        {
            yield return tableRow.Split('\t', StringSplitOptions.TrimEntries);
        }
    }

    private sealed class Role
    {
        private readonly AauModuleRuntime.AppearanceActor? _gameplayAppearance;
        private bool _gameplayModelLoaded;
        private readonly int _useCase;
        private readonly CharacterLightingBinding? _lighting;
        private Visual _visual = null!;
        private MotionSet _motions = null!;
        private ClothingPreviewState? _pendingModuleClothing;
        private double _elapsed;
        private float _firstWeight;
        private float _secondWeight;
        private float? _variationFrame;
        private bool _bloodVisible;
        private bool _wornCondom;
        private bool _useUpperCollisionLayers;
        private int _footwearMode = (int)FootwearMode.Default;
        private int _outerwearMode = (int)OuterwearMode.Dressed;
        private LoopSequence? _loopSequence;
        private double _loopAbsolute;
        private double _loopElapsed;

        internal bool ActionBoundary
        {
            get;
            private set;
        }

        internal bool SoundBoundary
        {
            get;
            private set;
        }

        internal bool SlapBoundary
        {
            get;
            private set;
        }

        internal bool RestoreMouthLiquidOnReload
        {
            get; set;
        }

        internal void AnimateFace(
            CharacterFaceExpression expression,
            float eyes,
            float mouth,
            double delta)
        {
            _visual.AnimateFace(
                expression,
                eyes,
                mouth,
                delta);
        }

        internal Role(
            ParticipantModel participant,
            int useCase,
            Motion motion,
            CharacterModel.EncounterOutfit outfit)
        {
            Member = participant.Member;
            _useCase = useCase;
            _lighting = participant.Lighting;
            _gameplayAppearance = participant.Appearance;
            Model = new Node3D
            {
                Name = "EncounterParticipant"
            };
            try
            {
                var motions = new MotionSet(motion);
                global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Prepared initialPreparedMotion = Prepare(motions, outfit);
                Commit(initialPreparedMotion);
            }
            catch
            {
                Despawn();
                Model.Free();
                throw;
            }
        }

        internal void Despawn()
        {
            if (!_gameplayModelLoaded)
                return;

            _gameplayModelLoaded = false;
            _gameplayAppearance?.Despawning();
            _gameplayAppearance?.ReleaseModel(_visual.Model);
        }

        internal RosterMember Member
        {
            get;
        }
        internal Node3D Model
        {
            get;
        }

        internal void UseUpperCollisionLayers()
        {
            _useUpperCollisionLayers = true;
            _visual.Physics.UseUpperCollisionLayers = true;
        }
        internal CharacterModel.EncounterOutfit Outfit
        {
            get
            {
                return _visual.Outfit;
            }
        }

        internal bool HasSkirt
        {
            get
            {
                return _visual.Model.GetMeta("encounter_skirt_available", false).AsBool();
            }
        }
        internal bool DisplayVisible => Model.IsVisibleInTree() && _visual.Model.Visible;

        internal int WardrobeStyle
        {
            get
            {
                return MemberOutfit().Style;
            }
        }

        internal int Slot
        {
            get
            {
                return _motions.Main.Slot;
            }
        }

        internal double Duration
        {
            get
            {
                var initial = _loopSequence?.Initial ?? _motions.Main;

                return initial.Duration * Math.Max(1, initial.Cycles);
            }
        }

        internal float EndFrame => _motions.Main.EndFrame;

        internal bool HasRecoveryVariations
        {
            get
            {
                return _motions.FirstVariation is { } firstVariation && firstVariation.EndFrame > firstVariation.StartFrame && _motions.SecondVariation is { } secondVariation && secondVariation.EndFrame > secondVariation.StartFrame;
            }
        }

        internal float VariationDuration(bool useSecondVariation)
        {
            var motion = useSecondVariation ? _motions.SecondVariation! : _motions.FirstVariation!;

            return motion.Duration;
        }

        internal float VariationFrame(double elapsed, bool useSecondVariation)
        {
            var motion = useSecondVariation ? _motions.SecondVariation! : _motions.FirstVariation!;

            return motion.Frame(elapsed);
        }

        internal void ResetLoopSequence(LoopSequence? sequence)
        {
            _loopSequence = sequence;
            _loopAbsolute = 0;
            _loopElapsed = 0;
            ActionBoundary = false;
            SoundBoundary = false;
            SlapBoundary = false;
            _firstWeight = 0;
            _secondWeight = 0;
            _variationFrame = null;
        }

        internal void SampleCurrent(double elapsed)
        {
            AdvanceSequence(elapsed);
            double clipElapsedSeconds = _loopSequence is null ? elapsed : _loopElapsed;
            Sample(
                clipElapsedSeconds,
                _firstWeight,
                _secondWeight,
                _variationFrame);
        }

        internal void SampleLoop(double elapsed, float firstWeight, float secondWeight)
        {
            if (_loopSequence is null)
            {
                Sample(elapsed, firstWeight, secondWeight);

                return;
            }
            AdvanceSequence(elapsed);
            Sample(_loopElapsed, firstWeight, secondWeight);
        }

        private void AdvanceSequence(double elapsed)
        {
            ActionBoundary = false;
            SoundBoundary = false;
            SlapBoundary = false;
            if (_loopSequence is null)
            {
                return;
            }

            double loopElapsed = _loopElapsed;
            double elapsedDelta = elapsed - _loopAbsolute;
            _loopElapsed = loopElapsed + Math.Max(0, elapsedDelta);
            _loopAbsolute = elapsed;
            var main = _motions.Main;
            if (main.Slot == _loopSequence.VoiceSlot && main.Duration > 0 && loopElapsed > 0 &&
                (main.Cycles == 0 || loopElapsed <= main.Duration * main.Cycles))
            {
                double previousCycle = Math.Ceiling(loopElapsed / main.Duration);
                double currentCycle = Math.Ceiling(_loopElapsed / main.Duration);
                ActionBoundary = currentCycle > previousCycle;
                SlapBoundary = ActionBoundary;
            }
            if (main.Slot == _loopSequence.Initial.Slot && main.Duration > 0 && loopElapsed > 0 &&
                (main.Cycles == 0 || loopElapsed <= main.Duration * main.Cycles))
            {
                double previousCycle = Math.Ceiling(loopElapsed / main.Duration);
                double currentCycle = Math.Ceiling(_loopElapsed / main.Duration);
                SoundBoundary = currentCycle > previousCycle;
            }
            if (main.Duration > 0 && main.Cycles > 0 && _loopElapsed > main.Duration * main.Cycles &&
                main.NextSlot is { } nextClipSlot && _loopSequence.Clips.TryGetValue(nextClipSlot, out var following))
            {
                ActionBoundary = main.Slot == _loopSequence.VoiceSlot || following.Main.Slot == _loopSequence.VoiceSlot;
                SoundBoundary = following.Main.Slot == _loopSequence.Initial.Slot;
                SlapBoundary = following.Main.Slot == _loopSequence.VoiceSlot;
                // 6010F0 -> 600FF0 changes the clip on the existing model and preserves its physics bodies.
                global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Prepared successorPreparedMotion = Prepare(following, Outfit);
                Commit(successorPreparedMotion, resetPhysics: false);
                _loopElapsed = 0;
            }
        }

        internal Prepared Prepare(MotionSet motions, CharacterModel.EncounterOutfit outfit)
        {
            if (_visual is { } existing && existing.Outfit == outfit)
            {
                return Bind(existing);
            }
            // Rebuilding clothing midway through a chained cycle must retain
            // the position's original fitting anchor, rather than refitting the
            // body against whichever half happens to be active at that instant.
            var visualMember = Member;
            if (_gameplayAppearance is { } appearance)
            {
                if (RequiresNativeModelLoad(outfit))
                {
                    if (appearance.Initializing() is { } clothing)
                        outfit = outfit with
                        {
                            BodyVariant = (int)clothing
                        };
                    visualMember = appearance.BuildMember(Member);
                }
                else
                {
                    visualMember = _visual.Member;
                }
            }

            int visualWardrobeUseCase = _useCase;
            global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Motion fittingReferenceMotion = motions.Sequence?.Initial ?? motions.Main;
            var card = CharacterCards.PreviewMember(visualMember) with
            {
                PreserveModuleSkirtBranches = _gameplayAppearance?.RequiresModelSkirtBranches == true
            };
            var visual = new Visual(
                card,
                visualWardrobeUseCase,
                fittingReferenceMotion,
                outfit,
                _lighting);
            try
            {
                return Bind(visual);
            }
            catch
            {
                visual.Model.Free();
                throw;
            }

            Prepared Bind(Visual visual)
            {
                global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Visual preparedVisual = visual;
                global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.MotionSet preparedMotionSet = motions;
                global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.BoundTrack[] mainTracks = visual.Bind(motions.Main);
                global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.BoundTrack[] firstVariationTracks = motions.FirstVariation is { } firstVariation ? visual.Bind(firstVariation) : [];
                global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.BoundTrack[] secondVariationTracks = motions.SecondVariation is { } secondVariation ? visual.Bind(secondVariation) : [];

                return new(
                    preparedVisual,
                    preparedMotionSet,
                    mainTracks,
                    firstVariationTracks,
                    secondVariationTracks);
            }
        }

        private bool RequiresNativeModelLoad(CharacterModel.EncounterOutfit outfit)
        {
            return _visual is null || _visual.Outfit.BodyVariant != outfit.BodyVariant;
        }

        internal void Commit(Prepared prepared, float fadeSeconds = 0, bool resetPhysics = true)
        {
            bool replacingVisual = _visual != prepared.Visual;
            bool nativeLoad = replacingVisual && RequiresNativeModelLoad(prepared.Visual.Outfit);
            if (replacingVisual)
            {
                // A full body Spawn reloads XL. Skirt/footwear controls only
                // update parts in AA2; our technical rebuild must retain lights.
                if (nativeLoad)
                {
                    ResetLighting();
                    _bloodVisible = false;
                }

                if (_visual is { } prior)
                {
                    _gameplayAppearance?.ReleaseModel(prior.Model);
                    Model.RemoveChild(prior.Model);
                    prior.Model.Free();
                }
                _visual = prepared.Visual;
                _visual.Physics.UseUpperCollisionLayers = _useUpperCollisionLayers;
                Model.AddChild(_visual.Model);
                _gameplayAppearance?.AttachModel(_visual.Model, _useCase, new(QueueModuleClothing, _visual.SelectModuleSkirt));
                if (Member.Gender == 1 && RestoreMouthLiquidOnReload)
                    ShowMouthLiquid();
            }
            CharacterBodyVisibility.SetBloodVisible(_visual.Model, _bloodVisible);
            CharacterModel.SetWornCondom(_visual.Model, _wornCondom);
            var outgoing = _motions?.Main;
            _motions = prepared.Motions;
            _visual.SetTracks(
                prepared.Tracks,
                prepared.FirstVariationTracks,
                prepared.SecondVariationTracks,
                new(outgoing, _elapsed, fadeSeconds, replacingVisual || resetPhysics));
            Model.SetMeta("native_encounter_member", _motions.Main.Member);
            Model.SetMeta("native_encounter_slot", _motions.Main.Slot);
            Model.SetMeta("native_encounter_body_variant", Outfit.BodyVariant);
            if (nativeLoad && _gameplayAppearance is { } appearance)
            {
                bool initial = !_gameplayModelLoaded;
                _gameplayModelLoaded = true;
                appearance.Loaded(initial);
            }
        }

        internal void ShowBlood()
        {
            _bloodVisible = true;
            CharacterBodyVisibility.SetBloodVisible(_visual.Model, true);
        }

        private void QueueModuleClothing(ClothingPreviewState clothing)
        {
            if (_pendingModuleClothing is null)
                Callable.From(ApplyModuleClothing).CallDeferred();

            _pendingModuleClothing = clothing;
        }

        private void ApplyModuleClothing()
        {
            if (_pendingModuleClothing is not { } clothing)
                return;

            _pendingModuleClothing = null;
            if (!_gameplayModelLoaded || _visual.Outfit.BodyVariant == (int)clothing)
                return;

            var outfit = _visual.Outfit with
            {
                BodyVariant = (int)clothing
            };
            Commit(Prepare(_motions, outfit));
        }

        internal void ShowMouthLiquid()
        {
            CharacterModel.SetMouthLiquidVisible(_visual.Model, true);
        }

        internal void SetWornCondom(bool enabled)
        {
            _wornCondom = enabled;
            CharacterModel.SetWornCondom(_visual.Model, enabled);
        }

        internal void ChangeOutfit(CharacterModel.EncounterOutfit outfit)
        {
            if (outfit == Outfit)
            {
                return;
            }

            global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Prepared outfitPreparedMotion = Prepare(_motions, outfit);
            Commit(outfitPreparedMotion);
            Sample(
                _elapsed,
                _firstWeight,
                _secondWeight,
                _variationFrame);
        }

        internal void ResetLighting()
        {
            _lighting?.Actor.Reset();
        }

        internal void CycleFootwear()
        {
            var wardrobeOutfit = MemberOutfit();
            int defaultSocks = wardrobeOutfit.Socks;
            int socks = Outfit.Socks ?? defaultSocks;
            int shoes = Outfit.Shoes ?? wardrobeOutfit.IndoorShoes;
            int nextFootwearMode = _footwearMode;
            while ((nextFootwearMode = (nextFootwearMode + 1) % FootwearModeCount) != (int)FootwearMode.Default)
            {
                bool changesFootwear = (FootwearMode)nextFootwearMode switch
                {
                    FootwearMode.Default => socks != defaultSocks || shoes > 0,
                    FootwearMode.KeepSocks => shoes > 0,
                    FootwearMode.RemoveSocks => socks > 0 || shoes > 0,
                    FootwearMode.RestoreSocks => socks != defaultSocks || shoes > 0,
                    _ => socks != defaultSocks || shoes > 0,
                };
                if (changesFootwear)
                {
                    break;
                }
            }
            var footwearOutfit = Outfit with
            {
                Socks = (FootwearMode)nextFootwearMode switch
                {
                    FootwearMode.Default => null,
                    FootwearMode.KeepSocks => socks,
                    FootwearMode.RemoveSocks => 0,
                    FootwearMode.RestoreSocks => null,
                    _ => null,
                },
                Shoes = nextFootwearMode == (int)FootwearMode.Default ? null : 0,
            };
            ChangeOutfit(footwearOutfit);
            _footwearMode = nextFootwearMode;
        }

        private WardrobeOutfit MemberOutfit()
        {
            var appearance = new CharacterAppearanceState((WardrobeSlot)_useCase, ClothingPreviewState.Dressed);

            return appearance.ReadOutfit(Member);
        }

        internal void CycleOutfit()
        {
            var wardrobeOutfit = MemberOutfit();
            int nextOuterwearMode = (_outerwearMode + 1) % OuterwearModeCount;
            if (wardrobeOutfit.UnderwearFlag == 0 && nextOuterwearMode is (int)OuterwearMode.FirstUnderwear or (int)OuterwearMode.SecondUnderwear)
            {
                nextOuterwearMode = (nextOuterwearMode + 1) % OuterwearModeCount;
            }

            bool usesReducedBodyVariant = Outfit.BodyVariant is (int)BodyVariant.ReducedDressed or (int)BodyVariant.ReducedUnderwear;
            var outerwearOutfit = Outfit with
            {
                BodyVariant = (OuterwearMode)nextOuterwearMode switch
                {
                    OuterwearMode.Dressed => usesReducedBodyVariant ? (int)BodyVariant.ReducedDressed : (int)BodyVariant.Dressed,
                    OuterwearMode.Naked => (int)BodyVariant.Naked,
                    OuterwearMode.FirstUnderwear or OuterwearMode.SecondUnderwear => usesReducedBodyVariant ? (int)BodyVariant.ReducedUnderwear : (int)BodyVariant.Underwear,
                    _ => usesReducedBodyVariant ? (int)BodyVariant.ReducedUnderwear : (int)BodyVariant.Underwear
                },
                HideSkirt = nextOuterwearMode != (int)OuterwearMode.Dressed,
                Socks = nextOuterwearMode == (int)OuterwearMode.Naked ? 0 : null,
                Shoes = nextOuterwearMode != (int)OuterwearMode.Dressed ? 0 : null,
            };
            ChangeOutfit(outerwearOutfit);
            _outerwearMode = nextOuterwearMode;
        }

        internal void ApplyDisplay(bool visible, Color? color)
        {
            _visual.Model.Visible = visible;
            EncounterSimpleBody.Apply(_visual.Model, color);
        }

        internal void SampleMatching(Role primary)
        {
            // 601C80 advances the S clip once and samples both rigs at its absolute frame.
            Sample(
                primary._elapsed,
                primary._firstWeight,
                primary._secondWeight,
                primary._variationFrame,
                primary);
        }

        internal void Sample(double elapsed, float firstWeight = 0, float secondWeight = 0, float? variationFrame = null, Role? primaryTiming = null)
        {
            _elapsed = elapsed;
            _firstWeight = firstWeight;
            _secondWeight = secondWeight;
            _variationFrame = variationFrame;
            var timing = primaryTiming?._motions ?? _motions;
            float frame = timing.Main.Frame(elapsed);
            global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Visual visual = _visual;
            visual.RelativeMotionFrame = frame - _motions.Main.MouthMotionOrigin;
            float mainFrame = frame;
            float firstVariationFrame = variationFrame ?? Relative(timing.FirstVariation);
            float secondVariationFrame = variationFrame ?? Relative(timing.SecondVariation);
            visual.Sample(
                mainFrame,
                firstVariationFrame,
                secondVariationFrame,
                firstWeight,
                secondWeight,
                elapsed);

            float Relative(Motion? variant)
            {
                if (variant is null)
                {
                    return 0;
                }

                float relativeFrame = frame - timing.Main.StartFrame + variant.StartFrame;

                return Mathf.Clamp(relativeFrame, variant.StartFrame, variant.EndFrame);
            }
        }
    }

    private sealed class LoopSequence(Motion initial, int voiceSlot)
    {
        internal int VoiceSlot
        {
            get;
        } = voiceSlot;

        internal Motion Initial
        {
            get;
        } = initial;
        internal Dictionary<int, MotionSet> Clips
        {
            get;
        } = [];
    }

    private readonly record struct TrackTransition(Motion? Outgoing, double Elapsed, float FadeSeconds, bool ResetPhysics);

    private sealed record MotionSet(
        Motion Main,
        Motion? FirstVariation = null,
        Motion? SecondVariation = null,
        LoopSequence? Sequence = null);
    private sealed record Prepared(
        Visual Visual,
        MotionSet Motions,
        BoundTrack[] Tracks,
        BoundTrack[] FirstVariationTracks,
        BoundTrack[] SecondVariationTracks);
    private readonly record struct BoundTrack(int Bone, Track Track, Transform3D? Fit);

    private sealed class Visual
    {
        private Action<float, float, double>? _animateFace;
        private readonly Action<int, CharacterFaceExpression?>? _changeFace;
        private readonly CharacterChestPhysics? _chestPhysics;
        private CharacterFaceExpression? _faceExpression;
        private Skeleton3D _rig = null!;
        private Node3D[] _attachments = [];
        private Transform3D[] _baseline = [];
        private readonly Dictionary<int, Transform3D> _fit = [];
        private BoundTrack[] _tracks = [];
        private BoundTrack[] _firstVariationTracks = [];
        private BoundTrack[] _secondVariationTracks = [];
        private BoundTrack[] _fadingTracks = [];
        private Motion? _fadingMotion;
        private float _fadingFrame;
        private float _fadeSeconds;
        private bool _rebuildPhysics;
        private readonly Dictionary<int, Transform3D> _fadingPose = [];
        private int _neck;
        private Transform3D _neckInverse;

        internal Action<int>? SelectModuleSkirt
        {
            get;
        }

        internal Visual(
            CharacterCard card,
            int useCase,
            Motion motion,
            CharacterModel.EncounterOutfit outfit,
            CharacterLightingBinding? lighting)
        {
            Member = card.Member;
            Outfit = outfit;
            var pose = motion.Tracks.ToDictionary(
                track => track.Name,
                track => track.At(motion.InitialFrame),
                StringComparer.Ordinal);
            var encounter = new CharacterModel.EncounterBinding(
                pose,
                BindRig,
                outfit,
                () => RelativeMotionFrame);
            var built = CharacterModel.Build(
                card,
                useCase,
                outdoorShoes: false,
                wardrobeMode: CharacterModel.WardrobePreviewMode.ReadOnly,
                conversationClip: null,
                encounter,
                lighting: lighting,
                bindFaceAnimation: BindFace);
            Model = built.Model;
            SelectModuleSkirt = built.SelectModuleSkirt;
            Physics = Model.GetNode<CharacterPhysics>("CharacterPhysics");
            _chestPhysics = Model.GetNodeOrNull<CharacterChestPhysics>("ChestPhysics");
            _changeFace = built.ChangeConversationPose;

            void BindFace(Action<float, float, double> animate)
            {
                _animateFace = animate;
            }

            void BindRig(Skeleton3D rig, Node3D[] attachments, Transform3D initialNeck)
            {
                _rig = rig;
                _neck = rig.FindBone(Neck);
                _neckInverse = initialNeck.AffineInverse();
                _attachments = attachments;
                int boneCount = rig.GetBoneCount();
                _baseline = Enumerable.Range(0, boneCount)
                    .Select(
                        rig.GetBonePose)
                    .ToArray();
                if (Member.Gender != 1)
                {
                    return;
                }

                foreach (var (name, unscaled) in pose)
                {
                    if (!name.StartsWith("a01_J_Mune", StringComparison.Ordinal) &&
                        !name.StartsWith("a01_J_Chiku", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int bone = rig.FindBone(name);
                    if (bone >= 0)
                    {
                        _fit[bone] = unscaled.AffineInverse() * _baseline[bone];
                    }
                }
            }
        }

        internal RosterMember Member
        {
            get;
        }

        internal Node3D Model
        {
            get;
        }

        internal CharacterPhysics Physics
        {
            get;
        }

        internal float RelativeMotionFrame
        {
            get; set;
        }

        internal void AnimateFace(
            CharacterFaceExpression expression,
            float eyes,
            float mouth,
            double delta)
        {
            if (_faceExpression != expression)
            {
                _changeFace?.Invoke(FaceOnlyClip, expression);
                _faceExpression = expression;
            }
            _animateFace?.Invoke(eyes, mouth, delta);
        }
        internal CharacterModel.EncounterOutfit Outfit
        {
            get;
        }

        internal BoundTrack[] Bind(Motion motion)
        {
            var bound = new List<BoundTrack>();
            foreach (var track in motion.Tracks)
            {
                int bone = _rig.FindBone(track.Name);
                if (bone >= 0)
                {
                    global::System.Collections.Generic.List<global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.BoundTrack> boundTracks = bound;
                    int boneIndex = bone;
                    global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.Track motionTrack = track;
                    global::Godot.Transform3D? fittingCorrection = _fit.TryGetValue(bone, out var fit) ? fit : null;
                    global::AAReborn.Characters.Rendering.HighDetail.EncounterMotion.BoundTrack boundTrack = new(boneIndex, motionTrack, fittingCorrection);
                    boundTracks.Add(boundTrack);
                }
            }
            if (_neck < 0 || bound.Count == 0)
            {
                string rigMismatchMessage = $"Encounter animation '{motion.Member}' does not match its character rig.";
                throw new InvalidDataException(rigMismatchMessage);
            }

            return bound.ToArray();
        }

        internal void SetTracks(
            BoundTrack[] tracks,
            BoundTrack[] firstVariationTracks,
            BoundTrack[] secondVariationTracks,
            TrackTransition transition)
        {
            _fadingTracks = transition.FadeSeconds > 0 ? _tracks : [];
            _fadingMotion = transition.FadeSeconds > 0 ? transition.Outgoing : null;
            _fadingFrame = transition.Outgoing?.Frame(transition.Elapsed) ?? 0;
            _fadeSeconds = transition.FadeSeconds;
            ResetTracks(_tracks);
            ResetTracks(_firstVariationTracks);
            ResetTracks(_secondVariationTracks);

            _tracks = tracks;
            _firstVariationTracks = firstVariationTracks;
            _secondVariationTracks = secondVariationTracks;
            _rebuildPhysics |= transition.ResetPhysics;

            void ResetTracks(BoundTrack[] previousTracks)
            {
                foreach (var track in previousTracks)
                {
                    if (!Physics.WritesBone(_rig, track.Bone))
                        _rig.SetBonePose(track.Bone, _baseline[track.Bone]);
                }
            }
        }

        internal void Sample(
            float frame,
            float firstFrame,
            float secondFrame,
            float firstWeight,
            float secondWeight,
            double elapsed)
        {
            _fadingPose.Clear();
            float fadeWeight = 1;
            if (_fadingMotion is { } outgoing && elapsed < _fadeSeconds)
            {
                float outgoingDelta = outgoing.Duration == 0 ? 0 : (float)((outgoing.EndFrame - outgoing.StartFrame) * elapsed / outgoing.Duration);
                float outgoingFrame = outgoing.Reverse ? _fadingFrame - outgoingDelta : _fadingFrame + outgoingDelta;
                outgoingFrame = Mathf.Clamp(outgoingFrame, outgoing.StartFrame, outgoing.EndFrame);
                fadeWeight = (float)(elapsed / _fadeSeconds);
                foreach (var (bone, track, fit) in _fadingTracks)
                {
                    var pose = track.At(outgoingFrame);
                    _fadingPose[bone] = fit is { } correction ? pose * correction : pose;
                }
            }

            bool resetPhysics = _rebuildPhysics && (_fadingTracks.Length == 0 || elapsed >= _fadeSeconds);
            if (resetPhysics && Model.IsInsideTree())
                Physics.RebuildForPose(ApplyPose);
            else
                ApplyPose();

            if (resetPhysics)
                _rebuildPhysics = false;

            // Render-frame samples can run after the physics tick. Apply its current result to the fresh pose.
            if (Model.IsInsideTree())
                _chestPhysics?.ApplyPose();

            void ApplyPose()
            {
                if (resetPhysics)
                    _rig.ResetBonePoses();

                foreach (var (bone, track, fit) in _tracks)
                {
                    if (!resetPhysics && Physics.WritesBone(_rig, bone))
                        continue;

                    var pose = track.At(frame);
                    var sampledLocalPose = fit is { } correction ? pose * correction : pose;
                    if (_fadingPose.TryGetValue(bone, out var fading))
                        sampledLocalPose = fading.InterpolateWith(sampledLocalPose, fadeWeight);

                    _rig.SetBonePose(bone, sampledLocalPose);
                }
                Blend(_firstVariationTracks, firstFrame, firstWeight);
                Blend(_secondVariationTracks, secondFrame, secondWeight);
                var headDelta = _rig.GetBoneGlobalPose(_neck) * _neckInverse;
                CharacterModel.MoveHead(_attachments, headDelta, resetPoses: resetPhysics);
            }

            void Blend(BoundTrack[] tracks, float overlayFrame, float variationWeight)
            {
                if (variationWeight <= 0)
                {
                    return;
                }

                foreach (var (bone, track, fit) in tracks)
                {
                    if (!resetPhysics && Physics.WritesBone(_rig, bone))
                        continue;

                    var pose = track.At(overlayFrame);
                    if (fit is { } correction)
                        pose *= correction;

                    _rig.SetBonePose(bone, _rig.GetBonePose(bone).InterpolateWith(pose, variationWeight));
                }
            }
        }
    }

    private sealed record Motion(
        string Member,
        int Slot,
        float Duration,
        float StartFrame,
        float EndFrame,
        int Cycles,
        bool Reverse,
        Track[] Tracks,
        int? NextSlot = null)
    {
        private const int HeaderSize = 10;
        private const int DurationOffset = 64;
        private const int StartFrameOffset = 72;
        private const int EndFrameOffset = 76;
        private const int CycleFlagOffset = 80;
        private const int CycleCountOffset = 81;
        private const int SuccessorFlagOffset = 82;
        private const int SuccessorSlotOffset = 83;
        private const int ReverseFlagOffset = 87;
        private const int MaximumTrackCount = 8192;
        private const int KeyPaddingSize = 8;

        internal float MouthMotionOrigin
        {
            get; init;
        }

        internal float InitialFrame
        {
            get
            {
                return Reverse ? EndFrame : StartFrame;
            }
        }

        internal float Frame(double elapsed)
        {
            double time = Math.Max(0, elapsed);
            double fraction = 0;
            if (Duration > 0)
            {
                double remainder = time % Duration;
                fraction = Cycles > 0 && time >= Duration * Cycles || time > 0 && remainder == 0 ? 1 : remainder / Duration;
            }

            float frameBlendWeight = (float)(Reverse ? 1 - fraction : fraction);

            return Mathf.Lerp(StartFrame, EndFrame, frameBlendWeight);
        }

        internal static byte[] ReadMember(string archive, string member)
        {
            return Assets.Instance.ReadMember(archive, member) ??
                throw new FileNotFoundException($"Original encounter animation '{member}' is missing.", member);
        }

        internal static Motion Read(string archive, string member, int slot)
        {
            byte[] motionBytes = ReadMember(archive, member);

            return Read(motionBytes, member, slot);
        }

        internal static Motion? ReadVariation(byte[] motionBytes, string member, int slot)
        {
            int clipByteOffset = HeaderSize + slot * CharacterPose.ClipSize;
            var clip = motionBytes.AsSpan(clipByteOffset, CharacterPose.ClipSize);
            var durationBytes = clip[DurationOffset..];
            float duration = BinaryPrimitives.ReadSingleLittleEndian(durationBytes);
            var startBytes = clip[StartFrameOffset..];
            float startFrame = BinaryPrimitives.ReadSingleLittleEndian(startBytes);
            var endBytes = clip[EndFrameOffset..];
            float endFrame = BinaryPrimitives.ReadSingleLittleEndian(endBytes);

            return duration == 0 && startFrame == 0 && endFrame == 0 ? null : Read(motionBytes, member, slot);
        }

        internal static Motion Read(byte[] motionBytes, string member, int slot, Motion? sampleWindow = null)
        {
            if (!CharacterPose.IsAnimationOnly(motionBytes) || !CharacterPose.IsClipIndex(slot))
            {
                string unsupportedFormatMessage = $"Original encounter animation '{member}' has an unsupported format.";
                throw new InvalidDataException(unsupportedFormatMessage);
            }

            int clipByteOffset = HeaderSize + slot * CharacterPose.ClipSize;
            var clip = motionBytes.AsSpan(clipByteOffset, CharacterPose.ClipSize);
            var durationBytes = clip[DurationOffset..];
            float duration = BinaryPrimitives.ReadSingleLittleEndian(durationBytes);
            var startBytes = clip[StartFrameOffset..];
            float startFrame = BinaryPrimitives.ReadSingleLittleEndian(startBytes);
            var endBytes = clip[EndFrameOffset..];
            float endFrame = BinaryPrimitives.ReadSingleLittleEndian(endBytes);
            if (!float.IsFinite(duration) || !float.IsFinite(startFrame) || !float.IsFinite(endFrame) ||
                duration < 0 || startFrame < 0 || endFrame < startFrame)
            {
                string invalidWindowMessage = $"Original encounter animation '{member}' has an invalid clip window.";
                throw new InvalidDataException(invalidWindowMessage);
            }

            int cycleCount = clip[CycleCountOffset];
            int cycles = clip[CycleFlagOffset] != 1 ? 1 : clip[SuccessorFlagOffset] == 1 ? Math.Max(1, cycleCount) : 0;
            int? nextSlot = null;
            if (clip[SuccessorFlagOffset] == 1)
            {
                var successorBytes = clip[SuccessorSlotOffset..ReverseFlagOffset];
                nextSlot = BinaryPrimitives.ReadInt32LittleEndian(successorBytes);
            }
            if (nextSlot is { } successor && !CharacterPose.IsClipIndex(successor))
            {
                string invalidSuccessorMessage = $"Original encounter animation '{member}' has an invalid successor clip.";
                throw new InvalidDataException(invalidSuccessorMessage);
            }

            using var stream = new MemoryStream(motionBytes, writable: false);
            using var reader = new BinaryReader(stream);
            stream.Position = HeaderSize + CharacterPose.ClipCount * CharacterPose.ClipSize;
            int trackCount = reader.ReadInt32();
            if (trackCount is < 1 or > MaximumTrackCount)
            {
                string invalidTrackCountMessage = $"Original encounter animation '{member}' has an invalid track count.";
                throw new InvalidDataException(invalidTrackCountMessage);
            }

            var tracks = new List<Track>(trackCount);
            float sampleStart = sampleWindow?.StartFrame ?? startFrame;
            float sampleEnd = sampleWindow?.EndFrame ?? endFrame;
            for (int trackIndex = 0; trackIndex < trackCount; trackIndex++)
            {
                var (name, keys, _) = CharacterPose.ReadTrackHeader(reader);
                long nextTrackByteOffset = stream.Position + keys * (long)CharacterPose.KeySize;
                var retained = new List<TransformKeyframe>();
                TransformKeyframe? before = null;
                for (int keyIndex = 0; keyIndex < keys; keyIndex++)
                {
                    int frame = reader.ReadInt32();
                    var keyframe = ReadKey(reader, frame);
                    if (frame < sampleStart)
                    {
                        before = keyframe;
                        continue;
                    }
                    if (before is { } precedingKeyframe)
                    {
                        retained.Add(precedingKeyframe);
                        before = null;
                    }
                    retained.Add(keyframe);
                    if (frame >= sampleEnd)
                    {
                        break;
                    }
                }
                if (before is { } last)
                {
                    retained.Add(last);
                }

                if (retained.Count > 0)
                {
                    var retainedKeys = retained.ToArray();
                    var retainedTrack = new Track(name, retainedKeys);
                    tracks.Add(retainedTrack);
                }

                stream.Position = nextTrackByteOffset;
            }

            var motionTracks = tracks.ToArray();

            // 0x50D100 uses the first clip's start frame for each 1/2, 3/4, ... pair.
            int mouthOriginSlot = slot > 0 && (slot & 1) == 0 ? slot - 1 : slot;
            float mouthOrigin = BinaryPrimitives.ReadSingleLittleEndian(motionBytes.AsSpan(HeaderSize + mouthOriginSlot * CharacterPose.ClipSize + StartFrameOffset));

            string motionMemberName = member;
            int clipSlot = slot;
            float durationSeconds = duration;
            float clipStartFrame = startFrame;
            float clipEndFrame = endFrame;
            int repeatCycles = cycles;
            bool isReversed = clip[ReverseFlagOffset] == 1;

            return new Motion(
                motionMemberName,
                clipSlot,
                durationSeconds,
                clipStartFrame,
                clipEndFrame,
                repeatCycles,
                isReversed,
                motionTracks,
                nextSlot)
            {
                MouthMotionOrigin = mouthOrigin
            };
        }

        private static TransformKeyframe ReadKey(BinaryReader reader, int frame)
        {
            float rotationX = reader.ReadSingle();
            float rotationY = reader.ReadSingle();
            float rotationZ = reader.ReadSingle();
            float rotationW = reader.ReadSingle();
            var rotation = new Quaternion(
                rotationX,
                rotationY,
                rotationZ,
                rotationW);
            reader.BaseStream.Position += KeyPaddingSize;
            var normalizedRotation = rotation.Normalized();
            var position = CharacterPose.ReadVector(reader);
            var scale = CharacterPose.ReadVector(reader);

            return new TransformKeyframe(
                frame,
                normalizedRotation,
                position,
                scale);
        }
    }

    private sealed record Track(string Name, TransformKeyframe[] Keys)
    {
        internal Transform3D At(float frame)
        {
            int upper = 0;
            while (upper < Keys.Length - 1 && Keys[upper].Frame < frame)
            {
                upper++;
            }

            var after = Keys[upper];
            var before = upper > 0 && after.Frame >= frame ? Keys[upper - 1] : after;
            float blend = before.Frame == after.Frame ? 0 : (frame - before.Frame) / (after.Frame - before.Frame);
            var rotation = before.Rotation.Slerp(after.Rotation, blend).Normalized();
            var scale = before.Scale.Lerp(after.Scale, blend);

            var basis = new Basis(rotation) * Basis.FromScale(scale);
            var position = before.Position.Lerp(after.Position, blend);

            return new Transform3D(basis, position);
        }
    }

    private readonly record struct TransformKeyframe(
        int Frame,
        Quaternion Rotation,
        Vector3 Position,
        Vector3 Scale);
}
