using AAReborn.Characters.Rendering.Shared;
using AAReborn.Content.Original;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Characters.Rendering.HighDetail;

internal sealed partial class EncounterMotion
{
    internal readonly record struct PositionSource(EncounterStyle Style, int PrimaryHeight, int SecondaryHeight)
    {
        private const int HeightCount = MaximumHeight + 1;
        private string Archive => FormattableString.Invariant($"jg2p09_{Style.Category + StyleArchiveOffset:00}_00");
        private string Suffix => FormattableString.Invariant($"{Style.Stem}_{PrimaryHeight}{SecondaryHeight}.xa");

        internal int Take(int slot)
        {
            return checked(((Style.NativeOrder * HeightCount + PrimaryHeight) * HeightCount + SecondaryHeight) * CharacterPose.ClipCount + slot);
        }

        internal static PositionSource Decode(IReadOnlyList<EncounterStyle> styles, int take)
        {
            int variant = take / CharacterPose.ClipCount;
            int style = variant / (HeightCount * HeightCount);

            if ((uint)style >= styles.Count)
                throw new InvalidDataException("The encounter position is unavailable.");

            return new(styles[style], variant / HeightCount % HeightCount, variant % HeightCount);
        }

        internal Dictionary<int, float> Segments()
        {
            byte[] primary = Motion.ReadMember(Archive, "S" + Suffix);
            byte[] secondary = Motion.ReadMember(Archive, "U" + Suffix);
            int primaryOffset = Table(primary);
            int secondaryOffset = Table(secondary);
            string section = Style.Category >= (int)EncounterStyleCategory.CaressClimax ? "【絶頂】" : "【行為】";
            int[] slots = OriginalEncounterCatalog.LoadMotionSlots(section, AssetLoading.Assets.Instance.ReadMember);
            var durations = new Dictionary<int, float>(slots.Length);

            foreach (int slot in slots)
            {
                if (!CharacterPose.IsClipIndex(slot))
                    continue;

                CharacterPose.ClipFields timing = CharacterPose.ReadClip(primary, slot, primaryOffset);

                if (timing.Duration > 0 && float.IsFinite(timing.Duration) && Valid(timing) && Valid(CharacterPose.ReadClip(secondary, slot, secondaryOffset)))
                    durations.TryAdd(slot, timing.Duration);
            }

            if (durations.Count == 0)
                throw new InvalidDataException($"No playable segments in {Suffix}.");

            return durations;

            static int Table(byte[] bytes)
            {
                return CharacterPose.ReadClipTableOffset(bytes) ?? throw new InvalidDataException("Invalid encounter animation table.");
            }

            static bool Valid(CharacterPose.ClipFields clip)
            {
                return clip.StartFrame >= 0 && clip.EndFrame > clip.StartFrame && float.IsFinite(clip.EndFrame);
            }
        }

        internal PositionSegment Bind(int take, CharacterSkeleton? primary, CharacterSkeleton? secondary)
        {
            return new(Archive, Suffix, take % CharacterPose.ClipCount, new PositionRigs(primary, secondary));
        }
    }

    internal readonly record struct PositionRigs(CharacterSkeleton? Primary, CharacterSkeleton? Secondary);

    internal sealed class PositionSegment
    {
        private readonly Clip _clock;
        private readonly BoundRole? _primary;
        private readonly BoundRole? _secondary;

        internal PositionSegment(string archive, string suffix, int slot, PositionRigs rigs)
        {
            string member = "S" + suffix;
            byte[] bytes = Motion.ReadMember(archive, member);
            int offset = CharacterPose.ReadClipTableOffset(bytes) ?? throw new InvalidDataException($"Invalid animation {member}.");
            CharacterPose.ClipFields timing = CharacterPose.ReadClip(bytes, slot, offset);

            if (!(timing.Duration > 0 && timing.StartFrame >= 0 && timing.EndFrame >= timing.StartFrame && float.IsFinite(timing.Duration + timing.EndFrame)))
                throw new InvalidDataException($"Unavailable segment {slot} in {member}.");

            _clock = new(timing.Duration, timing.StartFrame, timing.EndFrame, 1, timing.Reverse ? 1 : 0);

            if (rigs.Primary != null)
                _primary = new(rigs.Primary, new MotionFile(bytes, member, false).Read(slot, followSuccessor: false));

            if (rigs.Secondary != null)
            {
                string partner = "U" + suffix;
                var window = new Motion(member, slot, timing.Duration, timing.StartFrame, timing.EndFrame, 1, timing.Reverse, []);
                _secondary = new(rigs.Secondary, new MotionFile(Motion.ReadMember(archive, partner), partner, false).Read(slot, window, false));
            }
        }

        internal void Sample(float seconds, bool primary, bool secondary)
        {
            var timing = new Playback(seconds, _clock, default, default, 0, 0, -1);

            if (primary)
                _primary?.Sample(timing);

            if (secondary)
                _secondary?.Sample(timing);
        }

        private sealed class BoundRole
        {
            private readonly TransformKeyframe[] _keys;
            private readonly BoundTrack[] _tracks;
            private readonly ulong _handle;
            private readonly int _neck;

            internal BoundRole(CharacterSkeleton rig, Motion motion)
            {
                _handle = rig.Handle;
                _neck = rig.FindBone(Neck);
                _keys = motion.Keys;
                var tracks = new List<BoundTrack>(motion.Tracks.Length);

                foreach (Track track in motion.Tracks)
                {
                    int bone = rig.FindBone(track.Name);

                    if (bone >= 0)
                        tracks.Add(new BoundTrack(track.Keys, bone, 0, 0, default));
                }

                if (_neck < 0 || tracks.Count == 0)
                    throw new InvalidDataException($"Encounter animation {motion.Member} does not match this character.");

                _tracks = tracks.ToArray();
            }

            internal unsafe void Sample(Playback timing)
            {
                fixed (BoundTrack* tracks = _tracks)
                fixed (TransformKeyframe* keys = _keys)
                {
                    var request = new PoseRequest
                    {
                        Rig = _handle,
                        Timing = timing,
                        Main = new Layer((nint)tracks, (nint)keys, _tracks.Length),
                        Neck = _neck,
                        NeckInverse = Godot.Transform3D.Identity,
                        Anatomy = -1
                    };

                    if (Runtime->Apply(&request) == 0)
                        throw new InvalidOperationException("Encounter animation rig is unavailable.");
                }
            }
        }
    }
}