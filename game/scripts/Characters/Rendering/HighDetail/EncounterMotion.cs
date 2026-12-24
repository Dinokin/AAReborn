using System.Runtime.InteropServices;
using AAReborn.AssetLoading;
using AAReborn.Characters.Appearance;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Formats.Original.Cards;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering;
using AAReborn.Settings;
using Godot;
using LoopClock = AAReborn.Characters.Rendering.Shared.NativePlayback.LoopClock;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed partial class EncounterMotion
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

    private const int FitBatchSize = 32;

    private readonly Role _initiator;
    private readonly Role _recipient;
    private BodyRoleDisplayMode _bodyRoleDisplayMode;
    private Role _feminineRole;
    private bool _outsideFinish;
    private Role _primary;
    private EncounterStyle? _style;

    private EncounterMotion(Role primary, Role secondary, bool initiatorPrimary)
    {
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

    internal bool PrimaryActionBoundary => _primary.ActionBoundary;
    internal bool PrimarySoundBoundary => _primary.SoundBoundary;

    internal bool PrimarySlapBoundary => _primary.SlapBoundary;

    // 481F80 checks both authored endpoints after the shared clock samples both actors.
    internal bool EndingMotionFinished => _initiator.ReachedClipEnd && _recipient.ReachedClipEnd;

    internal bool HasRecoveryVariations => _primary.HasRecoveryVariations;

    private static unsafe EncounterApi* Runtime => (EncounterApi*)NativeAnimation.Encounter;

    internal static PreparingPair PreparePair(CharacterModel.EncounterModelRequest initiator, CharacterModel.EncounterModelRequest recipient, IntroSetup setup, CancellationToken cancellation)
    {
        Assets assets = Assets.Instance;
        bool initiatorPrimary = setup.Roles.InitiatorPrimary;
        IntroRequest? request = null;

        try
        {
            request = SelectIntroRequest(initiatorPrimary ? initiator.Member : recipient.Member, initiatorPrimary ? recipient.Member : initiator.Member, initiator.Member.Gender, setup.Forced);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            // The normal load path reports missing intro assets under the fade.
        }

        Task<IntroPlayback?>? playback = null;

        if (request is { } intro)
        {
            playback = assets.PrepareInBackground(PreparePlayback, cancellation);

            if (intro.Selection.HalfDress)
            {
                if (initiatorPrimary)
                    recipient = Reduced(recipient);
                else
                    initiator = Reduced(initiator);
            }

            IntroPlayback PreparePlayback(CancellationToken stop)
            {
                IntroPlayback result = ReadIntro(intro);
                stop.ThrowIfCancellationRequested();
                result.PrimaryMotion.PreparePose();
                result.SecondaryMotion.PreparePose();

                return result;
            }
        }

        return new PreparingPair(new CharacterModel.PreparingCharacter(assets, initiator, cancellation, initiator.Partner is null), new CharacterModel.PreparingCharacter(assets, recipient, cancellation, recipient.Partner is null), request, playback);

        static CharacterModel.EncounterModelRequest Reduced(CharacterModel.EncounterModelRequest model) => model.BodyVariant is (int)BodyVariant.Dressed or (int)BodyVariant.Underwear
            ? model with
            {
                BodyVariant = model.BodyVariant + 1
            }
            : model;
    }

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
        IntroPlayback intro = setup.Models?.Playback ?? ReadIntro(setup.Models?.Intro ?? SelectIntroRequest(primary.Member, secondary.Member, initiator.Member.Gender, setup.Forced));
        Role primaryRole = BuildRole(primary, intro.PrimaryMotion, false);

        try
        {
            Role secondaryRole = BuildRole(secondary, intro.SecondaryMotion, true);
            var encounter = new EncounterMotion(primaryRole, secondaryRole, initiatorPrimary);
            encounter.ApplyDisplaySettings();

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
                participant = participant with
                {
                    Appearance = appearance ?? participant.Appearance,
                    IncludeStrapOn = femalePair
                };

            CharacterModel.PreparedEncounterModels? prepared = secondary == initiatorPrimary ? setup.Models?.Recipient : setup.Models?.Initiator;

            if (prepared?.SharedTextures is { } textures && prepared.Matches(participant.Member, participant.Appearance.ResolveStyle(participant.Member)))
                participant = participant with
                {
                    Textures = textures
                };

            var role = new Role(participant, motion, InitialOutfit(participant, intro.Selection, secondary), prepared);
            participant.AppearanceLoaded?.Invoke();

            return role;
        }
    }

    private static IntroRequest SelectIntroRequest(RosterMember primary, RosterMember secondary, int initiatorGender, bool forced)
    {
        (string stem, int heightMask) = OriginalEncounterMotion.ReadFilename("【導入】");
        Intro intro = SelectIntro(initiatorGender, secondary, primary.Gender == 1 && secondary.Gender == 1, forced);
        // 0x4815B0 orders the height digits by the animation roles.
        int primaryHeight = (heightMask & PrimaryRoleFlag) == 0 ? DefaultMotionHeight : Height(primary);
        int secondaryHeight = (heightMask & SecondaryRoleFlag) == 0 ? DefaultMotionHeight : Height(secondary);
        string suffix = FormattableString.Invariant($"{stem}{primaryHeight}{secondaryHeight}.xa");

        return new IntroRequest(suffix, intro);
    }

    private static IntroPlayback ReadIntro(IntroRequest request) => new(Motion.Read(Archive, "S" + request.Suffix, request.Selection.Slot), Motion.Read(Archive, "U" + request.Suffix, request.Selection.Slot), request.Selection);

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

        return outfit with
        {
            BodyVariant = bodyVariant,
            LiftSkirt = intro.LiftSkirt
        };
    }

    internal void PreloadOutfit(bool initiator)
    {
        (initiator ? _initiator : _recipient).PreloadOutfit();
    }

    internal void PreloadWardrobe()
    {
        _feminineRole.PreloadOutfit();

        if (IsWardrobeControlVisible(EncounterWardrobeControl.PartnerOutfit))
            BodyRole.PreloadOutfit();
        else
            BodyRole.CancelPreparation();
    }

    internal void CancelWardrobe()
    {
        _initiator.CancelPreparation();
        _recipient.CancelPreparation();
    }

    internal void SwapIntro(bool forced, EncounterPlaybackRoles roles)
    {
        Role primary = roles.InitiatorPrimary ? _initiator : _recipient;
        Role secondary = Opposite(primary);
        IntroPlayback intro = ReadIntro(SelectIntroRequest(primary.Member, secondary.Member, _initiator.Member.Gender, forced));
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

    internal bool ParticipantVisible(bool initiator) => (initiator ? _initiator : _recipient).DisplayVisible;

    internal CharacterModel.PreparedEncounterModels? DialogueModels(bool initiator) => (initiator ? _initiator : _recipient).DialogueModels;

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
        SetPairMotion(new RoleMotion(primary, primaryMotion ?? WithoutPositionTracks(primaryMotionMember, secondaryMotion), Outfit(primary, PrimaryRoleFlag, style), style.ReadBodyAnimation(true)), new RoleMotion(secondary, secondaryMotion ?? WithoutPositionTracks(secondaryMotionMember, primaryMotion), Outfit(secondary, SecondaryRoleFlag, style), style.ReadBodyAnimation(false)), playback);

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
                return new MotionSet(new Motion(member, motionSlot, 0, 0, 0, 1, false, [])
                {
                    MissingAsset = true
                });

            // DEVIATION: original leaves this role without clip timing; now its partner supplies timing so playback can progress. Reason: Reborn's phase controller uses the primary role's clip timing.
            MotionSet empty = WithoutTracks(timing);

            if (!ending || timing.Sequence is not { } roleSequence)
                return empty;

            var sequence = new LoopSequence(archive, empty.Main, roleSequence.VoiceSlot);

            foreach ((int clipSlot, MotionSet clip) in roleSequence.Clips)
            {
                sequence.Clips.Add(clipSlot, WithoutTracks(clip) with
                {
                    Sequence = sequence
                });
            }

            return sequence.Clips[motionSlot];

            MotionSet WithoutTracks(MotionSet clips) => new(WithoutTracksForClip(clips.Main), clips.FirstVariation is { } first ? WithoutTracksForClip(first) : null, clips.SecondVariation is { } second ? WithoutTracksForClip(second) : null);

            Motion WithoutTracksForClip(Motion clip) => clip with
            {
                Member = member,
                Tracks = [],
                Keys = [],
                MissingAsset = true
            };
        }

        MotionSet? ReadPosition(string member, Role role, MotionSet? primaryTiming = null)
        {
            if (!ending && role.ActiveLoop?.RestartAt(archive, member, motionSlot) is { } loaded)
                return loaded;

            if (Assets.Instance.ReadSharedMember(archive, member) is not { } motionBytes)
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
                main = main with
                {
                    Cycles = 0
                };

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
                    clip = clip with
                    {
                        NextSlot = motionSlot
                    };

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

            return role.Outfit with
            {
                BodyVariant = body,
                LiftSkirt = female && (style.SkirtLiftRoleMask & roleBit) != 0
            };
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
        Prepared preparedPrimary = primary.Role.Prepare(primary.Motion, primary.Outfit, animation: primary.Animation);
        Prepared preparedSecondary;

        try
        {
            preparedSecondary = secondary.Role.Prepare(secondary.Motion, secondary.Outfit, animation: secondary.Animation);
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
                        BodyVariant = display == BodyRoleDisplayMode.Dressed ? (int)BodyVariant.Dressed : (int)BodyVariant.Naked,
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
                    BodyVariant = (BodyVariant)outfit.BodyVariant switch
                    {
                        BodyVariant.Dressed => (int)BodyVariant.ReducedDressed,
                        BodyVariant.ReducedDressed => (int)BodyVariant.Dressed,
                        BodyVariant.Underwear => (int)BodyVariant.ReducedUnderwear,
                        BodyVariant.ReducedUnderwear => (int)BodyVariant.Underwear,
                        BodyVariant.Naked => (int)BodyVariant.Naked,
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

    internal Vector3? FocusPoint(CameraFocusPoint point, bool initiatorFirst)
    {
        Role role = initiatorFirst ? _initiator : _recipient;

        if (role.Member.Gender != 1)
            role = role == _initiator ? _recipient : _initiator;

        Span<Vector3?> position = stackalloc Vector3?[1];
        ReadFocusPoints(role, [point], position);

        return position[0];
    }

    internal void ParticipantFocusPoints(bool initiator, ReadOnlySpan<CameraFocusPoint> points, Span<Vector3?> positions)
    {
        Role role = initiator ? _initiator : _recipient;

        if (role.DisplayVisible)
            ReadFocusPoints(role, points, positions);
        else
            positions.Clear();
    }

    private static void ReadFocusPoints(Role role, ReadOnlySpan<CameraFocusPoint> points, Span<Vector3?> positions)
    {
        positions.Clear();

        if (OriginalEncounterMotion.FocusFrames(role.Member.Gender) is not { } frames)
            return;

        Span<CharacterSkeleton.JointPose> joints = stackalloc CharacterSkeleton.JointPose[points.Length];
        Span<int> slots = stackalloc int[points.Length];
        int remaining = points.Length;

        foreach (Node node in role.Model.FindChildren("*", "Node3D", true, false))
        {
            if (node is not CharacterSkeleton rig)
                continue;

            var count = 0;

            for (var slot = 0; slot < points.Length; slot++)
            {
                if (positions[slot].HasValue || rig.FindBone(frames[(int)points[slot]]) is not (>= 0 and var bone))
                    continue;

                slots[count] = slot;
                joints[count++] = new CharacterSkeleton.JointPose(bone, default);
            }

            if (count == 0)
                continue;

            Transform3D world = rig.GlobalTransform;
            rig.ReadGlobals(joints[..count]);

            for (var index = 0; index < count; index++)
            {
                int slot = slots[index];
                positions[slot] = world * (joints[index].Local * FocusOffset(points[slot]));
            }

            remaining -= count;

            if (remaining == 0)
                break;
        }

        static Vector3 FocusOffset(CameraFocusPoint point)
        {
            return point switch
            {
                CameraFocusPoint.Head => Vector3.Up,
                CameraFocusPoint.Chest => new Vector3(0, .5f, .5f),
                CameraFocusPoint.Pelvis => new Vector3(0, -.5f, 0),
                _ => throw new ArgumentOutOfRangeException(nameof(point))
            };
        }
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

    internal void Advance(ref NativePlayback.EncounterClock clock, double delta, NativePlayback.EncounterPhase phase, Vector2 durations)
    {
        bool matched = phase == NativePlayback.EncounterPhase.Recovery || _style is { Category: >= (int)EncounterStyleCategory.CaressClimax };
        Role first = matched ? _primary : _initiator;
        bool advanceFirst = first.ActiveLoop is not null;
        bool advanceSecond = !matched && _recipient.ActiveLoop is not null;

        var tick = new NativePlayback.EncounterTick
        {
            Durations = durations,
            First = advanceFirst ? first.Tick : advanceSecond ? _recipient.Tick : default,
            Second = advanceFirst && advanceSecond ? _recipient.Tick : default,
            Count = (advanceFirst ? 1 : 0) + (advanceSecond ? 1 : 0)
        };

        clock.Advance(delta, phase, ref tick);

        if (advanceFirst)
            first.Clock = tick.First.Clock;

        if (advanceSecond)
            _recipient.Clock = advanceFirst ? tick.Second.Clock : tick.First.Clock;
    }

    internal void Sample(double elapsed, bool advanceClock = true)
    {
        if (_style is { Category: >= (int)EncounterStyleCategory.CaressClimax })
        {
            _primary.SampleCurrent(elapsed, advanceClock);
            Role secondary = _primary == _initiator ? _recipient : _initiator;
            secondary.SampleMatching(_primary);

            return;
        }

        _initiator.SampleCurrent(elapsed, advanceClock);
        _recipient.SampleCurrent(elapsed, advanceClock);
    }

    internal void SampleLoop(double elapsed, float variation, float axis)
    {
        if (_style is { Category: >= (int)EncounterStyleCategory.CaressClimax })
        {
            _primary.SampleLoop(elapsed, variation, axis);
            Role secondary = _primary == _initiator ? _recipient : _initiator;
            secondary.SampleMatching(_primary);

            return;
        }

        _initiator.SampleLoop(elapsed, variation, axis);
        _recipient.SampleLoop(elapsed, variation, axis);
    }

    internal float RecoveryVariationDuration(bool useSecondVariation) => _primary.VariationDuration(useSecondVariation);

    internal void SampleRecovery(double elapsed, double variationElapsed, bool useSecondVariation, float variationWeight)
    {
        float frame = _primary.VariationFrame(variationElapsed, useSecondVariation);
        _primary.SampleLoop(elapsed, variationWeight, useSecondVariation ? 0 : 1, frame);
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

    internal readonly record struct WardrobeRequest(bool Initiator, EncounterWardrobeControl? Control, WardrobeChange Module = default);

    private readonly record struct FitRequest(int Index, Transform3D Unscaled, Transform3D Baseline, int Bone = -1);

    internal sealed record ParticipantModel(RosterMember Member, CharacterAppearanceState Appearance, CampusFootwearMode Footwear, CharacterLightingBinding? Lighting)
    {
        internal CharacterModel.EncounterTextures Textures { get; init; } = new();
        internal Func<CharacterAppearanceState, CharacterAppearanceState>? InitializeAppearance { get; init; }
        internal Action? AppearanceLoaded { get; init; }
        internal bool IncludeStrapOn { get; init; }
    }

    internal readonly record struct IntroSetup(EncounterPlaybackRoles Roles, bool Forced)
    {
        internal PreparedPair? Models { get; init; }
    }

    internal sealed record PreparedPair(CharacterModel.PreparedEncounterModels? Initiator, CharacterModel.PreparedEncounterModels? Recipient, IntroRequest? Intro, IntroPlayback? Playback);

    internal sealed record PreparingPair(CharacterModel.PreparingCharacter Initiator, CharacterModel.PreparingCharacter Recipient, IntroRequest? Intro, Task<IntroPlayback?>? Playback)
    {
        internal PreparedPair ReadyModels()
        {
            CharacterModel.PreparedEncounterModels? first = Initiator.ReadyModels;
            CharacterModel.PreparedEncounterModels? second = Recipient.ReadyModels;

            return new PreparedPair(first, second, Intro, Playback is { IsCompletedSuccessfully: true } ? Playback.Result : null);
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

    internal readonly record struct IntroRequest(string Suffix, Intro Selection);

    internal sealed record IntroPlayback(Motion PrimaryMotion, Motion SecondaryMotion, Intro Selection);

    internal readonly record struct Intro(int Slot, bool HalfDress, bool LiftSkirt);

    private sealed class Role
    {
        private readonly Dictionary<int, Prepared> _loopBindings = [];
        private readonly ParticipantModel _participant;
        private bool _bloodVisible;
        private bool _bodyRequested;
        private LoopClock _clock;
        private double _elapsed;
        private bool _encounterAccessoryVisible;
        private int _footwearMode;
        private MotionSet _motions = null!;
        private OuterwearMode _outerwearMode;
        private CharacterModel.PreparingCharacter? _preparation;
        private int _preparationGeneration;
        private CancellationTokenSource? _preparationStop;
        private int _preparingVariant;
        private Variation _variation;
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

            _outerwearMode = (BodyVariant)outfit.BodyVariant switch
            {
                BodyVariant.Naked => OuterwearMode.Naked,
                BodyVariant.Dressed or BodyVariant.ReducedDressed => OuterwearMode.Dressed,
                BodyVariant.Underwear or BodyVariant.ReducedUnderwear => OuterwearMode.FirstUnderwear,
                _ => throw new ArgumentOutOfRangeException(nameof(outfit))
            };

            Model = new Node3D
            {
                Name = "EncounterParticipant"
            };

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

        internal NativePlayback.RoleTick Tick => new(_clock, _motions.Main.Duration, _motions.Main.Cycles);

        internal LoopClock Clock
        {
            set => _clock = value;
        }

        internal bool ActionBoundary { get; private set; }
        internal bool SoundBoundary { get; private set; }
        internal bool SlapBoundary { get; private set; }
        internal bool RestoreMouthLiquidOnReload { get; set; }

        internal RosterMember Member => _participant.Member;
        internal Node3D Model { get; }

        internal CharacterModel.PreparedEncounterModels? DialogueModels => _visual.DialogueModels;
        internal CharacterModel.EncounterOutfit Outfit => _visual.Outfit;
        internal NativeCharacter? Simulation => _visual.Physics.Secondary.Runtime;
        internal LoopSequence? ActiveLoop { get; private set; }

        internal bool HasSkirt => _visual.Model.GetMeta("encounter_skirt_available", false).AsBool();
        internal bool DisplayVisible => Model.IsVisibleInTree() && _visual.Model.Visible;
        internal int WardrobeStyle => MemberOutfit().Style;
        internal int Slot => _motions.Main.Slot;
        internal bool ReachedClipEnd => _visual.ReachedEnd(_elapsed, _motions.Main);

        internal bool HasRecoveryVariations => _motions.FirstVariation is { } firstVariation && firstVariation.EndFrame > firstVariation.StartFrame && _motions.SecondVariation is { } secondVariation && secondVariation.EndFrame > secondVariation.StartFrame;

        internal bool IncludesStrapOn => _participant.IncludeStrapOn;

        private bool PreparationCurrent => _preparationGeneration == Assets.Instance.ClassCacheGeneration && _visual.MatchesAppearance;

        internal bool WaitingForBody => _bodyRequested && _preparation is { ReadyModels: null, Completion.IsCompleted: false } && PreparationCurrent;

        internal void AnimateFace(CharacterFaceExpression expression, float eyes, float mouth, double delta)
        {
            _visual.AnimateFace(expression, eyes, mouth, delta);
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
            _loopBindings.Clear();
            ActiveLoop = sequence;
            _clock = default;
            ActionBoundary = false;
            SoundBoundary = false;
            SlapBoundary = false;
            _variation = default;
        }

        internal void SampleCurrent(double elapsed, bool advanceClock)
        {
            AdvanceSequence(elapsed, advanceClock);
            double clipElapsedSeconds = ActiveLoop is null ? elapsed : _clock.Elapsed;
            ApplySample(clipElapsedSeconds, _variation, _motions);
        }

        internal void SampleLoop(double elapsed, float variation, float axis, float? variationFrame = null)
        {
            if (ActiveLoop is not null)
                AdvanceSequence(elapsed, false);

            ApplySample(ActiveLoop is null ? elapsed : _clock.Elapsed, new Variation(variation, axis, variationFrame), _motions);
        }

        private unsafe void AdvanceSequence(double elapsed, bool advanceClock)
        {
            ActionBoundary = false;
            SoundBoundary = false;
            SlapBoundary = false;

            if (ActiveLoop is null)
                return;

            Motion main = _motions.Main;

            if (advanceClock)
                Runtime->Advance(ref _clock, main.Window, elapsed);

            ActionBoundary = _clock.Boundary != 0 && main.Slot == ActiveLoop.VoiceSlot;
            SlapBoundary = ActionBoundary;
            SoundBoundary = _clock.Boundary != 0 && main.Slot == ActiveLoop.Initial.Slot;

            if (_clock.Overrun > 0 && main.NextSlot is { } nextClipSlot && ActiveLoop.Clips.TryGetValue(nextClipSlot, out MotionSet? following))
            {
                ActionBoundary = main.Slot == ActiveLoop.VoiceSlot || following.Main.Slot == ActiveLoop.VoiceSlot;
                SoundBoundary = following.Main.Slot == ActiveLoop.Initial.Slot;
                SlapBoundary = following.Main.Slot == ActiveLoop.VoiceSlot;
                // 6010F0 -> 600FF0 changes the clip on the existing model and preserves its physics bodies.
                SwitchClip(following);
                _clock.Elapsed = _clock.Overrun;
                _clock.Overrun = 0;
            }
        }

        private void SwitchClip(MotionSet following)
        {
            // Only loop advances have no fade. Position changes need separate outgoing cursors.
            if (!_loopBindings.TryGetValue(following.Main.Slot, out Prepared? prepared) || prepared.Animation != _visual.Physics.Secondary.AnimatedSides)
            {
                prepared = Prepare(following, Outfit);
                _loopBindings[following.Main.Slot] = prepared;
            }

            Commit(prepared, reset: PhysicsReset.Keep);
        }

        internal void PreloadOutfit()
        {
            CharacterModel.EncounterOutfit next = NextOutfit().Outfit;

            if (next.BodyVariant == Outfit.BodyVariant)
                CancelPreparation();
            else
                PrepareBody(next, false);
        }

        internal bool PrepareBody(CharacterModel.EncounterOutfit outfit, bool requested = true)
        {
            if (Outfit.BodyVariant == outfit.BodyVariant)
                return true;

            if (_preparation is not null)
            {
                if (_preparingVariant == outfit.BodyVariant && PreparationCurrent)
                {
                    _bodyRequested = requested;

                    return _preparation.ReadyModels is not null || _preparation.Completion.IsCompleted;
                }

                CancelPreparation();
            }

            if (!_visual.MatchesAppearance)
                return true;

            var request = new CharacterModel.EncounterModelRequest(Member, Member.ActiveAauAppearance, _participant.Appearance.Outfit, outfit.BodyVariant)
            {
                Replacement = outfit,
                Blood = _visual.BloodOverlay,
                Outdoor = _participant.Footwear == CampusFootwearMode.Outdoor
            };

            _preparationGeneration = Assets.Instance.ClassCacheGeneration;
            _preparingVariant = outfit.BodyVariant;
            _bodyRequested = requested;
            _preparationStop = new CancellationTokenSource();
            _preparation = new CharacterModel.PreparingCharacter(Assets.Instance, request.WithPartner(DialogueModels), _preparationStop.Token);

            return false;
        }

        internal void CancelPreparation()
        {
            _preparation = null;
            _bodyRequested = false;
            _preparationStop?.Cancel();
            _preparationStop?.Dispose();
            _preparationStop = null;
        }

        internal Prepared Prepare(MotionSet motions, CharacterModel.EncounterOutfit outfit, CharacterModel.PreparedEncounterModels? prepared = null, BodyAnimation? animation = null)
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

                if (_preparation is not null && existing.Outfit.BodyVariant != outfit.BodyVariant)
                {
                    if (PreparationCurrent)
                    {
                        // Build checks the body key separately, so a position can also reuse just the matching parts.
                        if (_preparingVariant == outfit.BodyVariant && _preparation.ReadyModels is null && !_preparation.Completion.IsCompleted)
                            _preparation.Completion.GetAwaiter().GetResult();

                        prepared = _preparation.ReadyModels;
                    }

                    CancelPreparation();
                }

                if (existing.PrepareClothing(_participant, new OutfitFit(fitting, sameMotion), outfit, prepared) is { } clothing)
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
                if (sameMotion && !animation.HasValue && clothing is not null && visual.CanKeepTracks(motions, clothing))
                    return visual.KeepTracks(motions, clothing);

                BodyAnimation sides = animation ?? _visual?.Physics.Secondary.AnimatedSides ?? default;
                BoundLayer mainTracks = visual.Bind(motions.Main, clothing, sides.Chest);
                BoundLayer firstVariationTracks = motions.FirstVariation is { } firstVariation ? visual.Bind(firstVariation, clothing, sides.Chest) : BoundLayer.Empty;
                BoundLayer secondVariationTracks = motions.SecondVariation is { } secondVariation ? visual.Bind(secondVariation, clothing, sides.Chest) : BoundLayer.Empty;

                return new Prepared(visual, motions, mainTracks, firstVariationTracks, secondVariationTracks)
                {
                    Clothing = clothing,
                    Animation = sides
                };
            }
        }

        private bool RequiresNativeModelLoad(CharacterModel.EncounterOutfit outfit) => _visual is null || _visual.Outfit.BodyVariant != outfit.BodyVariant;

        internal void Commit(Prepared prepared, float fadeSeconds = 0, PhysicsReset reset = PhysicsReset.Rebuild)
        {
            bool replacingVisual = _visual != prepared.Visual;
            bool changingClothing = replacingVisual || prepared.Clothing is not null;
            bool sameMotion = prepared.Clothing?.Parts is not null && ReferenceEquals(_motions, prepared.Motions);
            bool reuseRig = prepared.Clothing is { ReuseRig: true } && prepared.Animation == _visual.Physics.Secondary.AnimatedSides;

            if (changingClothing && !reuseRig)
                _loopBindings.Clear();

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
                Model.AddChild(_visual.Model);
            }
            else if (prepared.Clothing is { } change)
            {
                _visual.ApplyClothing(change, sameMotion || reuseRig);
            }

            _visual.Physics.Secondary.AnimatedSides = prepared.Animation;

            if (changingClothing && Member.Gender == 1 && RestoreMouthLiquidOnReload)
                ShowMouthLiquid();

            CharacterBodyVisibility.SetBloodVisible(_visual.Model, _bloodVisible);

            if (changingClothing && _encounterAccessoryVisible)
                CharacterModel.SetEncounterAccessoryVisible(_visual.Model, Member.Gender == 0, true);

            if (reuseRig)
            {
                Model.SetMeta("native_encounter_body_variant", Outfit.BodyVariant);

                return;
            }

            if (sameMotion)
            {
                _visual.UpdatePartTracks(prepared);

                return;
            }

            Motion? outgoing = _motions?.Main;
            _motions = prepared.Motions;

            if (prepared.Clothing is { PreservePhysics: true })
                reset = PhysicsReset.Keep;
            else if (changingClothing && reset == PhysicsReset.Keep)
                reset = PhysicsReset.Rebuild;

            _visual.SetTracks(prepared.Tracks, prepared.FirstVariationTracks, prepared.SecondVariationTracks, new TrackTransition(outgoing, _elapsed, fadeSeconds, reset));
            Model.SetMeta("native_encounter_member", _motions.Main.Member);
            Model.SetMeta("native_encounter_slot", _motions.Main.Slot);
            Model.SetMeta("native_encounter_body_variant", Outfit.BodyVariant);
        }

        internal void ShowBlood()
        {
            _bloodVisible = true;
            CharacterBodyVisibility.SetBloodVisible(_visual.Model, true);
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
            ApplySample(_elapsed, _variation, _motions);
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

        internal OutfitStep NextOutfit()
        {
            // The male display button may have changed this actor's clothing before a role swap.
            OuterwearMode currentOuterwearMode = Member.Gender == 0
                ? (BodyVariant)Outfit.BodyVariant switch
                {
                    BodyVariant.Naked => OuterwearMode.Naked,
                    BodyVariant.Dressed or BodyVariant.ReducedDressed => OuterwearMode.Dressed,
                    BodyVariant.Underwear or BodyVariant.ReducedUnderwear => _outerwearMode,
                    _ => throw new ArgumentOutOfRangeException(nameof(Outfit))
                }
                : _outerwearMode;

            var nextOuterwearMode = (OuterwearMode)(((int)currentOuterwearMode + 1) % OuterwearModeCount);

            if (nextOuterwearMode is OuterwearMode.FirstUnderwear or OuterwearMode.SecondUnderwear && MemberOutfit().UnderwearFlag == 0)
                nextOuterwearMode = (OuterwearMode)(((int)nextOuterwearMode + 1) % OuterwearModeCount);

            bool usesReducedBodyVariant = Outfit.BodyVariant is (int)BodyVariant.ReducedDressed or (int)BodyVariant.ReducedUnderwear;

            CharacterModel.EncounterOutfit outerwearOutfit = Outfit with
            {
                BodyVariant = nextOuterwearMode switch
                {
                    OuterwearMode.Dressed => usesReducedBodyVariant ? (int)BodyVariant.ReducedDressed : (int)BodyVariant.Dressed,
                    OuterwearMode.Naked => (int)BodyVariant.Naked,
                    OuterwearMode.FirstUnderwear or OuterwearMode.SecondUnderwear => usesReducedBodyVariant ? (int)BodyVariant.ReducedUnderwear : (int)BodyVariant.Underwear,
                    _ => throw new ArgumentOutOfRangeException(nameof(nextOuterwearMode))
                },
                HideSkirt = nextOuterwearMode != OuterwearMode.Dressed,
                CampusBarefoot = false,
                Socks = nextOuterwearMode == OuterwearMode.Naked ? 0 : null,
                Shoes = nextOuterwearMode != OuterwearMode.Dressed ? 0 : null
            };

            return new OutfitStep(outerwearOutfit, nextOuterwearMode);
        }

        internal void CycleOutfit(OutfitStep step)
        {
            ChangeOutfit(step.Outfit);
            _outerwearMode = step.Mode;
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
                SwitchClip(following);

            ApplySample(primary._elapsed, primary._variation, primary._motions);
        }

        private void ApplySample(double elapsed, Variation variation, MotionSet timing)
        {
            _elapsed = elapsed;
            _variation = variation;
            var playback = new Playback(elapsed, timing.Main.Window, timing.FirstVariation?.Window ?? default, timing.SecondVariation?.Window ?? default, variation.Weight, variation.Axis, variation.Frame ?? -1);
            _visual.Sample(_motions, playback);
        }

        internal readonly record struct OutfitStep(CharacterModel.EncounterOutfit Outfit, OuterwearMode Mode);

        private readonly record struct Variation(float Weight, float Axis, float? Frame);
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
                restarted.Clips.Add(clip.Main.Slot, clip with
                {
                    Sequence = restarted
                });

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

    private readonly record struct RoleMotion(Role Role, MotionSet Motion, CharacterModel.EncounterOutfit Outfit, BodyAnimation Animation = default);

    private sealed record MotionSet(Motion Main, Motion? FirstVariation = null, Motion? SecondVariation = null, LoopSequence? Sequence = null);

    private sealed record Prepared(Visual Visual, MotionSet Motions, BoundLayer Tracks, BoundLayer FirstVariationTracks, BoundLayer SecondVariationTracks)
    {
        internal ClothingChange? Clothing { get; init; }
        internal required BodyAnimation Animation { get; init; }

        internal void Discard()
        {
            if (Clothing is not null)
                Clothing.Discard();
            else if (Visual.Model.GetParent() is null)
                Visual.Model.Free();
        }
    }

    private readonly record struct OutfitFit(Motion Motion, bool SameMotion);

    private sealed record ClothingChange(CharacterModel.EncounterOutfit Outfit, CharacterModel.BuildResult? Body, EncounterClothing.Change? Parts)
    {
        internal CharacterModel.EncounterBinding? Binding { get; init; }
        internal Motion? Fitting { get; init; }
        internal bool PreservePhysics { get; init; }
        internal bool ReuseRig { get; init; }
        internal CharacterRig? StagedRig => Body?.Clothing?.Rig ?? Parts?.Staging?.Rig;

        internal void Discard()
        {
            Body?.Model.Free();
            Parts?.Staging?.Model.Free();
        }
    }

    internal readonly record struct Clip(float Duration, float Start, float End, int Cycles, int Reverse);
    private readonly record struct Playback(double Elapsed, Clip Main, Clip First, Clip Second, float Variation, float Axis, float OverrideFrame);
    internal readonly record struct KeyRange(int Offset, int Count, int Ordered);
    private readonly record struct RotationArc(float Magnitude, float Angle, float Sine);
    private readonly record struct BoundTrack(KeyRange Keys, int Bone, int Upper, int Fit, RotationArc Arc = default);

    private readonly record struct BoundLayer(BoundTrack[] Tracks, Transform3D[] Fits)
    {
        internal static readonly BoundLayer Empty = new([], []);
        internal int RequiredBones { get; init; }
        internal bool AnimatesSkirt { get; init; }
        internal bool AnimatesAnatomy { get; init; }
    }

    private readonly record struct Layer(nint Tracks, nint Keys, int Count, nint Fits = 0);
    private readonly record struct FadeSource(nint Tracks, nint Keys, int Matches, nint Fits);

    private unsafe struct PoseRequest
    {
        internal ulong Rig;
        internal Playback Timing;
        internal Layer Main;
        internal Layer First;
        internal Layer Second;
        internal FadeSource Outgoing;
        internal int* OutgoingByBone;
        internal int MapSize;
        internal Clip Previous;
        internal float FadeStart;
        internal float FadeSeconds;
        internal float MouthOrigin;
        internal int Reset;
        internal int Neck;
        internal int Anatomy;
        internal int Pelvis;
        internal Transform3D NeckInverse;
        internal Transform3D FromPelvis;
        internal float RelativeFrame;
        internal NativeAnimation.HeadPiece* Head;
        internal int PieceCount;
    }

    private readonly record struct Bindings(nint Tracks, int Count);
    private readonly record struct Baseline(ulong Rig, nint Poses, int Count);

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct EncounterApi
    {
        internal delegate* unmanaged[Cdecl]<in Clip, double, float> Frame;
        internal delegate* unmanaged[Cdecl]<TransformKeyframe*, KeyRange*, in Clip, Transform3D*, int, void> Initial;
        internal delegate* unmanaged[Cdecl]<FitRequest*, int, ulong, void> Fit;
        internal delegate* unmanaged[Cdecl]<PoseRequest*, int> Apply;
        internal delegate* unmanaged[Cdecl]<ref LoopClock, in Clip, double, void> Advance;
        internal delegate* unmanaged[Cdecl]<in Baseline, Bindings*, int, void> ResetTracks;
        internal delegate* unmanaged[Cdecl]<in Bindings, in Bindings, int*, int, int> BindFade;
        internal delegate* unmanaged[Cdecl]<byte*, TransformKeyframe*, CharacterPose.KeyBlock*, int, void> DecodeKeys;
    }

    private sealed class Visual
    {
        private readonly byte[]? _card;
        private readonly AauMemberAppearance? _cardStyle;
        private readonly Action<int, CharacterFaceExpression?>? _changeFace;
        private readonly Dictionary<int, Transform3D> _fit = [];
        private CharacterModel.EncounterAnatomyAttachment? _anatomyAttachment;
        private bool _anatomyFollowsPelvis;
        private Action<float, float, double>? _animateFace;
        private NativeAnimation.HeadPiece[] _attachments = [];
        private Transform3D[] _baseline = [];
        private CharacterModel.EncounterBinding _binding;
        private EncounterClothing _clothing;
        private CharacterFaceExpression? _faceExpression;
        private int _fadeMatches;
        private float _fadeSeconds;
        private float _fadingFrame;
        private Motion? _fadingMotion;
        private BoundLayer _fadingTracks = BoundLayer.Empty;
        private BoundLayer _firstVariationTracks = BoundLayer.Empty;
        private Motion _fittingMotion;
        private int _neck;
        private Transform3D _neckInverse;
        private int[] _outgoingByBone = [];
        private PhysicsReset _pendingPhysicsReset;
        private CharacterSkeleton _rig = null!;
        private BoundLayer _secondVariationTracks = BoundLayer.Empty;
        private BoundLayer _tracks = BoundLayer.Empty;

        internal Visual(ParticipantModel participant, Motion motion, CharacterModel.EncounterOutfit outfit, CharacterModel.PreparedEncounterModels? prepared)
        {
            Member = participant.Member;
            Outfit = outfit;
            _fittingMotion = motion;
            _card = Member.ModelCard;
            _cardStyle = Member.ActiveAauAppearance;
            Dictionary<string, Transform3D> pose = motion.PreparePose();

            _binding = new CharacterModel.EncounterBinding(pose, BindRig, outfit, () => RelativeMotionFrame)
            {
                IncludeStrapOn = participant.IncludeStrapOn,
                Textures = participant.Textures
            };

            CharacterModel.BuildResult built = CharacterModel.Build(Member, (int)participant.Appearance.Outfit, participant.Footwear == CampusFootwearMode.Outdoor, CharacterModel.WardrobePreviewMode.ReadOnly, null, _binding, lighting: participant.Lighting, bindFaceAnimation: BindFace, preparedModels: prepared);
            Model = built.Model;
            DialogueModels = built.Partner;
            _clothing = built.Clothing!;
            Physics = Model.GetNode<CharacterPhysics>("CharacterPhysics");
            _changeFace = built.ChangeConversationPose;

            void BindFace(Action<float, float, double> animate)
            {
                _animateFace = animate;
            }

            void BindRig(CharacterSkeleton rig, Node3D[] attachments, Transform3D initialNeck, CharacterModel.EncounterAnatomyAttachment? anatomyAttachment)
            {
                _rig = rig;
                _neck = rig.FindBone(Neck);
                _neckInverse = NativeAnimation.Inverse(initialNeck);
                _attachments = CharacterModel.BindHead(attachments);
                _anatomyAttachment = anatomyAttachment;
                _baseline = new Transform3D[rig.GetBoneCount()];
                rig.CopyPoses(_baseline);

                BindFittingCorrections(0);
            }
        }

        internal RosterMember Member { get; }
        internal Node3D Model { get; }
        internal CharacterModel.PreparedEncounterModels? DialogueModels { get; }
        internal CharacterPhysics Physics { get; }
        internal EncounterClothing.FootwearState Footwear => _clothing.CurrentFootwear;
        internal float RelativeMotionFrame { get; set; }

        internal CharacterModel.EncounterOutfit Outfit { get; private set; }

        internal CharacterModel.BloodOverlay? BloodOverlay => _binding.Blood;
        internal bool MatchesAppearance => ReferenceEquals(_card, Member.ModelCard) && ReferenceEquals(_cardStyle, Member.ActiveAauAppearance) && _binding.Textures.Matches(_card, _cardStyle);

        internal void AnimateFace(CharacterFaceExpression expression, float eyes, float mouth, double delta)
        {
            if (_faceExpression != expression)
            {
                _changeFace?.Invoke(FaceOnlyClip, expression);
                _faceExpression = expression;
            }

            _animateFace?.Invoke(eyes, mouth, delta);
        }

        internal ClothingChange? PrepareClothing(ParticipantModel participant, OutfitFit fit, CharacterModel.EncounterOutfit outfit, CharacterModel.PreparedEncounterModels? prepared)
        {
            if (!MatchesAppearance)
                return null;

            bool sameBody = Outfit.BodyVariant == outfit.BodyVariant;

            // An intro can set the lift flag even for a model without a skirt.
            if (sameBody && _clothing.Matches(outfit))
                return new ClothingChange(outfit, null, _clothing.Prepare(outfit));

            // A garment control uses the live fit. A simultaneous position and clothing change uses the incoming position's fit.
            bool refit = (!sameBody || !fit.SameMotion) && !SameFittingPose(fit.Motion);

            if (sameBody && !refit)
                return new ClothingChange(outfit, null, _clothing.Prepare(outfit));

            CharacterModel.EncounterBinding binding = _binding with
            {
                Outfit = outfit,
                Pose = refit ? fit.Motion.PreparePose() : _binding.Pose,
                BodyOnly = true,
                Replacing = refit ? null : _clothing
            };

            CharacterModel.BuildResult body = CharacterModel.Build(Member, (int)participant.Appearance.Outfit, participant.Footwear == CampusFootwearMode.Outdoor, CharacterModel.WardrobePreviewMode.ReadOnly, null, binding, preparedModels: prepared ?? DialogueModels);

            EncounterClothing incoming = body.Clothing!;

            bool sameBase = incoming.BaseBoneCount == _clothing.BaseBoneCount;
            bool reuseRig = sameBase && fit.SameMotion && !refit && incoming.Rig.Skeleton.GetBoneCount() == _baseline.Length && _clothing.Rig.MatchesPrefix(incoming.Rig, _baseline.Length, false);

            if (reuseRig || (sameBase && _clothing.Rig.MatchesPrefix(incoming.Rig, incoming.BaseBoneCount, refit)))
                return new ClothingChange(outfit, body, null)
                {
                    Binding = binding,
                    Fitting = refit ? fit.Motion : _fittingMotion,
                    PreservePhysics = fit.SameMotion && !refit,
                    ReuseRig = reuseRig
                };

            body.Model.Free();

            return null;
        }

        private bool SameFittingPose(Motion motion)
        {
            if (ReferenceEquals(motion, _fittingMotion))
                return true;

            if (motion.Tracks.Length != _binding.Pose.Count)
                return false;

            foreach ((string name, Transform3D initial) in motion.PreparePose())
            {
                if (!_binding.Pose.TryGetValue(name, out Transform3D pose) || pose != initial)
                    return false;
            }

            return true;
        }

        internal void ApplyClothing(ClothingChange change, bool sameMotion)
        {
            if (change.Body is null && _clothing.Matches(change.Outfit))
            {
                Outfit = change.Outfit;

                return;
            }

            int firstNewBone = _rig.GetBoneCount();

            if (change.Body is { } body)
            {
                EncounterClothing next = body.Clothing!;

                if (!ReferenceEquals(change.Fitting, _fittingMotion) && Model.GetNodeOrNull<CharacterTongue>("TongueAttachment") is { } tongue)
                {
                    tongue.ResetExpression();
                    _faceExpression = null;
                }

                _binding = change.Binding!;
                _fittingMotion = change.Fitting!;
                _clothing.ReplaceBody(next, Physics, change.PreservePhysics, change.ReuseRig);
                Physics.Secondary.AdoptFit(body.Model.GetNode<CharacterPhysics>("CharacterPhysics").Secondary, change.PreservePhysics);
                DialogueModels?.AdoptOutfit(body.Replacement!);
                _clothing = next;
                body.Model.Free();

                if (!change.ReuseRig)
                {
                    _fit.Clear();
                    firstNewBone = 0;
                }
            }
            else
            {
                _clothing.Apply(change.Parts!, Physics);
            }

            Array.Resize(ref _baseline, _rig.GetBoneCount());

            if (firstNewBone < _baseline.Length)
            {
                _rig.CopyRests(firstNewBone, _baseline.AsSpan(firstNewBone));
                BindFittingCorrections(firstNewBone);
            }

            if (!sameMotion)
            {
                _tracks = BoundLayer.Empty;
                _firstVariationTracks = BoundLayer.Empty;
                _secondVariationTracks = BoundLayer.Empty;
            }

            Outfit = change.Outfit;
            EncounterClothing.RefreshMeshes(Model);
        }

        internal void UpdatePartTracks(Prepared prepared)
        {
            BindMainTracks(prepared.Tracks);
            _firstVariationTracks = prepared.FirstVariationTracks;
            _secondVariationTracks = prepared.SecondVariationTracks;
        }

        internal bool CanKeepTracks(MotionSet motions, ClothingChange change)
        {
            if (change.Parts is not null)
                return change.StagedRig is not { } staged || staged.Skeleton.GetBoneCount() == _baseline.Length;

            if (change.ReuseRig)
                return true;

            if (!change.PreservePhysics)
                return false;

            // Only garment bones changed. Each active layer must still resolve entirely within the verified base rig.
            CharacterRig incoming = change.StagedRig!;

            return FitsBase(motions.Main, _tracks) && FitsBase(motions.FirstVariation, _firstVariationTracks) && FitsBase(motions.SecondVariation, _secondVariationTracks);

            bool FitsBase(Motion? motion, BoundLayer layer)
            {
                if (motion is null || motion.MissingAsset)
                    return true;

                if (layer.RequiredBones > incoming.SharedBoneCount)
                    return false;

                if (layer.Tracks.Length == motion.Tracks.Length)
                    return true;

                // A previously missing track may have acquired a bone on the incoming garment.
                foreach (Track track in motion.Tracks)
                {
                    if (incoming.Find(track.Name) >= incoming.SharedBoneCount)
                        return false;
                }

                return true;
            }
        }

        internal Prepared KeepTracks(MotionSet motions, ClothingChange clothing) => new(this, motions, _tracks, _firstVariationTracks, _secondVariationTracks)
        {
            Clothing = clothing,
            Animation = Physics.Secondary.AnimatedSides
        };

        private static bool IsFittedTrack(string name) => name is CharacterModel.RibbonBone or CharacterModel.AlternateRibbonBone || name.StartsWith("a01_J_Mune", StringComparison.Ordinal) || name.StartsWith("a01_J_Chiku", StringComparison.Ordinal);

        private void BindFittingCorrections(int firstBone)
        {
            if (Member.Gender != 1)
                return;

            Span<FitRequest> requests = stackalloc FitRequest[FitBatchSize];
            var count = 0;

            foreach ((string name, Transform3D unscaled) in _binding.Pose)
            {
                if (!IsFittedTrack(name))
                    continue;

                int bone = _rig.FindBone(name);

                if (bone < firstBone)
                    continue;

                requests[count++] = new FitRequest(bone, unscaled, _baseline[bone]);

                if (count == requests.Length)
                {
                    ApplyFits(requests, null);
                    count = 0;
                }
            }

            if (count > 0)
                ApplyFits(requests[..count], null);
        }

        private unsafe void ApplyFits(Span<FitRequest> requests, List<Transform3D>? corrections, ulong staged = 0)
        {
            fixed (FitRequest* start = requests)
            {
                Runtime->Fit(start, requests.Length, staged);
            }

            foreach (ref readonly FitRequest request in requests)
            {
                if (corrections is null)
                    _fit[request.Index] = request.Baseline;
                else
                    corrections[request.Index] = request.Baseline;
            }
        }

        internal BoundLayer Bind(Motion motion, ClothingChange? clothing, AnimationSides animatedChest)
        {
            if (motion.MissingAsset)
                return BoundLayer.Empty;

            CharacterRig? stagedRig = clothing?.StagedRig;
            CharacterRig rig = stagedRig ?? _clothing.Rig;
            BoundTrack[] bound = GC.AllocateUninitializedArray<BoundTrack>(motion.Tracks.Length);
            var boundCount = 0;
            var requiredBones = 0;
            List<Transform3D>? corrections = null;
            Span<FitRequest> requests = stagedRig is not null && Member.Gender == 1 ? stackalloc FitRequest[FitBatchSize] : [];
            var count = 0;
            var animatesSkirt = false;
            var animatesAnatomy = false;

            foreach (Track track in motion.Tracks)
            {
                int bone = rig.Find(track.Name);

                if (bone < 0)
                    continue;

                Transform3D fit = default;
                bool fitted = stagedRig is null && _fit.TryGetValue(bone, out fit);
                bool staged = !requests.IsEmpty && IsFittedTrack(track.Name);

                // The regular-build middle key is the animated bone itself. Fitting it here would apply size twice.
                if ((fitted || staged) && animatedChest != AnimationSides.None && TtyBody.IsAnimatedChestBone(track.Name, animatedChest))
                {
                    fitted = false;
                }
                else if (staged && (clothing?.Binding ?? _binding).Pose.TryGetValue(track.Name, out Transform3D unscaled))
                {
                    requests[count++] = new FitRequest(corrections?.Count ?? 0, unscaled, default, bone);
                    fitted = true;
                }

                if (fitted)
                    (corrections ??= []).Add(fit);

                animatesSkirt = animatesSkirt || track.Name.Contains("a01_J_SK_", StringComparison.Ordinal);
                animatesAnatomy |= bone == _anatomyAttachment?.Bone;
                requiredBones = Math.Max(requiredBones, bone + 1);
                bound[boundCount++] = new BoundTrack(track.Keys, bone, 0, fitted ? corrections!.Count : 0);

                if (count == FitBatchSize)
                {
                    ApplyFits(requests, corrections, stagedRig!.Skeleton.Handle);
                    count = 0;
                }
            }

            if (count > 0)
                ApplyFits(requests[..count], corrections, stagedRig!.Skeleton.Handle);

            if (_neck < 0 || boundCount == 0)
            {
                var rigMismatchMessage = $"Encounter animation '{motion.Member}' does not match its character rig.";

                throw new InvalidDataException(rigMismatchMessage);
            }

            Array.Resize(ref bound, boundCount);

            return new BoundLayer(bound, corrections?.ToArray() ?? [])
            {
                RequiredBones = requiredBones,
                AnimatesSkirt = animatesSkirt,
                AnimatesAnatomy = animatesAnatomy
            };
        }

        internal unsafe void SetTracks(BoundLayer tracks, BoundLayer firstVariationTracks, BoundLayer secondVariationTracks, TrackTransition transition)
        {
            _fadingTracks = transition.FadeSeconds > 0 ? _tracks : BoundLayer.Empty;
            _fadingMotion = transition.FadeSeconds > 0 ? transition.Outgoing : null;
            _fadingFrame = _fadingMotion?.Frame(transition.Elapsed) ?? 0;

            _fadeSeconds = transition.FadeSeconds;

            fixed (Transform3D* baseline = _baseline)
            {
                fixed (BoundTrack* main = _tracks.Tracks, first = _firstVariationTracks.Tracks, second = _secondVariationTracks.Tracks)
                {
                    Bindings* layers = stackalloc Bindings[]
                    {
                        new((nint)main, _tracks.Tracks.Length), new((nint)first, _firstVariationTracks.Tracks.Length), new((nint)second, _secondVariationTracks.Tracks.Length)
                    };

                    Runtime->ResetTracks(new Baseline(_rig.Handle, (nint)baseline, _baseline.Length), layers, 3);
                }
            }

            BindMainTracks(tracks);

            if (Physics.Cloth is { } cloth)
                cloth.Authored = tracks.AnimatesSkirt;

            _firstVariationTracks = firstVariationTracks;
            _secondVariationTracks = secondVariationTracks;
            _anatomyFollowsPelvis = _anatomyAttachment is not null && !tracks.AnimatesAnatomy;

            if (transition.Reset != PhysicsReset.Keep)
                _pendingPhysicsReset = transition.Reset;
        }

        private unsafe void BindMainTracks(BoundLayer tracks)
        {
            _tracks = tracks;

            if (_fadingMotion is null || _fadingTracks.Tracks.Length == 0)
            {
                _fadeMatches = 0;

                return;
            }

            if (_outgoingByBone.Length < _baseline.Length)
                _outgoingByBone = GC.AllocateUninitializedArray<int>(_baseline.Length);

            fixed (BoundTrack* previous = _fadingTracks.Tracks, current = tracks.Tracks)
            {
                fixed (int* map = _outgoingByBone)
                {
                    _fadeMatches = Runtime->BindFade(new Bindings((nint)previous, _fadingTracks.Tracks.Length), new Bindings((nint)current, tracks.Tracks.Length), map, _outgoingByBone.Length);
                }
            }
        }

        internal bool ReachedEnd(double elapsed, Motion motion) => (_fadingMotion is null || elapsed >= _fadeSeconds) && RelativeMotionFrame >= motion.EndFrame - motion.MouthMotionOrigin;

        internal void Sample(MotionSet motions, Playback timing)
        {
            bool resetPhysics = _pendingPhysicsReset != PhysicsReset.Keep && (_fadingTracks.Tracks.Length == 0 || timing.Elapsed >= _fadeSeconds);

            if (resetPhysics && Model.IsInsideTree())
                RebuildPose(motions, timing);
            else
                ApplyPose(motions, timing, resetPhysics);

            if (resetPhysics)
                _pendingPhysicsReset = PhysicsReset.Keep;
        }

        private void RebuildPose(MotionSet motions, Playback timing)
        {
            Physics.RebuildForPose(Apply);

            void Apply()
            {
                ApplyPose(motions, timing, true);
            }
        }

        private unsafe void ApplyPose(MotionSet motions, Playback timing, bool resetPhysics)
        {
            PoseRequest request;

            fixed (Transform3D* mainFits = _tracks.Fits, firstFits = _firstVariationTracks.Fits, secondFits = _secondVariationTracks.Fits, outgoingFits = _fadingTracks.Fits)
            {
                fixed (BoundTrack* main = _tracks.Tracks, first = _firstVariationTracks.Tracks, second = _secondVariationTracks.Tracks, outgoing = _fadingTracks.Tracks)
                {
                    fixed (TransformKeyframe* mainKeys = motions.Main.Keys, firstKeys = motions.FirstVariation?.Keys, secondKeys = motions.SecondVariation?.Keys, outgoingKeys = _fadingMotion?.Keys)
                    {
                        fixed (int* map = _outgoingByBone)
                        {
                            fixed (NativeAnimation.HeadPiece* pieces = _attachments)
                            {
                                CharacterModel.EncounterAnatomyAttachment anatomy = _anatomyAttachment.GetValueOrDefault();

                                request = new PoseRequest
                                {
                                    Rig = _rig.Handle,
                                    Timing = timing,
                                    Main = new Layer((nint)main, (nint)mainKeys, _tracks.Tracks.Length, (nint)mainFits),
                                    First = new Layer((nint)first, (nint)firstKeys, _firstVariationTracks.Tracks.Length, (nint)firstFits),
                                    Second = new Layer((nint)second, (nint)secondKeys, _secondVariationTracks.Tracks.Length, (nint)secondFits),
                                    Outgoing = new FadeSource((nint)outgoing, (nint)outgoingKeys, _fadeMatches, (nint)outgoingFits),
                                    OutgoingByBone = map,
                                    MapSize = _outgoingByBone.Length,
                                    Previous = _fadingMotion?.Window ?? default,
                                    FadeStart = _fadingFrame,
                                    FadeSeconds = _fadeSeconds,
                                    MouthOrigin = motions.Main.MouthMotionOrigin,
                                    Reset = resetPhysics ? 1 : 0,
                                    Neck = _neck,
                                    NeckInverse = _neckInverse,
                                    Anatomy = _anatomyFollowsPelvis ? anatomy.Bone : -1,
                                    Pelvis = anatomy.Pelvis,
                                    FromPelvis = anatomy.FromPelvis,
                                    Head = pieces,
                                    PieceCount = _attachments.Length
                                };

                                if (Runtime->Apply(&request) == 0)
                                    throw new InvalidOperationException("Encounter animation rig is unavailable.");
                            }
                        }
                    }
                }
            }

            RelativeMotionFrame = request.RelativeFrame;
        }
    }

    internal sealed record Motion(string Member, int Slot, float Duration, float StartFrame, float EndFrame, int Cycles, bool Reverse, Track[] Tracks, int? NextSlot = null)
    {
        private Dictionary<string, Transform3D>? _openingPose;
        internal float MouthMotionOrigin { get; init; }
        internal bool MissingAsset { get; init; }

        internal TransformKeyframe[] Keys { get; init; } = [];
        internal Clip Window => new(Duration, StartFrame, EndFrame, Cycles, Reverse ? 1 : 0);

        internal unsafe float Frame(double elapsed) => Runtime->Frame(Window, elapsed);

        internal unsafe Dictionary<string, Transform3D> PreparePose()
        {
            if (_openingPose is not null)
                return _openingPose;

            const int batchSize = 128;
            var pose = new Dictionary<string, Transform3D>(Tracks.Length, StringComparer.Ordinal);
            KeyRange* ranges = stackalloc KeyRange[batchSize];
            Transform3D* poses = stackalloc Transform3D[batchSize];

            fixed (TransformKeyframe* keys = Keys)
            {
                for (var first = 0; first < Tracks.Length; first += batchSize)
                {
                    int count = Math.Min(batchSize, Tracks.Length - first);

                    for (var index = 0; index < count; index++)
                        ranges[index] = Tracks[first + index].Keys;

                    Runtime->Initial(keys, ranges, Window, poses, count);

                    for (var index = 0; index < count; index++)
                        pose.Add(Tracks[first + index].Name, poses[index]);
                }
            }

            return _openingPose = pose;
        }

        internal static byte[] ReadMember(string archive, string member) => Assets.Instance.ReadSharedMember(archive, member) ?? throw new FileNotFoundException($"Original encounter animation '{member}' is missing.", member);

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
            const byte looping = 1;
            int cycles = clip.LoopFlag != looping ? 1 : nextSlot.HasValue ? Math.Max(1, (int)clip.LoopLimit) : 0;

            if (nextSlot is { } successor && !CharacterPose.IsClipIndex(successor))
            {
                var invalidSuccessorMessage = $"Original encounter animation '{member}' has an invalid successor clip.";

                throw new InvalidDataException(invalidSuccessorMessage);
            }

            var window = new SampleWindow(sampleWindow?.StartFrame ?? startFrame, sampleWindow?.EndFrame ?? endFrame);
            Track[] motionTracks;
            TransformKeyframe[] keys;

            if (indexTracks)
            {
                IndexedTrack[] tracks = _tracks ??= ReadDirectory();
                motionTracks = new Track[tracks.Length];
                keys = ReadIndexed(tracks, motionTracks, window);
            }
            else
            {
                var tracks = new List<Track>();
                var blocks = new List<CharacterPose.KeyBlock>();
                var total = 0;

                foreach (CharacterPose.Track track in ReadTracks())
                {
                    Track selected = ReadAuthored(track, window, total, blocks);
                    tracks.Add(selected);
                    total += selected.Keys.Count;
                }

                motionTracks = tracks.ToArray();
                keys = Decode(total, CollectionsMarshal.AsSpan(blocks));
            }

            // 0x50D100 uses the first clip's start frame for each 1/2, 3/4, ... pair.
            int mouthOriginSlot = slot > 0 && (slot & 1) == 0 ? slot - 1 : slot;
            float mouthOrigin = CharacterPose.ReadClip(motionBytes, mouthOriginSlot, _clipTableOffset).StartFrame;

            bool isReversed = clip.Reverse;

            return new Motion(member, slot, duration, startFrame, endFrame, cycles, isReversed, motionTracks, nextSlot)
            {
                MouthMotionOrigin = mouthOrigin,
                Keys = keys
            };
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

        private TransformKeyframe[] ReadIndexed(IndexedTrack[] tracks, Track[] motionTracks, SampleWindow window)
        {
            const int stackTrackLimit = 256;
            Span<CharacterPose.KeyBlock> blocks = tracks.Length <= stackTrackLimit ? stackalloc CharacterPose.KeyBlock[tracks.Length] : new CharacterPose.KeyBlock[tracks.Length];
            List<CharacterPose.KeyBlock>? authored = null;
            var blockCount = 0;
            var total = 0;

            for (var index = 0; index < tracks.Length; index++)
            {
                (CharacterPose.Track track, bool ordered) = tracks[index];

                if (ordered)
                {
                    int first = Math.Max(0, LowerBound(track, window.Start) - 1);
                    int last = Math.Min(track.KeyCount - 1, LowerBound(track, window.End));
                    int count = last - first + 1;
                    blocks[blockCount++] = new CharacterPose.KeyBlock(track.KeyOffset(first), total, count);
                    motionTracks[index] = new Track(track.Name, new KeyRange(total, count, 1));
                }
                else
                {
                    motionTracks[index] = ReadAuthored(track, window, total, authored ??= []);
                }

                total = checked(total + motionTracks[index].Keys.Count);
            }

            return Decode(total, blocks[..blockCount], CollectionsMarshal.AsSpan(authored));
        }

        private unsafe TransformKeyframe[] Decode(int total, ReadOnlySpan<CharacterPose.KeyBlock> blocks, ReadOnlySpan<CharacterPose.KeyBlock> authored = default)
        {
            TransformKeyframe[] keys = GC.AllocateUninitializedArray<TransformKeyframe>(total);

            fixed (byte* bytes = motionBytes)
            {
                fixed (TransformKeyframe* destination = keys)
                {
                    fixed (CharacterPose.KeyBlock* ranges = blocks, extra = authored)
                    {
                        if (!blocks.IsEmpty)
                            Runtime->DecodeKeys(bytes, destination, ranges, blocks.Length);

                        if (!authored.IsEmpty)
                            Runtime->DecodeKeys(bytes, destination, extra, authored.Length);
                    }
                }
            }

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

        private Track ReadAuthored(CharacterPose.Track track, SampleWindow window, int destination, List<CharacterPose.KeyBlock> blocks)
        {
            var ordered = true;
            int previousFrame = int.MinValue;
            var count = 0;
            var runStart = 0;
            var index = 0;

            while (index < track.KeyCount)
            {
                int frame = Frame(track, index);

                // Keep only the last key in each run before the window, even on unordered tracks.
                if (index > 0 && previousFrame < window.Start && frame < window.Start)
                {
                    FlushRun(index - 1);
                    runStart = index;
                }
                else if (frame < previousFrame)
                {
                    ordered = false;
                }

                previousFrame = frame;
                index++;

                if (frame >= window.End)
                    break;
            }

            FlushRun(index);

            return new Track(track.Name, new KeyRange(destination, count, ordered ? 1 : 0));

            void FlushRun(int end)
            {
                int length = end - runStart;

                if (length == 0)
                    return;

                blocks.Add(new CharacterPose.KeyBlock(track.KeyOffset(runStart), destination + count, length));
                count += length;
            }
        }

        private int Frame(CharacterPose.Track track, int index) => CharacterPose.ReadKeyFrame(motionBytes.AsSpan(track.KeyOffset(index)));

        private readonly record struct SampleWindow(float Start, float End);
        private readonly record struct IndexedTrack(CharacterPose.Track Track, bool Ordered);
    }

    internal readonly record struct Track(string Name, KeyRange Keys);

    internal readonly record struct TransformKeyframe(int Frame, Quaternion Rotation, Vector3 Position, Vector3 Scale);
}