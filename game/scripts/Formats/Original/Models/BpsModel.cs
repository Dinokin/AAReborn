using System.Buffers.Binary;
using System.Text;
using Godot;

namespace AAReborn.Formats.Original.Models;

internal enum BpsShape
{
    Sphere = 0,
    Capsule = 1,
    Box = 2
}

internal enum BpsMotionState : byte
{
    Default = 0,
    Kinematic = 1,
    Revision = 2
}

internal enum BpsSkirtChain
{
    Other,
    Front,
    FrontRight,
    FrontLeft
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
    private const int BodyMotionStateOffset = 12;
    private const int BodyFactorBytes = 25;
    private const int BodyReservedBytes = 13;
    private const int AttachmentReservedBytes = 8;
    private const int ModelNameBytes = 260;
    private const float LegacyGravity = -9.8f;

    public static BpsModel Read(byte[] bytes)
    {
        var stream = new MemoryStream(bytes, false);
        using var reader = new BinaryReader(stream);
        int version = reader.ReadInt32();

        if (version is < 0 or > MaximumVersion)
            throw new InvalidDataException("Unsupported character physics version.");

        var bodies = new BpsBody[Count(reader, MinimumBodyBytes)];

        for (var i = 0; i < bodies.Length; i++)
        {
            var shape = (BpsShape)reader.ReadInt32();
            string name = ReadName(reader);
            int bodyByteCount = version == 0 ? LegacyBodyBytes : BodyBytes;
            ReadOnlySpan<byte> bodyFields = ReadFields(bodyByteCount);
            Vector3 angles = Vector(bodyFields, 12);
            Basis basis = Euler(angles);
            Vector3 position = Vector(bodyFields, 0);
            var local = new Transform3D(basis, position);
            Vector3 size = Vector(bodyFields, 24);
            float radius = Float(bodyFields, 45);
            float mass = Float(bodyFields, 49);
            float linearDamping = Float(bodyFields, 53);
            float angularDamping = Float(bodyFields, 57);
            float friction = Float(bodyFields, 61);
            float restitution = Float(bodyFields, 65);
            float gravity = version == 0 ? LegacyGravity : Float(bodyFields, 70);
            ReadOnlySpan<byte> groupField = bodyFields[36..];
            ushort group = BinaryPrimitives.ReadUInt16LittleEndian(groupField);
            ReadOnlySpan<byte> collidesWithField = bodyFields[38..];
            ushort collidesWith = BinaryPrimitives.ReadUInt16LittleEndian(collidesWithField);
            bool writeback = bodyFields[44] != 0;
            bodies[i] = new BpsBody(name, shape, local, size, radius, mass, linearDamping, angularDamping, friction, restitution, gravity, group, collidesWith, writeback);
        }

        var joints = new BpsJoint[Count(reader, JointBytes)];

        for (var i = 0; i < joints.Length; i++)
        {
            ReadOnlySpan<byte> jointFields = ReadFields(JointBytes);
            int type = BinaryPrimitives.ReadInt32LittleEndian(jointFields);
            ReadOnlySpan<byte> firstEndpointField = jointFields[sizeof(int)..];
            int bodyAIndex = BinaryPrimitives.ReadInt32LittleEndian(firstEndpointField);
            ReadOnlySpan<byte> secondEndpointField = jointFields[(2 * sizeof(int))..];
            int bodyBIndex = BinaryPrimitives.ReadInt32LittleEndian(secondEndpointField);

            if ((uint)bodyAIndex >= bodies.Length || (uint)bodyBIndex >= bodies.Length || bodyAIndex == bodyBIndex)
                throw new InvalidDataException("Invalid character physics joint endpoints.");

            Vector3 angles = Vector(jointFields, 24);
            Basis basis = Euler(angles);
            Vector3 position = Vector(jointFields, 12);
            var local = new Transform3D(basis, position);
            Vector3 linearLower = Vector(jointFields, 48);
            Vector3 linearUpper = Vector(jointFields, 36);
            Vector3 angularLower = Vector(jointFields, 72);
            Vector3 angularUpper = Vector(jointFields, 60);
            Vector3 linearDamping = Vector(jointFields, 84);
            Vector3 angularDamping = Vector(jointFields, 96);
            Vector3 linearStiffness = Vector(jointFields, 108);
            Vector3 angularStiffness = Vector(jointFields, 120);
            joints[i] = new BpsJoint(type, bodyAIndex, bodyBIndex, local, linearLower, linearUpper, angularLower, angularUpper, linearDamping, angularDamping, linearStiffness, angularStiffness);
        }

        if (version >= 2)
        {
            for (var i = 0; i < bodies.Length; i++)
            {
                bodies[i] = bodies[i] with { CopyTranslation = reader.ReadByte() != 0 };
                reader.ReadByte();
            }

            for (var i = 0; i < joints.Length; i++)
            {
                ReadOnlySpan<byte> attachmentFields = ReadFields(JointAttachmentBytes);

                if (attachmentFields[16] == 1)
                {
                    Vector3 parentAngles = Vector(attachmentFields, 17);
                    joints[i] = joints[i] with { ParentBasis = Euler(parentAngles) };
                }

                if (version == 7)
                {
                    Skip(reader, Count(reader, 1));
                    Skip(reader, AttachmentReservedBytes);
                }
            }

            Skip(reader, ModelNameBytes);
        }

        if (version >= 3)
            for (var i = 0; i < bodies.Length; i++)
            {
                ReadOnlySpan<byte> revisionFields = ReadFields(BodyRevisionBytes);

                bodies[i] = bodies[i] with
                {
                    AngularFactor = Vector(revisionFields, 0),
                    MotionState = (BpsMotionState)revisionFields[BodyMotionStateOffset],
                    // AA2's 0x62b8ce call puts the first triplet in the lower slots.
                    RevisionLower = RevisionAngles(revisionFields, 14),
                    RevisionUpper = RevisionAngles(revisionFields, 26),
                    PositionLower = Vector(revisionFields, 38),
                    PositionUpper = Vector(revisionFields, 50)
                };
            }

        if (version >= 4)
            for (var i = 0; i < bodies.Length; i++)
            {
                BpsBody body = bodies[i];
                bool scaleShape = reader.ReadByte() != 0;
                bool localGravity = body.LocalGravity;
                Vector3 linearFactor = body.LinearFactor;

                if (version >= 5)
                {
                    ReadOnlySpan<byte> factors = ReadFields(BodyFactorBytes);
                    localGravity = factors[0] != 0;
                    linearFactor = Vector(factors, 13);
                }

                if (version >= 6)
                    Skip(reader, BodyReservedBytes);

                BpsSkirtChain skirtChain = body.SkirtChain;

                if (version == 7)
                {
                    skirtChain = ReadName(reader).Trim() switch
                    {
                        "0" => BpsSkirtChain.Front,
                        "1" => BpsSkirtChain.FrontRight,
                        "2" => BpsSkirtChain.FrontLeft,
                        _ => BpsSkirtChain.Other
                    };

                    Skip(reader, AttachmentReservedBytes);
                }

                bodies[i] = body with { ScaleShape = scaleShape, LocalGravity = localGravity, LinearFactor = linearFactor, SkirtChain = skirtChain };
            }

        if (reader.BaseStream.Position != bytes.Length)
            throw new InvalidDataException("Unexpected character physics data.");

        return new BpsModel(bodies, joints);

        ReadOnlySpan<byte> ReadFields(int length)
        {
            var position = (int)stream.Position;
            Skip(reader, length);

            return bytes.AsSpan(position, length);
        }
    }

