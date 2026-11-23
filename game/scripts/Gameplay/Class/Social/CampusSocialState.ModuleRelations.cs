namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal sealed partial class Actor
    {
        private const int NativeOpinionSize = 92;
        private readonly Dictionary<(int Target, int Field), byte> _aauTransientOpinions = [];

        internal int AauOpinion(int target, int field)
        {
            if ((uint)field >= NativeOpinionSize)
                return -1;

            if (_aauTransientOpinions.TryGetValue((target, field), out byte transient))
                return transient;

            if (field is ActorOpinionOmittedOffset or > ActorOpinionLastOffset)
                return 0;

            int serialized = field < ActorOpinionOmittedOffset ? field : field - 1;
            return (OpinionEntry(target) ?? CreateInitialOpinion(target))[serialized];
        }

        internal void SetAauOpinion(int target, int field, int scalar)
        {
            // DEVIATION: original indexes the raw opinion array unchecked; now limits writes to the selected record.
            if ((uint)field >= NativeOpinionSize)
                return;

            byte flag = unchecked((byte)scalar);
            if (field is < ActorOpinionFirstOffset or ActorOpinionOmittedOffset or > ActorOpinionLastOffset)
            {
                _aauTransientOpinions[(target, field)] = flag;
                return;
            }

            int serialized = field < ActorOpinionOmittedOffset ? field : field - 1;
            EditOpinion(target)[serialized] = flag;
        }

        internal void SetAauLover(int target, bool enabled)
        {
            _romanceLovers[target] = (enabled, ReadLoverProgress(target).DayWord);
        }
    }
}
