using System.Numerics;

namespace AAReborn.Poser;

internal sealed class PlaylistSchedule
{
    private readonly Dictionary<Guid, Lane> _lanes = [];

    internal PlaylistSchedule(PoserPerformance performance)
    {
        var links = new Dictionary<Guid, Step>();
        var ready = new Queue<Step>();
        var pending = 0;

        foreach ((Guid id, PoserPerformerTracks tracks) in performance.Performers)
        {
            if (tracks.Clips.IsEmpty)
                continue;

            var lane = new Lane(tracks);
            _lanes.Add(id, lane);
            Step? previous = null;

            for (var index = 0; index < tracks.Clips.Length; index++)
            {
                SequenceClip clip = tracks.Clips[index];
                var slot = new Slot(lane, index);
                Step step;

                if (clip.Link != Guid.Empty && links.TryGetValue(clip.Link, out Step? partner))
                {
                    if (partner.Second != null || partner.First.Lane == lane || partner.First.Clip.Secondary == clip.Secondary || partner.First.Clip.Take != clip.Take || partner.First.Clip.In != clip.In || partner.First.Clip.Out != clip.Out || partner.First.Clip.Speed != clip.Speed)
                        throw new InvalidDataException("Invalid paired animation.");

                    step = partner;
                    step.Second = slot;

                    if (slot.Repeats && step.First.Repeats && slot.Paired && step.First.Paired)
                        LoopGroup.Link(lane, step.First.Lane);
                }
                else
                {
                    step = new Step(slot);
                    pending++;

                    if (clip.Link != Guid.Empty)
                        links.Add(clip.Link, step);
                }

                previous?.Connect(step);
                lane.Steps[index] = step;
                previous = step;
            }
        }

        foreach (Lane lane in _lanes.Values)
        {
            Step first = lane.Steps[0];

            if (first.Waiting == 0 && first.First.Lane == lane)
                ready.Enqueue(first);
        }

        while (ready.TryDequeue(out Step? step))
        {
            pending--;
            step.Schedule(ready);
        }

        if (pending != 0)
            foreach ((Guid id, Lane lane) in _lanes)
            {
                for (var i = 0; i < lane.Steps.Length; i++)
                {
                    if (lane.Steps[i].Waiting != 0 && lane.Steps[i].Second.HasValue)
                        throw new PlaylistConflict(id, i);
                }
            }

        foreach (Lane lane in _lanes.Values)
        {
            if (lane.Tracks.Active)
                Duration = Math.Max(Duration, lane.End);

            lane.PrepareLoop();
        }
    }

    internal double Duration { get; }

    internal Sample At(Guid id, double seconds, bool final)
    {
        if (!_lanes.TryGetValue(id, out Lane? lane) || !lane.Tracks.Active)
            return Sample.Still;

        return lane.At(seconds, final);
    }

    internal readonly record struct Sample(int Index, double Elapsed, bool Paired, int Previous, bool PreviousPaired, double PreviousElapsed)
    {
        internal static Sample Still => new(-1, 0, false, -1, false, 0);
    }

    private sealed class Step(Slot first)
    {
        internal readonly Slot First = first;
        internal Slot? Second;
        internal int Waiting;
        private Step? _next;
        private Step? _partnerNext;

        internal void Connect(Step next)
        {
            if (_next == null)
                _next = next;
            else
                _partnerNext = next;

            next.Waiting++;
        }

        internal void Schedule(Queue<Step> ready)
        {
            bool paired = First.Paired && Second is { Paired: true };
            var move = new Move(First, paired ? Second : null);
            move.Schedule();

            if (!paired && Second is { } solo)
                solo.SetStart(false);

            if (paired && First.Repeats && Second is { Repeats: true })
            {
                First.Lane.Group!.Moves.Add(move);
            }
            else
            {
                if (First.Repeats)
                    First.Lane.Group?.Moves.Add(new Move(First));

                if (Second is { Repeats: true } partner)
                    partner.Lane.Group?.Moves.Add(new Move(partner));
            }

            if (_next != null && --_next.Waiting == 0)
                ready.Enqueue(_next);

            if (_partnerNext != null && --_partnerNext.Waiting == 0)
                ready.Enqueue(_partnerNext);
        }
    }

