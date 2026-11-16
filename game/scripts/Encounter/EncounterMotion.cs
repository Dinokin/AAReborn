using System.Buffers.Binary;
using System.Text;
using Godot;

internal sealed class EncounterMotion
{
    private enum MaleDisplayMode
    {
        Dressed = 0,
        Bare = 1,
        Translucent = 2,
        Hidden = 3,
    }

    private enum BodyVariant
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
    private const int PrimaryPartsColumn = 3;
    private const int SecondaryPartsColumn = 4;
    private const char VaginalPart = '膣';
    private const int UnderwearControlExcludedStyle = 5;
    private const int MaleDisplayModeCount = (int)MaleDisplayMode.Hidden + 1;
    private const int FootwearModeCount = (int)FootwearMode.RestoreSocks + 1;
    private const int OuterwearModeCount = (int)OuterwearMode.SecondUnderwear + 1;
    private const int FilenameMinimumColumns = 3;
    private const int IntroMinimumColumns = 20;
    private const int FirstIntroPersonalityColumn = 6;
    private const int SocksRecordOffset = 5;
    private const int IndoorShoesRecordOffset = 6;
    private const int UnderwearRecordOffset = 0x49;
    private const float DefaultMaleOpacityPercentage = 80f;
    private const float OpacityPercentageScale = 100f;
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
    private int _maleDisplay = (int)MaleDisplayMode.Dressed;
    private EncounterStyle? _style;
    private bool _protection;
    private bool _outsideFinish;

    private EncounterMotion(Role primary, Role secondary, bool initiatorPrimary)
    {
        _primary = primary;
        _feminineRole = secondary;
        _initiator = initiatorPrimary ? primary : secondary;
        _recipient = initiatorPrimary ? secondary : primary;
        IntroCameraId = primary.Slot;
    }

    internal Node3D Initiator
    {
        get
        {
            return _initiator.Model;
        }
    }

    internal Node3D Recipient
    {
        get
        {
            return _recipient.Model;
        }
    }

