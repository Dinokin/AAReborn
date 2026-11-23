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
            SetAauByte(anal ? FirstAnalExperienceCardOffset : FirstExperienceCardOffset, experienced ? (byte)1 : (byte)0);
        }

        internal bool AauEncounterPreference(int preference)
        {
            return (uint)preference < NativeModulePreferenceCount && AauByte(SnapshotEncounterPreferenceOffset + preference) != 0;
        }

        internal void SetAauEncounterPreference(int preference, bool enabled)
        {
            // DEVIATION: original indexes unchecked; now accepts only the authored preference array. Reason: invalid indexes address unrelated card fields.
            if ((uint)preference < NativeModulePreferenceCount)
                SetAauByte(SnapshotEncounterPreferenceOffset + preference, enabled ? (byte)1 : (byte)0);
        }

        internal int AauCycleRisk(int day)
        {
            int cycleIndex = day % CycleRiskDayCount;

            return cycleIndex >= 0 ? AauByte(CycleRiskCardOffset + cycleIndex) : MissingCycleRisk;
        }

        internal void SetAauCycleRisk(int day, int risk)
        {
            int cycleIndex = day % CycleRiskDayCount;
            // DEVIATION: original uses a negative remainder as an index; now ignores it. Reason: the cycle array starts at index zero.
            if (cycleIndex >= 0)
                SetAauByte(CycleRiskCardOffset + cycleIndex, unchecked((byte)risk));
        }
    }
}
