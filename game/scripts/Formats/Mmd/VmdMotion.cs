using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Godot;

namespace AAReborn.Formats.Mmd;

internal sealed class VmdMotion
{
    internal const int FramesPerSecond = 30;
    private const int BoneRecordBytes = 111;
    private const int MorphRecordBytes = 23;
    private const int CameraRecordBytes = 61;
    private const int LightRecordBytes = 28;
    private const int ShadowRecordBytes = 9;
    private const int IkFrameHeaderBytes = 9;
    private const int IkSwitchBytes = 21;
    private const int MaximumSectionRecords = 2_000_000;
    private const int MaximumTrackNames = 8192;
    private const int ShiftJisCodePage = 932;
    private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;
    private readonly Dictionary<string, Track> _bones = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MorphTrack> _morphs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IkTrack> _ik = new(StringComparer.Ordinal);

    internal IReadOnlyDictionary<string, Track> Bones => _bones;
    internal IReadOnlyDictionary<string, MorphTrack> Morphs => _morphs;
    internal IReadOnlyDictionary<string, IkTrack> Ik => _ik;
    internal string ModelName { get; private init; } = "";
    internal CameraTrack? Camera { get; private set; }
    internal int LastFrame { get; private set; }

    internal readonly record struct BonePose(Vector3 Position, Quaternion Rotation);

    internal readonly record struct CameraPose
    {
        internal Vector3 Target { get; init; }
        internal Vector3 Rotation { get; init; }
        internal float Distance { get; init; }
        internal float Fov { get; init; }
        internal bool Perspective { get; init; }
        internal bool HasPerspectiveFov => Fov is > 0 and < 180;
    }

    internal static VmdMotion Read(Stream stream)
    {
        try
        {
            Span<byte> header = stackalloc byte[30];
            stream.ReadExactly(header);
            ReadOnlySpan<byte> signature = NullTerminated(header);
            int modelNameLength;
            if (signature.SequenceEqual("Vocaloid Motion Data 0002"u8))
                modelNameLength = 20;
            else if (signature.SequenceEqual("Vocaloid Motion Data file"u8))
                modelNameLength = 10;
            else
                throw new InvalidDataException("Unrecognized VMD signature.");

            stream.ReadExactly(header[..modelNameLength]);
            var motion = new VmdMotion { ModelName = ShiftJis.GetString(NullTerminated(header[..modelNameLength])) };
            motion.ReadBones(stream);
            motion.ReadMorphs(stream);
            motion.ReadCamera(stream);
            SkipSection(stream, LightRecordBytes);
            SkipSection(stream, ShadowRecordBytes);
            motion.ReadIk(stream);

            return motion;
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("The VMD ends inside a record.", exception);
        }
    }

    internal bool IsIkEnabled(string name, float frame)
    {
        return !_ik.TryGetValue(name, out var track) || track.Sample(frame);
    }

    private void ReadBones(Stream stream)
    {
        int count = ReadCount(stream, BoneRecordBytes, required: true);
        Span<byte> record = stackalloc byte[BoneRecordBytes];
        for (int index = 0; index < count; index++)
        {
            stream.ReadExactly(record);
            int frame = ReadFrame(record[15..]);
            Vector3 position = ReadVector(record[19..]);
            Vector3 rotationVector = ReadVector(record[31..]);
            var rotation = new Quaternion(rotationVector.X, rotationVector.Y, rotationVector.Z, ReadFloat(record[43..]));
            float lengthSquared = rotation.LengthSquared();
            if (lengthSquared <= 0 || !float.IsFinite(lengthSquared))
                throw new InvalidDataException("Invalid VMD bone quaternion.");

            var pose = new BonePose(position, rotation.Normalized());
            GetNamedTrack(_bones, record[..15]).Add(frame, new(pose, MotionCurves.ReadBone(record[47..])));
        }

        foreach (Track track in _bones.Values)
            track.Sort();
    }

    private void ReadMorphs(Stream stream)
    {
        int count = ReadCount(stream, MorphRecordBytes);
        Span<byte> record = stackalloc byte[MorphRecordBytes];
        for (int index = 0; index < count; index++)
        {
            stream.ReadExactly(record);
            GetNamedTrack(_morphs, record[..15]).Add(ReadFrame(record[15..]), ReadFloat(record[19..]));
        }

        foreach (MorphTrack track in _morphs.Values)
            track.Sort();
    }

