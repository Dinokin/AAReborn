using System.Numerics;
using AAReborn.Characters.Personalities;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Encounters;

internal sealed partial class CampusEncounterSession
{
    private const int SharedPreferenceRequiredCount = 2;
    private const int DistinctPreferenceBonusCount = 3;
    private const int RepeatedPreferenceCompatibilityBonus = 399;
    private const int MultiplePreferenceCompatibilityBonus = 199;
    private const int BothPreferenceCompatibilityBonus = 99;
    private const int OnePreferenceCompatibilityBonus = 50;
    private const int AnyStyleCompatibilityBonus = 25;
    private const int SecondStyleIndex = 2;

    private const int KissingPreferenceMask = 1 << (int)CreatorPreference.Kissing;
    private const int SwallowingPreferenceMask = 1 << (int)CreatorPreference.Swallowing;
    private const int CreampiesPreferenceMask = 1 << (int)CreatorPreference.Creampies;
    private const int BukkakePreferenceMask = 1 << (int)CreatorPreference.Bukkake;
    private const int UnprotectedPreferenceMask = (1 << (int)CreatorPreference.NoCondom) | CreampiesPreferenceMask;

    private int _matchedPreferences;

    private bool _protectionCounted;

    private bool _sharedPreferenceCounted;

    internal bool HadUnprotectedVaginalContact { get; private set; }

    internal int ContactPartMask { get; private set; }

    internal int ProtectionUses { get; private set; }

    // 0x4792A0, including the 0x4793E0 override for repeated matching preferences.
    internal int CompatibilityDelta
    {
        get
        {
            if (_matchedPreferences >= SharedPreferenceRequiredCount)
                return RepeatedPreferenceCompatibilityBonus;

            if (_matchedPreferences == 1)
                return MultiplePreferenceCompatibilityBonus;

            var initiatorPreferenceBits = (uint)Initiator.MatchedPreferences;
            int initiatorPreferenceCount = BitOperations.PopCount(initiatorPreferenceBits);

            if (initiatorPreferenceCount >= DistinctPreferenceBonusCount)
                return MultiplePreferenceCompatibilityBonus;

            var recipientPreferenceBits = (uint)Recipient.MatchedPreferences;
            int recipientPreferenceCount = BitOperations.PopCount(recipientPreferenceBits);

            if (recipientPreferenceCount >= DistinctPreferenceBonusCount)
                return MultiplePreferenceCompatibilityBonus;

            return (Initiator.MatchedPreferences != 0, Recipient.MatchedPreferences != 0) switch
            {
                (true, true) => BothPreferenceCompatibilityBonus,
                (true, false) or (false, true) => OnePreferenceCompatibilityBonus,
                _ => _styleCount > 0 ? AnyStyleCompatibilityBonus : 0
            };
        }
    }

    internal PreferenceMatches CurrentPreferenceMatches { get; private set; }

    internal void ObserveLiquidHit(bool covered)
    {
        Participant participant = Initiator.Gender == 1 ? Initiator : Recipient;
        participant.LiquidCovered |= covered;
    }

    internal static int ContactParts(EncounterStyle? style)
    {
        return style?.Category switch
        {
            (int)EncounterStyleCategory.Vaginal or (int)EncounterStyleCategory.VaginalClimax => (int)EncounterPart.Vaginal,
            (int)EncounterStyleCategory.Anal or (int)EncounterStyleCategory.AnalClimax => (int)EncounterPart.Anal,
            _ => 0
        };
    }

