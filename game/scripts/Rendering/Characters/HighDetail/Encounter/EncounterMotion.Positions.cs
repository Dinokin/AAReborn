using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Formats.Original.Cards;
using AAReborn.Formats.Original.Models;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal sealed partial class EncounterMotion
{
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
    private const int MaximumHeight = 2;

    internal bool PreparePositionBodies(EncounterStyle style, EncounterPlaybackRoles roles)
    {
        Role primary = roles.InitiatorPrimary ? _initiator : _recipient;
        Role secondary = Opposite(primary);
        bool primaryReady = primary.PrepareBody(PositionOutfit(primary, PrimaryRoleFlag, style));
        bool secondaryReady = secondary.PrepareBody(PositionOutfit(secondary, SecondaryRoleFlag, style));

        return primaryReady && secondaryReady;
    }

    internal void StartPosition(EncounterStyle style, int? slot, PositionPlayback playback)
    {
        Role primary = playback.Roles.InitiatorPrimary ? _initiator : _recipient;
        Role secondary = Opposite(primary);

        var source = new PositionSource(style, Height(primary.Member), Height(secondary.Member));
        bool ending = source.Ending;
        int[] motionSlots = source.MotionSlots();
        int motionSlot = slot ?? motionSlots[0];
        string archive = source.Archive;
        string suffix = source.Suffix;
        string primaryMotionMember = "S" + suffix;
        MotionSet? primaryMotion = ReadPosition(primaryMotionMember, primary);
        string secondaryMotionMember = "U" + suffix;
        MotionSet? secondaryMotion = ReadPosition(secondaryMotionMember, secondary, primaryMotion);
        // 0x4818F0 continues the switch after an XA miss, leaving that role without animation.
        SetPairMotion(new RoleMotion(primary, primaryMotion ?? WithoutPositionTracks(primaryMotionMember, secondaryMotion), PositionOutfit(primary, PrimaryRoleFlag, style), style.ReadBodyAnimation(true)), new RoleMotion(secondary, secondaryMotion ?? WithoutPositionTracks(secondaryMotionMember, primaryMotion), PositionOutfit(secondary, SecondaryRoleFlag, style), style.ReadBodyAnimation(false)), playback);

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
                VariationSlots variations = ActionVariations(motionSlots, currentClipSlot);
                sequence.Clips.Add(currentClipSlot, new MotionSet(clip, animation.ReadVariation(variations.First), animation.ReadVariation(variations.Second), sequence));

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
            Motion main = animation.Read(motionSlot, primaryTiming?.Main.Window, endingIndex != ClimaxMotionIndex);

            if (endingIndex == CompletionMotionIndex && main.NextSlot is null)
                // 4967D0 restarts completion when it reaches the end of a clip without a successor.
                main = main with
                {
                    Cycles = 0
                };

            VariationSlots variations = EndingVariations(motionSlots, endingIndex);
            Motion? first = primaryTiming is null || primaryTiming.FirstVariation is not null ? animation.ReadVariation(variations.First) : null;
            Motion? second = primaryTiming is null || primaryTiming.SecondVariation is not null ? animation.ReadVariation(variations.Second) : null;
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
                clip = animation.Read(next, primaryClip?.Window);

                if (endingIndex == CompletionMotionIndex && primaryClip is null && clip.NextSlot is null && clip.Cycles > 0)
                    clip = clip with
                    {
                        NextSlot = motionSlot
                    };

                timing = primaryClip ?? clip;
            }

            return sequence.Clips[motionSlot];
        }
    }

    private static CharacterModel.EncounterOutfit PositionOutfit(Role role, int roleBit, EncounterStyle style)
    {
        bool female = role.Member.Gender == 1;

        // 0x4818F0 promotes a female role from 1/3 to 2/4 once and keeps the new body for later positions.
        return role.Outfit with
        {
            BodyVariant = female && (style.HalfDressRoleMask & roleBit) != 0 ? role.HalfDressVariant : role.Outfit.BodyVariant,
            LiftSkirt = female && (style.SkirtLiftRoleMask & roleBit) != 0
        };
    }

    internal void StartOutsideFinish(int slot, EncounterPlaybackRoles roles)
    {
        Role primary = roles.InitiatorPrimary ? _initiator : _recipient;
        Role secondary = Opposite(primary);

        (string stem, int heightMask) = OriginalEncounterMotion.ReadFilename(EncounterMotionSection.Splash);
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

    private static int Height(RosterMember member)
    {
        if (member.ModelCard is not { } card)
            throw new InvalidDataException("Encounter character card data is missing.");

        if (RosterCard.ReadOptionalCampusHeight(card) is not { } height || height > MaximumHeight)
            throw new InvalidDataException("Encounter character height has no original intro animation.");

        return height;
    }

    private static VariationSlots ActionVariations(int[] slots, int slot)
    {
        if (slots.Length != LoopMotionSlotCount)
            return default;

        int index = slot == slots[0] ? 0 : slot == slots[1] ? 1 : -1;

        return index >= 0 ? new VariationSlots(slots[index + FirstVariationSlotOffset], slots[index + SecondVariationSlotOffset]) : default;
    }

    private static VariationSlots EndingVariations(int[] slots, int index) => index is CompletionMotionIndex or RecoveryMotionIndex && index + SecondEndingVariationOffset < slots.Length ? new VariationSlots(slots[index + FirstEndingVariationOffset], slots[index + SecondEndingVariationOffset]) : default;

    internal readonly record struct PositionPlayback(EncounterPlaybackRoles Roles, float FadeSeconds = 0, bool InitiatorExperienced = true, bool RecipientExperienced = true)
    {
        internal Action? PlaceActors { get; init; }
    }

    private readonly record struct VariationSlots(int? First, int? Second);

    internal readonly record struct PositionSource(EncounterStyle Style, int PrimaryHeight, int SecondaryHeight)
    {
        private const int HeightCount = MaximumHeight + 1;
        internal string Archive => FormattableString.Invariant($"jg2p09_{Style.Category + StyleArchiveOffset:00}_00");
        internal string Suffix => FormattableString.Invariant($"{Style.Stem}_{PrimaryHeight}{SecondaryHeight}.xa");

        internal bool Ending => Style.Category >= (int)EncounterStyleCategory.CaressClimax;
        internal int HeightVariant => PrimaryHeight * HeightCount + SecondaryHeight;
        internal int Take => checked((Style.NativeOrder * HeightCount * HeightCount + HeightVariant) * XaAnimation.ClipCount);

        internal int[] MotionSlots() => OriginalEncounterMotion.LoadMotionSlots(Ending ? EncounterMotionSection.Climax : EncounterMotionSection.Action, Assets.Instance.ReadMember);

        internal static PositionSource Decode(IReadOnlyList<EncounterStyle> styles, int take)
        {
            int variant = take / XaAnimation.ClipCount;
            int style = variant / (HeightCount * HeightCount);

            if ((uint)style >= styles.Count)
                throw new InvalidDataException("The encounter position is unavailable.");

            return new PositionSource(styles[style], variant / HeightCount % HeightCount, variant % HeightCount);
        }

        internal double Duration()
        {
            int[] slots = MotionSlots();
            var primary = new PositionPlan(this, Open(this, false), slots);
            MotionFile secondary = Open(this, true);

            return Ending ? primary.Duration : Math.Max(primary.Duration, new PositionPlan(this, secondary, slots).Duration);
        }
    }
}