namespace AAReborn.Gameplay.Class.Social;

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
        Actor? sourceActor,
        int moodRow,
        Func<int> draw)
    {
        if (GetRules() is not { } rules)
        {
            return;
        }

        rules.ApplySpecialMood(
            moodRow,
            owner,
            draw,
            sourceActor);
    }

    private void ClearPeriodMoodSourcesForDay(Actor owner)
    {
        owner.ClearMoodSources();

        //449420 calls519FD0, then5240A0/5241D0/524270/524310 for every
        //other loaded activity. This also clears cached flags loaded from save.
        foreach (int counterpartSeat in _actors.Keys)
        {
            if (owner.Seat == counterpartSeat)
            {
                continue;
            }

            owner.RefreshMoodSourceOpinions(counterpartSeat);
        }
    }

    internal sealed partial class Actor
    {
        private readonly HashSet<(int MoodAxis, int SourceSeat)> _moodSources = [];

        internal void RecordMoodSources(Actor sourceActor, ReadOnlySpan<int> points)
        {
            bool refreshOpinions = CanRefreshMoodSourceOpinions(sourceActor.Seat);
            for (int moodAxis = 0; moodAxis < points.Length; moodAxis++)
            {
                if (points[moodAxis] < MoodSourceThreshold)
                {
                    continue;
                }

                var sourceKey = (moodAxis, sourceActor.Seat);
                _moodSources.Add(sourceKey);
                //53F480 recomputes grievance even when the source was already present.
                if (refreshOpinions && moodAxis is AngryMoodAxis or SadMoodAxis)
                {
                    RefreshGrievance(sourceActor.Seat);
                }
            }

            //520F50 refreshes retained membership after every successful nonzero row.
            RefreshMoodSourceOpinions(sourceActor.Seat);
        }

        private bool CanRefreshMoodSourceOpinions(int sourceSeat)
        {
            if (sourceSeat == Seat)
            {
                return HasSavedOpinionSlot(sourceSeat);
            }

            return HasOpinion(sourceSeat);
        }

        internal void ClearMoodSources()
        {
            _moodSources.Clear();
        }

        internal void RefreshMoodSourceOpinions(int sourceSeat)
        {
            if (!CanRefreshMoodSourceOpinions(sourceSeat))
            {
                return;
            }

            bool positive = HasMoodSource(FirstPositiveMoodAxis, sourceSeat) || HasMoodSource(SecondPositiveMoodAxis, sourceSeat);
            bool angry = HasMoodSource(AngryMoodAxis, sourceSeat);
            bool sad = HasMoodSource(SadMoodAxis, sourceSeat);
            bool aroused = HasMoodSource(ArousedMoodAxis, sourceSeat);
            SetOpinion(sourceSeat, PositiveMoodSourceOpinion, positive);
            SetOpinion(sourceSeat, AngryMoodSourceOpinion, angry);
            SetOpinion(sourceSeat, SadMoodSourceOpinion, sad);
            SetOpinion(sourceSeat, ArousedMoodSourceOpinion, aroused);
        }

        private bool HasMoodSource(int moodAxis, int sourceSeat)
        {
            var sourceKey = (moodAxis, sourceSeat);

            return _moodSources.Contains(sourceKey);
        }

        internal bool HasSavedOpinionSlot(int targetSeat)
        {
            //5240A0 and siblings search existing native entries. A default
            //HasOpinion result does not establish an imported self slot.
            return _opinions is not null && _opinions.ContainsKey(targetSeat);
        }
    }
}
