using System.Runtime.InteropServices;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original.Models;
using AAReborn.Rendering.Characters.Shared.Native;
using Godot;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal sealed partial class EncounterMotion
{
    internal sealed record Motion(string Member, int Slot, float Duration, float StartFrame, float EndFrame, int Cycles, bool Reverse, Track[] Tracks, int? NextSlot = null)
    {
        private Dictionary<string, Transform3D>? _openingPose;
        internal float MouthMotionOrigin { get; init; }
        internal bool MissingAsset { get; init; }

        internal NativeAnimation.TransformKeyframe[] Keys { get; init; } = [];
        internal Clip Window => new(Duration, StartFrame, EndFrame, Cycles, Reverse ? 1 : 0);

        internal unsafe float Frame(double elapsed) => Runtime->Frame(Window, elapsed);

        internal unsafe Dictionary<string, Transform3D> PreparePose()
        {
            if (_openingPose is not null)
                return _openingPose;

            const int batchSize = 128;
            var pose = new Dictionary<string, Transform3D>(Tracks.Length, StringComparer.Ordinal);
            KeyRange* ranges = stackalloc KeyRange[batchSize];
            Transform3D* poses = stackalloc Transform3D[batchSize];

            fixed (NativeAnimation.TransformKeyframe* keys = Keys)
            {
                for (var first = 0; first < Tracks.Length; first += batchSize)
                {
                    int count = Math.Min(batchSize, Tracks.Length - first);

                    for (var index = 0; index < count; index++)
                        ranges[index] = Tracks[first + index].Keys;

                    Runtime->Initial(keys, ranges, Window, poses, count);

                    for (var index = 0; index < count; index++)
                        pose.Add(Tracks[first + index].Name, poses[index]);
                }
            }

            return _openingPose = pose;
        }

        internal static byte[] ReadMember(string archive, string member) => Assets.Instance.ReadSharedMember(archive, member) ?? throw new FileNotFoundException($"Original encounter animation '{member}' is missing.", member);

        internal static Motion Read(string archive, string member, int slot) => new MotionFile(ReadMember(archive, member), member, false).Read(slot);
    }

    private readonly record struct MotionTiming(Clip Window, int? NextSlot);

    private sealed class MotionFile(byte[] motionBytes, string member, bool indexTracks = true)
    {
        private readonly int _clipTableOffset = XaAnimation.ReadClipTableOffset(motionBytes) ?? throw new InvalidDataException($"Original encounter animation '{member}' has an unsupported format.");

        private IndexedTrack[]? _tracks;

        internal Motion? ReadVariation(int? variation)
        {
            if (variation is not { } slot)
                return null;

            XaAnimation.ClipFields clip = XaAnimation.ReadClip(motionBytes, slot, _clipTableOffset);
            (float duration, float startFrame, float endFrame) = clip;

            return duration == 0 && startFrame == 0 && endFrame == 0 ? null : Read(slot);
        }

        internal MotionTiming Timing(int slot, bool followSuccessor = true)
        {
            if (!XaAnimation.IsClipIndex(slot))
            {
                var unsupportedFormatMessage = $"Original encounter animation '{member}' has an unsupported format.";

                throw new InvalidDataException(unsupportedFormatMessage);
            }

            XaAnimation.ClipFields clip = XaAnimation.ReadClip(motionBytes, slot, _clipTableOffset);
            (float duration, float startFrame, float endFrame) = clip;

            if (!float.IsFinite(duration) || !float.IsFinite(startFrame) || !float.IsFinite(endFrame) || duration < 0 || startFrame < 0 || endFrame < startFrame)
            {
                var invalidWindowMessage = $"Original encounter animation '{member}' has an invalid clip window.";

                throw new InvalidDataException(invalidWindowMessage);
            }

            int? nextSlot = followSuccessor && clip.HasSuccessor ? clip.Successor : null;
            const byte looping = 1;
            int cycles = clip.LoopFlag != looping ? 1 : nextSlot.HasValue ? Math.Max(1, (int)clip.LoopLimit) : 0;

            if (nextSlot is { } successor && !XaAnimation.IsClipIndex(successor))
            {
                var invalidSuccessorMessage = $"Original encounter animation '{member}' has an invalid successor clip.";

                throw new InvalidDataException(invalidSuccessorMessage);
            }

            return new MotionTiming(new Clip(duration, startFrame, endFrame, cycles, clip.Reverse ? 1 : 0), nextSlot);
        }

        internal Motion Read(int slot, Clip? sampleWindow = null, bool followSuccessor = true)
        {
            MotionTiming timing = Timing(slot, followSuccessor);
            Clip clip = timing.Window;
            var window = new SampleWindow(sampleWindow?.Start ?? clip.Start, sampleWindow?.End ?? clip.End);
            Track[] motionTracks;
            NativeAnimation.TransformKeyframe[] keys;

            if (indexTracks)
            {
                IndexedTrack[] tracks = _tracks ??= ReadDirectory();
                motionTracks = new Track[tracks.Length];
                keys = ReadIndexed(tracks, motionTracks, window);
            }
            else
            {
                var tracks = new List<Track>();
                var blocks = new List<NativeAnimation.KeyBlock>();
                var total = 0;

                foreach (XaAnimation.Track track in ReadTracks())
                {
                    Track selected = ReadAuthored(track, window, total, blocks);
                    tracks.Add(selected);
                    total += selected.Keys.Count;
                }

                motionTracks = tracks.ToArray();
                keys = Decode(total, CollectionsMarshal.AsSpan(blocks));
            }

            // 0x50D100 uses the first clip's start frame for each 1/2, 3/4, ... pair.
            int mouthOriginSlot = slot > 0 && (slot & 1) == 0 ? slot - 1 : slot;
            float mouthOrigin = XaAnimation.ReadClip(motionBytes, mouthOriginSlot, _clipTableOffset).StartFrame;

            return new Motion(member, slot, clip.Duration, clip.Start, clip.End, clip.Cycles, clip.Reverse != 0, motionTracks, timing.NextSlot)
            {
                MouthMotionOrigin = mouthOrigin,
                Keys = keys
            };
        }

        private IEnumerable<XaAnimation.Track> ReadTracks() => XaAnimation.ReadTracks(motionBytes, 1, $"Original encounter animation '{member}' has an invalid track count.", _clipTableOffset);

        private IndexedTrack[] ReadDirectory()
        {
            var tracks = new List<IndexedTrack>();

            foreach (XaAnimation.Track track in ReadTracks())
            {
                var ordered = true;
                int previousFrame = Frame(track, 0);

                for (var index = 1; index < track.KeyCount; index++)
                {
                    int frame = Frame(track, index);

                    if (frame < previousFrame)
                    {
                        ordered = false;

                        break;
                    }

                    previousFrame = frame;
                }

                tracks.Add(new IndexedTrack(track, ordered));
            }

            return tracks.ToArray();
        }

        private NativeAnimation.TransformKeyframe[] ReadIndexed(IndexedTrack[] tracks, Track[] motionTracks, SampleWindow window)
        {
            const int stackTrackLimit = 256;
            Span<NativeAnimation.KeyBlock> blocks = tracks.Length <= stackTrackLimit ? stackalloc NativeAnimation.KeyBlock[tracks.Length] : new NativeAnimation.KeyBlock[tracks.Length];
            List<NativeAnimation.KeyBlock>? authored = null;
            var blockCount = 0;
            var total = 0;

            for (var index = 0; index < tracks.Length; index++)
            {
                (XaAnimation.Track track, bool ordered) = tracks[index];

                if (ordered)
                {
                    int first = Math.Max(0, LowerBound(track, window.Start) - 1);
                    int last = Math.Min(track.KeyCount - 1, LowerBound(track, window.End));
                    int count = last - first + 1;
                    blocks[blockCount++] = new NativeAnimation.KeyBlock(track.KeyOffset(first), total, count);
                    motionTracks[index] = new Track(track.Name, new KeyRange(total, count, 1));
                }
                else
                {
                    motionTracks[index] = ReadAuthored(track, window, total, authored ??= []);
                }

                total = checked(total + motionTracks[index].Keys.Count);
            }

            return Decode(total, blocks[..blockCount], CollectionsMarshal.AsSpan(authored));
        }

        private unsafe NativeAnimation.TransformKeyframe[] Decode(int total, ReadOnlySpan<NativeAnimation.KeyBlock> blocks, ReadOnlySpan<NativeAnimation.KeyBlock> authored = default)
        {
            NativeAnimation.TransformKeyframe[] keys = GC.AllocateUninitializedArray<NativeAnimation.TransformKeyframe>(total);

            fixed (byte* bytes = motionBytes)
            {
                fixed (NativeAnimation.TransformKeyframe* destination = keys)
                {
                    fixed (NativeAnimation.KeyBlock* ranges = blocks, extra = authored)
                    {
                        if (!blocks.IsEmpty)
                            NativeAnimation.DecodeKeys(bytes, destination, ranges, blocks.Length);

                        if (!authored.IsEmpty)
                            NativeAnimation.DecodeKeys(bytes, destination, extra, authored.Length);
                    }
                }
            }

            return keys;
        }

        private int LowerBound(XaAnimation.Track track, float target)
        {
            var first = 0;
            int end = track.KeyCount;

            while (first < end)
            {
                int middle = first + (end - first) / 2;

                if (Frame(track, middle) < target)
                    first = middle + 1;
                else
                    end = middle;
            }

            return first;
        }

        private Track ReadAuthored(XaAnimation.Track track, SampleWindow window, int destination, List<NativeAnimation.KeyBlock> blocks)
        {
            var ordered = true;
            int previousFrame = int.MinValue;
            var count = 0;
            var runStart = 0;
            var index = 0;

            while (index < track.KeyCount)
            {
                int frame = Frame(track, index);

                // Keep only the last key in each run before the window, even on unordered tracks.
                if (index > 0 && previousFrame < window.Start && frame < window.Start)
                {
                    FlushRun(index - 1);
                    runStart = index;
                }
                else if (frame < previousFrame)
                {
                    ordered = false;
                }

                previousFrame = frame;
                index++;

                if (frame >= window.End)
                    break;
            }

            FlushRun(index);

            return new Track(track.Name, new KeyRange(destination, count, ordered ? 1 : 0));

            void FlushRun(int end)
            {
                int length = end - runStart;

                if (length == 0)
                    return;

                blocks.Add(new NativeAnimation.KeyBlock(track.KeyOffset(runStart), destination + count, length));
                count += length;
            }
        }

        private int Frame(XaAnimation.Track track, int index) => XaAnimation.ReadKeyFrame(motionBytes.AsSpan(track.KeyOffset(index)));

        private readonly record struct SampleWindow(float Start, float End);
        private readonly record struct IndexedTrack(XaAnimation.Track Track, bool Ordered);
    }

    internal readonly record struct Track(string Name, KeyRange Keys);
}