    private void ApplyStyle(EncounterStyle style, bool initiatorIsPrimary, EncounterClimaxMode mode, bool complete)
    {
        if (_finalized || !style.IsAvailableForPair(PairMode))
            return;

        Participant primaryParticipant = initiatorIsPrimary ? Initiator : Recipient;
        Participant secondaryParticipant = primaryParticipant == Initiator ? Recipient : Initiator;
        int styleCategory = style.Category;
        int contactPartMask = ContactParts(style);
        ContactPartMask |= contactPartMask;
        _styleCount++;
        int firstPart = style.RolePartsMask(true);
        int secondPart = style.RolePartsMask(false);

        if ((firstPart & (int)EncounterPart.Oral) != 0)
            primaryParticipant.PrimaryOralStyles++;

        primaryParticipant.FirstExperience |= !primaryParticipant.Experienced && (primaryParticipant.Gender == 0 ? contactPartMask != 0 : (firstPart & contactPartMask & (int)EncounterPart.Vaginal) != 0);
        secondaryParticipant.FirstExperience |= !secondaryParticipant.Experienced && (secondaryParticipant.Gender == 0 ? contactPartMask != 0 : (secondPart & contactPartMask & (int)EncounterPart.Vaginal) != 0);
        primaryParticipant.FirstAnalExperience |= !primaryParticipant.AnalExperience && (firstPart & contactPartMask & (int)EncounterPart.Anal) != 0;
        secondaryParticipant.FirstAnalExperience |= !secondaryParticipant.AnalExperience && (secondPart & contactPartMask & (int)EncounterPart.Anal) != 0;

        bool isClimaxStyle = styleCategory is >= (int)EncounterStyleCategory.CaressClimax and <= (int)EncounterStyleCategory.AnalClimax;
        _pendingClimax = isClimaxStyle && !complete ? style.Id : null;
        _renderedFinishMode = null;
        int stylePreferenceMask = EffectivePreferenceMask(style, mode);
        RecordPreferenceMatches(stylePreferenceMask);

        if ((stylePreferenceMask & KissingPreferenceMask) != 0)
            primaryParticipant.Kissed = secondaryParticipant.Kissed = true;

        RecordProtection(contactPartMask);

        if (isClimaxStyle && complete)
            RecordClimax(style, primaryParticipant, secondaryParticipant, mode);

        if (mode != EncounterClimaxMode.None)
            _protectionCounted = false;
    }

    private void RecordProtection(int contactPartMask)
    {
        bool vaginal = contactPartMask == (int)EncounterPart.Vaginal;
        HadUnprotectedVaginalContact |= vaginal && !Condom;
        bool protectedVaginalContact = vaginal && Condom;

        if (protectedVaginalContact && !_protectionCounted)
            ProtectionUses++;

        _protectionCounted = protectedVaginalContact;
    }

    private void RecordPreferenceMatches(int stylePreferenceMask, bool protectionChanged = false)
    {
        int initiatorMatch = Initiator.Preferences & stylePreferenceMask;
        int recipientMatch = Recipient.Preferences & stylePreferenceMask;
        bool shared = (initiatorMatch & recipientMatch) != 0;
        Initiator.MatchedPreferences |= initiatorMatch;
        Recipient.MatchedPreferences |= recipientMatch;

        if (!protectionChanged)
            _sharedPreferenceCounted = false;

        if (shared && !_sharedPreferenceCounted)
        {
            _matchedPreferences++;
            _sharedPreferenceCounted = true;
        }

        CurrentPreferenceMatches = new PreferenceMatches(BitOperations.PopCount((uint)initiatorMatch), BitOperations.PopCount((uint)recipientMatch));
    }

