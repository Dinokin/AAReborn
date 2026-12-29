using AAReborn.AssetLoading;
using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Encounters;
using AAReborn.Rendering.Characters.Shared.Materials;
using AAReborn.Settings;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal sealed partial class EncounterMotion
{
    private const string Archive = "jg2p09_02_00";

    internal int IntroMotionSlot { get; private set; }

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

        CharacterModel.EncounterModelRequest primary = initiatorPrimary ? initiator : recipient;
        CharacterModel.EncounterModelRequest secondary = initiatorPrimary ? recipient : initiator;
        var primaryPreparation = new CharacterModel.PreparingCharacter(assets, primary, cancellation, primary.Partner is null);

        // Only a cold build owns all its sources. A transfer can share nodes and textures with the live actor.
        CancellationTokenSource? secondaryStop = secondary.Partner is null ? new CancellationTokenSource() : null;
        var secondaryPreparation = new CharacterModel.PreparingCharacter(assets, secondary, secondaryStop?.Token ?? cancellation, secondary.Partner is null);

        return new PreparingPair(initiatorPrimary ? primaryPreparation : secondaryPreparation, initiatorPrimary ? secondaryPreparation : primaryPreparation, request, playback)
        {
            SecondaryStop = secondaryStop
        };

        static CharacterModel.EncounterModelRequest Reduced(CharacterModel.EncounterModelRequest model) => model.BodyVariant is (int)ClothingPreviewState.Dressed or (int)ClothingPreviewState.Underwear
            ? model with
            {
                BodyVariant = model.BodyVariant + 1
            }
            : model;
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
            CharacterModel.PreparedEncounterModels? prepared = secondary == initiatorPrimary ? setup.Models?.Recipient : setup.Models?.Initiator;

            if (secondary && setup.Models?.Pending is { } pending)
            {
                prepared = pending.Generation == Assets.Instance.ClassCacheGeneration ? (initiatorPrimary ? pending.Recipient : pending.Initiator).TakeReadyModels() : null;
                pending.CancelSecondary();
            }

            CharacterAppearanceState? appearance = participant.InitializeAppearance?.Invoke(participant.Appearance);

            if (appearance is not null || femalePair)
                participant = participant with
                {
                    Appearance = appearance ?? participant.Appearance,
                    IncludeStrapOn = femalePair
                };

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
        (string stem, int heightMask) = OriginalEncounterMotion.ReadFilename(EncounterMotionSection.Intro);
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

        if (secondary && intro.HalfDress && bodyVariant is (int)ClothingPreviewState.Dressed or (int)ClothingPreviewState.Underwear)
            bodyVariant++;

        return outfit with
        {
            BodyVariant = bodyVariant,
            LiftSkirt = intro.LiftSkirt
        };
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
        internal CharacterModel.EncounterTextures Textures { get; init; } = new();
        internal Func<CharacterAppearanceState, CharacterAppearanceState>? InitializeAppearance { get; init; }
        internal Action? AppearanceLoaded { get; init; }
        internal bool IncludeStrapOn { get; init; }
    }

    internal readonly record struct IntroSetup(EncounterPlaybackRoles Roles, bool Forced)
    {
        internal PreparedPair? Models { get; init; }
    }

    internal sealed record PreparedPair(CharacterModel.PreparedEncounterModels? Initiator, CharacterModel.PreparedEncounterModels? Recipient, IntroRequest? Intro, IntroPlayback? Playback)
    {
        internal PreparingPair? Pending { get; init; }
    }

    internal sealed record PreparingPair(CharacterModel.PreparingCharacter Initiator, CharacterModel.PreparingCharacter Recipient, IntroRequest? Intro, Task<IntroPlayback?>? Playback)
    {
        internal int Generation { get; } = Assets.Instance.ClassCacheGeneration;
        internal CancellationTokenSource? SecondaryStop { get; set; }

        internal void CancelSecondary()
        {
            SecondaryStop?.Cancel();
            SecondaryStop?.Dispose();
            SecondaryStop = null;
        }

        internal PreparedPair ReadyModels()
        {
            CharacterModel.PreparedEncounterModels? first = Initiator.TakeReadyModels();
            CharacterModel.PreparedEncounterModels? second = Recipient.TakeReadyModels();

            return new PreparedPair(first, second, Intro, Playback is { IsCompletedSuccessfully: true } ? Playback.Result : null)
            {
                Pending = SecondaryStop is null ? null : this
            };
        }
    }

    internal readonly record struct IntroRequest(string Suffix, Intro Selection);

    internal sealed record IntroPlayback(Motion PrimaryMotion, Motion SecondaryMotion, Intro Selection);

    internal readonly record struct Intro(int Slot, bool HalfDress, bool LiftSkirt);
}