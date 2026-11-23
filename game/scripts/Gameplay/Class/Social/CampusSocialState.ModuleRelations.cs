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

            if (field is OpinionProgress.OmittedFlag or > OpinionProgress.LastFlag)
                return 0;

            if (field < OpinionProgress.FirstFlag)
                return unchecked((byte)(target >> (field * 8)));

            return (OpinionEntry(target) ?? OpinionProgress.Initial()).Fields[field];
        }

        internal void SetAauOpinion(int target, int field, int scalar)
        {
            // DEVIATION: original indexes the raw opinion array unchecked; now limits writes to the selected record.
            if ((uint)field >= NativeOpinionSize)
                return;

            byte flag = unchecked((byte)scalar);
            if (field is < OpinionProgress.FirstFlag or OpinionProgress.OmittedFlag or > OpinionProgress.LastFlag)
            {
                _aauTransientOpinions[(target, field)] = flag;
                return;
            }

            EditOpinion(target).Fields[field] = flag;
        }

        internal void SetAauLover(int target, bool enabled)
        {
            _lovers[target] = new(enabled ? (byte)1 : (byte)0, ReadLoverProgress(target).DayWord);
        }
    }
}
