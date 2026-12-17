using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Modules;
using AAReborn.Rendering;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed class EncounterMotion
{
    private const int PrimaryRoleFlag = 1;
    private const int SecondaryRoleFlag = 2;
    private const int DefaultMotionHeight = 1;
    private const int StyleArchiveOffset = 4;
    private const int LoopMotionSlotCount = 6;
    private const int ActionVoiceMotionIndex = 1;
    private const int FirstVariationSlotOffset = 2;
    private const int SecondVariationSlotOffset = 4;
    private const int ClimaxMotionIndex = 1;
    private const int CompletionMotionIndex = 2;
    private const int RecoveryMotionIndex = 5;
    private const int FirstEndingVariationOffset = 1;
    private const int SecondEndingVariationOffset = 2;
    private const char VaginalPart = '膣';
    private const int UnderwearControlExcludedStyle = 5;
    private const int BodyRoleDisplayModeCount = (int)BodyRoleDisplayMode.Hidden + 1;
    private const int FootwearModeCount = (int)FootwearMode.RestoreSocks + 1;
    private const int OuterwearModeCount = (int)OuterwearMode.SecondUnderwear + 1;
    private const int FaceOnlyClip = -1;

    private const string Archive = "jg2p09_02_00";
    private const string Neck = "a01_J_Neck_03";
    private const int MaximumHeight = 2;

    private readonly Role _initiator;
    private readonly Role _recipient;
    private BodyRoleDisplayMode _bodyRoleDisplayMode;
    private Role _feminineRole;
    private bool _outsideFinish;
    private Role _primary;
    private EncounterStyle? _style;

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

    internal bool Protection { get; private set; }

    internal Node3D Initiator => _initiator.Model;

    // 0x483310 selects role 0 even when both participants use female models.
    private Role BodyRole => _feminineRole == _initiator ? _recipient : _initiator;

    internal Node3D Recipient => _recipient.Model;

    internal int IntroMotionSlot { get; private set; }

    internal double Duration
    {
        get
        {
            if (_style is { Category: >= (int)EncounterStyleCategory.CaressClimax })
                return _primary.Duration;

            return Math.Max(_initiator.Duration, _recipient.Duration);
        }
    }

    internal bool PrimaryActionBoundary => _primary.ActionBoundary;
    internal bool PrimarySoundBoundary => _primary.SoundBoundary;

    internal bool PrimarySlapBoundary => _primary.SlapBoundary;

    // 481F80 checks both authored endpoints after the shared clock samples both actors.
    internal bool EndingMotionFinished => _initiator.ReachedClipEnd && _recipient.ReachedClipEnd;

    internal bool HasRecoveryVariations => _primary.HasRecoveryVariations;

    internal static PreparingPair PreparePair(Assets assets, CharacterModel.EncounterModelRequest initiator, CharacterModel.EncounterModelRequest recipient, CancellationToken cancellation) => new(new CharacterModel.PreparingCharacter(assets, initiator, cancellation), new CharacterModel.PreparingCharacter(assets, recipient, cancellation));

    internal void AnimateFace(bool initiator, CharacterFaceExpression expression, float eyes, float mouth, double delta)
    {
        Role role = initiator ? _initiator : _recipient;
        role.AnimateFace(expression, eyes, mouth, delta);
    }

    internal void ShowMouthLiquid(bool initiator)
    {
        Role role = initiator ? _initiator : _recipient;
        role.ShowMouthLiquid();
    }

    internal void RememberOralFinishes(bool initiatorHasMouthLiquid, bool recipientHasMouthLiquid)
    {
        _initiator.RestoreMouthLiquidOnReload = initiatorHasMouthLiquid;
        _recipient.RestoreMouthLiquidOnReload = recipientHasMouthLiquid;
    }

    internal static EncounterMotion Build(ParticipantModel initiator, ParticipantModel recipient, IntroSetup setup)
    {
        if (initiator.Member.Gender is not (0 or 1) || recipient.Member.Gender is not (0 or 1))
            throw new InvalidDataException("The detailed encounter requires supported character rigs.");

        bool femalePair = initiator.Member.Gender == 1 && recipient.Member.Gender == 1;
        bool initiatorPrimary = setup.Roles.InitiatorPrimary;
        ParticipantModel primary = initiatorPrimary ? initiator : recipient;
        ParticipantModel secondary = initiatorPrimary ? recipient : initiator;
        IntroPlayback intro = LoadIntro(primary.Member, secondary.Member, initiator.Member.Gender, setup.Forced);
        Role primaryRole = BuildRole(primary, intro.PrimaryMotion, false);

        try
        {
            Role secondaryRole = BuildRole(secondary, intro.SecondaryMotion, true);
            var encounter = new EncounterMotion(primaryRole, secondaryRole, initiatorPrimary);
            encounter.ApplyDisplaySettings(true);

            return encounter;
        }
        catch
        {
            primaryRole.Model.Free();

            throw;
        }

        Role BuildRole(ParticipantModel participant, Motion motion, bool secondary)
        {
            CharacterAppearanceState? appearance = participant.InitializeAppearance?.Invoke(participant.Appearance);

            if (appearance is not null || femalePair)
                participant = participant with { Appearance = appearance ?? participant.Appearance, IncludeStrapOn = femalePair };

            CharacterModel.PreparedEncounterModels? prepared = secondary == initiatorPrimary ? setup.Models?.Recipient : setup.Models?.Initiator;
            var role = new Role(participant, motion, InitialOutfit(participant, intro.Selection, secondary), prepared);
            participant.AppearanceLoaded?.Invoke();

            return role;
        }
    }

    private static IntroPlayback LoadIntro(RosterMember primary, RosterMember secondary, int initiatorGender, bool forced)
    {
        (string stem, int heightMask) = OriginalEncounterMotion.ReadFilename("【導入】");
        Intro intro = SelectIntro(initiatorGender, secondary, primary.Gender == 1 && secondary.Gender == 1, forced);
        // 0x4815B0 orders the height digits by the animation roles.
        int primaryHeight = (heightMask & PrimaryRoleFlag) == 0 ? DefaultMotionHeight : Height(primary);
        int secondaryHeight = (heightMask & SecondaryRoleFlag) == 0 ? DefaultMotionHeight : Height(secondary);
        string suffix = FormattableString.Invariant($"{stem}{primaryHeight}{secondaryHeight}.xa");

        return new IntroPlayback(Motion.Read(Archive, "S" + suffix, intro.Slot), Motion.Read(Archive, "U" + suffix, intro.Slot), intro);
    }

    private static CharacterModel.EncounterOutfit InitialOutfit(ParticipantModel participant, Intro intro, bool secondary)
    {
        CharacterAppearanceState appearance = participant.Appearance;
        var outfit = CharacterModel.EncounterOutfit.ForCampus(appearance.Clothing, participant.Footwear, appearance.ReadOutfit(participant.Member), appearance.Skirt);

        return ApplyIntroOutfit(outfit, intro, secondary);
    }

    private static CharacterModel.EncounterOutfit ApplyIntroOutfit(CharacterModel.EncounterOutfit outfit, Intro intro, bool secondary)
    {
        // 494EE0 reduces the second actor's current dressed or underwear variant when the intro requests it.
        int bodyVariant = outfit.BodyVariant;

        if (secondary && intro.HalfDress && bodyVariant is (int)BodyVariant.Dressed or (int)BodyVariant.Underwear)
            bodyVariant++;

        return outfit with { BodyVariant = bodyVariant, LiftSkirt = intro.LiftSkirt };
    }

    internal void SwapIntro(bool forced, EncounterPlaybackRoles roles)
    {
        Role primary = roles.InitiatorPrimary ? _initiator : _recipient;
        Role secondary = Opposite(primary);
        IntroPlayback intro = LoadIntro(primary.Member, secondary.Member, _initiator.Member.Gender, forced);
        SetPairMotion(new RoleMotion(primary, new MotionSet(intro.PrimaryMotion), ApplyIntroOutfit(primary.Outfit, intro.Selection, false)), new RoleMotion(secondary, new MotionSet(intro.SecondaryMotion), ApplyIntroOutfit(secondary.Outfit, intro.Selection, true)));
        IntroMotionSlot = primary.Slot;
        CompleteRoleSwap(roles);
    }

    private void CompleteRoleSwap(EncounterPlaybackRoles roles)
    {
        _feminineRole = roles.InitiatorFeminine ? _initiator : _recipient;

        ApplyBodyRoleDisplay();
        ApplyPositionAccessories();
    }

    private Role Opposite(Role role) => role == _initiator ? _recipient : _initiator;

    internal CharacterModel.EncounterOutfit ParticipantOutfit(bool initiator) => (initiator ? _initiator : _recipient).Outfit;

    internal CharacterModel.ConversationLiquid ParticipantLiquid(bool initiator)
    {
        Role role = initiator ? _initiator : _recipient;

        return new CharacterModel.ConversationLiquid(role.Member.Liquid.Skin.Snapshot(), CharacterModel.HasVisibleMouthLiquid(role.Model.GetNode<Node3D>("CharacterModel")));
    }

    internal void StartPosition(EncounterStyle style, int? slot, PositionPlayback playback)
    {
        Role primary = playback.Roles.InitiatorPrimary ? _initiator : _recipient;
        Role secondary = Opposite(primary);

        bool ending = style.Category >= (int)EncounterStyleCategory.CaressClimax;
        int[] motionSlots = OriginalEncounterCatalog.LoadMotionSlots(ending ? "【絶頂】" : "【行為】", Assets.Instance.ReadMember);
        int motionSlot = slot ?? motionSlots[0];
        FormattableString positionArchiveFormat = $"jg2p09_{style.Category + StyleArchiveOffset:00}_00";
        string archive = FormattableString.Invariant(positionArchiveFormat);
        FormattableString positionMotionNameFormat = $"{style.Stem}_{Height(primary.Member)}{Height(secondary.Member)}.xa";
        string suffix = FormattableString.Invariant(positionMotionNameFormat);
        string primaryMotionMember = "S" + suffix;
        MotionSet? primaryMotion = ReadPosition(primaryMotionMember, primary);
        string secondaryMotionMember = "U" + suffix;
        MotionSet? secondaryMotion = ReadPosition(secondaryMotionMember, secondary, primaryMotion);
        // 0x4818F0 continues the switch after an XA miss, leaving that role without animation.
        SetPairMotion(new RoleMotion(primary, primaryMotion ?? WithoutPositionTracks(primaryMotionMember, secondaryMotion), Outfit(primary, PrimaryRoleFlag, style)), new RoleMotion(secondary, secondaryMotion ?? WithoutPositionTracks(secondaryMotionMember, primaryMotion), Outfit(secondary, SecondaryRoleFlag, style)), playback);
        primary.SetGluteAnimationSides(style.ReadGluteAnimationSides(true));
        secondary.SetGluteAnimationSides(style.ReadGluteAnimationSides(false));

        if (style.Category is (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax)
        {
            bool primaryExperienced = primary == _initiator ? playback.InitiatorExperienced : playback.RecipientExperienced;
            bool secondaryExperienced = secondary == _initiator ? playback.InitiatorExperienced : playback.RecipientExperienced;

            if (primary.Member.Gender == 1 && !primaryExperienced && style.Parts(true).Contains(VaginalPart))
                primary.ShowBlood();

            if (secondary.Member.Gender == 1 && !secondaryExperienced && style.Parts(false).Contains(VaginalPart))
                secondary.ShowBlood();
        }

        _feminineRole = playback.Roles.InitiatorFeminine ? _initiator : _recipient;
        _style = style;
        _outsideFinish = false;
        ApplyBodyRoleDisplay();
        ApplyPositionAccessories();

        MotionSet WithoutPositionTracks(string member, MotionSet? timing)
        {
            if (timing is null)
                return new MotionSet(new Motion(member, motionSlot, 0, 0, 0, 1, false, []) { MissingAsset = true });

            // DEVIATION: original leaves this role without clip timing; now its partner supplies timing so playback can progress. Reason: Reborn's phase controller uses the primary role's clip timing.
            MotionSet empty = WithoutTracks(timing);

            if (!ending || timing.Sequence is not { } roleSequence)
                return empty;

            var sequence = new LoopSequence(archive, empty.Main, roleSequence.VoiceSlot);

            foreach ((int clipSlot, MotionSet clip) in roleSequence.Clips)
                sequence.Clips.Add(clipSlot, WithoutTracks(clip) with { Sequence = sequence });

            return sequence.Clips[motionSlot];

            MotionSet WithoutTracks(MotionSet clips) => new(WithoutTracksForClip(clips.Main), clips.FirstVariation is { } first ? WithoutTracksForClip(first) : null, clips.SecondVariation is { } second ? WithoutTracksForClip(second) : null);

            Motion WithoutTracksForClip(Motion clip) => clip with { Member = member, Tracks = [], MissingAsset = true };
        }

        MotionSet? ReadPosition(string member, Role role, MotionSet? primaryTiming = null)
        {
            if (!ending && role.ActiveLoop?.RestartAt(archive, member, motionSlot) is { } loaded)
                return loaded;

            if (Assets.Instance.ReadMember(archive, member) is not { } motionBytes)
                return null;

            var animation = new MotionFile(motionBytes, member);

            if (ending)
                return ReadEnding(animation, primaryTiming);

            Motion main = animation.Read(motionSlot);
            var sequence = new LoopSequence(archive, main, motionSlots[ActionVoiceMotionIndex]);
            int currentClipSlot = motionSlot;

            while (!sequence.Clips.ContainsKey(currentClipSlot))
            {
                Motion clip = currentClipSlot == motionSlot ? main : animation.Read(currentClipSlot);
                int actSlotIndex = Array.IndexOf(motionSlots, currentClipSlot);
                bool variations = actSlotIndex is 0 or 1 && motionSlots.Length == LoopMotionSlotCount;
                Dictionary<int, MotionSet> sequenceClipSets = sequence.Clips;
                int sequenceClipSlot = currentClipSlot;
                Motion? firstVariationMotion = null;

                if (variations)
                {
                    int firstVariationSlot = motionSlots[actSlotIndex + FirstVariationSlotOffset];
                    firstVariationMotion = animation.ReadVariation(firstVariationSlot);
                }

                Motion? secondVariationMotion = null;

                if (variations)
                {
                    int secondVariationSlot = motionSlots[actSlotIndex + SecondVariationSlotOffset];
                    secondVariationMotion = animation.ReadVariation(secondVariationSlot);
                }

                MotionSet sequenceMotionSet = new(clip, firstVariationMotion, secondVariationMotion, sequence);
                sequenceClipSets.Add(sequenceClipSlot, sequenceMotionSet);

                if (clip.Cycles == 0 || clip.NextSlot is not { } nextClipSlot)
                    break;

                currentClipSlot = nextClipSlot;
            }

            return sequence.Clips[motionSlot];
        }

        MotionSet ReadEnding(MotionFile animation, MotionSet? primaryTiming)
        {
            int endingIndex = Array.IndexOf(motionSlots, motionSlot);
            // 496490 clears the successor when entering the climax itself. The surrounding phases follow their XA links.
            Motion main = animation.Read(motionSlot, primaryTiming?.Main, endingIndex != ClimaxMotionIndex);

            if (endingIndex == CompletionMotionIndex && main.NextSlot is null)
                // 4967D0 restarts completion when it reaches the end of a clip without a successor.
                main = main with { Cycles = 0 };

            bool hasVariations = endingIndex is CompletionMotionIndex or RecoveryMotionIndex;
            Motion? first = hasVariations && (primaryTiming is null || primaryTiming.FirstVariation is not null) ? animation.ReadVariation(motionSlots[endingIndex + FirstEndingVariationOffset]) : null;
            Motion? second = hasVariations && (primaryTiming is null || primaryTiming.SecondVariation is not null) ? animation.ReadVariation(motionSlots[endingIndex + SecondEndingVariationOffset]) : null;
            Motion timing = primaryTiming?.Main ?? main;

            if (timing.Cycles == 0 || timing.NextSlot is null)
                return new MotionSet(main, first, second);

            var sequence = new LoopSequence(archive, main, motionSlots[ClimaxMotionIndex]);
            Motion clip = main;

            while (true)
            {
                sequence.Clips.Add(clip.Slot, new MotionSet(clip, first, second, sequence));

                if (timing.Cycles == 0 || timing.NextSlot is not { } next || sequence.Clips.ContainsKey(next))
                    break;

                Motion? primaryClip = primaryTiming?.Sequence?.Clips[next].Main;
                clip = animation.Read(next, primaryClip);

                if (endingIndex == CompletionMotionIndex && primaryClip is null && clip.NextSlot is null && clip.Cycles > 0)
                    clip = clip with { NextSlot = motionSlot };

                timing = primaryClip ?? clip;
            }

            return sequence.Clips[motionSlot];
        }

        static CharacterModel.EncounterOutfit Outfit(Role role, int roleBit, EncounterStyle style)
        {
            bool female = role.Member.Gender == 1;
            int body = role.Outfit.BodyVariant;

            // 0x4818F0 promotes a female role from 1/3 to 2/4 once and keeps the new body for later positions.
            if (female && (style.HalfDressRoleMask & roleBit) != 0 && body is (int)BodyVariant.Dressed or (int)BodyVariant.Underwear)
                body++;

            return role.Outfit with { BodyVariant = body, LiftSkirt = female && (style.SkirtLiftRoleMask & roleBit) != 0 };
        }
    }

    internal void StartOutsideFinish(int slot, EncounterPlaybackRoles roles)
    {
        Role primary = roles.InitiatorPrimary ? _initiator : _recipient;
        Role secondary = Opposite(primary);

        (string stem, int heightMask) = OriginalEncounterMotion.ReadFilename("【ブッカケ】");
        int primaryHeight = (heightMask & PrimaryRoleFlag) == 0 ? DefaultMotionHeight : Height(primary.Member);
        int secondaryHeight = (heightMask & SecondaryRoleFlag) == 0 ? DefaultMotionHeight : Height(secondary.Member);
        // 0x481770 attaches the same XA to both role rigs.
        FormattableString outsideFinishNameFormat = $"{stem}{primaryHeight}{secondaryHeight}.xa";
        string member = FormattableString.Invariant(outsideFinishNameFormat);
        var outsideFinishMotion = Motion.Read("jg2p09_03_00", member, slot);
        var motions = new MotionSet(outsideFinishMotion);
        SetPairMotion(new RoleMotion(primary, motions, primary.Outfit), new RoleMotion(secondary, motions, secondary.Outfit));
        _primary = primary;
        _outsideFinish = true;
        ApplyPositionAccessories();
        ApplyBodyRoleDisplay();
    }

    private void SetPairMotion(RoleMotion primary, RoleMotion secondary, PositionPlayback playback = default)
    {
        Prepared preparedPrimary = primary.Role.Prepare(primary.Motion, primary.Outfit);
        Prepared preparedSecondary;

        try
        {
            preparedSecondary = secondary.Role.Prepare(secondary.Motion, secondary.Outfit);
        }
        catch
        {
            preparedPrimary.Discard();

            throw;
        }

        // Move the stage after both models are ready and before either one's BPS bodies are registered.
        playback.PlaceActors?.Invoke();
        PhysicsReset reset = playback.PlaceActors is not null ? PhysicsReset.ClearSkirt : PhysicsReset.Rebuild;
        primary.Role.Commit(preparedPrimary, playback.FadeSeconds, reset);
        secondary.Role.Commit(preparedSecondary, playback.FadeSeconds, reset);
        primary.Role.ResetLoopSequence(primary.Motion.Sequence);
        secondary.Role.ResetLoopSequence(secondary.Motion.Sequence);
        _primary = primary.Role;
        Sample(0);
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
            visible = visible && _feminineRole.Outfit.BodyVariant != (int)BodyVariant.Naked && _feminineRole.WardrobeStyle != UnderwearControlExcludedStyle && ((_style?.HalfDressRoleMask ?? 0) & roleBit) == 0;
        }

        return visible;
    }

    internal void ChangeWardrobe(EncounterWardrobeControl wardrobeControl)
    {
        if (!IsWardrobeControlVisible(wardrobeControl))
            return;

        if (wardrobeControl == EncounterWardrobeControl.MaleDisplay)
        {
            Role bodyRole = BodyRole;
            var nextDisplayMode = (BodyRoleDisplayMode)(((int)_bodyRoleDisplayMode + 1) % BodyRoleDisplayModeCount);
            int nextBodyVariant = nextDisplayMode == BodyRoleDisplayMode.Dressed ? (int)BodyVariant.Dressed : (int)BodyVariant.Naked;
            bool keepsBodyVariant = bodyRole.Outfit.BodyVariant == nextBodyVariant;

            // 0x47EB50 cycles dressed, bare, translucent and hidden.
            if (nextDisplayMode != BodyRoleDisplayMode.Hidden)
            {
                CharacterModel.EncounterOutfit displayOutfit = bodyRole.Outfit with { BodyVariant = nextBodyVariant, CampusBarefoot = false, Socks = nextDisplayMode == BodyRoleDisplayMode.Dressed ? null : 0, Shoes = nextDisplayMode == BodyRoleDisplayMode.Dressed ? null : 0 };
                bodyRole.ChangeOutfit(displayOutfit);
            }

            if (nextDisplayMode != BodyRoleDisplayMode.Hidden && keepsBodyVariant)
                bodyRole.ResetLighting();

            _bodyRoleDisplayMode = nextDisplayMode;
            ApplyBodyRoleDisplay();

            return;
        }

        Role wardrobeRole = _feminineRole;
        CharacterModel.EncounterOutfit outfit = wardrobeRole.Outfit;

        switch (wardrobeControl)
        {
            case EncounterWardrobeControl.Skirt:
                outfit = outfit with { HideSkirt = !outfit.HideSkirt };

                break;
            case EncounterWardrobeControl.Shoes:
                wardrobeRole.CycleFootwear();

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
                wardrobeRole.CycleOutfit();

                return;
            case EncounterWardrobeControl.PartnerOutfit:
                BodyRole.CycleOutfit();

                return;
            case EncounterWardrobeControl.MaleDisplay:
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(wardrobeControl), wardrobeControl, null);
        }

        wardrobeRole.ChangeOutfit(outfit);
    }

    internal Vector3? FocusPoint(CameraFocusPoint point, bool initiatorFirst)
    {
        Role role = initiatorFirst ? _initiator : _recipient;

        if (role.Member.Gender != 1)
            role = role == _initiator ? _recipient : _initiator;

        return ReadFocusPoint(role, point);
    }

    internal Vector3? ParticipantFocusPoint(CameraFocusPoint point, bool initiator)
    {
        Role role = initiator ? _initiator : _recipient;

        if (!role.DisplayVisible)
            return null;

        return ReadFocusPoint(role, point);
    }

    private static Vector3? ReadFocusPoint(Role role, CameraFocusPoint point)
    {
        if (OriginalEncounterMotion.FocusFrames(role.Member.Gender) is not { } frames)
            return null;

        string frame = frames[(int)point];

        // 47FFF0 uses the first three cached frames and these local offsets.
        Vector3 localFocusOffset = point switch
        {
            CameraFocusPoint.Head => new Vector3(0, 1, 0),
            CameraFocusPoint.Chest => new Vector3(0, 0.5f, 0.5f),
            CameraFocusPoint.Pelvis => new Vector3(0, -0.5f, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(point), point, null)
        };

        foreach (CharacterSkeleton rig in role.Model.FindChildren("*", "Node3D", true, false).OfType<CharacterSkeleton>())
        {
            int bone = rig.FindBone(frame);

            if (bone >= 0)
            {
                Vector3 position = rig.GetBoneGlobalPose(bone) * localFocusOffset;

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
        Protection = enabled;
        ApplyPositionAccessories();
    }

    internal void ApplyModuleWardrobe(bool initiator, AauAppearanceWardrobeChange change)
    {
        Role role = initiator ? _initiator : _recipient;
        CharacterModel.EncounterOutfit outfit = role.Outfit;

        if (change.Clothing is { } clothing)
            outfit = outfit with { BodyVariant = (int)clothing, HideSkirt = clothing is ClothingPreviewState.Naked or ClothingPreviewState.Underwear or ClothingPreviewState.ReducedUnderwear, SkirtBranch = null };

        if (change.Skirt is { } skirt)
            outfit = outfit with { SkirtBranch = skirt, HideSkirt = skirt < 0, LiftSkirt = false };

        if (outfit != role.Outfit)
        {
            role.ChangeOutfit(outfit);

            if (role == BodyRole)
                ApplyBodyRoleDisplay();
        }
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

    internal void Sample(double elapsed)
    {
        if (_style is { Category: >= (int)EncounterStyleCategory.CaressClimax })
        {
            _primary.SampleCurrent(elapsed);
            Role secondary = _primary == _initiator ? _recipient : _initiator;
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
            Role secondary = _primary == _initiator ? _recipient : _initiator;
            secondary.SampleMatching(_primary);

            return;
        }

        _initiator.SampleLoop(elapsed, firstWeight, secondWeight);
        _recipient.SampleLoop(elapsed, firstWeight, secondWeight);
    }

    internal float RecoveryVariationDuration(bool useSecondVariation) => _primary.VariationDuration(useSecondVariation);

    internal void SampleRecovery(double elapsed, double variationElapsed, bool useSecondVariation, float variationWeight)
    {
        float frame = _primary.VariationFrame(variationElapsed, useSecondVariation);
        float firstWeight = useSecondVariation ? 0 : variationWeight;
        float secondWeight = useSecondVariation ? variationWeight : 0;
        _primary.SampleLoop(elapsed, firstWeight, secondWeight, frame);
        Role secondary = _primary == _initiator ? _recipient : _initiator;
        secondary.SampleMatching(_primary);
    }

    private static int Height(RosterMember member)
    {
        if (member.ModelCard is not { } card)
            throw new InvalidDataException("Encounter character card data is missing.");

        if (RosterCard.ReadOptionalCampusHeight(card) is not { } height || height > MaximumHeight)
            throw new InvalidDataException("Encounter character height has no original intro animation.");

        return height;
    }

    private static Intro SelectIntro(int initiatorGender, RosterMember secondary, bool femalePair, bool forced)
    {
        int personalityGroup = Assets.Instance.Personalities.MotionGroup(secondary.Personality);
        bool rut = GameSettings.Instance?.GetValue("additional", "everyone_in_mood").AsBool() ?? false;
        int highest = -1;
        var candidates = new List<Intro>();

        foreach (OriginalEncounterMotion.IntroOption option in OriginalEncounterMotion.Intros(personalityGroup, new OriginalEncounterMotion.IntroContext(initiatorGender, forced, rut, femalePair)))
        {
            if (option.Priority < highest)
                continue;

            if (option.Priority > highest)
            {
                candidates.Clear();
                highest = option.Priority;
            }

            candidates.Add(new Intro(option.Slot, option.HalfDress, option.LiftSkirt));
        }

        if (candidates.Count == 0)
            throw new InvalidDataException("No original encounter intro matches the pair and route.");

        return candidates[Random.Shared.Next(candidates.Count)];
    }

    internal sealed record ParticipantModel(RosterMember Member, CharacterAppearanceState Appearance, CampusFootwearMode Footwear, CharacterLightingBinding? Lighting)
    {
        internal Func<CharacterAppearanceState, CharacterAppearanceState>? InitializeAppearance { get; init; }
        internal Action? AppearanceLoaded { get; init; }
        internal bool IncludeStrapOn { get; init; }
    }

    internal readonly record struct IntroSetup(EncounterPlaybackRoles Roles, bool Forced)
    {
        internal PreparedPair? Models { get; init; }
    }

    internal sealed record PreparedPair(CharacterModel.PreparedEncounterModels? Initiator, CharacterModel.PreparedEncounterModels? Recipient);

    internal sealed record PreparingPair(CharacterModel.PreparingCharacter Initiator, CharacterModel.PreparingCharacter Recipient)
    {
        internal PreparedPair? ReadyModels()
        {
            CharacterModel.PreparedEncounterModels? first = Initiator.ReadyModels;
            CharacterModel.PreparedEncounterModels? second = Recipient.ReadyModels;

            return first is null && second is null ? null : new PreparedPair(first, second);
        }
    }

    internal readonly record struct PositionPlayback(EncounterPlaybackRoles Roles, float FadeSeconds = 0, bool InitiatorExperienced = true, bool RecipientExperienced = true)
    {
        internal Action? PlaceActors { get; init; }
    }

    private enum BodyRoleDisplayMode
    {
        Dressed = 0,
        Bare = 1,
        Translucent = 2,
        Hidden = 3
    }

    internal enum BodyVariant
    {
        Naked = 0,
        Dressed = 1,
        ReducedDressed = 2,
        Underwear = 3,
        ReducedUnderwear = 4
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

    private sealed record IntroPlayback(Motion PrimaryMotion, Motion SecondaryMotion, Intro Selection);

    private readonly record struct Intro(int Slot, bool HalfDress, bool LiftSkirt);

    private sealed class Role
    {
        private readonly ParticipantModel _participant;
        private bool _bloodVisible;
        private double _elapsed;
        private bool _encounterAccessoryVisible;
        private float _firstWeight;
        private int _footwearMode;
        private GluteAnimationSides _gluteAnimationSides;
        private double _loopAbsolute;
        private double _loopElapsed;
        private MotionSet _motions = null!;
        private int _outerwearMode;
        private float _secondWeight;
        private bool _useUpperCollisionLayers;
        private float? _variationFrame;
        private Visual _visual = null!;

        internal Role(ParticipantModel participant, Motion motion, CharacterModel.EncounterOutfit outfit, CharacterModel.PreparedEncounterModels? prepared)
        {
            _participant = participant;

            _footwearMode = (int)(outfit.BodyVariant == (int)BodyVariant.Naked
                ? FootwearMode.RemoveSocks
                : participant.Footwear switch
                {
                    CampusFootwearMode.Indoor or CampusFootwearMode.Outdoor => FootwearMode.Default,
                    CampusFootwearMode.SocksOnly => FootwearMode.KeepSocks,
                    CampusFootwearMode.Barefoot => FootwearMode.RemoveSocks,
                    _ => throw new ArgumentOutOfRangeException(nameof(participant))
                });

            _outerwearMode = (int)((BodyVariant)outfit.BodyVariant switch
            {
                BodyVariant.Naked => OuterwearMode.Naked,
                BodyVariant.Dressed or BodyVariant.ReducedDressed => OuterwearMode.Dressed,
                BodyVariant.Underwear or BodyVariant.ReducedUnderwear => OuterwearMode.FirstUnderwear,
                _ => throw new ArgumentOutOfRangeException(nameof(outfit))
            });

            Model = new Node3D { Name = "EncounterParticipant" };

            try
            {
                var motions = new MotionSet(motion);
                Prepared initialPreparedMotion = Prepare(motions, outfit, prepared);
                Commit(initialPreparedMotion);
            }
            catch
            {
                Model.Free();

                throw;
            }
        }

        internal bool ActionBoundary { get; private set; }
        internal bool SoundBoundary { get; private set; }
        internal bool SlapBoundary { get; private set; }
        internal bool RestoreMouthLiquidOnReload { get; set; }

        internal RosterMember Member => _participant.Member;
        internal Node3D Model { get; }

        internal CharacterModel.EncounterOutfit Outfit => _visual.Outfit;
        internal LoopSequence? ActiveLoop { get; private set; }

        internal bool HasSkirt => _visual.Model.GetMeta("encounter_skirt_available", false).AsBool();
        internal bool DisplayVisible => Model.IsVisibleInTree() && _visual.Model.Visible;
        internal int WardrobeStyle => MemberOutfit().Style;
        internal int Slot => _motions.Main.Slot;
        internal bool ReachedClipEnd => _visual.MotionFadeFinished(_elapsed) && _visual.RelativeMotionFrame >= _motions.Main.EndFrame - _motions.Main.MouthMotionOrigin;

        internal double Duration
        {
            get
            {
                Motion initial = ActiveLoop?.Initial ?? _motions.Main;

                return initial.Duration * Math.Max(1, initial.Cycles);
            }
        }

        internal bool HasRecoveryVariations => _motions.FirstVariation is { } firstVariation && firstVariation.EndFrame > firstVariation.StartFrame && _motions.SecondVariation is { } secondVariation && secondVariation.EndFrame > secondVariation.StartFrame;

        internal bool IncludesStrapOn => _participant.IncludeStrapOn;

        internal void AnimateFace(CharacterFaceExpression expression, float eyes, float mouth, double delta)
        {
            _visual.AnimateFace(expression, eyes, mouth, delta);
        }

        internal void UseUpperCollisionLayers()
        {
            _useUpperCollisionLayers = true;
            _visual.Physics.UseUpperCollisionLayers = true;
        }

        internal float VariationDuration(bool useSecondVariation)
        {
            Motion motion = useSecondVariation ? _motions.SecondVariation! : _motions.FirstVariation!;

            return motion.Duration;
        }

        internal float VariationFrame(double elapsed, bool useSecondVariation)
        {
            Motion motion = useSecondVariation ? _motions.SecondVariation! : _motions.FirstVariation!;

            return motion.Frame(elapsed);
        }

        internal void ResetLoopSequence(LoopSequence? sequence)
        {
            ActiveLoop = sequence;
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
            double clipElapsedSeconds = ActiveLoop is null ? elapsed : _loopElapsed;
            Sample(clipElapsedSeconds, _firstWeight, _secondWeight, _variationFrame);
        }

        internal void SampleLoop(double elapsed, float firstWeight, float secondWeight, float? variationFrame = null)
        {
            if (ActiveLoop is null)
            {
                Sample(elapsed, firstWeight, secondWeight, variationFrame);

                return;
            }

            AdvanceSequence(elapsed);
            Sample(_loopElapsed, firstWeight, secondWeight, variationFrame);
        }

        private void AdvanceSequence(double elapsed)
        {
            ActionBoundary = false;
            SoundBoundary = false;
            SlapBoundary = false;

            if (ActiveLoop is null)
                return;

            double loopElapsed = _loopElapsed;
            double elapsedDelta = elapsed - _loopAbsolute;
            _loopElapsed = loopElapsed + Math.Max(0, elapsedDelta);
            _loopAbsolute = elapsed;
            Motion main = _motions.Main;

            if (main.Slot == ActiveLoop.VoiceSlot && main.Duration > 0 && loopElapsed > 0 && (main.Cycles == 0 || loopElapsed <= main.Duration * main.Cycles))
            {
                double previousCycle = Math.Ceiling(loopElapsed / main.Duration);
                double currentCycle = Math.Ceiling(_loopElapsed / main.Duration);
                ActionBoundary = currentCycle > previousCycle;
                SlapBoundary = ActionBoundary;
            }

            if (main.Slot == ActiveLoop.Initial.Slot && main.Duration > 0 && loopElapsed > 0 && (main.Cycles == 0 || loopElapsed <= main.Duration * main.Cycles))
            {
                double previousCycle = Math.Ceiling(loopElapsed / main.Duration);
                double currentCycle = Math.Ceiling(_loopElapsed / main.Duration);
                SoundBoundary = currentCycle > previousCycle;
            }

            if (main.Duration > 0 && main.Cycles > 0 && _loopElapsed > main.Duration * main.Cycles && main.NextSlot is { } nextClipSlot && ActiveLoop.Clips.TryGetValue(nextClipSlot, out MotionSet? following))
            {
                ActionBoundary = main.Slot == ActiveLoop.VoiceSlot || following.Main.Slot == ActiveLoop.VoiceSlot;
                SoundBoundary = following.Main.Slot == ActiveLoop.Initial.Slot;
                SlapBoundary = following.Main.Slot == ActiveLoop.VoiceSlot;
                // 6010F0 -> 600FF0 changes the clip on the existing model and preserves its physics bodies.
                Prepared successorPreparedMotion = Prepare(following, Outfit);
                Commit(successorPreparedMotion, reset: PhysicsReset.Keep);
                _loopElapsed = 0;
            }
        }

        internal Prepared Prepare(MotionSet motions, CharacterModel.EncounterOutfit outfit, CharacterModel.PreparedEncounterModels? prepared = null)
        {
            // Rebuilding clothing midway through a chained cycle must retain
            // the position's original fitting anchor, rather than refitting the
            // body against whichever half happens to be active at that instant.
            Motion fitting = motions.Sequence?.Initial ?? motions.Main;
            bool sameMotion = ReferenceEquals(_motions, motions);

            if (_visual is { } existing)
            {
                if (existing.Outfit == outfit)
                    return Bind(existing, null);

                if (existing.PrepareClothing(_participant, fitting, outfit, sameMotion) is { } clothing)
                    try
                    {
                        return Bind(existing, clothing);
                    }
                    catch
                    {
                        clothing.Discard();

                        throw;
                    }
            }

            var visual = new Visual(_participant, fitting, outfit, prepared);

            try
            {
                return Bind(visual, null);
            }
            catch
            {
                visual.Model.Free();

                throw;
            }

            Prepared Bind(Visual visual, ClothingChange? clothing)
            {
                if (clothing?.Parts is not null && sameMotion && !visual.AddsBones(clothing))
                    return visual.KeepTracks(motions, clothing);

                CharacterRig? rig = clothing?.StagedRig;
                BoundTrack[] mainTracks = visual.Bind(motions.Main, rig);
                BoundTrack[] firstVariationTracks = motions.FirstVariation is { } firstVariation ? visual.Bind(firstVariation, rig) : [];
                BoundTrack[] secondVariationTracks = motions.SecondVariation is { } secondVariation ? visual.Bind(secondVariation, rig) : [];

                return new Prepared(visual, motions, mainTracks, firstVariationTracks, secondVariationTracks) { Clothing = clothing };
            }
        }

        private bool RequiresNativeModelLoad(CharacterModel.EncounterOutfit outfit) => _visual is null || _visual.Outfit.BodyVariant != outfit.BodyVariant;

        internal void Commit(Prepared prepared, float fadeSeconds = 0, PhysicsReset reset = PhysicsReset.Rebuild)
        {
            bool replacingVisual = _visual != prepared.Visual;
            bool changingClothing = replacingVisual || prepared.Clothing is not null;
            bool sameMotion = prepared.Clothing?.Parts is not null && ReferenceEquals(_motions, prepared.Motions);

            if (changingClothing && RequiresNativeModelLoad(prepared.Clothing?.Outfit ?? prepared.Visual.Outfit))
            {
                ResetLighting();
                _bloodVisible = false;

                if (prepared.Clothing is not null && Member.Gender == 1)
                    CharacterModel.SetMouthLiquidVisible(prepared.Visual.Model, Member.ModuleVisuals.Override(ModuleFacePart.MouthLiquid) == true);
            }

            if (replacingVisual)
            {
                if (_visual is { } prior)
                {
                    Model.RemoveChild(prior.Model);
                    prior.Model.Free();
                }

                _visual = prepared.Visual;
                _visual.SetGluteAnimationSides(_gluteAnimationSides);
                _visual.Physics.UseUpperCollisionLayers = _useUpperCollisionLayers;
                Model.AddChild(_visual.Model);
            }
            else if (prepared.Clothing is { } change)
            {
                _visual.ApplyClothing(change, sameMotion);
                _visual.SetGluteAnimationSides(_gluteAnimationSides);
            }

            if (changingClothing && Member.Gender == 1 && RestoreMouthLiquidOnReload)
                ShowMouthLiquid();

            CharacterBodyVisibility.SetBloodVisible(_visual.Model, _bloodVisible);

            if (changingClothing && _encounterAccessoryVisible)
                CharacterModel.SetEncounterAccessoryVisible(_visual.Model, Member.Gender == 0, true);

            if (sameMotion)
            {
                _visual.UpdatePartTracks(prepared);

                return;
            }

            Motion? outgoing = _motions?.Main;
            _motions = prepared.Motions;
            _visual.SetTracks(prepared.Tracks, prepared.FirstVariationTracks, prepared.SecondVariationTracks, new TrackTransition(outgoing, _elapsed, fadeSeconds, changingClothing && reset == PhysicsReset.Keep ? PhysicsReset.Rebuild : reset));
            Model.SetMeta("native_encounter_member", _motions.Main.Member);
            Model.SetMeta("native_encounter_slot", _motions.Main.Slot);
            Model.SetMeta("native_encounter_body_variant", Outfit.BodyVariant);
        }

        internal void ShowBlood()
        {
            _bloodVisible = true;
            CharacterBodyVisibility.SetBloodVisible(_visual.Model, true);
        }

        internal void SetGluteAnimationSides(GluteAnimationSides sides)
        {
            _gluteAnimationSides = sides;
            _visual.SetGluteAnimationSides(sides);
        }

        internal void ShowMouthLiquid()
        {
            Member.ModuleVisuals.Observe(ModuleFacePart.MouthLiquid, true);
            CharacterModel.SetMouthLiquidVisible(_visual.Model, Member.ModuleVisuals.Override(ModuleFacePart.MouthLiquid) != false);
        }

        internal void SetEncounterAccessory(bool enabled)
        {
            if (_encounterAccessoryVisible == enabled)
                return;

            _encounterAccessoryVisible = enabled;
            CharacterModel.SetEncounterAccessoryVisible(_visual.Model, Member.Gender == 0, enabled);
        }

        internal void ChangeOutfit(CharacterModel.EncounterOutfit outfit)
        {
            if (outfit == Outfit)
                return;

            Prepared outfitPreparedMotion = Prepare(_motions, outfit);
            Commit(outfitPreparedMotion);
            Sample(_elapsed, _firstWeight, _secondWeight, _variationFrame);
        }

        internal void ResetLighting()
        {
            _participant.Lighting?.Actor.Reset();
        }

        internal void CycleFootwear()
        {
            EncounterClothing.FootwearState current = _visual.Footwear;
            int nextFootwearMode = _footwearMode;

            while ((nextFootwearMode = (nextFootwearMode + 1) % FootwearModeCount) != (int)FootwearMode.Default)
            {
                bool changesFootwear = (FootwearMode)nextFootwearMode switch
                {
                    FootwearMode.Default => current.SocksChanged || current.Shoes,
                    FootwearMode.KeepSocks => current.Shoes,
                    FootwearMode.RemoveSocks => current.Socks || current.Shoes,
                    FootwearMode.RestoreSocks => current.SocksChanged || current.Shoes,
                    _ => throw new ArgumentOutOfRangeException(nameof(nextFootwearMode))
                };

                if (changesFootwear)
                    break;
            }

            CharacterModel.EncounterOutfit footwearOutfit = Outfit with
            {
                CampusBarefoot = (FootwearMode)nextFootwearMode == FootwearMode.KeepSocks && Outfit.CampusBarefoot,
                Socks = (FootwearMode)nextFootwearMode switch
                {
                    FootwearMode.Default => null,
                    FootwearMode.KeepSocks => Outfit.Socks,
                    FootwearMode.RemoveSocks => 0,
                    FootwearMode.RestoreSocks => null,
                    _ => null
                },
                Shoes = nextFootwearMode == (int)FootwearMode.Default ? null : 0
            };

            ChangeOutfit(footwearOutfit);
            _footwearMode = nextFootwearMode;
        }

        private WardrobeOutfit MemberOutfit() => _participant.Appearance.ReadOutfit(Member);

        internal void CycleOutfit()
        {
            WardrobeOutfit wardrobeOutfit = MemberOutfit();

            // The male display button may have changed this actor's clothing before a role swap.
            int currentOuterwearMode = Member.Gender == 0
                ? (BodyVariant)Outfit.BodyVariant switch
                {
                    BodyVariant.Naked => (int)OuterwearMode.Naked,
                    BodyVariant.Dressed or BodyVariant.ReducedDressed => (int)OuterwearMode.Dressed,
                    BodyVariant.Underwear or BodyVariant.ReducedUnderwear => _outerwearMode,
                    _ => throw new ArgumentOutOfRangeException(nameof(Outfit))
                }
                : _outerwearMode;

            int nextOuterwearMode = (currentOuterwearMode + 1) % OuterwearModeCount;

            if (wardrobeOutfit.UnderwearFlag == 0 && nextOuterwearMode is (int)OuterwearMode.FirstUnderwear or (int)OuterwearMode.SecondUnderwear)
                nextOuterwearMode = (nextOuterwearMode + 1) % OuterwearModeCount;

            bool usesReducedBodyVariant = Outfit.BodyVariant is (int)BodyVariant.ReducedDressed or (int)BodyVariant.ReducedUnderwear;

            CharacterModel.EncounterOutfit outerwearOutfit = Outfit with
            {
                BodyVariant = (OuterwearMode)nextOuterwearMode switch
                {
                    OuterwearMode.Dressed => usesReducedBodyVariant ? (int)BodyVariant.ReducedDressed : (int)BodyVariant.Dressed,
                    OuterwearMode.Naked => (int)BodyVariant.Naked,
                    OuterwearMode.FirstUnderwear or OuterwearMode.SecondUnderwear => usesReducedBodyVariant ? (int)BodyVariant.ReducedUnderwear : (int)BodyVariant.Underwear,
                    _ => usesReducedBodyVariant ? (int)BodyVariant.ReducedUnderwear : (int)BodyVariant.Underwear
                },
                HideSkirt = nextOuterwearMode != (int)OuterwearMode.Dressed,
                CampusBarefoot = false,
                Socks = nextOuterwearMode == (int)OuterwearMode.Naked ? 0 : null,
                Shoes = nextOuterwearMode != (int)OuterwearMode.Dressed ? 0 : null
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
            if (Slot != primary.Slot && ActiveLoop is { } sequence && sequence.Clips.TryGetValue(primary.Slot, out MotionSet? following))
                Commit(Prepare(following, Outfit), reset: PhysicsReset.Keep);

            Sample(primary._elapsed, primary._firstWeight, primary._secondWeight, primary._variationFrame, primary);
        }

        internal void Sample(double elapsed, float firstWeight, float secondWeight, float? variationFrame = null, Role? primaryTiming = null)
        {
            _elapsed = elapsed;
            _firstWeight = firstWeight;
            _secondWeight = secondWeight;
            _variationFrame = variationFrame;
            MotionSet timing = primaryTiming?._motions ?? _motions;
            float frame = timing.Main.Frame(elapsed);
            Visual visual = _visual;
            visual.RelativeMotionFrame = frame - _motions.Main.MouthMotionOrigin;
            float firstVariationFrame = variationFrame ?? Relative(timing.FirstVariation);
            float secondVariationFrame = variationFrame ?? Relative(timing.SecondVariation);
            visual.Sample(frame, firstVariationFrame, secondVariationFrame, firstWeight, secondWeight, elapsed);

            float Relative(Motion? variant)
            {
                if (variant is null)
                    return 0;

                float relativeFrame = frame - timing.Main.StartFrame + variant.StartFrame;

                return Mathf.Clamp(relativeFrame, variant.StartFrame, variant.EndFrame);
            }
        }
    }

    private sealed class LoopSequence(string archive, Motion initial, int voiceSlot)
    {
        internal int VoiceSlot { get; } = voiceSlot;
        internal Motion Initial { get; } = initial;
        internal Dictionary<int, MotionSet> Clips { get; } = [];

        internal MotionSet? RestartAt(string requestedArchive, string member, int slot)
        {
            if (requestedArchive != archive || Initial.Member != member || !Clips.TryGetValue(slot, out MotionSet? clip))
                return null;

            if (slot == Initial.Slot)
                return clip;

            // The starting slot sets the fitting pose and the sound boundary for the restarted sequence.
            var restarted = new LoopSequence(archive, clip.Main, VoiceSlot);

            while (!restarted.Clips.ContainsKey(clip.Main.Slot))
            {
                restarted.Clips.Add(clip.Main.Slot, clip with { Sequence = restarted });

                if (clip.Main.Cycles == 0 || clip.Main.NextSlot is not { } next)
                    break;

                clip = Clips[next];
            }

            return restarted.Clips[slot];
        }
    }

    private enum PhysicsReset
    {
        Keep,
        Rebuild,
        ClearSkirt
    }

    private readonly record struct TrackTransition(Motion? Outgoing, double Elapsed, float FadeSeconds, PhysicsReset Reset);

    private readonly record struct RoleMotion(Role Role, MotionSet Motion, CharacterModel.EncounterOutfit Outfit);

    private sealed record MotionSet(Motion Main, Motion? FirstVariation = null, Motion? SecondVariation = null, LoopSequence? Sequence = null);

    private sealed record Prepared(Visual Visual, MotionSet Motions, BoundTrack[] Tracks, BoundTrack[] FirstVariationTracks, BoundTrack[] SecondVariationTracks)
    {
        internal ClothingChange? Clothing { get; init; }

        internal void Discard()
        {
            if (Clothing is not null)
                Clothing.Discard();
            else if (Visual.Model.GetParent() is null)
                Visual.Model.Free();
        }
    }

    private sealed record ClothingChange(CharacterModel.EncounterOutfit Outfit, CharacterModel.BuildResult? Body, EncounterClothing.Change? Parts)
    {
        internal CharacterRig? StagedRig => Body?.Clothing?.Rig ?? Parts?.Staging?.Rig;

        internal void Discard()
        {
            Body?.Model.Free();
            Parts?.Staging?.Model.Free();
        }
    }

    private struct BoundTrack(int bone, Track track, Transform3D? fit)
    {
        private int _upper;

        internal int Bone { get; } = bone;

        internal Transform3D At(float frame)
        {
            _upper = track.UpperKey(frame, _upper);
            Transform3D pose = track.Interpolate(frame, _upper);

            return fit is { } correction ? pose * correction : pose;
        }
    }

    private sealed class Visual
    {
        private readonly CharacterModel.EncounterBinding _binding;
        private readonly byte[]? _card;
        private readonly AauMemberAppearance? _cardStyle;
        private readonly Action<int, CharacterFaceExpression?>? _changeFace;
        private readonly Dictionary<int, Transform3D> _fadingPose = [];
        private readonly Dictionary<int, Transform3D> _fit = [];
        private readonly Motion _fittingMotion;
        private CharacterModel.EncounterAnatomyAttachment? _anatomyAttachment;
        private bool _anatomyFollowsPelvis;
        private Action<float, float, double>? _animateFace;
        private Node3D[] _attachments = [];
        private Transform3D[] _baseline = [];
        private NativeAnimation.Bone[] _batch = [];
        private CharacterSkeleton.JointPose[] _changes = [];
        private CharacterChestPhysics? _chestPhysics;
        private EncounterClothing _clothing;
        private CharacterFaceExpression? _faceExpression;
        private float _fadeSeconds;
        private float _fadingFrame;
        private Motion? _fadingMotion;
        private BoundTrack[] _fadingTracks = [];
        private BoundTrack[] _firstVariationTracks = [];
        private CharacterGlutePhysics? _glutePhysics;
        private int _neck;
        private Transform3D _neckInverse;
        private PhysicsReset _pendingPhysicsReset;
        private CharacterSkeleton _rig = null!;
        private BoundTrack[] _secondVariationTracks = [];
        private bool _skirtCarrierChanged;
        private BoundTrack[] _tracks = [];

        internal Visual(ParticipantModel participant, Motion motion, CharacterModel.EncounterOutfit outfit, CharacterModel.PreparedEncounterModels? prepared)
        {
            Member = participant.Member;
            Outfit = outfit;
            _fittingMotion = motion;
            _card = Member.ModelCard;
            _cardStyle = Member.ActiveAauAppearance;
            var pose = motion.Tracks.ToDictionary(static track => track.Name, track => track.At(motion.InitialFrame), StringComparer.Ordinal);
            _binding = new CharacterModel.EncounterBinding(pose, BindRig, outfit, () => RelativeMotionFrame) { IncludeStrapOn = participant.IncludeStrapOn };
            CharacterModel.BuildResult built = CharacterModel.Build(Member, (int)participant.Appearance.Outfit, participant.Footwear == CampusFootwearMode.Outdoor, CharacterModel.WardrobePreviewMode.ReadOnly, null, _binding, lighting: participant.Lighting, bindFaceAnimation: BindFace, preparedModels: prepared);
            Model = built.Model;
            _clothing = built.Clothing!;
            Physics = Model.GetNode<CharacterPhysics>("CharacterPhysics");
            _chestPhysics = Model.GetNodeOrNull<CharacterChestPhysics>("ChestPhysics");
            _glutePhysics = Model.GetNodeOrNull<CharacterGlutePhysics>("GlutePhysics");
            _changeFace = built.ChangeConversationPose;

            void BindFace(Action<float, float, double> animate)
            {
                _animateFace = animate;
            }

            void BindRig(CharacterSkeleton rig, Node3D[] attachments, Transform3D initialNeck, CharacterModel.EncounterAnatomyAttachment? anatomyAttachment)
            {
                _rig = rig;
                _neck = rig.FindBone(Neck);
                _neckInverse = initialNeck.AffineInverse();
                _attachments = attachments;
                _anatomyAttachment = anatomyAttachment;
                _baseline = new Transform3D[rig.GetBoneCount()];
                rig.CopyPoses(_baseline);

                BindFittingCorrections(0);
            }
        }

        internal RosterMember Member { get; }
        internal Node3D Model { get; }
        internal CharacterPhysics Physics { get; }
        internal EncounterClothing.FootwearState Footwear => _clothing.CurrentFootwear;
        internal float RelativeMotionFrame { get; set; }

        internal CharacterModel.EncounterOutfit Outfit { get; private set; }

        internal void SetGluteAnimationSides(GluteAnimationSides sides)
        {
            _glutePhysics?.SetAnimatedSides(sides);
        }

        internal void AnimateFace(CharacterFaceExpression expression, float eyes, float mouth, double delta)
        {
            if (_faceExpression != expression)
            {
                _changeFace?.Invoke(FaceOnlyClip, expression);
                _faceExpression = expression;
            }

            _animateFace?.Invoke(eyes, mouth, delta);
        }

        internal ClothingChange? PrepareClothing(ParticipantModel participant, Motion fitting, CharacterModel.EncounterOutfit outfit, bool sameMotion)
        {
            if (!ReferenceEquals(_card, Member.ModelCard) || !ReferenceEquals(_cardStyle, Member.ActiveAauAppearance))
                return null;

            bool sameBody = Outfit.BodyVariant == outfit.BodyVariant;

            // A garment control uses the live fit. A simultaneous position and clothing change uses the incoming position's fit.
            if ((!sameBody || !sameMotion) && !SameFittingPose(fitting))
                return null;

            if (sameBody)
                return new ClothingChange(outfit, null, _clothing.Prepare(outfit));

            CharacterModel.BuildResult body = CharacterModel.Build(Member, (int)participant.Appearance.Outfit, participant.Footwear == CampusFootwearMode.Outdoor, CharacterModel.WardrobePreviewMode.ReadOnly, null, _binding with { Outfit = outfit, BodyOnly = true });
            EncounterClothing incoming = body.Clothing!;

            if (incoming.BaseBoneCount == _clothing.BaseBoneCount && _clothing.Rig.MatchesPrefix(incoming.Rig, incoming.BaseBoneCount))
                return new ClothingChange(outfit, body, null);

            body.Model.Free();

            return null;
        }

        private bool SameFittingPose(Motion motion)
        {
            if (ReferenceEquals(motion, _fittingMotion))
                return true;

            if (motion.Tracks.Length != _binding.Pose.Count)
                return false;

            foreach (Track track in motion.Tracks)
            {
                if (!_binding.Pose.TryGetValue(track.Name, out Transform3D pose) || pose != track.At(motion.InitialFrame))
                    return false;
            }

            return true;
        }

        internal void ApplyClothing(ClothingChange change, bool sameMotion)
        {
            int firstNewBone = _rig.GetBoneCount();

            if (change.Body is { } body)
            {
                EncounterClothing next = body.Clothing!;
                _clothing.ReplaceBody(next, Physics);
                _clothing = next;
                body.Model.Free();
                _chestPhysics = Model.GetNodeOrNull<CharacterChestPhysics>("ChestPhysics");
                _glutePhysics = Model.GetNodeOrNull<CharacterGlutePhysics>("GlutePhysics");
                _fit.Clear();
                firstNewBone = 0;
            }
            else if (_clothing.Apply(change.Parts!, Physics) && sameMotion)
            {
                _skirtCarrierChanged = true;
            }

            Array.Resize(ref _baseline, _rig.GetBoneCount());

            for (int bone = firstNewBone; bone < _baseline.Length; bone++)
                _baseline[bone] = _rig.GetBoneRest(bone);

            if (firstNewBone < _baseline.Length)
                BindFittingCorrections(firstNewBone);

            if (!sameMotion)
            {
                _tracks = [];
                _firstVariationTracks = [];
                _secondVariationTracks = [];
            }

            Outfit = change.Outfit;
            Model.GetNodeOrNull<CharacterShadows>("CharacterShadows")?.RefreshClothing();
            CharacterLighting.ForModel(Model)?.Refresh();

            foreach (Node child in Model.GetChildren())
            {
                if (child is CharacterDisplaySettings display)
                    display.RefreshMeshes();
                else if (child is CharacterLiquidEffect effect && (change.Body.HasValue || firstNewBone < _baseline.Length))
                    effect.BindTargetBones();
            }
        }

        internal void UpdatePartTracks(Prepared prepared)
        {
            ReserveTracks(prepared.Tracks.Length, prepared.FirstVariationTracks.Length, prepared.SecondVariationTracks.Length);
            _tracks = prepared.Tracks;
            _firstVariationTracks = prepared.FirstVariationTracks;
            _secondVariationTracks = prepared.SecondVariationTracks;
        }

        internal bool AddsBones(ClothingChange clothing) => clothing.StagedRig is { } rig && rig.Skeleton.GetBoneCount() != _baseline.Length;

        internal Prepared KeepTracks(MotionSet motions, ClothingChange clothing) => new(this, motions, _tracks, _firstVariationTracks, _secondVariationTracks) { Clothing = clothing };

        private static bool IsChestTrack(string name) => name.StartsWith("a01_J_Mune", StringComparison.Ordinal) || name.StartsWith("a01_J_Chiku", StringComparison.Ordinal);

        private void BindFittingCorrections(int firstBone)
        {
            if (Member.Gender != 1)
                return;

            foreach ((string name, Transform3D unscaled) in _binding.Pose)
            {
                if (!IsChestTrack(name))
                    continue;

                int bone = _rig.FindBone(name);

                if (bone >= firstBone)
                    _fit[bone] = unscaled.AffineInverse() * _baseline[bone];
            }
        }

        private Transform3D? FittingCorrection(string name, CharacterSkeleton stagedRig, int bone)
        {
            if (Member.Gender == 1 && IsChestTrack(name) && _binding.Pose.TryGetValue(name, out Transform3D unscaled))
                return unscaled.AffineInverse() * stagedRig.GetBoneRest(bone);

            return null;
        }

        internal BoundTrack[] Bind(Motion motion, CharacterRig? stagedRig)
        {
            if (motion.MissingAsset)
                return [];

            CharacterRig rig = stagedRig ?? _clothing.Rig;
            var bound = new List<BoundTrack>();

            foreach (Track track in motion.Tracks)
            {
                int bone = rig.Find(track.Name);

                if (bone >= 0)
                {
                    Transform3D? fittingCorrection = stagedRig is not null ? FittingCorrection(track.Name, stagedRig.Skeleton, bone) : _fit.TryGetValue(bone, out Transform3D fit) ? fit : null;
                    BoundTrack boundTrack = new(bone, track, fittingCorrection);
                    bound.Add(boundTrack);
                }
            }

            if (_neck < 0 || bound.Count == 0)
            {
                var rigMismatchMessage = $"Encounter animation '{motion.Member}' does not match its character rig.";

                throw new InvalidDataException(rigMismatchMessage);
            }

            return bound.ToArray();
        }

        private void ReserveTracks(int main, int first, int second)
        {
            if (_batch.Length < main)
                _batch = new NativeAnimation.Bone[main];

            int capacity = Math.Max(main, Math.Max(first, second));

            if (_changes.Length < capacity)
                _changes = new CharacterSkeleton.JointPose[capacity];
        }

        internal void SetTracks(BoundTrack[] tracks, BoundTrack[] firstVariationTracks, BoundTrack[] secondVariationTracks, TrackTransition transition)
        {
            _fadingTracks = transition.FadeSeconds > 0 ? _tracks : [];
            _fadingMotion = transition.FadeSeconds > 0 ? transition.Outgoing : null;
            _fadingFrame = transition.Outgoing?.Frame(transition.Elapsed) ?? 0;
            _fadeSeconds = transition.FadeSeconds;
            ResetTracks(_tracks);
            ResetTracks(_firstVariationTracks);
            ResetTracks(_secondVariationTracks);

            _tracks = tracks;
            ReserveTracks(tracks.Length, firstVariationTracks.Length, secondVariationTracks.Length);

            _firstVariationTracks = firstVariationTracks;
            _secondVariationTracks = secondVariationTracks;
            _anatomyFollowsPelvis = _anatomyAttachment is not null;

            if (_anatomyAttachment is { } anatomy)
                foreach (ref readonly BoundTrack track in tracks.AsSpan())
                {
                    if (track.Bone != anatomy.Bone)
                        continue;

                    _anatomyFollowsPelvis = false;

                    break;
                }

            if (transition.Reset != PhysicsReset.Keep)
                _pendingPhysicsReset = transition.Reset;

            void ResetTracks(BoundTrack[] previousTracks)
            {
                var count = 0;

                foreach (ref readonly BoundTrack track in previousTracks.AsSpan())
                {
                    if ((uint)track.Bone >= (uint)_baseline.Length)
                        continue;

                    Transform3D local = _baseline[track.Bone];

                    if (Physics.PrepareAnimationBone(_rig, track.Bone, local, false))
                        _changes[count++] = new CharacterSkeleton.JointPose(track.Bone, local);
                }

                _rig.SetBonePoses(_changes.AsSpan(0, count));
            }
        }

        internal bool MotionFadeFinished(double elapsed) => _fadingMotion is null || elapsed >= _fadeSeconds;

        internal void Sample(float frame, float firstFrame, float secondFrame, float firstWeight, float secondWeight, double elapsed)
        {
            _fadingPose.Clear();
            float fadeWeight = 1;

            if (_fadingMotion is { } outgoing && elapsed < _fadeSeconds)
            {
                float outgoingDelta = outgoing.Duration == 0 ? 0 : (float)((outgoing.EndFrame - outgoing.StartFrame) * elapsed / outgoing.Duration);
                float outgoingFrame = outgoing.Reverse ? _fadingFrame - outgoingDelta : _fadingFrame + outgoingDelta;
                outgoingFrame = Mathf.Clamp(outgoingFrame, outgoing.StartFrame, outgoing.EndFrame);
                fadeWeight = (float)(elapsed / _fadeSeconds);

                foreach (ref BoundTrack track in _fadingTracks.AsSpan())
                    _fadingPose[track.Bone] = track.At(outgoingFrame);
            }

            bool resetPhysics = _pendingPhysicsReset != PhysicsReset.Keep && (_fadingTracks.Length == 0 || elapsed >= _fadeSeconds);
            var sample = new PoseSample(frame, fadeWeight, new Variation(firstFrame, firstWeight), new Variation(secondFrame, secondWeight));

            if ((resetPhysics || _skirtCarrierChanged) && Model.IsInsideTree())
                RebuildPose(sample, resetPhysics);
            else
                ApplyPose(sample, resetPhysics);

            _skirtCarrierChanged = false;

            if (resetPhysics)
                _pendingPhysicsReset = PhysicsReset.Keep;

            // Render-frame samples can run after the physics tick. Apply its current result to the fresh pose.
            if (Model.IsInsideTree())
                _chestPhysics?.ApplyPose();
        }

        private void RebuildPose(PoseSample sample, bool resetPhysics)
        {
            if (resetPhysics)
                Physics.RebuildForPose(Apply, _pendingPhysicsReset == PhysicsReset.ClearSkirt);
            else
                Physics.RebuildSkirtForPose(Apply);

            void Apply()
            {
                ApplyPose(sample, resetPhysics);
            }
        }

        private void ApplyPose(PoseSample sample, bool resetPhysics)
        {
            if (resetPhysics)
                _rig.ResetBonePoses();

            var count = 0;

            foreach (ref BoundTrack track in _tracks.AsSpan())
            {
                Transform3D sampledLocalPose = track.At(sample.Frame);

                if (_fadingPose.TryGetValue(track.Bone, out Transform3D fading))
                    sampledLocalPose = fading.InterpolateWith(sampledLocalPose, sample.FadeWeight);

                if (Physics.PrepareAnimationBone(_rig, track.Bone, sampledLocalPose, resetPhysics))
                    _batch[count++] = new NativeAnimation.Bone { Index = track.Bone, Frame = -1, Pose = sampledLocalPose };
            }

            if (count > 0)
                NativeAnimation.Submit(_rig, _batch.AsSpan(0, count));

            // Receiving-role clips may omit the anatomy root and otherwise leave it at the unposed model position.
            if (_anatomyFollowsPelvis && _anatomyAttachment is { } anatomy)
                _rig.SetBoneGlobalPose(anatomy.Bone, _rig.GetBoneGlobalPose(anatomy.Pelvis) * anatomy.FromPelvis);

            Blend(_firstVariationTracks, sample.First, resetPhysics);
            Blend(_secondVariationTracks, sample.Second, resetPhysics);

            if (Model.IsInsideTree())
                _glutePhysics?.ApplyPose();

            Transform3D headDelta = _rig.GetBoneGlobalPose(_neck) * _neckInverse;
            CharacterModel.MoveHead(_attachments, headDelta, resetPhysics);
        }

        private void Blend(BoundTrack[] tracks, Variation variation, bool resetPhysics)
        {
            if (variation.Weight <= 0)
                return;

            var count = 0;

            foreach (ref BoundTrack track in tracks.AsSpan())
            {
                Transform3D pose = track.At(variation.Frame);

                if (!resetPhysics && Physics.WritesBone(_rig, track.Bone))
                    Physics.BlendAnimationBone(_rig, track.Bone, pose, variation.Weight);
                else
                    _changes[count++] = new CharacterSkeleton.JointPose(track.Bone, pose);
            }

            Span<CharacterSkeleton.JointPose> changes = _changes.AsSpan(0, count);

            if (resetPhysics)
            {
                _rig.BlendPoses(changes, variation.Weight);
                Physics.RememberSkirtPoses(_rig, changes);
            }
            else
            {
                _rig.SetBonePoses(changes, variation.Weight);
            }
        }

        private readonly record struct Variation(float Frame, float Weight);
        private readonly record struct PoseSample(float Frame, float FadeWeight, Variation First, Variation Second);
    }

    private sealed record Motion(string Member, int Slot, float Duration, float StartFrame, float EndFrame, int Cycles, bool Reverse, Track[] Tracks, int? NextSlot = null)
    {
        internal float MouthMotionOrigin { get; init; }
        internal bool MissingAsset { get; init; }
        internal float InitialFrame => Reverse ? EndFrame : StartFrame;

        internal float Frame(double elapsed)
        {
            double time = Math.Max(0, elapsed);
            double fraction = 0;

            if (Duration > 0)
            {
                double remainder = time % Duration;
                fraction = (Cycles > 0 && time >= Duration * Cycles) || (time > 0 && remainder == 0) ? 1 : remainder / Duration;
            }

            var frameBlendWeight = (float)(Reverse ? 1 - fraction : fraction);

            return Mathf.Lerp(StartFrame, EndFrame, frameBlendWeight);
        }

        internal static byte[] ReadMember(string archive, string member) => Assets.Instance.ReadMember(archive, member) ?? throw new FileNotFoundException($"Original encounter animation '{member}' is missing.", member);

        internal static Motion Read(string archive, string member, int slot) => new MotionFile(ReadMember(archive, member), member, false).Read(slot);
    }

    private sealed class MotionFile(byte[] motionBytes, string member, bool indexTracks = true)
    {
        private readonly int _clipTableOffset = CharacterPose.ReadClipTableOffset(motionBytes) ?? throw new InvalidDataException($"Original encounter animation '{member}' has an unsupported format.");

        private IndexedTrack[]? _tracks;

        internal Motion? ReadVariation(int slot)
        {
            CharacterPose.ClipFields clip = CharacterPose.ReadClip(motionBytes, slot, _clipTableOffset);
            (float duration, float startFrame, float endFrame) = clip;

            return duration == 0 && startFrame == 0 && endFrame == 0 ? null : Read(slot);
        }

        internal Motion Read(int slot, Motion? sampleWindow = null, bool followSuccessor = true)
        {
            if (!CharacterPose.IsClipIndex(slot))
            {
                var unsupportedFormatMessage = $"Original encounter animation '{member}' has an unsupported format.";

                throw new InvalidDataException(unsupportedFormatMessage);
            }

            CharacterPose.ClipFields clip = CharacterPose.ReadClip(motionBytes, slot, _clipTableOffset);
            (float duration, float startFrame, float endFrame) = clip;

            if (!float.IsFinite(duration) || !float.IsFinite(startFrame) || !float.IsFinite(endFrame) || duration < 0 || startFrame < 0 || endFrame < startFrame)
            {
                var invalidWindowMessage = $"Original encounter animation '{member}' has an invalid clip window.";

                throw new InvalidDataException(invalidWindowMessage);
            }

            int? nextSlot = followSuccessor && clip.HasSuccessor ? clip.Successor : null;
            int cycles = clip.LoopFlag != 1 ? 1 : nextSlot.HasValue ? Math.Max(1, (int)clip.LoopLimit) : 0;

            if (nextSlot is { } successor && !CharacterPose.IsClipIndex(successor))
            {
                var invalidSuccessorMessage = $"Original encounter animation '{member}' has an invalid successor clip.";

                throw new InvalidDataException(invalidSuccessorMessage);
            }

            float sampleStart = sampleWindow?.StartFrame ?? startFrame;
            float sampleEnd = sampleWindow?.EndFrame ?? endFrame;
            Track[] motionTracks;

            if (indexTracks)
            {
                IndexedTrack[] tracks = _tracks ??= ReadDirectory();
                motionTracks = new Track[tracks.Length];

                for (var index = 0; index < tracks.Length; index++)
                {
                    (CharacterPose.Track track, bool ordered) = tracks[index];
                    TransformKeyframe[] keys = ordered ? ReadOrdered(track, sampleStart, sampleEnd) : ReadAuthored(track, sampleStart, sampleEnd);
                    motionTracks[index] = new Track(track.Name, keys);
                }
            }
            else
            {
                var tracks = new List<Track>();

                foreach (CharacterPose.Track track in ReadTracks())
                    tracks.Add(new Track(track.Name, ReadAuthored(track, sampleStart, sampleEnd)));

                motionTracks = tracks.ToArray();
            }

            // 0x50D100 uses the first clip's start frame for each 1/2, 3/4, ... pair.
            int mouthOriginSlot = slot > 0 && (slot & 1) == 0 ? slot - 1 : slot;
            float mouthOrigin = CharacterPose.ReadClip(motionBytes, mouthOriginSlot, _clipTableOffset).StartFrame;

            bool isReversed = clip.Reverse;

            return new Motion(member, slot, duration, startFrame, endFrame, cycles, isReversed, motionTracks, nextSlot) { MouthMotionOrigin = mouthOrigin };
        }

        private IEnumerable<CharacterPose.Track> ReadTracks() => CharacterPose.ReadTracks(motionBytes, 1, $"Original encounter animation '{member}' has an invalid track count.", _clipTableOffset);

        private IndexedTrack[] ReadDirectory()
        {
            var tracks = new List<IndexedTrack>();

            foreach (CharacterPose.Track track in ReadTracks())
            {
                var ordered = true;
                int previousFrame = Frame(track, 0);

                for (var index = 1; index < track.KeyCount; index++)
                {
                    int frame = Frame(track, index);

                    if (frame < previousFrame)
                    {
                        ordered = false;

                        break;
                    }

                    previousFrame = frame;
                }

                tracks.Add(new IndexedTrack(track, ordered));
            }

            return tracks.ToArray();
        }

        private TransformKeyframe[] ReadOrdered(CharacterPose.Track track, float start, float end)
        {
            int first = Math.Max(0, LowerBound(track, start) - 1);
            int last = Math.Min(track.KeyCount - 1, LowerBound(track, end));
            var keys = new TransformKeyframe[last - first + 1];

            for (int index = first; index <= last; index++)
                keys[index - first] = ReadTransform(track.KeyOffset(index));

            return keys;
        }

        private int LowerBound(CharacterPose.Track track, float target)
        {
            var first = 0;
            int end = track.KeyCount;

            while (first < end)
            {
                int middle = first + (end - first) / 2;

                if (Frame(track, middle) < target)
                    first = middle + 1;
                else
                    end = middle;
            }

            return first;
        }

        private TransformKeyframe[] ReadAuthored(CharacterPose.Track track, float start, float end)
        {
            var retained = new List<TransformKeyframe>();
            int precedingOffset = -1;

            for (var index = 0; index < track.KeyCount; index++)
            {
                int offset = track.KeyOffset(index);
                int frame = CharacterPose.ReadKeyFrame(motionBytes.AsSpan(offset));

                if (frame < start)
                {
                    precedingOffset = offset;

                    continue;
                }

                if (precedingOffset >= 0)
                {
                    retained.Add(ReadTransform(precedingOffset));
                    precedingOffset = -1;
                }

                retained.Add(ReadTransform(offset));

                if (frame >= end)
                    break;
            }

            if (precedingOffset >= 0)
                retained.Add(ReadTransform(precedingOffset));

            return retained.ToArray();
        }

        private int Frame(CharacterPose.Track track, int index) => CharacterPose.ReadKeyFrame(motionBytes.AsSpan(track.KeyOffset(index)));

        private TransformKeyframe ReadTransform(int offset)
        {
            CharacterPose.QuaternionKey key = CharacterPose.ReadQuaternionKey(motionBytes.AsSpan(offset));

            return new TransformKeyframe(key.Frame, key.Rotation.Normalized(), key.Position, key.Scale);
        }

        private readonly record struct IndexedTrack(CharacterPose.Track Track, bool Ordered);
    }

    private sealed record Track(string Name, TransformKeyframe[] Keys)
    {
        private readonly bool _ordered = IsOrdered(Keys);

        private static bool IsOrdered(TransformKeyframe[] keys)
        {
            for (var index = 1; index < keys.Length; index++)
            {
                if (keys[index].Frame < keys[index - 1].Frame)
                    return false;
            }

            return true;
        }

        internal Transform3D At(float frame) => Interpolate(frame, UpperKey(frame, 0));

        internal int UpperKey(float frame, int upper)
        {
            var first = 0;
            int last = Keys.Length - 1;

            if (!_ordered)
            {
                while (first < last && Keys[first].Frame < frame)
                    first++;

                return first;
            }

            if (Keys[upper].Frame < frame)
            {
                if (upper == last)
                    return upper;

                first = upper + 1;

                if (Keys[first].Frame >= frame)
                    return first;
            }
            else
            {
                if (upper == 0 || Keys[upper - 1].Frame < frame)
                    return upper;

                last = upper - 1;

                if (last == 0 || Keys[last - 1].Frame < frame)
                    return last;
            }

            while (first < last)
            {
                int middle = first + (last - first) / 2;

                if (Keys[middle].Frame < frame)
                    first = middle + 1;
                else
                    last = middle;
            }

            return first;
        }

        internal Transform3D Interpolate(float frame, int upper)
        {
            TransformKeyframe after = Keys[upper];
            TransformKeyframe before = upper > 0 && after.Frame >= frame ? Keys[upper - 1] : after;
            float blend = before.Frame == after.Frame ? 0 : (frame - before.Frame) / (after.Frame - before.Frame);
            Quaternion rotation = before.Rotation.Slerp(after.Rotation, blend).Normalized();
            Vector3 scale = before.Scale.Lerp(after.Scale, blend);

            Basis basis = new Basis(rotation) * Basis.FromScale(scale);
            Vector3 position = before.Position.Lerp(after.Position, blend);

            return new Transform3D(basis, position);
        }
    }

    private readonly record struct TransformKeyframe(int Frame, Quaternion Rotation, Vector3 Position, Vector3 Scale);
}