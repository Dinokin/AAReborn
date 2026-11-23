namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal sealed partial class Actor
    {
        internal byte ReadOpinionFlag(int target, int opinionId)
        {
            return OpinionEntry(target)?.Flag(opinionId) ?? OpinionProgress.InitialFlag(opinionId);
        }

        internal void SetOpinionFlag(int target, int opinionId, byte strength)
        {
            EditOpinion(target).SetFlag(opinionId, strength);
        }

        internal void SetAauLover(int target, bool enabled)
        {
            _lovers[target] = new(enabled ? (byte)1 : (byte)0, ReadLoverProgress(target).DayWord);
        }
    }
}
