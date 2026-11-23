using AAReborn.Formats.Original.Cards;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal sealed partial class Actor
    {
        private const int NativeModulePreferenceCount = 13;
        private const int MissingCycleRisk = 3;

        internal void SetAauEncounterExperience(bool anal, bool experienced)
        {
            int experienceFlag = anal ? EncounterFirstAnalExperienceFlag : EncounterFirstExperienceFlag;
            _encounterExperience &= ~experienceFlag;
            byte[] card = (byte[])Card.Clone();
            RosterCard.WriteEncounterExperience(card.AsSpan(RosterCard.PreviewLength(card)), anal, experienced);
            CommitAauCard(card);
        }

        internal bool AauEncounterPreference(int preference)
        {
            return (uint)preference < NativeModulePreferenceCount && RosterCard.ReadEncounterPreference(Card, preference);
        }

        internal void SetAauEncounterPreference(int preference, bool enabled)
        {
            // DEVIATION: original indexes unchecked; now accepts only the authored preference array. Reason: invalid indexes address unrelated card fields.
            if ((uint)preference >= NativeModulePreferenceCount)
                return;

            byte[] card = (byte[])Card.Clone();
            RosterCard.WriteEncounterPreference(card, preference, enabled);
            CommitAauCard(card);
        }

        internal int AauCycleRisk(int day)
        {
            int cycleIndex = day % RosterCard.CycleRiskDayCount;

            return cycleIndex >= 0 ? RosterCard.ReadCycleRisk(Card, cycleIndex) : MissingCycleRisk;
        }

        internal void SetAauCycleRisk(int day, int risk)
        {
            int cycleIndex = day % RosterCard.CycleRiskDayCount;
            // DEVIATION: original uses a negative remainder as an index; now ignores it. Reason: the cycle array starts at index zero.
            if (cycleIndex < 0)
                return;

            byte[] card = (byte[])Card.Clone();
            RosterCard.WriteCycleRisk(card, cycleIndex, unchecked((byte)risk));
            CommitAauCard(card);
        }
    }
}
