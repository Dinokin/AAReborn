using System.Buffers.Binary;
using System.Text;
using Godot;

internal enum BpsShape
{
    Sphere = 0,
    Capsule = 1,
    Box = 2
}

internal sealed record BpsModel(BpsBody[] Bodies, BpsJoint[] Joints)
{
    private const int MaximumRecords = 2048;
    private const int MaximumVersion = 7;
    private const int MinimumBodyBytes = 78;
    private const int LegacyBodyBytes = 70;
    private const int BodyBytes = 74;
    private const int JointBytes = 132;
    private const int JointAttachmentBytes = 29;
    private const int BodyRevisionBytes = 62;
    private const int BodyFactorBytes = 25;
    private const int BodyReservedBytes = 13;
    private const int AttachmentReservedBytes = 8;
    private const int ModelNameBytes = 260;
    private const float LegacyGravity = -9.8f;

    public static BpsModel Read(byte[] bytes)
    {
        var stream = new MemoryStream(bytes, writable: false);
        using var reader = new BinaryReader(stream);
        int version = reader.ReadInt32();
        if (version is < 0 or > MaximumVersion)
        {
            throw new InvalidDataException("Unsupported character physics version.");
        }

        var bodies = new BpsBody[Count(reader, MinimumBodyBytes)];
        for (int i = 0; i < bodies.Length; i++)
        {
            var shape = (BpsShape)reader.ReadInt32();
            string name = ReadName(reader);
            global::System.IO.BinaryReader computedReader = reader;
            int computedLength = version == 0 ? LegacyBodyBytes : BodyBytes;
            var fields = Read(computedReader, computedLength);
            var angles = Vector(fields, 12);
            var basis = Euler(angles);
            var position = Vector(fields, 0);
            var local = new Transform3D(basis, position);
            var size = Vector(fields, 24);
            float radius = Float(fields, 45);
            float mass = Float(fields, 49);
            float linearDamping = Float(fields, 53);
            float angularDamping = Float(fields, 57);
            float friction = Float(fields, 61);
            float restitution = Float(fields, 65);
            float gravity = version == 0 ? LegacyGravity : Float(fields, 70);
            var groupField = fields.AsSpan(36);
            ushort group = BinaryPrimitives.ReadUInt16LittleEndian(groupField);
            var collidesWithField = fields.AsSpan(38);
            ushort collidesWith = BinaryPrimitives.ReadUInt16LittleEndian(collidesWithField);
            bool writeback = fields[44] != 0;
            bodies[i] = new BpsBody(
                name,
                shape,
                local,
                size,
                radius,
                mass,
                linearDamping,
                angularDamping,
                friction,
                restitution,
                gravity,
                group,
                collidesWith,
                writeback);
        }
        var joints = new BpsJoint[Count(reader, JointBytes)];
        for (int i = 0; i < joints.Length; i++)
        {
            var fields = Read(reader, JointBytes);
            int type = BinaryPrimitives.ReadInt32LittleEndian(fields);
            var firstEndpointField = fields.AsSpan(sizeof(int));
            int a = BinaryPrimitives.ReadInt32LittleEndian(firstEndpointField);
            var secondEndpointField = fields.AsSpan(2 * sizeof(int));
            int b = BinaryPrimitives.ReadInt32LittleEndian(secondEndpointField);
            if ((uint)a >= bodies.Length || (uint)b >= bodies.Length || a == b)
            {
                throw new InvalidDataException("Invalid character physics joint endpoints.");
            }

            var angles = Vector(fields, 24);
            var basis = Euler(angles);
            var position = Vector(fields, 12);
            var local = new Transform3D(basis, position);
            var linearLower = Vector(fields, 48);
            var linearUpper = Vector(fields, 36);
            var angularLower = Vector(fields, 72);
            var angularUpper = Vector(fields, 60);
            var linearDamping = Vector(fields, 84);
            var angularDamping = Vector(fields, 96);
            var linearStiffness = Vector(fields, 108);
            var angularStiffness = Vector(fields, 120);
            joints[i] = new BpsJoint(
                type,
                a,
                b,
                local,
                linearLower,
                linearUpper,
                angularLower,
                angularUpper,
                linearDamping,
                angularDamping,
                linearStiffness,
                angularStiffness);
        }
        if (version >= 2)
        {
            for (int i = 0; i < bodies.Length; i++)
            {
                bodies[i] = bodies[i] with
                {
                    CopyTranslation = reader.ReadByte() != 0
                };
                reader.ReadByte();
            }
            for (int i = 0; i < joints.Length; i++)
            {
                var fields = Read(reader, JointAttachmentBytes);
                if (fields[16] == 1)
                {
                    var parentAngles = Vector(fields, 17);
                    joints[i] = joints[i] with
                    {
                        ParentBasis = Euler(parentAngles)
                    };
                }

                if (version == 7)
                {
                    ReadName(reader);
                    Read(reader, AttachmentReservedBytes);
                }
            }
            Read(reader, ModelNameBytes);
        }
        if (version >= 3)
        {
            for (int i = 0; i < bodies.Length; i++)
            {
                var fields = Read(reader, BodyRevisionBytes);
                bodies[i] = bodies[i] with
                {
                    AngularFactor = Vector(fields, 0),
                    Revision = fields[12] == 2,
                    // AA2's 0x62b8ce call puts the first triplet in the lower slots.
                    RevisionLower = RevisionAngles(fields, 14),
                    RevisionUpper = RevisionAngles(fields, 26),
                    PositionLower = Vector(fields, 38),
                    PositionUpper = Vector(fields, 50),
                };
            }
        }

        if (version >= 4)
        {
            for (int i = 0; i < bodies.Length; i++)
            {
                var body = bodies[i] with
                {
                    ScaleShape = reader.ReadByte() != 0
                };
                if (version >= 5)
                {
                    var fields = Read(reader, BodyFactorBytes);
                    body = body with
                    {
                        LocalGravity = fields[0] != 0,
                        LinearFactor = Vector(fields, 13)
                    };
                }
                if (version >= 6)
                {
                    Read(reader, BodyReservedBytes);
                }

                if (version == 7)
                {
                    ReadName(reader);
                    Read(reader, AttachmentReservedBytes);
                }
                bodies[i] = body;
            }
        }

        if (reader.BaseStream.Position != bytes.Length)
        {
            throw new InvalidDataException("Unexpected character physics data.");
        }

        return new BpsModel(bodies, joints);
    }

