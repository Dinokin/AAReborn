internal sealed partial class CampusSocialState
{
    private const int MoodSourceThreshold = 30;
    private const int PositiveMoodSourceOpinion = 0x3a;
    private const int AngryMoodSourceOpinion = 0x3b;
    private const int SadMoodSourceOpinion = 0x3c;
    private const int ArousedMoodSourceOpinion = 0x3d;
    private const int FirstPositiveMoodAxis = 0;
    private const int SecondPositiveMoodAxis = 1;
    private const int AngryMoodAxis = 3;
    private const int SadMoodAxis = 4;
    private const int ArousedMoodAxis = 6;

    private void ApplyPeriodSpecialMood(
        Actor owner,
        Actor? other,
        int row,
        Func<int> draw)
    {
        if (GetRules() is not { } rules)
        {
            return;
        }

        rules.ApplySpecialMood(
            row,
            owner,
            draw,
            other);
    }

    private void ClearPeriodMoodSourcesForDay()
    {
        foreach (var owner in _actors.Values)
        {
            owner.ClearMoodSources();
        }

        //449420 calls519FD0, then5240A0/5241D0/524270/524310 for every
        //other loaded activity. This also clears cached flags loaded from save.
        foreach (var owner in _actors.Values)
        {
            foreach (int other in _actors.Keys)
            {
                if (owner.Seat == other)
                {
                    continue;
                }

                owner.RefreshMoodSourceOpinions(other);
            }
        }
    }

    internal sealed partial class Actor
    {
        private readonly HashSet<(int Axis, int OtherSeat)> _moodSources = [];

        internal void RecordMoodSources(Actor other, ReadOnlySpan<int> points)
        {
            bool refreshOpinions = CanRefreshMoodSourceOpinions(other.Seat);
            for (int axis = 0; axis < points.Length; axis++)
            {
                if (points[axis] < MoodSourceThreshold)
                {
                    continue;
                }

                var source = (axis, other.Seat);
                _moodSources.Add(source);
                //53F480 recomputes grievance even when the source was already present.
                if (refreshOpinions && axis is AngryMoodAxis or SadMoodAxis)
                {
                    RefreshGrievance(other.Seat);
                }
            }

            //520F50 refreshes retained membership after every successful nonzero row.
            RefreshMoodSourceOpinions(other.Seat);
        }

        private bool CanRefreshMoodSourceOpinions(int other)
        {
            if (other == Seat)
            {
                return HasSavedOpinionSlot(other);
            }

            return HasOpinion(other);
        }

        internal void ClearMoodSources()
        {
            _moodSources.Clear();
        }

        internal void RefreshMoodSourceOpinions(int other)
        {
            if (!CanRefreshMoodSourceOpinions(other))
            {
                return;
            }

            bool positive = HasMoodSource(FirstPositiveMoodAxis, other) || HasMoodSource(SecondPositiveMoodAxis, other);
            bool angry = HasMoodSource(AngryMoodAxis, other);
            bool sad = HasMoodSource(SadMoodAxis, other);
            bool aroused = HasMoodSource(ArousedMoodAxis, other);
            SetOpinion(other, PositiveMoodSourceOpinion, positive);
            SetOpinion(other, AngryMoodSourceOpinion, angry);
            SetOpinion(other, SadMoodSourceOpinion, sad);
            SetOpinion(other, ArousedMoodSourceOpinion, aroused);
        }

        private bool HasMoodSource(int axis, int other)
        {
            var source = (axis, other);

            return _moodSources.Contains(source);
        }

        internal bool HasSavedOpinionSlot(int target)
        {
            //5240A0 and siblings search existing native entries. A default
            //HasOpinion result does not establish an imported self slot.
            return _opinions is not null && _opinions.ContainsKey(target);
        }
    }
}