    private readonly record struct Move(Slot First, Slot? Second = null)
    {
        internal void Schedule()
        {
            if (Second is { } partner)
            {
                double start = Math.Max(First.Ready, partner.Ready);
                First.SetStart(true, start);
                partner.SetStart(true, start);
            }
            else
            {
                First.SetStart(false);
            }
        }
    }

    private readonly record struct Slot(Lane Lane, int Index)
    {
        internal SequenceClip Clip => Lane.Tracks.Clips[Index];
        internal bool Paired => Lane.Tracks.Enabled && (Lane.Tracks.Channels & MotionChannels.Body) != 0;
        internal bool Repeats => Index >= Lane.RepeatFrom;
        internal double Ready => Lane.End + Clip.Delay;

        internal void SetStart(bool together, double shared = 0)
        {
            double start = together ? shared : Ready;
            Lane.End = start + Clip.Length;

            if (Lane.OutputOffset >= 0)
                Lane.Events[Lane.OutputOffset + Index] = new Event(start, Lane.End, Index, together);
        }
    }

    private sealed class LoopGroup
    {
        internal readonly List<Move> Moves = [];
        private readonly List<Lane> _lanes = [];
        private double _checkpointTime;

        internal static void Link(Lane left, Lane right)
        {
            if (left.Group == null)
            {
                (right.Group ?? Create(right)).Add(left);
            }
            else if (right.Group == null)
            {
                left.Group.Add(right);
            }
            else if (left.Group != right.Group)
            {
                LoopGroup larger = left.Group._lanes.Count >= right.Group._lanes.Count ? left.Group : right.Group;
                LoopGroup smaller = larger == left.Group ? right.Group : left.Group;

                foreach (Lane lane in smaller._lanes)
                    larger.Add(lane);
            }
        }

        private static LoopGroup Create(Lane lane)
        {
            var group = new LoopGroup();
            group.Add(lane);

            return group;
        }

        private void Add(Lane lane)
        {
            lane.Group = this;
            _lanes.Add(lane);
        }

        internal void Seek(double target)
        {
            // A performer can be a pass ahead of a partner. Save the last common
            // starting point, and keep only the pass covering target on each lane.
            bool rewind = target < _checkpointTime;
            double latest = 0;

            foreach (Lane lane in _lanes)
            {
                lane.Period = 0;
                lane.End = rewind ? lane.FirstEnd : lane.Checkpoint;
                latest = Math.Max(latest, lane.End);
            }

            // Checkpoint at powers of two to detect cycles without retaining
            // their history. Changing partners can make several passes alternate.
            for (var pass = 1;; pass++)
            {
                bool common = latest <= target;
                bool checkpoint = common && BitOperations.IsPow2(pass);

                if (checkpoint)
                    _checkpointTime = latest;

                foreach (Lane lane in _lanes)
                {
                    if (checkpoint)
                        lane.Checkpoint = lane.End;

                    lane.OutputOffset = lane.End <= target ? lane.LoopLength : -1;

                    if (lane.OutputOffset >= 0)
                        lane.LoopStart = lane.End;
                }

                foreach (Move move in Moves)
                    move.Schedule();

                double period = _lanes[0].End - _lanes[0].Checkpoint;
                bool periodic = common;
                double earliest = double.PositiveInfinity;
                latest = 0;

                foreach (Lane lane in _lanes)
                {
                    earliest = Math.Min(earliest, lane.End);
                    latest = Math.Max(latest, lane.End);

                    if (Math.Abs(lane.End - lane.Checkpoint - period) > PoserSequence.TimeTolerance)
                        periodic = false;
                }

                if (periodic && checkpoint)
                {
                    foreach (Lane lane in _lanes)
                        lane.Period = period;

                    return;
                }

                if (earliest > target)
                    return;

                if (periodic && latest + period <= target)
                {
                    double shift = Math.Floor((target - latest) / period) * period;

                    foreach (Lane lane in _lanes)
                        lane.End += shift;

                    latest += shift;
                }
            }
        }
    }

    private readonly record struct Event(double Start, double End, int Index, bool Paired);