    private static Basis Euler(Vector3 angles)
    {
        return Basis.FromEuler(angles, EulerOrder.Zyx);
    }

    // The native motion state clamps in Y, Z, X order before rebuilding an XYZ basis.
    private static Vector3 RevisionAngles(byte[] fields, int offset)
    {
        var stored = Vector(fields, offset);

        return new Vector3(stored.Z, stored.X, stored.Y);
    }

    private static Vector3 Vector(byte[] data, int offset)
    {
        float computedX = Float(data, offset);
        byte[] computedData3 = data;
        int computedOffset15 = offset + sizeof(float);
        float computedY = Float(computedData3, computedOffset15);
        byte[] computedData4 = data;
        int computedOffset16 = offset + 2 * sizeof(float);
        float computedZ = Float(computedData4, computedOffset16);

        return new(computedX, computedY, computedZ);
    }

    private static float Float(byte[] data, int offset)
    {
        var field = data.AsSpan(offset);
        float value = BinaryPrimitives.ReadSingleLittleEndian(field);

        return float.IsFinite(value) ? value : throw new InvalidDataException("Invalid character physics number.");
    }

    private static int Count(BinaryReader reader, int size)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / size || count > MaximumRecords)
        {
            throw new InvalidDataException("Invalid character physics count.");
        }

        return count;
    }

    private static byte[] Read(BinaryReader reader, int length)
    {
        byte[] bytes = reader.ReadBytes(length);

        return bytes.Length == length ? bytes : throw new EndOfStreamException();
    }

    private static string ReadName(BinaryReader reader)
    {
        global::System.IO.BinaryReader computedReader2 = reader;
        int computedLength2 = Count(reader, 1);
        byte[] name = Read(computedReader2, computedLength2);
        for (int i = 0; i < name.Length; i++)
        {
            name[i] ^= byte.MaxValue;
        }

        return Encoding.Latin1.GetString(name).TrimEnd('\0');
    }
}

internal sealed record BpsBody(
    string Name,
    BpsShape Shape,
    Transform3D Local,
    Vector3 Size,
    float Radius,
    float Mass,
    float LinearDamping,
    float AngularDamping,
    float Friction,
    float Restitution,
    float Gravity,
    ushort Group,
    ushort CollidesWith,
    bool Writeback)
{
    public bool CopyTranslation
    {
        get; init;
    }
    public bool ScaleShape
    {
        get; init;
    }
    public bool LocalGravity
    {
        get; init;
    }
    public bool Revision
    {
        get; init;
    }
    public Vector3 RevisionLower
    {
        get; init;
    }
    public Vector3 RevisionUpper
    {
        get; init;
    }
    public Vector3 PositionLower
    {
        get; init;
    }
    public Vector3 PositionUpper
    {
        get; init;
    }
    public Vector3 AngularFactor
    {
        get;
        init;
    } = Vector3.One;
    public Vector3 LinearFactor
    {
        get;
        init;
    } = Vector3.One;
}

internal sealed record BpsJoint(
    int Type,
    int A,
    int B,
    Transform3D Local,
    Vector3 LinearLower,
    Vector3 LinearUpper,
    Vector3 AngularLower,
    Vector3 AngularUpper,
    Vector3 LinearDamping,
    Vector3 AngularDamping,
    Vector3 LinearStiffness,
    Vector3 AngularStiffness)
{
    public Basis? ParentBasis
    {
        get; init;
    }
}