    private void RecordClimax(EncounterStyle style, Participant primaryParticipant, Participant secondaryParticipant, EncounterClimaxMode mode)
    {
        // 0x487940 applies separate marks for each eligible role and for a shared climax.
        string role = style.ClimaxRoles;
        bool primaryClimaxes = (role.Contains('責') || role.Contains('両')) && (mode != EncounterClimaxMode.Outside || primaryParticipant.Gender == 0);
        bool secondaryClimaxes = (role.Contains('受') || role.Contains('両')) && (mode != EncounterClimaxMode.Outside || secondaryParticipant.Gender == 0);

        if (primaryClimaxes && secondaryClimaxes)
        {
            primaryParticipant.SharedClimaxes++;
            secondaryParticipant.SharedClimaxes++;
        }
        else if (primaryClimaxes)
        {
            primaryParticipant.Climaxes++;
        }
        else if (secondaryClimaxes)
        {
            secondaryParticipant.Climaxes++;
        }

        if (_styleCount == SecondStyleIndex)
        {
            primaryParticipant.ClimaxOnSecondStyle = primaryClimaxes;
            secondaryParticipant.ClimaxOnSecondStyle = secondaryClimaxes;
        }

        if (PairMode == (int)EncounterPairMode.Female)
            return;

        switch (mode)
        {
            case EncounterClimaxMode.None:
                return;
            case EncounterClimaxMode.Internal:
                RecordInternalClimax(primaryParticipant, secondaryParticipant, style.RolePartsMask(true), style.RolePartsMask(false));

                break;
            case EncounterClimaxMode.Outside:
                primaryParticipant.Outside++;
                secondaryParticipant.Outside++;

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }

    private void RecordInternalClimax(Participant primaryParticipant, Participant secondaryParticipant, int firstPart, int secondPart)
    {
        if (PairMode == (int)EncounterPairMode.Mixed && HasParts((int)EncounterPart.Vaginal))
        {
            if (Condom)
            {
                primaryParticipant.Protected++;
                secondaryParticipant.Protected++;
            }
            else
            {
                primaryParticipant.Internal++;
                secondaryParticipant.Internal++;
            }
        }
        else if (HasParts((int)EncounterPart.Anal))
        {
            primaryParticipant.Anal++;
            secondaryParticipant.Anal++;
        }
        else if (HasParts((int)EncounterPart.Oral))
        {
            primaryParticipant.Oral++;
            secondaryParticipant.Oral++;
        }

        bool HasParts(int receivingPartMask) => (primaryParticipant.Gender == 0 && (firstPart & (int)EncounterPart.Penile) != 0 && (secondPart & receivingPartMask) != 0) || (secondaryParticipant.Gender == 0 && (secondPart & (int)EncounterPart.Penile) != 0 && (firstPart & receivingPartMask) != 0);
    }

    private int EffectivePreferenceMask(EncounterStyle style, EncounterClimaxMode climaxMode)
    {
        // 4791F0 augments the authored bits with the finish and protection state.
        int stylePreferenceMask = style.AuthoredPreferenceMask;

        switch (climaxMode)
        {
            case EncounterClimaxMode.None:
                break;
            case EncounterClimaxMode.Internal:
                stylePreferenceMask |= style.RolePartsMask(true) == (int)EncounterPart.Oral || style.RolePartsMask(false) == (int)EncounterPart.Oral ? SwallowingPreferenceMask : CreampiesPreferenceMask;

                break;
            case EncounterClimaxMode.Outside:
                stylePreferenceMask |= BukkakePreferenceMask;

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(climaxMode));
        }

        if (Condom || PairMode == (int)EncounterPairMode.Female)
            stylePreferenceMask &= ~UnprotectedPreferenceMask;

        return stylePreferenceMask;
    }

    internal enum EncounterPart
    {
        None = 0,
        Vaginal = 1,
        Anal = 2,
        Oral = 8,
        Penile = 128
    }

    internal readonly record struct PreferenceMatches(int Initiator, int Recipient);

    internal sealed class Participant(CampusSocialState.Actor actor)
    {
        internal CampusSocialState.Actor Actor { get; } = actor;

        internal bool FirstContactRefused { get; set; }

        internal int PrimaryOralStyles { get; set; }

        internal bool UsedClimaxCarry { get; set; }

        internal bool LiquidCovered { get; set; }

        internal bool ClimaxCarry { get; set; }

        internal bool ExpressionActive { get; set; }

        internal bool PreClimaxExpressionEvent { get; set; }

        internal int? EndingResultCode { get; set; }

        internal bool StoppedInPublic { get; set; }

        internal bool ContinuedInPublic { get; set; }

        internal int Gender { get; } = actor.Gender;

        internal int Preferences { get; } = actor.EncounterPreferences;

        internal bool PrefersUnprotected => (Preferences & UnprotectedPreferenceMask) != 0;

        internal bool Experienced { get; } = actor.HasEncounterExperience;

        internal bool AnalExperience { get; } = actor.HasAnalExperience;

        internal int MatchedPreferences { get; set; }

        internal bool FirstExperience { get; set; }

        internal bool FirstAnalExperience { get; set; }

        internal bool Kissed { get; set; }

        internal int Climaxes { get; set; }

        internal int SharedClimaxes { get; set; }

        internal bool ClimaxOnSecondStyle { get; set; }

        internal int Internal { get; set; }

        internal int Protected { get; set; }

        internal int Outside { get; set; }

        internal int Oral { get; set; }

        internal int Anal { get; set; }

        internal EncounterPart InitialContact(EncounterStyle? style, int parts)
        {
            int inexperienced = (Experienced ? 0 : (int)EncounterPart.Vaginal) | (AnalExperience ? 0 : (int)EncounterPart.Anal);

            return (EncounterPart)(ContactParts(style) & parts & inexperienced);
        }
    }
}