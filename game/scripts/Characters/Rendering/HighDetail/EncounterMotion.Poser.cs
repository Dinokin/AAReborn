using System.Buffers.Binary;
using AAReborn.AssetLoading;
using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Encounters;
using Godot;
using Phase = AAReborn.Characters.Rendering.Shared.NativePlayback.EncounterPhase;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed partial class EncounterMotion
{
    private static MotionFile Open(PositionSource source, bool secondary)
    {
        string member = (secondary ? "U" : "S") + source.Suffix;

        return new MotionFile(Motion.ReadMember(source.Archive, member), member);
    }

    internal readonly record struct PositionSource(EncounterStyle Style, int PrimaryHeight, int SecondaryHeight)
    {
        private const int HeightCount = MaximumHeight + 1;
        internal string Archive => FormattableString.Invariant($"jg2p09_{Style.Category + StyleArchiveOffset:00}_00");
        internal string Suffix => FormattableString.Invariant($"{Style.Stem}_{PrimaryHeight}{SecondaryHeight}.xa");

        internal bool Ending => Style.Category >= (int)EncounterStyleCategory.CaressClimax;
        internal int HeightVariant => PrimaryHeight * HeightCount + SecondaryHeight;
        internal int Take => checked((Style.NativeOrder * HeightCount * HeightCount + HeightVariant) * CharacterPose.ClipCount);

        internal int[] MotionSlots() => OriginalEncounterCatalog.LoadMotionSlots(Ending ? "【絶頂】" : "【行為】", Assets.Instance.ReadMember);

        internal static PositionSource Decode(IReadOnlyList<EncounterStyle> styles, int take)
        {
            int variant = take / CharacterPose.ClipCount;
            int style = variant / (HeightCount * HeightCount);

            if ((uint)style >= styles.Count)
                throw new InvalidDataException("The encounter position is unavailable.");

            return new PositionSource(styles[style], variant / HeightCount % HeightCount, variant % HeightCount);
        }

        internal double Duration()
        {
            int[] slots = MotionSlots();
            var primary = new PositionPlan(this, Open(this, false), slots);
            MotionFile secondary = Open(this, true);

            return Ending ? primary.Duration : Math.Max(primary.Duration, new PositionPlan(this, secondary, slots).Duration);
        }
    }

    private readonly record struct PositionStep(int Slot, Clip Main, VariationSlots Variations, EncounterEndingPhase? Ending, double Start);

    private sealed class PositionPlan
    {
        internal readonly double RepeatStart;
        internal readonly List<PositionStep> Steps = new(4);
        internal double Duration;

        internal PositionPlan(PositionSource source, MotionFile timing, int[] slots)
        {
            if (source.Ending)
            {
                // DEVIATION: the game waits for voices and player input. Poser plays one pass of each available phase before repeating.
                AddPhase(0, EncounterEndingPhase.Initial);
                AddPhase(ClimaxMotionIndex, EncounterEndingPhase.Climax);
                AddPhase(CompletionMotionIndex, EncounterEndingPhase.Completion);
                AddPhase(RecoveryMotionIndex, EncounterEndingPhase.Recovery);
            }
            else
            {
                Span<ushort> visited = stackalloc ushort[CharacterPose.ClipCount];
                visited.Clear();
                int slot = slots[0];

                while (true)
                {
                    MotionTiming motion = timing.Timing(slot);
                    Add(slot, motion.Window, ActionVariations(slots, slot), null);
                    visited[slot] = (ushort)Steps.Count;

                    if (motion.Window.Cycles == 0 || motion.NextSlot is not { } next)
                    {
                        if (motion.Window.Cycles == 0)
                            RepeatStart = Steps[^1].Start;

                        break;
                    }

                    if (visited[next] != 0)
                    {
                        RepeatStart = Steps[visited[next] - 1].Start;

                        break;
                    }

                    slot = next;
                }
            }

            if (Duration <= 0)
                throw new InvalidDataException($"No playable motion in {source.Suffix}.");

            void AddPhase(int index, EncounterEndingPhase phase)
            {
                if (index >= slots.Length)
                    return;

                int slot = slots[index];
                Clip window = timing.Timing(slot, false).Window;

                if (window.Duration <= 0)
                    return;

                Add(slot, window, EndingVariations(slots, index), phase);
            }
        }

        private void Add(int slot, Clip main, VariationSlots variations, EncounterEndingPhase? phase)
        {
            if (main.Duration <= 0)
                throw new InvalidDataException($"Unavailable encounter segment {slot}.");

            Steps.Add(new PositionStep(slot, main, variations, phase, Duration));
            Duration += main.Duration * Math.Max(1, main.Cycles);
        }
    }

    internal sealed class PositionClock
    {
        private readonly ulong _seed;
        private NativePlayback.PositionClock _clock;
        private Phase _phase;

        internal PositionClock(Guid link)
        {
            // Both roles use the same seed but keep independent playback cursors.
            Span<byte> identity = stackalloc byte[16];
            link.TryWriteBytes(identity);
            _seed = BinaryPrimitives.ReadUInt64LittleEndian(identity);
        }

        internal FaceSample Face { get; set; }
        internal float Weight => _clock.Weight;
        internal float Axis => _clock.Axis;
        internal bool Second => _clock.Second;

        internal void Advance(double seconds, Phase phase, Vector2 durations)
        {
            if (phase != _phase)
            {
                _clock = default;
                _phase = phase;
            }

            if (phase != Phase.Plain)
                _clock.Sample(seconds, _seed, new NativePlayback.VariationInput(durations, phase));
        }
    }

    internal readonly record struct FaceSample(EncounterEndingPhase Phase, double Seconds, float RelativeFrame);

    internal sealed class PositionCycle
    {
        private readonly double _duration;
        private readonly ulong _handle;
        private readonly int _neck;
        private readonly double _repeatStart;
        private readonly BoundStep[] _steps;

        internal PositionCycle(CharacterSkeleton rig, PositionSource source, bool secondary)
        {
            MotionFile animation = Open(source, secondary);
            MotionFile timing = secondary && source.Ending ? Open(source, false) : animation;
            var plan = new PositionPlan(source, timing, source.MotionSlots());
            _handle = rig.Handle;
            _neck = rig.FindBone(Neck);
            _duration = plan.Duration;
            _repeatStart = plan.RepeatStart;
            _steps = new BoundStep[plan.Steps.Count];

            List<RigTrack>? mapping = null;

            for (var index = 0; index < _steps.Length; index++)
            {
                PositionStep step = plan.Steps[index];
                Motion main = animation.Read(step.Slot, step.Main, false);
                BoundMotion bound = Bind(main, step.Main);
                BoundMotion first = Variation(step.Variations.First);
                BoundMotion second = Variation(step.Variations.Second);

                _steps[index] = new BoundStep(step.Start, step.Ending ?? EncounterEndingPhase.Initial, bound, main.MouthMotionOrigin)
                {
                    First = first,
                    Second = second,
                    PlaybackPhase = step.Ending switch
                    {
                        null => Phase.Loop,
                        EncounterEndingPhase.Initial or EncounterEndingPhase.Climax => Phase.Plain,
                        EncounterEndingPhase.Completion => Phase.Completion,
                        EncounterEndingPhase.Recovery => Usable(first.Window) && Usable(second.Window) ? Phase.Recovery : Phase.Plain,
                        _ => throw new InvalidOperationException("Unknown encounter phase.")
                    }
                };
            }

            static bool Usable(Clip window) => window.Duration > 0 && window.End > window.Start;

            BoundMotion Variation(int? slot)
            {
                if (slot is not { } variation)
                    return default;

                if (timing == animation)
                    return animation.ReadVariation(variation) is { } motion ? Bind(motion, motion.Window) : default;

                Clip window = timing.Timing(variation).Window;

                return window.Duration == 0 && window.Start == 0 && window.End == 0 ? default : Bind(animation.Read(variation, window), window);
            }

            BoundMotion Bind(Motion motion, Clip window)
            {
                // All windows in an indexed XA use the same track directory.
                if (mapping == null)
                {
                    mapping = new List<RigTrack>(motion.Tracks.Length);

                    for (var index = 0; index < motion.Tracks.Length; index++)
                    {
                        int bone = rig.FindBone(motion.Tracks[index].Name);

                        if (bone >= 0)
                            mapping.Add(new RigTrack(index, bone));
                    }

                    if (_neck < 0 || mapping.Count == 0)
                        throw new InvalidDataException($"Encounter animation {motion.Member} does not match this character.");
                }

                var tracks = new BoundTrack[mapping.Count];

                for (var index = 0; index < tracks.Length; index++)
                {
                    RigTrack track = mapping[index];
                    tracks[index] = new BoundTrack(motion.Tracks[track.Index].Keys, track.Bone, 0, 0);
                }

                return new BoundMotion(window, tracks, motion.Keys);
            }
        }

        internal unsafe void Sample(double seconds, PositionClock clock)
        {
            double time = seconds < _duration ? seconds : _repeatStart + (seconds - _repeatStart) % (_duration - _repeatStart);
            var index = 0;
            int limit = _steps.Length;

            while (index + 1 < limit)
            {
                int middle = (index + limit) / 2;

                if (time < _steps[middle].Start)
                    limit = middle;
                else
                    index = middle;
            }

            ref readonly BoundStep step = ref _steps[index];
            Clip first = step.First.Window;
            Clip second = step.Second.Window;
            double localTime = time - step.Start;
            double elapsed = step.PlaybackPhase == Phase.Loop ? seconds : localTime;
            clock.Advance(elapsed, step.PlaybackPhase, new Vector2(first.Duration, second.Duration));
            bool recovery = step.PlaybackPhase == Phase.Recovery;
            float frame = recovery ? Runtime->Frame(clock.Second ? second : first, clock.Axis) : -1;
            float axis = recovery ? clock.Second ? 0 : 1 : clock.Axis;
            var timing = new Playback(localTime, step.Main.Window, first, second, clock.Weight, axis, frame);

            fixed (BoundTrack* mainTracks = step.Main.Tracks, firstTracks = step.First.Tracks, secondTracks = step.Second.Tracks)
            {
                fixed (TransformKeyframe* mainKeys = step.Main.Keys, firstKeys = step.First.Keys, secondKeys = step.Second.Keys)
                {
                    var request = new PoseRequest
                    {
                        Rig = _handle,
                        Timing = timing,
                        Main = new Layer((nint)mainTracks, (nint)mainKeys, step.Main.Tracks!.Length),
                        First = new Layer((nint)firstTracks, (nint)firstKeys, step.First.Tracks?.Length ?? 0),
                        Second = new Layer((nint)secondTracks, (nint)secondKeys, step.Second.Tracks?.Length ?? 0),
                        MouthOrigin = step.MouthOrigin,
                        Neck = _neck,
                        NeckInverse = Transform3D.Identity,
                        Anatomy = -1
                    };

                    if (Runtime->Apply(&request) == 0)
                        throw new InvalidOperationException("Encounter animation rig is unavailable.");

                    clock.Face = new FaceSample(step.FacePhase, elapsed, request.RelativeFrame);
                }
            }
        }

        private readonly record struct RigTrack(int Index, int Bone);
        private readonly record struct BoundMotion(Clip Window, BoundTrack[]? Tracks, TransformKeyframe[]? Keys);

        private readonly record struct BoundStep(double Start, EncounterEndingPhase FacePhase, BoundMotion Main, float MouthOrigin)
        {
            internal Phase PlaybackPhase { get; init; }
            internal BoundMotion First { get; init; }
            internal BoundMotion Second { get; init; }
        }
    }
}