    private void ReadCamera(Stream stream)
    {
        int count = ReadCount(stream, CameraRecordBytes);
        if (count == 0)
            return;

        Camera = new();
        Span<byte> record = stackalloc byte[CameraRecordBytes];
        for (int index = 0; index < count; index++)
        {
            stream.ReadExactly(record);
            var pose = new CameraPose
            {
                Distance = ReadFloat(record[4..]),
                Target = ReadVector(record[8..]),
                Rotation = ReadVector(record[20..]),
                Fov = BinaryPrimitives.ReadUInt32LittleEndian(record[56..]),
                Perspective = record[60] == 0
            };
            if (pose.Perspective && !pose.HasPerspectiveFov)
                throw new InvalidDataException("VMD perspective field of view must be between 1 and 179 degrees.");

            if (record[32..56].ContainsAnyInRange((byte)128, byte.MaxValue))
                throw new InvalidDataException("VMD camera curve controls must be between 0 and 127.");

            var movement = new MotionCurves(Curve.ReadCamera(record[32..]), Curve.ReadCamera(record[36..]), Curve.ReadCamera(record[40..]), Curve.ReadCamera(record[44..]));
            Camera.Add(ReadFrame(record), new(pose, movement, Curve.ReadCamera(record[48..]), Curve.ReadCamera(record[52..])));
        }

        Camera.Sort();
    }

    private void ReadIk(Stream stream)
    {
        int frames = ReadCount(stream, IkFrameHeaderBytes);
        int totalSwitches = 0;
        Span<byte> frameAndVisibility = stackalloc byte[5];
        Span<byte> ikSwitch = stackalloc byte[IkSwitchBytes];
        for (int index = 0; index < frames; index++)
        {
            stream.ReadExactly(frameAndVisibility);
            int frame = ReadFrame(frameAndVisibility);
            int switches = ReadCount(stream, IkSwitchBytes, required: true);
            totalSwitches += switches;
            if (totalSwitches > MaximumSectionRecords)
                throw new InvalidDataException("Too many VMD IK switches.");

            for (int entry = 0; entry < switches; entry++)
            {
                stream.ReadExactly(ikSwitch);
                GetNamedTrack(_ik, ikSwitch[..20]).Add(frame, ikSwitch[20] != 0);
            }
        }

        foreach (var track in _ik.Values)
            track.Prepare();
    }

    private static int ReadCount(Stream stream, int recordBytes, bool required = false)
    {
        int firstByte = stream.ReadByte();
        if (firstByte < 0)
        {
            if (required)
                throw new EndOfStreamException();

            return 0;
        }

        Span<byte> field = stackalloc byte[sizeof(int)];
        field[0] = (byte)firstByte;
        stream.ReadExactly(field[1..]);
        int count = BinaryPrimitives.ReadInt32LittleEndian(field);
        if (count is < 0 or > MaximumSectionRecords || (stream.CanSeek && (long)count * recordBytes > stream.Length - stream.Position))
            throw new InvalidDataException("Invalid VMD record count for the section length.");

        return count;
    }

    private static void SkipSection(Stream stream, int recordBytes)
    {
        int remaining = ReadCount(stream, recordBytes) * recordBytes;
        if (stream.CanSeek)
        {
            stream.Seek(remaining, SeekOrigin.Current);
            return;
        }

        Span<byte> buffer = stackalloc byte[512];
        while (remaining > 0)
        {
            int chunk = Math.Min(remaining, buffer.Length);
            stream.ReadExactly(buffer[..chunk]);
            remaining -= chunk;
        }
    }

    private int ReadFrame(ReadOnlySpan<byte> field)
    {
        int frame = BinaryPrimitives.ReadInt32LittleEndian(field);
        if (frame < 0)
            throw new InvalidDataException("VMD frame number exceeds the playback range.");

        LastFrame = Math.Max(frame, LastFrame);
        return frame;
    }

    private static float ReadFloat(ReadOnlySpan<byte> field)
    {
        float component = BinaryPrimitives.ReadSingleLittleEndian(field);
        if (!float.IsFinite(component))
            throw new InvalidDataException("A VMD key contains a non-finite number.");

        return component;
    }

    private static Vector3 ReadVector(ReadOnlySpan<byte> field)
    {
        return new(ReadFloat(field), ReadFloat(field[4..]), ReadFloat(field[8..]));
    }

