using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Numerics;
using System.Text;

internal sealed class XlModel
{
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
    public (uint First, uint Second, uint Third, uint Fourth)? Version3Fields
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
        (uint, uint, uint, uint)? version3,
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

        return Read(bytes.AsSpan());
    }

    public static XlModel Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > 128 * 1024 * 1024)
        {
            throw new InvalidDataException("The AA2 lighting file exceeds the supported size.");
        }

        return new Reader(bytes).ReadModel();
    }

    private ref struct Reader
    {
        private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(
            932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;
        private int _offset;
        private readonly ReadOnlySpan<byte> _bytes;

        public Reader(ReadOnlySpan<byte> bytes)
        {
            _bytes = bytes;
        }

        public XlModel ReadModel()
        {
            uint version = UInt32();
            if (version is < 1 or > 5)
            {
                throw new InvalidDataException("Unsupported AA2 lighting version.");
            }

            byte headerByte = Byte();
            uint ambient = UInt32();
            uint? version2 = version >= 2 ? UInt32() : null;
            // These header DWORDs are copied verbatim by 0x606650; their meaning is unconfirmed.
            (uint, uint, uint, uint)? version3 = version >= 3 ?
                (UInt32(), UInt32(), UInt32(), UInt32()) : null;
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
            var matrix = new Matrix4x4(
                Float(),
                Float(),
                Float(),
                Float(),
                Float(),
                Float(),
                Float(),
                Float(),
                Float(),
                Float(),
                Float(),
                Float(),
                Float(),
                Float(),
                Float(),
                Float());
            uint? version2 = version >= 2 ? UInt32() : null;
            byte flags = version >= 4 ? Byte() : (byte)0;
            float? pitch = null, yaw = null, roll = null;
            Vector3? translation = null;
            if (version >= 5)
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
            if (length > 4096)
            {
                throw new InvalidDataException("The AA2 lighting name exceeds the supported size.");
            }

            byte[] encoded = Take((int)length).ToArray();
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
            return BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
        }

        private float Float()
        {
            float value = BinaryPrimitives.ReadSingleLittleEndian(Take(4));

            return float.IsFinite(value) ? value :
                throw new InvalidDataException("Invalid AA2 lighting number.");
        }

        private Vector3 Vector3()
        {
            return new(Float(), Float(), Float());
        }

        private Vector4 Vector4()
        {
            return new(
                Float(),
                Float(),
                Float(),
                Float());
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
