using System.Text;
using Godot;

namespace AAReborn.Formats.Original;

internal static class CharacterGazeFormat
{
    internal const int SlotCount = 32;
    private const int DescriptorHeaderBytes = 5;
    private const int DescriptorParameterWords = 12;
    private const float ExtendedDescriptorScale = 1.0099999904632568f;
    private const int AuthoredTargetCount = 10;
    private const int LookTargetFileBytes = 844;
    private const int MatrixFloatCount = 16;

    private enum DescriptorMode : byte
    {
        Standard = 0,
        Extended = 1
    }

    internal enum GazeAlgorithm
    {
        Unchanged = 0,
        Rest = 1,
        Bounded = 2,
        Damped = 3,
        Projected = 4,
        Averted = 5,
        Region = 6,
        ImmediateRegion = 7
    }

    internal sealed record Parameters
    {
        public GazeAlgorithm Algorithm
        {
            get; init;
        }
        public float YawNegative
        {
            get; init;
        }
        public float YawPositive
        {
            get; init;
        }
        public float PitchNegative
        {
            get; init;
        }
        public float PitchPositive
        {
            get; init;
        }
        public uint Duration
        {
            get; init;
        }
        public uint Delay
        {
            get; init;
        }
        public float Gain
        {
            get; init;
        }
        public float Tolerance
        {
            get; init;
        }
        public float ExtraAngle
        {
            get; init;
        }
        public uint EnterDuration
        {
            get; init;
        }
        public uint EnterDelay
        {
            get; init;
        }
        public uint ReturnDuration
        {
            get; init;
        }
        public uint ReturnDelay
        {
            get; init;
        }
        public float ExtraNegative
        {
            get; init;
        }
        public float ExtraPositive
        {
            get; init;
        }
    }

    internal sealed record Descriptor(string[] Targets, IReadOnlyDictionary<int, Parameters> Slots)
    {
        public byte ExtendedMode
        {
            get; init;
        }
        public float Scale
        {
            get; init;
        }
        public float Convergence
        {
            get; init;
        }
        public byte Correction
        {
            get; init;
        }
    }

    internal sealed record LookTargets(Transform3D Base, Transform3D[] Offsets);

    internal static Descriptor ReadEyes(byte[] eyeDescriptorBytes)
    {
        return ReadDescriptor(eyeDescriptorBytes, eyes: true);
    }

    internal static Descriptor ReadNeck(byte[] neckDescriptorBytes)
    {
        return ReadDescriptor(neckDescriptorBytes, eyes: false);
    }

    private static Descriptor ReadDescriptor(byte[] descriptorBytes, bool eyes)
    {
        using var stream = new MemoryStream(descriptorBytes, writable: false);
        using var reader = new BinaryReader(stream);
        if (reader.ReadBytes(DescriptorHeaderBytes) is not [1, 0, 0, 0, 0])
            throw new InvalidDataException("Unsupported gaze descriptor header.");

        var mode = (DescriptorMode)reader.ReadByte();
        if (mode is not (DescriptorMode.Standard or DescriptorMode.Extended))
            throw new InvalidDataException("Unsupported gaze descriptor mode.");

        string[] names = eyes ? [ReadName(reader), ReadName(reader)] : [ReadName(reader)];
        var slots = new Dictionary<int, Parameters>();
        int recordCount = reader.ReadUInt16();
        if (recordCount > SlotCount)
            throw new InvalidDataException("Too many gaze descriptor records.");

        for (int recordIndex = 0; recordIndex < recordCount; recordIndex++)
        {
            int slot = reader.ReadUInt16();
            _ = ReadName(reader); // The Japanese display label occupies the same field as a frame name.
            var parameters = ReadParameters(reader, mode, eyes);
            if (slot >= SlotCount || parameters.Algorithm is not (GazeAlgorithm.Unchanged or GazeAlgorithm.Rest or GazeAlgorithm.Bounded or GazeAlgorithm.Damped or GazeAlgorithm.Projected or GazeAlgorithm.Averted or GazeAlgorithm.Region or GazeAlgorithm.ImmediateRegion) ||
                !slots.TryAdd(slot, parameters) || !HasFiniteParameters(parameters))
                throw new InvalidDataException("Invalid gaze descriptor record.");
        }

        byte correction = eyes && mode == DescriptorMode.Extended ? reader.ReadByte() : (byte)0;
        float convergence = eyes && mode == DescriptorMode.Extended ? reader.ReadSingle() : 0;
        if (!float.IsFinite(convergence) || reader.BaseStream.Position != reader.BaseStream.Length)
            throw new InvalidDataException("Invalid gaze descriptor trailer.");

        return new Descriptor(names, slots)
        {
            ExtendedMode = (byte)mode,
            Scale = mode == DescriptorMode.Standard ? 1 : ExtendedDescriptorScale,
            Convergence = convergence,
            Correction = correction
        };
    }

