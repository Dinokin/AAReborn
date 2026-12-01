using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Encounters;

internal static class CampusEncounterInterruptionEffects
{
    internal static int EndMoodRow(
        int moodOwnerRole,
        int contestEffectOutcome,
        bool forced,
        bool reluctant)
    {
        const int ordinaryBaseRow = 19;
        const int reluctantBaseRow = 24;
        const int forcedBaseRow = 29;
        int moodBaseRow = moodOwnerRole == (int)CampusSocialState.EncounterInterruptionRole.Observer || !forced ? ordinaryBaseRow : reluctant ? reluctantBaseRow : forcedBaseRow;

        return moodBaseRow + (moodOwnerRole == (int)CampusSocialState.EncounterInterruptionRole.Other ? contestEffectOutcome == 2 ? 4 : 2 : contestEffectOutcome == 2 ? 3 :
            contestEffectOutcome == moodOwnerRole ? 0 : 1);
    }

    internal static int EndRelationshipRow(
        int contestEffectOutcome,
        bool forced,
        bool targetLovesOther,
        bool otherLovesTarget,
        bool otherIsAggressor)
    {
        const int maximumContestEffectOutcome = 3;
        const int ordinaryBaseRow = 6;
        const int otherLoverAggressorBaseRow = 18;
        const int otherLoverBaseRow = 26;
        const int targetLoverAggressorBaseRow = 22;
        const int targetLoverBaseRow = 30;
        const int neitherLoverAggressorBaseRow = 10;
        const int neitherLoverBaseRow = 14;
        if ((uint)contestEffectOutcome > maximumContestEffectOutcome)
        {
            return -1;
        }

        int relationshipBaseRow = !forced || targetLovesOther && otherLovesTarget ? ordinaryBaseRow :
            !targetLovesOther && otherLovesTarget ? otherIsAggressor ? otherLoverAggressorBaseRow : otherLoverBaseRow :
            targetLovesOther && !otherLovesTarget ? otherIsAggressor ? targetLoverAggressorBaseRow : targetLoverBaseRow :
            otherIsAggressor ? neitherLoverAggressorBaseRow : neitherLoverBaseRow;

        return relationshipBaseRow + contestEffectOutcome;
    }

    internal static int NoticeRelationshipRow(bool neutralTowardObserver, bool neutralTowardPartner)
    {
        const int noticeBaseRow = 9;

        return noticeBaseRow + (neutralTowardObserver ? 2 : 0) + (neutralTowardPartner ? 1 : 0);
    }

    internal static int[] MoodPoints(float[] moodRowValues, float[][] traits, Func<int, bool> hasTrait)
    {
        const int impulsiveTrait = 16;
        const int impulsiveTraitRow = 17;
        const int passiveTrait = 19;
        const int passiveTraitRow = 20;
        const int arousedAxis = 6;
        ReadOnlySpan<int> moodTraits = [9, 10, 11, 18, 12, 17, 13, 14, 15];
        ReadOnlySpan<int> traitRows = [10, 11, 12, 19, 13, 18, 14, 15, 16];
        var points = new int[moodTraits.Length];

        for (int moodAxis = 0; moodAxis < points.Length; moodAxis++)
        {
            int moodPoint = (int)moodRowValues[moodAxis];

            // Each trait step uses C# float arithmetic before truncating to an integer.
            if (hasTrait(impulsiveTrait))
            {
                float scaledValue = moodPoint * traits[impulsiveTraitRow][0];
                moodPoint = (int)scaledValue;
            }
            else
            {
                int moodAxisTrait = moodTraits[moodAxis];

                if (hasTrait(moodAxisTrait))
                {
                    int traitRow = traitRows[moodAxis];
                    float scaledValue = moodPoint * traits[traitRow][0];
                    moodPoint = (int)scaledValue;
                }

                if (moodAxis == arousedAxis && hasTrait(passiveTrait))
                {
                    float scaledValue = moodPoint * traits[passiveTraitRow][0];
                    moodPoint = (int)scaledValue;
                }
            }

            points[moodAxis] = moodPoint;
        }

        return points;
    }
}