    private static Basis Euler(Vector3 angles) => Basis.FromEuler(angles, EulerOrder.Zyx);

    // The native motion state clamps in Y, Z, X order before rebuilding an XYZ basis.
    private static Vector3 RevisionAngles(ReadOnlySpan<byte> fields, int offset)
    {
        Vector3 stored = Vector(fields, offset);

        return new Vector3(stored.Z, stored.X, stored.Y);
    }

    private static Vector3 Vector(ReadOnlySpan<byte> recordFieldBytes, int offset)
    {
        float x = Float(recordFieldBytes, offset);
        int yByteOffset = offset + sizeof(float);
        float y = Float(recordFieldBytes, yByteOffset);
        int zByteOffset = offset + 2 * sizeof(float);
        float z = Float(recordFieldBytes, zByteOffset);

        return new Vector3(x, y, z);
    }

    private static float Float(ReadOnlySpan<byte> recordFieldBytes, int offset)
    {
        ReadOnlySpan<byte> field = recordFieldBytes[offset..];
        float decodedPhysicsScalar = BinaryPrimitives.ReadSingleLittleEndian(field);

        return float.IsFinite(decodedPhysicsScalar) ? decodedPhysicsScalar : throw new InvalidDataException("Invalid character physics number.");
    }

    private static int Count(BinaryReader reader, int minimumRecordBytes)
    {
        int count = reader.ReadInt32();

        if (count < 0 || count > (reader.BaseStream.Length - reader.BaseStream.Position) / minimumRecordBytes || count > MaximumRecords)
            throw new InvalidDataException("Invalid character physics count.");

        return count;
    }

    private static void Skip(BinaryReader reader, int byteCount)
    {
        Stream stream = reader.BaseStream;

        if (byteCount > stream.Length - stream.Position)
            throw new EndOfStreamException();

        stream.Position += byteCount;
    }

    private static byte[] Read(BinaryReader reader, int byteCount)
    {
        byte[] bytes = reader.ReadBytes(byteCount);

        return bytes.Length == byteCount ? bytes : throw new EndOfStreamException();
    }

    private static string ReadName(BinaryReader reader)
    {
        int nameByteCount = Count(reader, 1);
        byte[] name = Read(reader, nameByteCount);

        for (var i = 0; i < name.Length; i++)
            name[i] ^= byte.MaxValue;

        return Encoding.Latin1.GetString(name.AsSpan().TrimEnd((byte)0));
    }
}

internal sealed record BpsBody(string Name, BpsShape Shape, Transform3D Local, Vector3 Size, float Radius, float Mass, float LinearDamping, float AngularDamping, float Friction, float Restitution, float Gravity, ushort Group, ushort CollidesWith, bool Writeback)
{
    public bool CopyTranslation { get; init; }

    public BpsSkirtChain SkirtChain { get; init; }

    public bool ScaleShape { get; init; }

    public bool LocalGravity { get; init; }

    public BpsMotionState MotionState { get; init; }

    public bool Revision => MotionState == BpsMotionState.Revision;

    public Vector3 RevisionLower { get; init; }

    public Vector3 RevisionUpper { get; init; }

    public Vector3 PositionLower { get; init; }

    public Vector3 PositionUpper { get; init; }

    public Vector3 AngularFactor { get; init; } = Vector3.One;

    public Vector3 LinearFactor { get; init; } = Vector3.One;
}

internal sealed record BpsJoint(int Type, int BodyAIndex, int BodyBIndex, Transform3D Local, Vector3 LinearLower, Vector3 LinearUpper, Vector3 AngularLower, Vector3 AngularUpper, Vector3 LinearDamping, Vector3 AngularDamping, Vector3 LinearStiffness, Vector3 AngularStiffness)
{
    public Basis? ParentBasis { get; init; }
}