    private static ReadOnlySpan<byte> NullTerminated(ReadOnlySpan<byte> field)
    {
        int terminator = field.IndexOf((byte)0);
        return terminator < 0 ? field : field[..terminator];
    }

    private static T GetNamedTrack<T>(Dictionary<string, T> tracks, ReadOnlySpan<byte> encodedName) where T : new()
    {
        Span<char> name = stackalloc char[encodedName.Length];
        int length = ShiftJis.GetChars(NullTerminated(encodedName), name);
        if (tracks.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name[..length], out var track))
            return track;

        if (tracks.Count >= MaximumTrackNames)
            throw new InvalidDataException("Too many distinct VMD track names.");

        track = new();
        tracks.Add(new string(name[..length]), track);
        return track;
    }

    internal readonly record struct Curve(byte StartX, byte StartY, byte EndX, byte EndY)
    {
        private const float ControlMaximum = 127;
        private const int BisectionIterations = 18;

        internal static Curve ReadCamera(ReadOnlySpan<byte> controls)
        {
            return new(controls[0], controls[2], controls[1], controls[3]);
        }

        internal float Map(float fraction)
        {
            if (StartX == StartY && EndX == EndY)
                return fraction;

            double target = (double)fraction * ControlMaximum;
            double low = 0;
            double high = 1;
            for (int iteration = 0; iteration < BisectionIterations; iteration++)
            {
                double parameter = (low + high) * 0.5;
                double x = Mathf.BezierInterpolate(0, StartX, EndX, ControlMaximum, parameter);
                if (x == target)
                    return Mathf.BezierInterpolate(0, StartY, EndY, ControlMaximum, (float)parameter) / ControlMaximum;

                if (x < target)
                    low = parameter;
                else
                    high = parameter;
            }

            return Mathf.BezierInterpolate(0, StartY, EndY, ControlMaximum, (float)((low + high) * 0.5)) / ControlMaximum;
        }

        internal float Interpolate(float from, float to, float fraction)
        {
            return from == to ? from : Mathf.Lerp(from, to, Map(fraction));
        }
    }

    internal readonly record struct MotionCurves(Curve X, Curve Y, Curve Z, Curve Rotation)
    {
        internal static MotionCurves ReadBone(ReadOnlySpan<byte> controls)
        {
            // MMD repurposes bytes 2 and 3 as physics flags and keeps the original control points in the shifted second row.
            bool physicsMarker = (controls[2], controls[3]) is (0, 0) or (99, 15);
            return new(
                new(controls[0], controls[4], controls[8], controls[12]),
                new(controls[1], controls[5], controls[9], controls[13]),
                new(physicsMarker ? controls[17] : controls[2], controls[6], controls[10], controls[14]),
                new(physicsMarker ? controls[18] : controls[3], controls[7], controls[11], controls[15]));
        }

        internal Vector3 Position(Vector3 from, Vector3 to, float fraction)
        {
            return new(X.Interpolate(from.X, to.X, fraction), Y.Interpolate(from.Y, to.Y, fraction), Z.Interpolate(from.Z, to.Z, fraction));
        }
    }

    internal readonly record struct BoneKey(BonePose Pose, MotionCurves Curves);
    internal readonly record struct CameraKey(CameraPose Pose, MotionCurves Curves, Curve Distance, Curve Fov);
    internal readonly record struct Key<T>(int Frame, int FileOrder, T Sample);

    internal class Timeline<T>
    {
        private readonly List<Key<T>> _keys = [];
        private bool _needsSort;
        internal ReadOnlySpan<Key<T>> Keys => CollectionsMarshal.AsSpan(_keys);
        internal int LastFrame => Keys[^1].Frame;

        internal void Add(int frame, T sample)
        {
            _needsSort |= _keys.Count != 0 && _keys[^1].Frame >= frame;
            _keys.Add(new(frame, _keys.Count, sample));
        }

        internal void Sort()
        {
            if (!_needsSort)
                return;

            _keys.Sort(Compare);
            int count = 0;
            Span<Key<T>> keys = CollectionsMarshal.AsSpan(_keys);
            foreach (var key in keys)
            {
                if (count > 0 && keys[count - 1].Frame == key.Frame)
                    count--;

                keys[count++] = key;
            }

            _keys.RemoveRange(count, _keys.Count - count);
        }

        private static int Compare(Key<T> left, Key<T> right)
        {
            int order = left.Frame.CompareTo(right.Frame);
            return order != 0 ? order : left.FileOrder.CompareTo(right.FileOrder);
        }

        internal int FindPrevious(float frame)
        {
            var keys = Keys;
            int low = 0;
            int high = keys.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (keys[middle].Frame <= (double)frame)
                    low = middle + 1;
                else
                    high = middle;
            }

            return low - 1;
        }

        protected readonly record struct Interval(int Start, int End, float Fraction);

        protected Interval Locate(float frame)
        {
            int start = FindPrevious(frame);
            if (start < 0)
                return new(0, 0, 0);

            var keys = Keys;
            if (start == keys.Length - 1 || keys[start].Frame == (double)frame)
                return new(start, start, 0);

            int firstFrame = keys[start].Frame;
            return new(start, start + 1, (float)(((double)frame - firstFrame) / (keys[start + 1].Frame - firstFrame)));
        }
    }

    internal sealed class Track : Timeline<BoneKey>
    {
        internal BonePose Sample(float frame)
        {
            Interval interval = Locate(frame);
            var keys = Keys;
            var from = keys[interval.Start].Sample.Pose;
            if (interval.Start == interval.End)
                return from;

            var to = keys[interval.End].Sample;
            return new(to.Curves.Position(from.Position, to.Pose.Position, interval.Fraction), from.Rotation.Slerp(to.Pose.Rotation, to.Curves.Rotation.Map(interval.Fraction)));
        }
    }

    internal sealed class MorphTrack : Timeline<float>
    {
        internal float Sample(float frame)
        {
            Interval interval = Locate(frame);
            var keys = Keys;
            return Mathf.Lerp(keys[interval.Start].Sample, keys[interval.End].Sample, interval.Fraction);
        }
    }

    internal sealed class IkTrack : Timeline<bool>
    {
        private const float HandoffFrames = 3f;
        private int[] _changes = [];
        private bool _initiallyEnabled = true;

        internal void Prepare()
        {
            Sort();
            var changes = new List<int>();
            bool enabled = true;
            foreach (var key in Keys)
            {
                if (key.Frame == 0)
                    _initiallyEnabled = key.Sample;
                else if (enabled != key.Sample)
                    changes.Add(key.Frame);

                enabled = key.Sample;
            }
            _changes = [.. changes];
        }

        internal bool Sample(float frame)
        {
            int index = FindPrevious(frame);
            return index < 0 || Keys[index].Sample;
        }

        internal float FitWeight(float frame)
        {
            int next = 0;
            int end = _changes.Length;
            while (next < end)
            {
                int middle = next + (end - next) / 2;
                if (_changes[middle] <= (double)frame)
                    next = middle + 1;
                else
                    end = middle;
            }
            if (_initiallyEnabled == (next % 2 == 0))
                return 1f;

            float since = next > 0 ? frame - _changes[next - 1] : float.PositiveInfinity;
            float until = next < _changes.Length ? _changes[next] - frame : float.PositiveInfinity;
            float width = HandoffFrames;
            if (float.IsFinite(since) && float.IsFinite(until))
                width = Mathf.Min(width, (since + until) * 0.5f);

            return 1f - Mathf.SmoothStep(0f, width, Mathf.Min(since, until));
        }
    }

    internal sealed class CameraTrack : Timeline<CameraKey>
    {
        internal bool CrossesCut(double from, float to)
        {
            var keys = Keys;
            for (int i = FindPrevious(to); i > 0 && keys[i].Frame > from; i--)
                if (keys[i].Frame == keys[i - 1].Frame + 1)
                    return true;

            return false;
        }

        internal CameraPose Sample(float frame)
        {
            Interval interval = Locate(frame);
            var keys = Keys;
            var from = keys[interval.Start].Sample.Pose;
            if (interval.Start == interval.End || keys[interval.End].Frame - keys[interval.Start].Frame == 1)
                return from;

            var to = keys[interval.End].Sample;
            return new()
            {
                Target = to.Curves.Position(from.Target, to.Pose.Target, interval.Fraction),
                Rotation = from.Rotation.Lerp(to.Pose.Rotation, to.Curves.Rotation.Map(interval.Fraction)),
                Distance = to.Distance.Interpolate(from.Distance, to.Pose.Distance, interval.Fraction),
                Fov = from.Perspective && !to.Pose.HasPerspectiveFov ? from.Fov : to.Fov.Interpolate(from.Fov, to.Pose.Fov, interval.Fraction),
                Perspective = from.Perspective
            };
        }
    }
}
