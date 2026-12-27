using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Godot;

namespace AAReborn.Formats.Mmd;

internal sealed partial class VmdMotion
{
    internal readonly record struct TrackView(nint Address, int Count, int Cursor = 0);

    internal unsafe class Timeline<T> where T : unmanaged
    {
        private Key<T>[]? _frozen;
        private List<Key<T>> _keys = [];
        private bool _needsSort;
        internal ReadOnlySpan<Key<T>> Keys => _frozen is null ? CollectionsMarshal.AsSpan(_keys) : _frozen;

        // Bound tracks share stable storage across native playback calls. Their owners keep them alive through each call.
        internal TrackView View
        {
            get
            {
                if (_frozen is null)
                {
                    _frozen = GC.AllocateUninitializedArray<Key<T>>(_keys.Count, true);
                    _keys.CopyTo(_frozen);
                    _keys = [];
                }

                return new TrackView((nint)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(_frozen)), _frozen.Length);
            }
        }

        internal int LastFrame => Keys[^1].Frame;

        internal void Add(int frame, T sample)
        {
            if (_keys.Count != 0 && _keys[^1].Frame == frame)
            {
                _keys[^1] = new Key<T>(frame, sample);

                return;
            }

            _needsSort |= _keys.Count != 0 && _keys[^1].Frame > frame;
            _keys.Add(new Key<T>(frame, sample));
        }

        internal void Sort()
        {
            if (!_needsSort)
                return;

            // Sorting by frame then source index keeps the last authored duplicate.
            const int FrameShift = 32;
            Span<Key<T>> keys = CollectionsMarshal.AsSpan(_keys);
            ulong[] order = GC.AllocateUninitializedArray<ulong>(keys.Length);

            for (var index = 0; index < keys.Length; index++)
                order[index] = ((ulong)keys[index].Frame << FrameShift) | (uint)index;

            Array.Sort(order);
            var count = 0;

            foreach (ulong entry in order)
            {
                if (count > 0 && order[count - 1] >> FrameShift == entry >> FrameShift)
                    count--;

                order[count++] = entry;
            }

            _frozen = GC.AllocateUninitializedArray<Key<T>>(count, true);

            for (var index = 0; index < count; index++)
                _frozen[index] = keys[unchecked((int)order[index])];

            _keys = [];
        }
    }

    internal sealed class Track : Timeline<BoneKey>
    {
        internal bool HasRotation { get; private set; }
        internal bool HasTranslation { get; private set; }

        internal void Prepare()
        {
            Sort();

            foreach (ref readonly Key<BoneKey> key in Keys)
            {
                BonePose pose = key.Sample.Pose;
                HasTranslation |= pose.Position != Vector3.Zero;
                HasRotation |= pose.Rotation.X != 0 || pose.Rotation.Y != 0 || pose.Rotation.Z != 0;

                if (HasTranslation && HasRotation)
                    break;
            }
        }
    }

    internal sealed class MorphTrack : Timeline<float>
    {
    }

    internal sealed unsafe class IkTrack : Timeline<bool>
    {
        private int[] _changes = [];
        internal TrackView Switches { get; private set; }

        internal void Prepare()
        {
            Sort();
            ReadOnlySpan<Key<bool>> keys = Keys;
            bool initiallyEnabled = keys.IsEmpty || keys[0].Frame != 0 || keys[0].Sample;
            int count = CollectChanges(keys, initiallyEnabled, []);
            _changes = GC.AllocateUninitializedArray<int>(count + 1, true);
            _changes[0] = initiallyEnabled ? 1 : 0;

            if (count != 0)
                CollectChanges(keys, initiallyEnabled, _changes.AsSpan(1));

            Switches = new TrackView((nint)Unsafe.AsPointer(ref _changes[0]), count);

            static int CollectChanges(ReadOnlySpan<Key<bool>> keys, bool enabled, Span<int> output)
            {
                var count = 0;

                foreach (Key<bool> key in keys)
                {
                    if (enabled == key.Sample)
                        continue;

                    if (!output.IsEmpty)
                        output[count] = key.Frame;

                    enabled = key.Sample;
                    count++;
                }

                return count;
            }
        }
    }

    internal sealed class CameraTrack : Timeline<CameraKey>
    {
    }
}