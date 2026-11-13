using System.Buffers.Binary;
using System.Text;
using Godot;

internal sealed record BpsModel(BpsBody[] Bodies, BpsJoint[] Joints)
{
    public static BpsModel Read(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes, writable: false));
        int version = reader.ReadInt32();
        if (version is < 0 or > 7)
        {
            throw new InvalidDataException("Unsupported character physics version.");
        }

        var bodies = new BpsBody[Count(reader, 78)];
        for (int i = 0; i < bodies.Length; i++)
        {
            int shape = reader.ReadInt32();
            string name = ReadName(reader);
            var fields = Read(reader, version == 0 ? 70 : 74);
            bodies[i] = new BpsBody(
                name,
                shape,
                new Transform3D(Euler(Vector(fields, 12)), Vector(fields, 0)),
                Vector(fields, 24),
                Float(fields, 45),
                Float(fields, 49),
                Float(fields, 53),
                Float(fields, 57),
                Float(fields, 61),
                Float(fields, 65),
                version == 0 ? -9.8f : Float(fields, 70),
                BinaryPrimitives.ReadUInt16LittleEndian(fields.AsSpan(36)),
                BinaryPrimitives.ReadUInt16LittleEndian(fields.AsSpan(38)),
                fields[44] != 0);
        }
        var joints = new BpsJoint[Count(reader, 132)];
        for (int i = 0; i < joints.Length; i++)
        {
            var fields = Read(reader, 132);
            int type = BinaryPrimitives.ReadInt32LittleEndian(fields);
            int a = BinaryPrimitives.ReadInt32LittleEndian(fields.AsSpan(4));
            int b = BinaryPrimitives.ReadInt32LittleEndian(fields.AsSpan(8));
            if ((uint)a >= bodies.Length || (uint)b >= bodies.Length || a == b)
            {
                throw new InvalidDataException("Invalid character physics joint endpoints.");
            }

            joints[i] = new BpsJoint(
                type,
                a,
                b,
                new Transform3D(Euler(Vector(fields, 24)), Vector(fields, 12)),
                Vector(fields, 48),
                Vector(fields, 36),
                Vector(fields, 72),
                Vector(fields, 60),
                Vector(fields, 84),
                Vector(fields, 96),
                Vector(fields, 108),
                Vector(fields, 120));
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
                var fields = Read(reader, 29);
                if (fields[16] == 1)
                {
                    joints[i] = joints[i] with
                    {
                        ParentBasis = Euler(Vector(fields, 17))
                    };
                }

                if (version == 7)
                {
                    ReadName(reader);
                    Read(reader, 8);
                }
            }
            Read(reader, 260);
        }
        if (version >= 3)
        {
            for (int i = 0; i < bodies.Length; i++)
            {
                var fields = Read(reader, 62);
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
                    var fields = Read(reader, 25);
                    body = body with
                    {
                        LocalGravity = fields[0] != 0,
                        LinearFactor = Vector(fields, 13)
                    };
                }
                if (version >= 6)
                {
                    Read(reader, 13);
                }

                if (version == 7)
                {
                    ReadName(reader);
                    Read(reader, 8);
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
        return new(Float(data, offset), Float(data, offset + 4), Float(data, offset + 8));
    }

    private static float Float(byte[] data, int offset)
    {
        float value = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(offset));

        return float.IsFinite(value) ? value : throw new InvalidDataException("Invalid character physics number.");
    }

    private static int Count(BinaryReader reader, int size)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / size || count > 2048)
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
        byte[] name = Read(reader, Count(reader, 1));
        for (int i = 0; i < name.Length; i++)
        {
            name[i] ^= 0xff;
        }

        return Encoding.Latin1.GetString(name).TrimEnd('\0');
    }
}

internal sealed record BpsBody(
    string Name,
    int Shape,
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