    internal int IntroCameraId
    {
        get;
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

    internal static EncounterMotion Build(
        RosterMember initiator,
        RosterMember recipient,
        CampusEncounterRoute route = CampusEncounterRoute.Invitation,
        int useCase = 0,
        CharacterLightingBinding? initiatorLighting = null,
        CharacterLightingBinding? recipientLighting = null)
    {
        if (initiator.Gender is not (0 or 1) || recipient.Gender is not (0 or 1) ||
            initiator.Gender == 0 && recipient.Gender == 0)
        {
            throw new InvalidDataException("The original detailed encounter requires a female participant.");
        }

        // The original selector orders mixed pairs with the female character in the U role (0x48DEE0).
        bool initiatorPrimary = recipient.Gender == 1;
        var primary = initiatorPrimary ? initiator : recipient;
        var secondary = initiatorPrimary ? recipient : initiator;
        var (stem, heightMask) = ReadFilename("【導入】");
        int computedInitiatorGender = initiator.Gender;
        global::RosterMember computedSecondary = secondary;
        bool computedFemalePair = primary.Gender == secondary.Gender;
        var intro = SelectIntro(
            computedInitiatorGender,
            computedSecondary,
            computedFemalePair,
            route);
        // Native intro loader 0x4815B0 orders the two digits by animation role.
        int primaryHeight = (heightMask & PrimaryRoleFlag) == 0 ? DefaultMotionHeight : Height(primary);
        int secondaryHeight = (heightMask & SecondaryRoleFlag) == 0 ? DefaultMotionHeight : Height(secondary);
        global::System.FormattableString computedFormattable = $"{stem}{primaryHeight}{secondaryHeight}.xa";
        var suffix = FormattableString.Invariant(computedFormattable);
        string computedMember = "S" + suffix;
        var primaryMotion = Motion.Read(Archive, computedMember, intro.Slot);
        string computedMember2 = "U" + suffix;
        var secondaryMotion = Motion.Read(Archive, computedMember2, intro.Slot);
        global::RosterMember computedMember3 = primary;
        int computedUseCase = useCase;
        global::EncounterMotion.Motion computedMotion = primaryMotion;
        global::CharacterModel.EncounterOutfit computedOutfit = new(BodyVariant: (int)BodyVariant.Dressed, LiftSkirt: intro.LiftSkirt);
        global::CharacterLightingBinding? computedLighting = initiatorPrimary ? initiatorLighting : recipientLighting;
        var primaryRole = new Role(
            computedMember3,
            computedUseCase,
            computedMotion,
            computedOutfit,
            computedLighting);
        try
        {
            global::RosterMember computedMember4 = secondary;
            int computedUseCase2 = useCase;
            global::EncounterMotion.Motion computedMotion2 = secondaryMotion;
            int computedBodyVariant = intro.HalfDress ? (int)BodyVariant.ReducedDressed : (int)BodyVariant.Dressed;
            global::CharacterModel.EncounterOutfit computedOutfit2 = new(BodyVariant: computedBodyVariant, LiftSkirt: intro.LiftSkirt);
            global::CharacterLightingBinding? computedLighting2 = initiatorPrimary ? recipientLighting : initiatorLighting;
            var secondaryRole = new Role(
                computedMember4,
                computedUseCase2,
                computedMotion2,
                computedOutfit2,
                computedLighting2);
            var encounter = new EncounterMotion(primaryRole, secondaryRole, initiatorPrimary);
            if (GameSettings.Instance?.GetValue("system", "boy_transparency_enabled").AsBool() == true)
            {
                encounter._maleDisplay = (int)MaleDisplayMode.Translucent;
            }

            encounter.ApplyMaleDisplay();

            return encounter;
        }
        catch
        {
            primaryRole.Model.Free();
            throw;
        }
    }

    internal bool PreviewInitiatorIsPrimary(EncounterStyle style, bool swapRoles)
    {
        var primary = _primary;
        var feminine = _feminineRole;
        if (swapRoles != _rolesSwapped)
        {
            primary = primary == _initiator ? _recipient : _initiator;
            if (_initiator.Member.Gender == _recipient.Member.Gender)
            {
                feminine = feminine == _initiator ? _recipient : _initiator;
            }
        }
        if (style.ForcedPrimaryGender is { } gender && (primary == feminine) != (gender == 1))
        {
            primary = primary == _initiator ? _recipient : _initiator;
        }

        return primary == _initiator;
    }

    internal void StartPosition(
        EncounterStyle style,
        int? slot = null,
        bool swapRoles = false,
        float fadeSeconds = 0,
        bool initiatorExperienced = true,
        bool recipientExperienced = true)
    {
        var primary = _primary;
        var secondary = primary == _initiator ? _recipient : _initiator;
        var feminine = _feminineRole;
        if (swapRoles != _rolesSwapped)
        {
            (primary, secondary) = (secondary, primary);
            if (primary.Member.Gender == secondary.Member.Gender)
            {
                feminine = feminine == _initiator ? _recipient : _initiator;
            }
        }
        // Style priority uses the native 0/1 role assignment. Both characters can be female.
        if (style.ForcedPrimaryGender is { } gender && (primary == feminine) != (gender == 1))
        {
            (primary, secondary) = (secondary, primary);
        }

        var actSlots = EncounterStyle.LoadMotionSlots("【行為】");
        int motionSlot = slot ?? actSlots[0];
        global::System.FormattableString computedFormattable2 = $"jg2p09_{style.Category + StyleArchiveOffset:00}_00";
        string archive = FormattableString.Invariant(computedFormattable2);
        global::System.FormattableString computedFormattable3 = $"{style.Stem}_{Height(primary.Member)}{Height(secondary.Member)}.xa";
        string suffix = FormattableString.Invariant(computedFormattable3);
        string computedMember5 = "S" + suffix;
        var primaryMotion = ReadPosition(computedMember5);
        string computedMember6 = "U" + suffix;
        var secondaryMotion = ReadPosition(computedMember6, primaryMotion);
        global::EncounterMotion.Role computedPrimary = primary;
        global::EncounterMotion.MotionSet computedPrimaryMotion = primaryMotion;
        global::CharacterModel.EncounterOutfit computedPrimaryOutfit = Outfit(primary, PrimaryRoleFlag, style);
        global::EncounterMotion.Role computedSecondary2 = secondary;
        global::EncounterMotion.MotionSet computedSecondaryMotion = secondaryMotion;
        global::CharacterModel.EncounterOutfit computedSecondaryOutfit = Outfit(secondary, SecondaryRoleFlag, style);
        SetPairMotion(
            computedPrimary,
            computedPrimaryMotion,
            computedPrimaryOutfit,
            computedSecondary2,
            computedSecondaryMotion,
            computedSecondaryOutfit,
            fadeSeconds);
        if (style.Category is (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax)
        {
            bool primaryExperienced = primary == _initiator ? initiatorExperienced : recipientExperienced;
            bool secondaryExperienced = secondary == _initiator ? initiatorExperienced : recipientExperienced;
            if (primary.Member.Gender == 1 && !primaryExperienced && style.Fields[PrimaryPartsColumn].Contains(VaginalPart))
            {
                primary.ShowBlood();
            }
            if (secondary.Member.Gender == 1 && !secondaryExperienced && style.Fields[SecondaryPartsColumn].Contains(VaginalPart))
            {
                secondary.ShowBlood();
            }
        }

        _feminineRole = feminine;
        _rolesSwapped = swapRoles;
        _style = style;
        _outsideFinish = false;
        ApplyProtection();

        MotionSet ReadPosition(string member, MotionSet? primaryTiming = null)
        {
            var bytes = Motion.ReadMember(archive, member);
            var sampleWindow = style.Category >= (int)EncounterStyleCategory.CaressClimax ? primaryTiming?.Main : null;
            var main = Motion.Read(
                bytes,
                member,
                motionSlot,
                sampleWindow);
            if (style.Category >= (int)EncounterStyleCategory.CaressClimax)
            {
                var endingSlots = EncounterStyle.LoadMotionSlots("【絶頂】");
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
                var first = primaryTiming is not null && primaryTiming.First is null ? null : Motion.ReadVariation(bytes, member, firstSlot);
                var second = primaryTiming is not null && primaryTiming.Second is null ? null : Motion.ReadVariation(bytes, member, secondSlot);

                return new(main, first, second);
            }

            var sequence = new LoopSequence(main, actSlots[ActionVoiceMotionIndex]);
            int current = motionSlot;
            while (!sequence.Clips.ContainsKey(current))
            {
                var clip = current == motionSlot ? main : Motion.Read(bytes, member, current);
                int index = Array.IndexOf(actSlots, current);
                bool variations = index is 0 or 1 && actSlots.Length == LoopMotionSlotCount;
                global::System.Collections.Generic.Dictionary<int, global::EncounterMotion.MotionSet> receiverClips = sequence.Clips;
                int computedKey = current;
                global::EncounterMotion.Motion computedMain2 = clip;
                global::EncounterMotion.Motion? computedFirst2 = null;
                if (variations)
                {
                    int firstVariationSlot = actSlots[index + FirstVariationSlotOffset];
                    computedFirst2 = Motion.ReadVariation(bytes, member, firstVariationSlot);
                }
                global::EncounterMotion.Motion? computedSecond2 = null;
                if (variations)
                {
                    int secondVariationSlot = actSlots[index + SecondVariationSlotOffset];
                    computedSecond2 = Motion.ReadVariation(bytes, member, secondVariationSlot);
                }
                global::EncounterMotion.MotionSet computedValue = new(
                    computedMain2,
                    computedFirst2,
                    computedSecond2,
                    sequence);
                receiverClips.Add(computedKey, computedValue);
                if (clip.Cycles == 0 || clip.NextSlot is not { } next)
                {
                    break;
                }

                current = next;
            }

            return sequence.Clips[motionSlot];
        }

        static CharacterModel.EncounterOutfit Outfit(Role role, int roleBit, EncounterStyle style)
        {
            bool female = role.Member.Gender == 1;
            int body = role.Outfit.BodyVariant;
            // 0x4818F0 promotes a female role from 1/3 to 2/4 once and keeps the new body for later positions.
            if (female && (style.HalfDressRoles & roleBit) != 0 && body is (int)BodyVariant.Dressed or (int)BodyVariant.Underwear)
            {
                body++;
            }

            return role.Outfit with
            {
                BodyVariant = body,
                LiftSkirt = female && (style.SkirtLiftRoles & roleBit) != 0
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
        global::System.FormattableString computedFormattable4 = $"{stem}{primaryHeight}{secondaryHeight}.xa";
        string member = FormattableString.Invariant(computedFormattable4);
        global::EncounterMotion.Motion computedMain = Motion.Read("jg2p09_03_00", member, slot);
        var motions = new MotionSet(computedMain);
        SetPairMotion(
            primary,
            motions,
            primary.Outfit,
            secondary,
            motions,
            secondary.Outfit);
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
        var first = primary.Prepare(primaryMotion, primaryOutfit);
        Prepared second;
        try
        {
            second = secondary.Prepare(secondaryMotion, secondaryOutfit);
        }
        catch
        {
            if (first.Visual.Model.GetParent() is null)
            {
                first.Visual.Model.Free();
            }

            throw;
        }
        primary.Commit(first, fadeSeconds);
        secondary.Commit(second, fadeSeconds);
        primary.ResetLoopSequence(primaryMotion.Sequence);
        secondary.ResetLoopSequence(secondaryMotion.Sequence);
        _primary = primary;
        ApplyMaleDisplay();
        Sample(0);
    }

    internal EncounterWardrobeState WardrobeState(EncounterWardrobeControl control)
    {
        // 47F9A0 keeps visibility separate from enabled state. The selected female
        // role may change in a same-gender pair, so query it after each role swap.
        bool female = _feminineRole.Member.Gender == 1;
        bool visible = control switch
        {
            EncounterWardrobeControl.MaleDisplay => _initiator.Member.Gender != _recipient.Member.Gender,
            EncounterWardrobeControl.Skirt => female && _feminineRole.HasSkirt,
            EncounterWardrobeControl.Shoes => female,
            EncounterWardrobeControl.Underwear => female,
            EncounterWardrobeControl.Outfit => female,
            _ => throw new ArgumentOutOfRangeException(nameof(control), control, null),
        };
        if (control == EncounterWardrobeControl.Underwear)
        {
            int roleBit = _feminineRole == _primary ? PrimaryRoleFlag : SecondaryRoleFlag;
            // 47F9A0 clears visibility byte ESP+37 here, not the enabled array
            // beginning at ESP+3C. Available clothing controls remain enabled.
            visible = visible && _feminineRole.Outfit.BodyVariant != (int)BodyVariant.Naked && _feminineRole.WardrobeStyle != UnderwearControlExcludedStyle &&
                ((_style?.HalfDressRoles ?? 0) & roleBit) == 0;
        }

        return new(visible, true);
    }

    internal void ChangeWardrobe(EncounterWardrobeControl control)
    {
        if (WardrobeState(control) is not { Visible: true, Enabled: true })
        {
            return;
        }

        if (control == EncounterWardrobeControl.MaleDisplay)
        {
            var male = _initiator.Member.Gender == 0 ? _initiator : _recipient;
            if (male.Member.Gender != 0)
            {
                return;
            }

            int mode = (_maleDisplay + 1) % MaleDisplayModeCount;
            bool sameBody = male.Outfit.BodyVariant == (mode == (int)MaleDisplayMode.Dressed ? (int)BodyVariant.Dressed : (int)BodyVariant.Naked);
            // 0x47EB50 cycles dressed, bare, translucent and hidden.
            if (mode != (int)MaleDisplayMode.Hidden)
            {
                var changedOutfit = male.Outfit with
                {
                    BodyVariant = mode == (int)MaleDisplayMode.Dressed ? (int)BodyVariant.Dressed : (int)BodyVariant.Naked,
                    Socks = mode == (int)MaleDisplayMode.Dressed ? null : 0,
                    Shoes = mode == (int)MaleDisplayMode.Dressed ? null : 0,
                };
                male.ChangeOutfit(changedOutfit);
            }

            if (mode != (int)MaleDisplayMode.Hidden && sameBody)
            {
                male.ResetLighting();
            }

            _maleDisplay = mode;
            ApplyMaleDisplay();

            return;
        }

        var female = _feminineRole;
        var outfit = female.Outfit;
        switch (control)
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
                throw new ArgumentOutOfRangeException(nameof(control), control, null);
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
        byte[]? bytes = Assets.Instance.ReadMember("jg2e00_00_00", table);
        if (bytes is null)
        {
            return null;
        }

        var row = ShiftJis.GetString(bytes).Split('\n').Select(
            line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).FirstOrDefault(
            columns => columns.Length > (int)CameraFocusPoint.Pelvis + FirstFrameColumn && columns[0] == "0");
        if (row is null)
        {
            return null;
        }

        string frame = row[(int)point + FirstFrameColumn];
        // 47FFF0 uses the first three cached frames and these local offsets.
        var offset = point switch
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
                var position = rig.GetBoneGlobalPose(bone) * offset;

                return rig.ToGlobal(position);
            }
        }

        return null;
    }

    internal void ApplyDisplaySettings(bool resetMode)
    {
        if (resetMode)
        {
            _maleDisplay = GameSettings.Instance.GetValue("system", "boy_transparency_enabled").AsBool()
                ? (int)MaleDisplayMode.Translucent : (int)MaleDisplayMode.Dressed;
        }

        ApplyMaleDisplay();
    }

    private void ApplyMaleDisplay()
    {
        var male = _initiator.Member.Gender == 0 ? _initiator : _recipient;
        if (male.Member.Gender == 0)
        {
            male.ApplyDisplay(_maleDisplay);
        }
    }

    internal void SetProtection(bool enabled)
    {
        _protection = enabled;
        ApplyProtection();
    }

    private void ApplyProtection()
    {
        bool worn = _protection && !_outsideFinish && _style?.Category is (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax;
        int accessoryRoles = _style?.AccessoryRoles ?? 0;
        SetRole(_initiator);
        SetRole(_recipient);

        void SetRole(Role role)
        {
            int roleBit = role == _primary ? PrimaryRoleFlag : SecondaryRoleFlag;
            bool enabled = worn && role.Member.Gender == 0 && (accessoryRoles & roleBit) != 0;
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

    internal float RecoveryVariationDuration(bool second)
    {
        return _primary.VariationDuration(second);
    }

    internal void SampleRecovery(
        double elapsed,
        double variationElapsed,
        bool second,
        float weight)
    {
        float frame = _primary.VariationFrame(variationElapsed, second);
        float firstWeight = second ? 0 : weight;
        float secondWeight = second ? weight : 0;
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

        int offset = RosterCard.PreviewLength(card) + HeightCardOffset;
        if ((uint)offset >= card.Length || card[offset] > MaximumHeight)
        {
            throw new InvalidDataException("Encounter character height has no original intro animation.");
        }

        return card[offset];
    }

    private readonly record struct MotionFilename(string Stem, int HeightMask);

    private static MotionFilename ReadFilename(string section)
    {
        foreach (string[] row in ReadTable("H_FileName.lst"))
        {
            if (row.Length >= FilenameMinimumColumns && row[0] == section && row[1].Length > 0 && int.TryParse(row[2], out int mask))
            {
                return new(row[1], mask);
            }
        }
        string computedMessage4 = $"The original encounter filename '{section}' is missing.";
        throw new InvalidDataException(computedMessage4);
    }

    private readonly record struct Intro(int Slot, bool HalfDress, bool LiftSkirt);

    private static Intro SelectIntro(
        int initiatorGender,
        RosterMember secondary,
        bool femalePair,
        CampusEncounterRoute route)
    {
        int personalityGroup = CampusMotion.PersonalityMotionGroup(secondary.Personality);
        bool forced = route is CampusEncounterRoute.Forced or CampusEncounterRoute.ForcedByLovedOne;
        bool rut = GameSettings.Instance?.GetValue("additional", "everyone_in_mood").AsBool() ?? false;
        int highest = -1;
        var candidates = new List<Intro>();
        foreach (string[] row in ReadTable("H_Intro.lst"))
        {
            // 0x48DEE0 checks the recipient's motion group, force/interest flags and initiating gender.
            // Scene flags at +0x50/+0x60 and extra saved character conditions remain unset here.
            if (row.Length < IntroMinimumColumns || row[2] is not ("着" or "半") || row[FirstIntroPersonalityColumn + personalityGroup] == "0" ||
                !Matches(row[11], forced) ||
                (row[12] != "-" && row[12] != (initiatorGender == 0 ? "男" : "女")) ||
                !Matches(row[13], rut) || !Matches(row[14], false) || row[15] != "-" ||
                !Matches(row[16], femalePair) || row[17] != "-" || row[18] != "-" ||
                !int.TryParse(row[19], out int priority) || priority < highest ||
                !int.TryParse(row[0], out int slot) || !CharacterPose.IsClipIndex(slot))
            {
                continue;
            }

            if (priority > highest)
            {
                candidates.Clear();
                highest = priority;
            }
            global::System.Collections.Generic.List<global::EncounterMotion.Intro> receiverCandidates = candidates;
            int computedSlot2 = slot;
            bool computedHalfDress = row[2] == "半";
            bool computedLiftSkirt = row[3] == "1";
            global::EncounterMotion.Intro computedItem = new(computedSlot2, computedHalfDress, computedLiftSkirt);
            receiverCandidates.Add(computedItem);
        }
        if (candidates.Count == 0)
        {
            throw new InvalidDataException("No original encounter intro matches the pair and route.");
        }

        return candidates[Random.Shared.Next(candidates.Count)];

        static bool Matches(string field, bool value)
        {
            return field == "-" || field == (value ? "1" : "0");
        }
    }

    private static IEnumerable<string[]> ReadTable(string member)
    {
        var bytes = Assets.Instance.ReadMember(Tables, member) ??
            throw new FileNotFoundException($"Original encounter table '{member}' is missing.", member);
        string text = ShiftJis.GetString(bytes);
        using var rows = new StringReader(text);
        while (rows.ReadLine() is { } row)
        {
            yield return row.Split('\t', StringSplitOptions.TrimEntries);
        }
    }

    private sealed class Role
    {
        private readonly int _useCase;
        private readonly CharacterLightingBinding? _lighting;
        private Visual _visual = null!;
        private MotionSet _motions = null!;
        private double _elapsed;
        private float _firstWeight;
        private float _secondWeight;
        private float? _variationFrame;
        private bool _bloodVisible;
        private bool _wornCondom;
        private int _footwear = (int)FootwearMode.Default;
        private int _outerwear = (int)OuterwearMode.Dressed;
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
            RosterMember member,
            int useCase,
            Motion motion,
            CharacterModel.EncounterOutfit outfit,
            CharacterLightingBinding? lighting)
        {
            Member = member;
            _useCase = useCase;
            _lighting = lighting;
            Model = new Node3D
            {
                Name = "EncounterParticipant"
            };
            try
            {
                var motions = new MotionSet(motion);
                global::EncounterMotion.Prepared computedPrepared = Prepare(motions, outfit);
                Commit(computedPrepared);
            }
            catch
            {
                Model.Free();
                throw;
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
                var wardrobe = WardrobeFile.Read(Member);

                return WardrobeFile.StyleId(wardrobe, _useCase);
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

        internal float EndFrame => _motions.Main.End;

        internal bool HasRecoveryVariations
        {
            get
            {
                return _motions.First is { } first && first.End > first.Start && _motions.Second is { } second && second.End > second.Start;
            }
        }

        internal float VariationDuration(bool second)
        {
            var motion = second ? _motions.Second! : _motions.First!;

            return motion.Duration;
        }

        internal float VariationFrame(double elapsed, bool second)
        {
            var motion = second ? _motions.Second! : _motions.First!;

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
            double computedElapsed = _loopSequence is null ? elapsed : _loopElapsed;
            Sample(
                computedElapsed,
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
                main.NextSlot is { } next && _loopSequence.Clips.TryGetValue(next, out var following))
            {
                ActionBoundary = main.Slot == _loopSequence.VoiceSlot || following.Main.Slot == _loopSequence.VoiceSlot;
                SoundBoundary = following.Main.Slot == _loopSequence.Initial.Slot;
                SlapBoundary = following.Main.Slot == _loopSequence.VoiceSlot;
                // 6010F0 -> 600FF0 starts the configured successor at its own
                // boundary and resets the repeat counter; elapsed overshoot is discarded.
                global::EncounterMotion.Prepared computedPrepared2 = Prepare(following, Outfit);
                Commit(computedPrepared2);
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
            global::RosterMember computedMember7 = Member;
            int computedUseCase3 = _useCase;
            global::EncounterMotion.Motion computedMotion3 = motions.Sequence?.Initial ?? motions.Main;
            var visual = new Visual(
                computedMember7,
                computedUseCase3,
                computedMotion3,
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
                global::EncounterMotion.Visual computedVisual = visual;
                global::EncounterMotion.MotionSet computedMotions = motions;
                global::EncounterMotion.BoundTrack[] computedTracks = visual.Bind(motions.Main);
                global::EncounterMotion.BoundTrack[] computedFirst = motions.First is { } first ? visual.Bind(first) : [];
                global::EncounterMotion.BoundTrack[] computedSecond = motions.Second is { } second ? visual.Bind(second) : [];

                return new(
                    computedVisual,
                    computedMotions,
                    computedTracks,
                    computedFirst,
                    computedSecond);
            }
        }

        internal void Commit(Prepared prepared, float fadeSeconds = 0)
        {
            if (_visual != prepared.Visual)
            {
                // A full body Spawn reloads XL. Skirt/footwear controls only
                // update parts in AA2; our technical rebuild must retain lights.
                if (_visual is null || _visual.Outfit.BodyVariant != prepared.Visual.Outfit.BodyVariant)
                {
                    ResetLighting();
                    _bloodVisible = false;
                }

                if (_visual is { } prior)
                {
                    Model.RemoveChild(prior.Model);
                    prior.Model.Free();
                }
                _visual = prepared.Visual;
                Model.AddChild(_visual.Model);
            }
            CharacterBodyVisibility.SetBloodVisible(_visual.Model, _bloodVisible);
            CharacterModel.SetWornCondom(_visual.Model, _wornCondom);
            var outgoing = _motions?.Main;
            _motions = prepared.Motions;
            _visual.SetTracks(
                prepared.Tracks,
                prepared.First,
                prepared.Second,
                outgoing,
                _elapsed,
                fadeSeconds);
            Model.SetMeta("native_encounter_member", _motions.Main.Member);
            Model.SetMeta("native_encounter_slot", _motions.Main.Slot);
            Model.SetMeta("native_encounter_body_variant", Outfit.BodyVariant);
        }

        internal void ShowBlood()
        {
            _bloodVisible = true;
            CharacterBodyVisibility.SetBloodVisible(_visual.Model, true);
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

            global::EncounterMotion.Prepared computedPrepared3 = Prepare(_motions, outfit);
            Commit(computedPrepared3);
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
            var wardrobe = WardrobeFile.Read(Member);
            int recordOffset = _useCase * WardrobeFile.RecordSize;
            var record = wardrobe.Slice(recordOffset, WardrobeFile.RecordSize);
            int defaultSocks = record[SocksRecordOffset];
            int socks = Outfit.Socks ?? defaultSocks;
            int shoes = Outfit.Shoes ?? record[IndoorShoesRecordOffset];
            int mode = _footwear;
            while ((mode = (mode + 1) % FootwearModeCount) != (int)FootwearMode.Default)
            {
                bool changesFootwear = (FootwearMode)mode switch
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
            var outfit = Outfit with
            {
                Socks = (FootwearMode)mode switch
                {
                    FootwearMode.Default => null,
                    FootwearMode.KeepSocks => socks,
                    FootwearMode.RemoveSocks => 0,
                    FootwearMode.RestoreSocks => null,
                    _ => null,
                },
                Shoes = mode == (int)FootwearMode.Default ? null : 0,
            };
            ChangeOutfit(outfit);
            _footwear = mode;
        }

        internal void CycleOutfit()
        {
            var wardrobe = WardrobeFile.Read(Member);
            int recordOffset = _useCase * WardrobeFile.RecordSize;
            var record = wardrobe.Slice(recordOffset, WardrobeFile.RecordSize);
            int mode = (_outerwear + 1) % OuterwearModeCount;
            if (record[UnderwearRecordOffset] == 0 && mode is (int)OuterwearMode.FirstUnderwear or (int)OuterwearMode.SecondUnderwear)
            {
                mode = (mode + 1) % OuterwearModeCount;
            }

            bool reduced = Outfit.BodyVariant is (int)BodyVariant.ReducedDressed or (int)BodyVariant.ReducedUnderwear;
            var outfit = Outfit with
            {
                BodyVariant = (OuterwearMode)mode switch
                {
                    OuterwearMode.Dressed => reduced ? (int)BodyVariant.ReducedDressed : (int)BodyVariant.Dressed,
                    OuterwearMode.Naked => (int)BodyVariant.Naked,
                    OuterwearMode.FirstUnderwear or OuterwearMode.SecondUnderwear => reduced ? (int)BodyVariant.ReducedUnderwear : (int)BodyVariant.Underwear,
                    _ => reduced ? (int)BodyVariant.ReducedUnderwear : (int)BodyVariant.Underwear
                },
                HideSkirt = mode != (int)OuterwearMode.Dressed,
                Socks = mode == (int)OuterwearMode.Naked ? 0 : null,
                Shoes = mode != (int)OuterwearMode.Dressed ? 0 : null,
            };
            ChangeOutfit(outfit);
            _outerwear = mode;
        }

        internal void ApplyDisplay(int mode)
        {
            _visual.Model.Visible = mode != (int)MaleDisplayMode.Hidden;
            float transparency = mode == (int)MaleDisplayMode.Translucent
                ? 1f - (GameSettings.Instance?.GetValue("system", "boy_opacity").AsSingle() ?? DefaultMaleOpacityPercentage) / OpacityPercentageScale
                : 0f;
            foreach (var mesh in _visual.Model.GetChildren().OfType<MeshInstance3D>())
            {
                mesh.Transparency = transparency;
            }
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
            global::EncounterMotion.Visual receiverVisual = _visual;
            float computedFrame = frame;
            float computedFirstFrame = variationFrame ?? Relative(timing.First);
            float computedSecondFrame = variationFrame ?? Relative(timing.Second);
            receiverVisual.Sample(
                computedFrame,
                computedFirstFrame,
                computedSecondFrame,
                firstWeight,
                secondWeight,
                elapsed);

            float Relative(Motion? variant)
            {
                if (variant is null)
                {
                    return 0;
                }

                float relativeFrame = frame - timing.Main.Start + variant.Start;

                return Mathf.Clamp(relativeFrame, variant.Start, variant.End);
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

    private sealed record MotionSet(
        Motion Main,
        Motion? First = null,
        Motion? Second = null,
        LoopSequence? Sequence = null);
    private sealed record Prepared(
        Visual Visual,
        MotionSet Motions,
        BoundTrack[] Tracks,
        BoundTrack[] First,
        BoundTrack[] Second);
    private readonly record struct BoundTrack(int Bone, Track Track, Transform3D? Fit);

    private sealed class Visual
    {
        private Action<float, float, double>? _animateFace;
        private readonly Action<int, CharacterFaceExpression?>? _changeFace;
        private CharacterFaceExpression? _faceExpression;
        private Skeleton3D _rig = null!;
        private Node3D[] _attachments = [];
        private Transform3D[] _baseline = [];
        private readonly Dictionary<int, Transform3D> _fit = [];
        private BoundTrack[] _tracks = [];
        private BoundTrack[] _first = [];
        private BoundTrack[] _second = [];
        private BoundTrack[] _fadingTracks = [];
        private Motion? _fadingMotion;
        private float _fadingFrame;
        private float _fadeSeconds;
        private readonly Dictionary<int, Transform3D> _fadingPose = [];
        private int _neck;
        private Transform3D _neckInverse;

        internal Visual(
            RosterMember member,
            int useCase,
            Motion motion,
            CharacterModel.EncounterOutfit outfit,
            CharacterLightingBinding? lighting)
        {
            Outfit = outfit;
            var pose = motion.Tracks.ToDictionary(
                track => track.Name,
                track => track.At(motion.InitialFrame),
                StringComparer.Ordinal);
            var card = RosterCard.PreviewMember(member);
            var encounter = new CharacterModel.EncounterBinding(
                pose,
                BindRig,
                outfit);
            var built = CharacterModel.Build(
                card,
                useCase,
                outdoorShoes: false,
                editingPose: false,
                conversationClip: null,
                encounter,
                lighting: lighting,
                bindFaceAnimation: BindFace);
            Model = built.Model;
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
                if (member.Gender != 1)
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

        internal Node3D Model
        {
            get;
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
                    global::System.Collections.Generic.List<global::EncounterMotion.BoundTrack> receiverBound = bound;
                    int computedBone5 = bone;
                    global::EncounterMotion.Track computedTrack3 = track;
                    global::Godot.Transform3D? computedFit = _fit.TryGetValue(bone, out var fit) ? fit : null;
                    global::EncounterMotion.BoundTrack computedItem2 = new(computedBone5, computedTrack3, computedFit);
                    receiverBound.Add(computedItem2);
                }
            }
            if (_neck < 0 || bound.Count == 0)
            {
                string computedMessage5 = $"Encounter animation '{motion.Member}' does not match its character rig.";
                throw new InvalidDataException(computedMessage5);
            }

            return bound.ToArray();
        }

        internal void SetTracks(
            BoundTrack[] tracks,
            BoundTrack[] first,
            BoundTrack[] second,
            Motion? outgoing,
            double elapsed,
            float fadeSeconds)
        {
            _fadingTracks = fadeSeconds > 0 ? _tracks : [];
            _fadingMotion = fadeSeconds > 0 ? outgoing : null;
            _fadingFrame = outgoing?.Frame(elapsed) ?? 0;
            _fadeSeconds = fadeSeconds;
            foreach (var track in _tracks)
            {
                _rig.SetBonePose(track.Bone, _baseline[track.Bone]);
            }

            foreach (var track in _first)
            {
                _rig.SetBonePose(track.Bone, _baseline[track.Bone]);
            }

            foreach (var track in _second)
            {
                _rig.SetBonePose(track.Bone, _baseline[track.Bone]);
            }

            _tracks = tracks;
            _first = first;
            _second = second;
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
                float outgoingDelta = outgoing.Duration == 0 ? 0 : (float)((outgoing.End - outgoing.Start) * elapsed / outgoing.Duration);
                float outgoingFrame = outgoing.Reverse ? _fadingFrame - outgoingDelta : _fadingFrame + outgoingDelta;
                outgoingFrame = Mathf.Clamp(outgoingFrame, outgoing.Start, outgoing.End);
                fadeWeight = (float)(elapsed / _fadeSeconds);
                foreach (var (bone, track, fit) in _fadingTracks)
                {
                    var pose = track.At(outgoingFrame);
                    _fadingPose[bone] = fit is { } correction ? pose * correction : pose;
                }
            }

            foreach (var (bone, track, fit) in _tracks)
            {
                var pose = track.At(frame);
                global::Godot.Skeleton3D receiverRig = _rig;
                int computedBoneIdx = bone;
                global::Godot.Transform3D computedPose = fit is { } correction ? pose * correction : pose;
                if (_fadingPose.TryGetValue(bone, out var fading))
                {
                    computedPose = fading.InterpolateWith(computedPose, fadeWeight);
                }

                receiverRig.SetBonePose(computedBoneIdx, computedPose);
            }
            Blend(_first, firstFrame, firstWeight);
            Blend(_second, secondFrame, secondWeight);
            var neck = _rig.GetBoneGlobalPose(_neck);
            global::Godot.Node3D[] computedAttachments = _attachments;
            global::Godot.Transform3D computedHeadDelta = neck * _neckInverse;
            CharacterModel.MoveHead(computedAttachments, computedHeadDelta);

            void Blend(BoundTrack[] tracks, float overlayFrame, float weight)
            {
                if (weight <= 0)
                {
                    return;
                }

                foreach (var (bone, track, fit) in tracks)
                {
                    var pose = track.At(overlayFrame);
                    if (fit is { } correction)
                    {
                        pose *= correction;
                    }

                    global::Godot.Skeleton3D receiverRig2 = _rig;
                    int computedBoneIdx2 = bone;
                    global::Godot.Transform3D computedPose2 = _rig.GetBonePose(bone).InterpolateWith(pose, weight);
                    receiverRig2.SetBonePose(computedBoneIdx2, computedPose2);
                }
            }
        }
    }

    private sealed record Motion(
        string Member,
        int Slot,
        float Duration,
        float Start,
        float End,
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

        internal float InitialFrame
        {
            get
            {
                return Reverse ? End : Start;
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

            float weight = (float)(Reverse ? 1 - fraction : fraction);

            return Mathf.Lerp(Start, End, weight);
        }

        internal static byte[] ReadMember(string archive, string member)
        {
            return Assets.Instance.ReadMember(archive, member) ??
                throw new FileNotFoundException($"Original encounter animation '{member}' is missing.", member);
        }

        internal static Motion Read(string archive, string member, int slot)
        {
            byte[] bytes = ReadMember(archive, member);

            return Read(bytes, member, slot);
        }

        internal static Motion? ReadVariation(byte[] bytes, string member, int slot)
        {
            int offset = HeaderSize + slot * CharacterPose.ClipSize;
            var clip = bytes.AsSpan(offset, CharacterPose.ClipSize);
            var durationBytes = clip[DurationOffset..];
            float duration = BinaryPrimitives.ReadSingleLittleEndian(durationBytes);
            var startBytes = clip[StartFrameOffset..];
            float start = BinaryPrimitives.ReadSingleLittleEndian(startBytes);
            var endBytes = clip[EndFrameOffset..];
            float end = BinaryPrimitives.ReadSingleLittleEndian(endBytes);

            return duration == 0 && start == 0 && end == 0 ? null : Read(bytes, member, slot);
        }

        internal static Motion Read(byte[] bytes, string member, int slot, Motion? sampleWindow = null)
        {
            if (!CharacterPose.IsAnimationOnly(bytes) || !CharacterPose.IsClipIndex(slot))
            {
                string computedMessage6 = $"Original encounter animation '{member}' has an unsupported format.";
                throw new InvalidDataException(computedMessage6);
            }

            int offset = HeaderSize + slot * CharacterPose.ClipSize;
            var clip = bytes.AsSpan(offset, CharacterPose.ClipSize);
            var durationBytes = clip[DurationOffset..];
            float duration = BinaryPrimitives.ReadSingleLittleEndian(durationBytes);
            var startBytes = clip[StartFrameOffset..];
            float start = BinaryPrimitives.ReadSingleLittleEndian(startBytes);
            var endBytes = clip[EndFrameOffset..];
            float end = BinaryPrimitives.ReadSingleLittleEndian(endBytes);
            if (!float.IsFinite(duration) || !float.IsFinite(start) || !float.IsFinite(end) ||
                duration < 0 || start < 0 || end < start)
            {
                string computedMessage7 = $"Original encounter animation '{member}' has an invalid clip window.";
                throw new InvalidDataException(computedMessage7);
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
                string computedMessage8 = $"Original encounter animation '{member}' has an invalid successor clip.";
                throw new InvalidDataException(computedMessage8);
            }

            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new BinaryReader(stream);
            stream.Position = HeaderSize + CharacterPose.ClipCount * CharacterPose.ClipSize;
            int count = reader.ReadInt32();
            if (count is < 1 or > MaximumTrackCount)
            {
                string computedMessage9 = $"Original encounter animation '{member}' has an invalid track count.";
                throw new InvalidDataException(computedMessage9);
            }

            var tracks = new List<Track>(count);
            float sampleStart = sampleWindow?.Start ?? start;
            float sampleEnd = sampleWindow?.End ?? end;
            for (int track = 0; track < count; track++)
            {
                var (name, keys, _) = CharacterPose.ReadTrackHeader(reader);
                long next = stream.Position + keys * (long)CharacterPose.KeySize;
                var retained = new List<Key>();
                Key? before = null;
                for (int index = 0; index < keys; index++)
                {
                    int frame = reader.ReadInt32();
                    var key = ReadKey(reader, frame);
                    if (frame < sampleStart)
                    {
                        before = key;
                        continue;
                    }
                    if (before is { } previous)
                    {
                        retained.Add(previous);
                        before = null;
                    }
                    retained.Add(key);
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

                stream.Position = next;
            }

            var motionTracks = tracks.ToArray();

            string computedMember8 = member;
            int computedSlot = slot;
            float computedDuration = duration;
            float computedStart = start;
            float computedEnd = end;
            int computedCycles = cycles;
            bool computedReverse = clip[ReverseFlagOffset] == 1;

            return new Motion(
                computedMember8,
                computedSlot,
                computedDuration,
                computedStart,
                computedEnd,
                computedCycles,
                computedReverse,
                motionTracks,
                nextSlot);
        }

        private static Key ReadKey(BinaryReader reader, int frame)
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

            return new Key(
                frame,
                normalizedRotation,
                position,
                scale);
        }
    }

    private sealed record Track(string Name, Key[] Keys)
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

    private readonly record struct Key(
        int Frame,
        Quaternion Rotation,
        Vector3 Position,
        Vector3 Scale);
}
