using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using AAReborn.Characters.Rendering.Shared;
using Godot;

namespace AAReborn.Formats.Mmd;

internal sealed unsafe class VmdMotion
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
    private readonly Dictionary<string, IkTrack> _ik = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MorphTrack> _morphs = new(StringComparer.Ordinal);

    internal IReadOnlyDictionary<string, Track> Bones => _bones;
    internal IReadOnlyDictionary<string, MorphTrack> Morphs => _morphs;
    internal IReadOnlyDictionary<string, IkTrack> Ik => _ik;
    internal string ModelName { get; private init; } = "";
    internal CameraTrack? Camera { get; private set; }
    internal int LastFrame { get; private set; }

    internal static Api* Native => (Api*)NativeAnimation.Mmd;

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

            var motion = new VmdMotion
            {
                ModelName = ShiftJis.GetString(NullTerminated(header[..modelNameLength]))
            };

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

    private void ReadBones(Stream stream)
    {
        int count = ReadCount(stream, BoneRecordBytes, true);
        Span<byte> record = stackalloc byte[BoneRecordBytes];

        for (var index = 0; index < count; index++)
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
            GetNamedTrack(_bones, record[..15]).Add(frame, new BoneKey(pose, MotionCurves.ReadBone(record[47..])));
        }

        foreach (Track track in _bones.Values)
            track.Sort();
    }

    private void ReadMorphs(Stream stream)
    {
        int count = ReadCount(stream, MorphRecordBytes);
        Span<byte> record = stackalloc byte[MorphRecordBytes];

        for (var index = 0; index < count; index++)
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

        Camera = new CameraTrack();
        Span<byte> record = stackalloc byte[CameraRecordBytes];

        for (var index = 0; index < count; index++)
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
            Camera.Add(ReadFrame(record), new CameraKey(pose, movement, Curve.ReadCamera(record[48..]), Curve.ReadCamera(record[52..])));
        }

        Camera.Sort();
    }

    private void ReadIk(Stream stream)
    {
        int frames = ReadCount(stream, IkFrameHeaderBytes);
        var totalSwitches = 0;
        Span<byte> frameAndVisibility = stackalloc byte[5];
        Span<byte> ikSwitch = stackalloc byte[IkSwitchBytes];

        for (var index = 0; index < frames; index++)
        {
            stream.ReadExactly(frameAndVisibility);
            int frame = ReadFrame(frameAndVisibility);
            int switches = ReadCount(stream, IkSwitchBytes, true);
            totalSwitches += switches;

            if (totalSwitches > MaximumSectionRecords)
                throw new InvalidDataException("Too many VMD IK switches.");

            for (var entry = 0; entry < switches; entry++)
            {
                stream.ReadExactly(ikSwitch);
                GetNamedTrack(_ik, ikSwitch[..20]).Add(frame, ikSwitch[20] != 0);
            }
        }

        foreach (IkTrack track in _ik.Values)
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

    private static Vector3 ReadVector(ReadOnlySpan<byte> field) => new(ReadFloat(field), ReadFloat(field[4..]), ReadFloat(field[8..]));

    private static ReadOnlySpan<byte> NullTerminated(ReadOnlySpan<byte> field)
    {
        int terminator = field.IndexOf((byte)0);

        return terminator < 0 ? field : field[..terminator];
    }

    private static T GetNamedTrack<T>(Dictionary<string, T> tracks, ReadOnlySpan<byte> encodedName) where T : new()
    {
        Span<char> name = stackalloc char[encodedName.Length];
        int length = ShiftJis.GetChars(NullTerminated(encodedName), name);

        if (tracks.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name[..length], out T? track))
            return track;

        if (tracks.Count >= MaximumTrackNames)
            throw new InvalidDataException("Too many distinct VMD track names.");

        track = new T();
        tracks.Add(new string(name[..length]), track);

        return track;
    }

    internal readonly record struct BonePose(Vector3 Position, Quaternion Rotation);

    [StructLayout(LayoutKind.Sequential)]
    internal struct CameraPlacement
    {
        internal Transform3D Placement;
        internal Vector3 Offset, Current, Rest;
        internal float Scale;
        internal int Count;
    }

    internal readonly record struct CameraPose
    {
        internal Vector3 Target { get; init; }
        internal Vector3 Rotation { get; init; }
        internal float Distance { get; init; }
        internal float Fov { get; init; }
        internal bool Perspective { get; init; }
        internal bool HasPerspectiveFov => Fov is > 0 and < 180;
    }

    internal readonly record struct Curve(byte StartX, byte StartY, byte EndX, byte EndY)
    {
        internal static Curve ReadCamera(ReadOnlySpan<byte> controls) => new(controls[0], controls[2], controls[1], controls[3]);
    }

    internal readonly record struct MotionCurves(Curve X, Curve Y, Curve Z, Curve Rotation)
    {
        internal static MotionCurves ReadBone(ReadOnlySpan<byte> controls)
        {
            // MMD repurposes bytes 2 and 3 as physics flags and keeps the original control points in the shifted second row.
            bool physicsMarker = (controls[2], controls[3]) is (0, 0) or (99, 15);

            return new MotionCurves(new Curve(controls[0], controls[4], controls[8], controls[12]), new Curve(controls[1], controls[5], controls[9], controls[13]), new Curve(physicsMarker ? controls[17] : controls[2], controls[6], controls[10], controls[14]), new Curve(physicsMarker ? controls[18] : controls[3], controls[7], controls[11], controls[15]));
        }
    }

    internal readonly record struct BoneKey(BonePose Pose, MotionCurves Curves);
    internal readonly record struct CameraKey(CameraPose Pose, MotionCurves Curves, Curve Distance, Curve Fov);
    internal readonly record struct Key<T>(int Frame, int FileOrder, T Sample);

    internal readonly record struct TrackView(nint Address, int Count);

    [StructLayout(LayoutKind.Sequential)]
    internal struct ArmFit
    {
        internal Vector3 Arm, Elbow, Wrist, Index, Middle, Little;
        internal int Side, HasPalm;
        internal Quaternion Upper, Forearm, Hand, Skin;
        internal Vector3 Target, Spread, Finger;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Api
    {
        internal delegate* unmanaged[Cdecl]<TrackView*, float, BonePose*, void> Bone;
        internal delegate* unmanaged[Cdecl]<TrackView*, float, float> Morph;
        internal delegate* unmanaged[Cdecl]<TrackView*, float, int> Ik;
        internal delegate* unmanaged[Cdecl]<TrackView*, float, CameraPose*, void> Camera;
        internal delegate* unmanaged[Cdecl]<TrackView*, double, float, int> Cut;
        internal delegate* unmanaged[Cdecl]<void*, float, void> Body;
        internal delegate* unmanaged[Cdecl]<void*, float, void*, void> Face;
        internal delegate* unmanaged[Cdecl]<ulong, in CameraPose, ref CameraPlacement, void> Orbit;
        internal delegate* unmanaged[Cdecl]<ulong, void*, int, in Vector2, void> Gaze;
        internal delegate* unmanaged[Cdecl]<ulong, int, void*, int> Joint;
        internal delegate* unmanaged[Cdecl]<in Vector3, in Vector3, in Vector3, float> Scale;
        internal delegate* unmanaged[Cdecl]<void*, in Vector3, void*, int, void> Calibrate;
        internal delegate* unmanaged[Cdecl]<ref ArmFit, void> Arm;
        internal delegate* unmanaged[Cdecl]<in ArmFit, in Vector3, in Vector3, ref Quaternion, void> Finger;
        internal delegate* unmanaged[Cdecl]<float*, float*, CharacterFaceAnimation.SequenceChannels*, void*, void> Mask;
        internal delegate* unmanaged[Cdecl]<ulong, void*, int, in Vector2, Basis*, void> BindEyes;
        internal delegate* unmanaged[Cdecl]<ulong, void*, int, void*, int> ReleaseFace;
    }

    internal class Timeline<T> where T : unmanaged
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
            _needsSort |= _keys.Count != 0 && _keys[^1].Frame >= frame;
            _keys.Add(new Key<T>(frame, _keys.Count, sample));
        }

        internal void Sort()
        {
            if (!_needsSort)
                return;

            _keys.Sort(Compare);
            var count = 0;
            Span<Key<T>> keys = CollectionsMarshal.AsSpan(_keys);

            foreach (Key<T> key in keys)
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
    }

    internal sealed class Track : Timeline<BoneKey>
    {
        internal BonePose Sample(float frame)
        {
            TrackView view = View;
            BonePose pose;
            Native->Bone(&view, frame, &pose);
            GC.KeepAlive(this);

            return pose;
        }
    }

    internal sealed class MorphTrack : Timeline<float>
    {
        internal float Sample(float frame)
        {
            TrackView view = View;
            float weight = Native->Morph(&view, frame);
            GC.KeepAlive(this);

            return weight;
        }
    }

    internal sealed class IkTrack : Timeline<bool>
    {
        private int[] _changes = [];
        internal TrackView Switches { get; private set; }

        internal void Prepare()
        {
            Sort();
            var changes = new List<int>();
            var enabled = true;
            var initiallyEnabled = true;

            foreach (Key<bool> key in Keys)
            {
                if (key.Frame == 0)
                    initiallyEnabled = key.Sample;
                else if (enabled != key.Sample)
                    changes.Add(key.Frame);

                enabled = key.Sample;
            }

            _changes = GC.AllocateUninitializedArray<int>(changes.Count + 1, true);
            _changes[0] = initiallyEnabled ? 1 : 0;
            changes.CopyTo(_changes, 1);
            Switches = new TrackView((nint)Unsafe.AsPointer(ref _changes[0]), changes.Count);
        }

        internal bool Sample(float frame)
        {
            TrackView view = View;
            bool enabled = Native->Ik(&view, frame) != 0;
            GC.KeepAlive(this);

            return enabled;
        }
    }

    internal sealed class CameraTrack : Timeline<CameraKey>
    {
        internal bool CrossesCut(double from, float to)
        {
            TrackView view = View;
            bool cut = Native->Cut(&view, from, to) != 0;
            GC.KeepAlive(this);

            return cut;
        }

        internal CameraPose Sample(float frame)
        {
            TrackView view = View;
            CameraPose pose;
            Native->Camera(&view, frame, &pose);
            GC.KeepAlive(this);

            return pose;
        }
    }
}