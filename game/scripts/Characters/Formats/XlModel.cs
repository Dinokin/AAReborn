using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Numerics;
using System.Text;

internal sealed record XlModel
{
    private const int MaximumFileBytes = 128 * 1024 * 1024;
    private const int MaximumNameBytes = 4096;
    private const int ShiftJisCodePage = 932;
    private const uint MinimumVersion = 1;
    private const uint ExtendedHeaderVersion = 2;
    private const uint ExtraHeaderFieldsVersion = 3;
    private const uint LightFlagsVersion = 4;
    private const uint LightOrientationVersion = 5;

    public uint Version
    {
        get;
    }
    public byte HeaderByte
    {
        get;
    }
    public uint GlobalAmbient
    {
        get;
    }
    public uint? Version2DWORD
    {
        get;
    }
    public XlVersion3Fields? Version3Fields
    {
        get;
    }
    public IReadOnlyList<XlLight> Lights
    {
        get;
    }

    private XlModel(
        uint version,
        byte headerByte,
        uint ambient,
        uint? version2,
        XlVersion3Fields? version3,
        XlLight[] lights)
    {
        Version = version;
        HeaderByte = headerByte;
        GlobalAmbient = ambient;
        Version2DWORD = version2;
        Version3Fields = version3;
        Lights = new ReadOnlyCollection<XlLight>(lights);
    }

    public static XlModel Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        var data = bytes.AsSpan();

        return Read(data);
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

            byte headerByte = Byte();
            uint ambient = UInt32();
            uint? version2 = version >= ExtendedHeaderVersion ? UInt32() : null;
            // These header DWORDs are copied verbatim by 0x606650; their meaning is unconfirmed.
            XlVersion3Fields? version3 = null;
            if (version >= ExtraHeaderFieldsVersion)
            {
                uint first = UInt32();
                uint second = UInt32();
                uint third = UInt32();
                uint fourth = UInt32();
                version3 = new XlVersion3Fields(
                    first,
                    second,
                    third,
                    fourth);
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

            return new XlModel(
                version,
                headerByte,
                ambient,
                version2,
                version3,
                lights);
        }

        private XlLight ReadLight(uint version)
        {
            // Native 0x606650: complemented length-prefixed names, kind, D3DLIGHT9, matrix.
            string name = Name();
            string attachment = Name();
            byte kind = Byte();
            uint d3dType = UInt32();
            var diffuse = Vector4();
            var specular = Vector4();
            var ambient = Vector4();
            var position = Vector3();
            var direction = Vector3();
            float range = Float(), falloff = Float();
            float attenuation0 = Float(), attenuation1 = Float(), attenuation2 = Float();
            float theta = Float(), phi = Float();
            float computedM11 = Float();
            float computedM12 = Float();
            float computedM13 = Float();
            float computedM14 = Float();
            float computedM21 = Float();
            float computedM22 = Float();
            float computedM23 = Float();
            float computedM24 = Float();
            float computedM31 = Float();
            float computedM32 = Float();
            float computedM33 = Float();
            float computedM34 = Float();
            float computedM41 = Float();
            float computedM42 = Float();
            float computedM43 = Float();
            float computedM44 = Float();
            var matrix = new Matrix4x4(
                computedM11,
                computedM12,
                computedM13,
                computedM14,
                computedM21,
                computedM22,
                computedM23,
                computedM24,
                computedM31,
                computedM32,
                computedM33,
                computedM34,
                computedM41,
                computedM42,
                computedM43,
                computedM44);
            uint? version2 = version >= ExtendedHeaderVersion ? UInt32() : null;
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

            // Preserve disk fields. Native 0x606650 subsequently derives position and direction
            // from the row-major matrix and attachment; that belongs to the lighting consumer.
            return new XlLight(
                name,
                attachment,
                kind,
                d3dType,
                diffuse,
                specular,
                ambient,
                position,
                direction,
                range,
                falloff,
                attenuation0,
                attenuation1,
                attenuation2,
                theta,
                phi,
                matrix,
                version2,
                flags,
                pitch,
                yaw,
                roll,
                translation);
        }

        private string Name()
        {
            uint length = UInt32();
            if (length > MaximumNameBytes)
            {
                throw new InvalidDataException("The AA2 lighting name exceeds the supported size.");
            }

            int nameLength = (int)length;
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
            float value = BinaryPrimitives.ReadSingleLittleEndian(field);

            return float.IsFinite(value) ? value :
                throw new InvalidDataException("Invalid AA2 lighting number.");
        }

        private Vector3 Vector3()
        {
            float computedX = Float();
            float computedY = Float();
            float computedZ = Float();

            return new(computedX, computedY, computedZ);
        }

        private Vector4 Vector4()
        {
            float computedX2 = Float();
            float computedY2 = Float();
            float computedZ2 = Float();
            float computedW = Float();

            return new(
                computedX2,
                computedY2,
                computedZ2,
                computedW);
        }

        private ReadOnlySpan<byte> Take(int length)
        {
            if ((uint)length > (uint)(_bytes.Length - _offset))
            {
                throw new EndOfStreamException("Truncated AA2 lighting data.");
            }

            var result = _bytes.Slice(_offset, length);
            _offset += length;

            return result;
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
    Vector3 Position,
    Vector3 Direction,
    float Range,
    float Falloff,
    float Attenuation0,
    float Attenuation1,
    float Attenuation2,
    float Theta,
    float Phi,
    Matrix4x4 OriginalMatrix,
    uint? Version2DWORD,
    byte Flags,
    float? Pitch,
    float? Yaw,
    float? Roll,
    Vector3? Translation);

internal readonly record struct XlVersion3Fields(
    uint First,
    uint Second,
    uint Third,
    uint Fourth);
