internal sealed partial class CampusSocialState
{
    private const int MoodSourceThreshold = 30;
    private const int PositiveMoodSourceOpinion = 0x3a;
    private const int AngryMoodSourceOpinion = 0x3b;
    private const int SadMoodSourceOpinion = 0x3c;
    private const int ArousedMoodSourceOpinion = 0x3d;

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

                _moodSources.Add((axis, other.Seat));
                //53F480 recomputes grievance even when the source was already present.
                if (refreshOpinions && axis is 3 or 4)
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

            bool positive = _moodSources.Contains((0, other)) || _moodSources.Contains((1, other));
            bool angry = _moodSources.Contains((3, other));
            bool sad = _moodSources.Contains((4, other));
            bool aroused = _moodSources.Contains((6, other));
            SetOpinion(other, PositiveMoodSourceOpinion, positive);
            SetOpinion(other, AngryMoodSourceOpinion, angry);
            SetOpinion(other, SadMoodSourceOpinion, sad);
            SetOpinion(other, ArousedMoodSourceOpinion, aroused);
        }

        internal bool HasSavedOpinionSlot(int target)
        {
            //5240A0 and siblings search existing native entries. A default
            //HasOpinion result does not establish an imported self slot.
            return _opinions is not null && _opinions.ContainsKey(target);
        }
    }
}