    private sealed class Lane
    {
        internal readonly Event[] Events;
        internal readonly int RepeatFrom;
        internal readonly PoserPerformerTracks Tracks;
        internal double Checkpoint;
        internal double End;
        internal LoopGroup? Group;
        internal double LoopStart;
        internal int OutputOffset;
        internal double Period;
        internal Step[] Steps;

        internal Lane(PoserPerformerTracks tracks)
        {
            Tracks = tracks;
            End = tracks.Delay;
            int count = tracks.Clips.Length;
            Steps = new Step[count];

            RepeatFrom = tracks.EndBehavior switch
            {
                PlaylistEnd.LoopPlaylist => 0,
                PlaylistEnd.LoopLast => count - 1,
                PlaylistEnd.Hold or PlaylistEnd.Restore => count,
                _ => throw new InvalidDataException("Invalid playlist end behavior.")
            };

            Events = new Event[tracks.Active ? count + (count - RepeatFrom) : count];
        }

        internal int LoopLength => Events.Length - Tracks.Clips.Length;
        internal double FirstEnd => Events[Tracks.Clips.Length - 1].End;

        internal void PrepareLoop()
        {
            Steps = [];
            Checkpoint = End;

            if (Group != null || LoopLength == 0)
                return;

            LoopStart = End;
            OutputOffset = LoopLength;

            for (int index = RepeatFrom; index < Tracks.Clips.Length; index++)
                new Slot(this, index).SetStart(false);

            Period = End - LoopStart;
        }

        internal Sample At(double time, bool final)
        {
            // Decimal durations and long seeks can put an exact boundary just before the next clip.
            if (time + PoserSequence.TimeTolerance < Events[0].Start)
                return Sample.Still;

            int count = Tracks.Clips.Length;
            var low = 0;
            int high = count;
            var repeated = false;
            double target = final ? Math.BitDecrement(time - PoserSequence.TimeTolerance) : time + PoserSequence.TimeTolerance;

            if (target >= FirstEnd)
            {
                if (Tracks.EndBehavior == PlaylistEnd.Restore)
                    return Sample.Still;

                if (LoopLength > 0)
                {
                    if (target < LoopStart || (Period == 0 && target >= Events[^1].End))
                        Group!.Seek(target);

                    low = count;
                    high = Events.Length;
                    repeated = LoopStart > FirstEnd;

                    if (Period > 0 && target >= Events[^1].End)
                    {
                        double offset = (time - LoopStart) % Period;

                        if (offset <= PoserSequence.TimeTolerance || Period - offset <= PoserSequence.TimeTolerance)
                            time = final ? Events[^1].End : LoopStart;
                        else
                            time = LoopStart + offset;

                        repeated = true;
                    }
                }
            }

            double limit = time + PoserSequence.TimeTolerance;

            while (low < high)
            {
                int mid = (low + high) / 2;

                if (Events[mid].Start <= limit)
                    low = mid + 1;
                else
                    high = mid;
            }

            int current = low - 1;

            if (final && current > 0 && Events[current].Start >= time - PoserSequence.TimeTolerance && Events[current - 1].End == Events[current].Start)
                current--;

            if (repeated && current < count)
            {
                // A delayed restart is still holding the preceding pass. Its own predecessor may have been paired.
                repeated = Group != null || target >= Events[^1].End + Period;
                current = Events.Length - 1;
                time = Tracks.Clips[Events[current].Index].Kind == SequenceSource.Encounter ? Events[current].End + time - LoopStart : Events[current].End;
            }

            Event active = Events[current];
            int prior = repeated && current == count ? Events.Length - 1 : current - 1;
            Event previous = prior < 0 ? default : Events[prior];

            double elapsed = Tracks.Clips[active.Index].Kind == SequenceSource.Encounter ? Math.Max(0, time - active.Start) : Math.Clamp(time, active.Start, active.End) - active.Start;
            double previousElapsed = repeated && current == count ? previous.End - previous.Start + active.Start - LoopStart : active.Start - previous.Start;

            return new Sample(active.Index, elapsed, active.Paired, prior < 0 ? -1 : previous.Index, previous.Paired, previousElapsed);
        }
    }
}

internal sealed class PlaylistConflict(Guid item, int index) : Exception
{
    internal Guid Item { get; } = item;
    internal int Index { get; } = index;
}