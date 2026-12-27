using AAReborn.Characters.Personalities;
using AAReborn.Formats.Original.Cards;

namespace AAReborn.Gameplay.Class.Social;

internal readonly record struct CampusEncounterTargetState(int DaysLovers, int PairCount, int ContactCount, int Compatibility, bool HasIncomingAgreement, byte? AgreementTo);

internal sealed partial class CampusSocialState
{
    private const int EncounterFirstExperienceFlag = 1;
    private const int EncounterFirstAnalExperienceFlag = 2;

    internal bool IsEncounterInexperienced(int owner)
    {
        Actor actor = _actors[owner];

        return !actor.HasEncounterExperience && !actor.HasAnalExperience;
    }

    internal bool HasPriorReceivingRoute(int owner, int other) => _actors[owner].Status.PairEncounterFlag(other);

    internal bool HasEncounterPreference(int owner, CreatorPreference preference)
    {
        int preferenceMask = 1 << (int)preference;

        return (_actors[owner].EncounterPreferences & preferenceMask) != 0;
    }

    internal int CycleRisk(int ownerSeat, int day) => _actors.TryGetValue(ownerSeat, out Actor? actor) ? actor.CycleRisk(day) : 0;

    internal CampusEncounterTargetState EncounterTargetState(int ownerSeat, int counterpartSeat)
    {
        if (!_actors.TryGetValue(ownerSeat, out Actor? actor))
            return default;

        int daysLovers = actor.DaysLovers(counterpartSeat);
        int pairCount = actor.Status.PairEncounterCount(counterpartSeat);
        int contactCount = actor.Status.PairContactCount(counterpartSeat);
        int compatibility = actor.CompatibilityWith(counterpartSeat);
        bool hasIncomingAgreement = actor.Status.HasIncomingEncounterAgreement(counterpartSeat);
        byte? agreementTo = actor.Status.EncounterAgreement(1, counterpartSeat);

        return new CampusEncounterTargetState(daysLovers, pairCount, contactCount, compatibility, hasIncomingAgreement, agreementTo);
    }

    internal sealed partial class Actor
    {
        private const int EncounterExperienceMask = 1;
        private const int NoCycleRiskTrait = 36;
        private readonly Dictionary<int, int> _encounterCompatibility = new();
        internal int _encounterExperience;

        internal string EncounterName { get; set; }

        internal bool EncounterCardChanged => _itemsChanged || _encounterExperience != 0 || _encounterCompatibility.Count > 0;

        internal bool HasEncounterExperience => (_encounterExperience & EncounterExperienceMask) != 0 || RosterCard.ReadEncounterExperience(Card, false);

        internal bool PrefersEncounterType => RosterCard.ReadEncounterTypePreference(Card);

        internal bool HasAnalExperience => (_encounterExperience & EncounterFirstAnalExperienceFlag) != 0 || RosterCard.ReadEncounterExperience(Card, true);

        internal int EncounterPreferences => RosterCard.ReadEncounterPreferences(Card);

        internal int CompatibilityWith(int counterpartSeat)
        {
            if ((uint)counterpartSeat >= GameSession.SeatCount)

                return 0;

            if (_encounterCompatibility.TryGetValue(counterpartSeat, out int changed))

                return changed;

            return RosterCard.ReadCompatibility(Card, counterpartSeat);
        }

        internal int CycleRisk(int cycleDay)
        {
            int? pregnancyChance = _planningPreferences != null ? _planningPreferences.PregnancyChance : ConfiguredPregnancyChance();

            if (pregnancyChance.HasValue)
                return pregnancyChance.Value;

            return HasTrait(NoCycleRiskTrait) ? 0 : RosterCard.ReadCycleRisk(Card, (Math.Max(1, cycleDay) - 1) % RosterCard.CycleRiskDayCount);
        }

        internal bool HasEncounterPreferenceValue(byte preference) => RosterCard.HasEncounterPreferenceValue(Card, preference);

        internal void SetCompatibility(int seat, int compatibilityScore)
        {
            int previous = CompatibilityWith(seat);

            if (compatibilityScore != previous)
            {
                _encounterCompatibility[seat] = compatibilityScore;

                if (previous >= OpinionCompatibilityMinimum != compatibilityScore >= OpinionCompatibilityMinimum)
                    InvalidateActivityOpinion(seat);
            }
        }

        private void WriteEncounterCardFields(Span<byte> nativeCardFields)
        {
            if ((_encounterExperience & EncounterFirstExperienceFlag) != 0)
                RosterCard.WriteEncounterExperience(nativeCardFields, false, true);

            if ((_encounterExperience & EncounterFirstAnalExperienceFlag) != 0)
                RosterCard.WriteEncounterExperience(nativeCardFields, true, true);

            foreach ((int seat, int compatibilityScore) in _encounterCompatibility)
                RosterCard.WriteCompatibility(nativeCardFields, seat, compatibilityScore);
        }
    }
}