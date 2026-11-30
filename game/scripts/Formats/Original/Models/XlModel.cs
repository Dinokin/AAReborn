using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Numerics;
using System.Text;

namespace AAReborn.Formats.Original.Models;

internal sealed record XlModel
{
    private const int MaximumFileBytes = 128 * 1024 * 1024;
    private const int MaximumNameBytes = 4096;
    private const int ShiftJisCodePage = 932;
    private const uint MinimumVersion = 1;
    private const uint ExtendedHeaderVersion = 2;
    private const uint HemisphereLightingVersion = 3;
    private const uint LightFlagsVersion = 4;
    private const uint LightOrientationVersion = 5;
    private const int LightRangeAndConeScalarCount = 7;

    public uint GlobalAmbient
    {
        get;
    }
    public IReadOnlyList<XlLight> Lights
    {
        get;
    }

    private XlModel(uint ambient, XlLight[] lights)
    {
        GlobalAmbient = ambient;
        Lights = new ReadOnlyCollection<XlLight>(lights);
    }

    public static XlModel Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        var lightingFileSpan = bytes.AsSpan();

        return Read(lightingFileSpan);
    }

    public static XlModel Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaximumFileBytes)
        {
            throw new InvalidDataException("The AA2 lighting file exceeds the supported size.");
        }

        return new Reader(bytes).ReadModel();
    }

    private ref struct Reader
    {
        private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(
            ShiftJisCodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;
        private int _offset;
        private readonly ReadOnlySpan<byte> _bytes;

        public Reader(ReadOnlySpan<byte> bytes)
        {
            _bytes = bytes;
        }

        public XlModel ReadModel()
        {
            uint version = UInt32();
            if (version is < MinimumVersion or > LightOrientationVersion)
            {
                throw new InvalidDataException("Unsupported AA2 lighting version.");
            }

            _ = Byte();
            uint ambient = UInt32();
            if (version >= ExtendedHeaderVersion)
                _ = UInt32();

            if (version >= HemisphereLightingVersion)
            {
                _ = UInt32();
                _ = UInt32();
                _ = UInt32();
                _ = UInt32();
            }

            var lights = new XlLight[Byte()];
            for (int i = 0; i < lights.Length; i++)
            {
                lights[i] = ReadLight(version);
            }

            if (_offset != _bytes.Length)
            {
                throw new InvalidDataException("Unexpected data after the AA2 lighting records.");
            }

            return new XlModel(ambient, lights);
        }

        private XlLight ReadLight(uint version)
        {
            // Native 0x606650: complemented length-prefixed names, kind, D3DLIGHT9, matrix.
            string name = Name();
            string attachment = Name();
            byte engineKind = Byte();
            uint d3dType = UInt32();
            var diffuse = Vector4();
            var specular = Vector4();
            var ambient = Vector4();
            // Rendering uses the matrix and attachment. Validate the disk vectors, range, falloff, attenuation and cone angles before reading the matrix.
            _ = Vector3();
            _ = Vector3();
            for (int scalar = 0; scalar < LightRangeAndConeScalarCount; scalar++)
                _ = Float();

            float matrixM11 = Float();
            float matrixM12 = Float();
            float matrixM13 = Float();
            float matrixM14 = Float();
            float matrixM21 = Float();
            float matrixM22 = Float();
            float matrixM23 = Float();
            float matrixM24 = Float();
            float matrixM31 = Float();
            float matrixM32 = Float();
            float matrixM33 = Float();
            float matrixM34 = Float();
            float matrixM41 = Float();
            float matrixM42 = Float();
            float matrixM43 = Float();
            float matrixM44 = Float();
            var matrix = new Matrix4x4(
                matrixM11,
                matrixM12,
                matrixM13,
                matrixM14,
                matrixM21,
                matrixM22,
                matrixM23,
                matrixM24,
                matrixM31,
                matrixM32,
                matrixM33,
                matrixM34,
                matrixM41,
                matrixM42,
                matrixM43,
                matrixM44);
            if (version >= ExtendedHeaderVersion)
                _ = UInt32();

            byte flags = version >= LightFlagsVersion ? Byte() : (byte)0;
            float? pitch = null, yaw = null, roll = null;
            Vector3? translation = null;
            if (version >= LightOrientationVersion)
            {
                // 0x483870 passes runtime +0x178/+0x174/+0x17c as yaw/pitch/roll.
                pitch = Float();
                yaw = Float();
                roll = Float();
                translation = Vector3();
            }

            return new XlLight(
                name,
                attachment,
                engineKind,
                d3dType,
                diffuse,
                specular,
                ambient,
                matrix,
                flags,
                pitch,
                yaw,
                roll,
                translation);
        }

        private string Name()
        {
            uint nameByteCount = UInt32();
            if (nameByteCount > MaximumNameBytes)
            {
                throw new InvalidDataException("The AA2 lighting name exceeds the supported size.");
            }

            int nameLength = (int)nameByteCount;
            byte[] encoded = Take(nameLength).ToArray();
            for (int i = 0; i < encoded.Length; i++)
            {
                encoded[i] = (byte)~encoded[i];
            }

            try
            {
                return ShiftJis.GetString(encoded).TrimEnd('\0');
            }
            catch (DecoderFallbackException error)
            {
                throw new InvalidDataException("Invalid AA2 lighting name encoding.", error);
            }
        }

        private byte Byte()
        {
            return Take(1)[0];
        }

        private uint UInt32()
        {
            var field = Take(sizeof(uint));

            return BinaryPrimitives.ReadUInt32LittleEndian(field);
        }

        private float Float()
        {
            var field = Take(sizeof(float));
            float decodedLightingScalar = BinaryPrimitives.ReadSingleLittleEndian(field);

            return float.IsFinite(decodedLightingScalar) ? decodedLightingScalar :
                throw new InvalidDataException("Invalid AA2 lighting number.");
        }

        private Vector3 Vector3()
        {
            float x = Float();
            float y = Float();
            float z = Float();

            return new(x, y, z);
        }

        private Vector4 Vector4()
        {
            float x = Float();
            float y = Float();
            float z = Float();
            float w = Float();

            return new(
                x,
                y,
                z,
                w);
        }

        private ReadOnlySpan<byte> Take(int byteCount)
        {
            if ((uint)byteCount > (uint)(_bytes.Length - _offset))
            {
                throw new EndOfStreamException("Truncated AA2 lighting data.");
            }

            var takenBytes = _bytes.Slice(_offset, byteCount);
            _offset += byteCount;

            return takenBytes;
        }
    }
}

internal sealed record XlLight(
    string Name,
    string Attachment,
    byte EngineKind,
    uint D3DType,
    Vector4 Diffuse,
    Vector4 Specular,
    Vector4 Ambient,
    Matrix4x4 OriginalMatrix,
    byte Flags,
    float? Pitch,
    float? Yaw,
    float? Roll,
    Vector3? Translation);