    private static string ReadName(BinaryReader reader)
    {
        int nameByteLength = reader.ReadByte();
        var encoded = reader.ReadBytes(nameByteLength);
        if (encoded.Length != nameByteLength)
            throw new EndOfStreamException();

        for (int nameByteIndex = 0; nameByteIndex < encoded.Length; nameByteIndex++)
            encoded[nameByteIndex] ^= byte.MaxValue;

        return Encoding.ASCII.GetString(encoded);
    }

    private static Parameters ReadParameters(BinaryReader reader, DescriptorMode mode, bool eyes)
    {
        var words = new uint[DescriptorParameterWords];
        for (int wordIndex = 0; wordIndex < words.Length; wordIndex++)
            words[wordIndex] = reader.ReadUInt32();

        float WordFloat(int wordIndex)
        {
            return BitConverter.UInt32BitsToSingle(words[wordIndex]);
        }

        float yawNegative = mode == DescriptorMode.Extended ? reader.ReadSingle() : -WordFloat(1);
        float pitchNegative = mode == DescriptorMode.Extended ? reader.ReadSingle() : -WordFloat(2);
        float extraNegative = eyes && mode == DescriptorMode.Extended ? reader.ReadSingle() : 0;
        float extraPositive = eyes && mode == DescriptorMode.Extended ? reader.ReadSingle() : 0;

        return new Parameters
        {
            Algorithm = (GazeAlgorithm)words[0],
            YawNegative = yawNegative,
            YawPositive = WordFloat(1),
            PitchNegative = pitchNegative,
            PitchPositive = WordFloat(2),
            Duration = words[3],
            Delay = words[4],
            Gain = WordFloat(5),
            Tolerance = WordFloat(6),
            ExtraAngle = WordFloat(7),
            EnterDuration = words[8],
            EnterDelay = words[9],
            ReturnDuration = words[10],
            ReturnDelay = words[11],
            ExtraNegative = extraNegative,
            ExtraPositive = extraPositive
        };
    }

    private static bool HasFiniteParameters(Parameters parameters)
    {
        return float.IsFinite(parameters.YawNegative) && float.IsFinite(parameters.YawPositive) &&
            float.IsFinite(parameters.PitchNegative) && float.IsFinite(parameters.PitchPositive) &&
            float.IsFinite(parameters.Gain) && float.IsFinite(parameters.Tolerance) && float.IsFinite(parameters.ExtraAngle) &&
            float.IsFinite(parameters.ExtraNegative) && float.IsFinite(parameters.ExtraPositive);
    }

    internal static LookTargets ReadLookTargets(byte[] targetDatBytes)
    {
        if (targetDatBytes.Length != LookTargetFileBytes)
            throw new InvalidDataException("Invalid gaze target DAT length.");

        using var stream = new MemoryStream(targetDatBytes, writable: false);
        using var reader = new BinaryReader(stream);
        _ = reader.ReadInt32();
        var origin = ReadTargetMatrix(reader);
        var offsets = new Transform3D[AuthoredTargetCount];
        for (int targetIndex = 0; targetIndex < offsets.Length; targetIndex++)
            offsets[targetIndex] = ReadTargetMatrix(reader);

        return new LookTargets(origin, offsets);
    }

    private static Transform3D ReadTargetMatrix(BinaryReader reader)
    {
        Span<float> matrixValues = stackalloc float[MatrixFloatCount];
        for (int elementIndex = 0; elementIndex < matrixValues.Length; elementIndex++)
            matrixValues[elementIndex] = reader.ReadSingle();

        foreach (float element in matrixValues)
        {
            if (!float.IsFinite(element))
                throw new InvalidDataException("Invalid gaze target DAT matrix.");
        }

        return new Transform3D(
            new Vector3(matrixValues[0], matrixValues[1], matrixValues[2]),
            new Vector3(matrixValues[4], matrixValues[5], matrixValues[6]),
            new Vector3(matrixValues[8], matrixValues[9], matrixValues[10]),
            new Vector3(matrixValues[12], matrixValues[13], matrixValues[14]));
    }
}
