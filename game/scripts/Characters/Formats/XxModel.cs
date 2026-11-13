using System.Buffers.Binary;
using System.Text;
using Godot;

internal sealed record XxModel(XxFrame Root, XxMaterial[] Materials, Dictionary<string, byte[]> Textures)
{
    public string Name
    {
        get;
        init;
    } = "";
    private const int MaximumBytes = 128 * 1024 * 1024;

    public static XxModel Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length > MaximumBytes)
        {
            throw new InvalidDataException("The AA2 model exceeds the supported size.");
        }

        return new Reader(bytes).ReadModel();
    }

    private sealed class Reader(byte[] bytes)
    {
        private const int MaximumFrameDepth = 128;
        private const int MaximumNameBytes = 4096;
        private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

        private int _offset;
        private int _format;
        private int VertexBytes
        {
            get
            {
                return _format == 1 ? 52 : 70;
            }
        }

        public XxModel ReadModel()
        {
            var header = Take(26);
            _format = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (_format is not (1 or >= 5 and <= 8) || header[4] != 0)
            {
                throw new InvalidDataException("Unsupported AA2 model format.");
            }

            var root = ReadFrame(1);
            Skip(4); // Material section metadata.
            var materials = new XxMaterial[ReadCount("materials", 240)];
            for (int i = 0; i < materials.Length; i++)
            {
                materials[i] = ReadMaterial();
            }

            var textures = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            int textureCount = ReadCount("textures", 41);
            for (int i = 0; i < textureCount; i++)
            {
                string name = ReadName();
                Skip(33); // Texture metadata and checksum.
                var image = Take(ReadCount("image bytes", 1));
                // Some modded models repeat a texture name. Keep the first embedded image.
                if (!textures.ContainsKey(name))
                {
                    textures.Add(name, image.ToArray());
                }
            }

            if (_format != 1)
            {
                Skip(10); // Footer.
            }

            if (_offset != bytes.Length)
            {
                throw new InvalidDataException("Unexpected data after the AA2 model footer.");
            }

            ValidateMaterialIndices(root, materials.Length);

            return new XxModel(root, materials, textures);
        }

        private XxFrame ReadFrame(int depth)
        {
            if (depth > MaximumFrameDepth)
            {
                throw new InvalidDataException("The AA2 model frame hierarchy is too deep.");
            }

            string name = ReadName();
            int childCount = ReadCount("child frames", _format >= 7 ? 200 : _format == 6 ? 136 : 132);
            var transform = ReadTransform();
            Skip(_format >= 7 ? 32 : 16);
            int minimumSurfaceBytes = _format switch
            {
                1 => 28,
                5 => 212,
                6 => 240,
                7 => 480,
                _ => 501
            };
            int surfaceCount = ReadCount("surfaces", minimumSurfaceBytes);
            Skip(24); // Bounds.
            var meshFlags = Take(_format >= 7 ? 64 : 16);
            bool toon = meshFlags[4] == 1;
            bool shadowReceiver = (meshFlags[9] & 4) != 0;
            if (_format >= 6)
            {
                SkipName();
            }

            XxSurface[] surfaces = [];
            XxBone[] bones = [];
            if (surfaceCount != 0)
            {
                int extraUvCount = Take(1)[0];
                surfaces = new XxSurface[surfaceCount];
                for (int i = 0; i < surfaces.Length; i++)
                {
                    surfaces[i] = ReadSurface(extraUvCount);
                }

                int duplicateVertexCount = ReadUInt16();
                Skip(8);
                Skip(duplicateVertexCount * VertexBytes);
                bones = new XxBone[ReadCount("bones", 72)];
                for (int i = 0; i < bones.Length; i++)
                {
                    string boneName = ReadName();
                    int index = ReadInt32();
                    bones[i] = new XxBone(boneName, ReadTransform())
                    {
                        Index = index
                    };
                }
            }

            if (childCount == 0)
            {
                return new XxFrame(
                    name,
                    transform,
                    surfaces,
                    bones,
                    [])
                {
                    Toon = toon,
                    ShadowReceiver = shadowReceiver
                };
            }

            // Grow as frames are consumed so nested counts cannot repeatedly reserve the same input bytes.
            var children = new List<XxFrame>();
            for (int i = 0; i < childCount; i++)
            {
                children.Add(ReadFrame(depth + 1));
            }

            return new XxFrame(
                name,
                transform,
                surfaces,
                bones,
                children.ToArray())
            {
                Toon = toon,
                ShadowReceiver = shadowReceiver
            };
        }

        private XxSurface ReadSurface(int extraUvCount)
        {
            var flags = Take(_format >= 7 ? 64 : 16);
            int materialIndex = ReadInt32();
            int indexCount = ReadCount("triangle indices", sizeof(ushort));
            if (indexCount % 3 != 0)
            {
                throw new InvalidDataException("An AA2 model surface has an incomplete triangle.");
            }

            var encodedIndices = Take(indexCount * sizeof(ushort));
            var vertices = new XxVertex[ReadCount("vertices", VertexBytes)];
            for (int i = 0; i < vertices.Length; i++)
            {
                Skip(_format == 1 ? 4 : 2); // Native vertex ID.
                var position = ReadVector3();
                var weights = ReadVector3();
                uint boneIndices = BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
                var normal = ReadVector3();
                var uv = new Vector2(ReadFloat(), ReadFloat());
                if (_format != 1)
                {
                    Skip(20);
                }

                vertices[i] = new XxVertex(
                    position,
                    normal,
                    uv,
                    weights,
                    boneIndices);
            }

            var indices = new int[indexCount];
            for (int i = 0; i < indices.Length; i++)
            {
                int index = BinaryPrimitives.ReadUInt16LittleEndian(encodedIndices[(i * sizeof(ushort))..]);
                if (index >= vertices.Length)
                {
                    throw new InvalidDataException("An AA2 model triangle references a missing vertex.");
                }

                indices[i] = index;
            }

            var edge = _format >= 7 ? Take(20) : default;
            int uvBytesPerVertex = extraUvCount * 2 * sizeof(float);
            if ((long)vertices.Length * uvBytesPerVertex > bytes.Length - _offset)
            {
                throw new InvalidDataException("The AA2 model's extra UV data is truncated.");
            }

            Skip(vertices.Length * uvBytesPerVertex);

            if (_format != 1)
            {
                Skip(100);
            }

            var surfaceData = Take(_format switch
            {
                1 => 0,
                6 => 112,
                >= 7 => 284,
                _ => 84
            });
            XxHairGloss? sphericalGloss = null;
            if (_format >= 8)
            {
                bool spherical = Take(1)[0] != 0;
                string reference = ReadName();
                var gloss = Take(16);
                if (spherical)
                {
                    sphericalGloss = new XxHairGloss(reference, new Vector3(Scalar(gloss, 0), Scalar(gloss, 4),
                        Scalar(gloss, 8)), Scalar(gloss, 12));
                }
            }

            XxOutline? outline = null;
            if (_format >= 7 && (flags[3] & 1) != 0)
            {
                var color = new Color(Scalar(edge, 0), Scalar(edge, 4), Scalar(edge, 8));
                float max = Mathf.Clamp(Scalar(surfaceData, 28), 0, 1);
                float min = Mathf.Clamp(Scalar(surfaceData, 52), 0, max);
                outline = new XxOutline(color, Scalar(edge, 16) * 0.5f, new Vector2(min, max));
            }

            return new XxSurface(
                materialIndex,
                indices,
                vertices,
                flags[0])
            {
                TwoSided = flags[2] != 0,
                MorphNormals = (flags[11] & 0x10) == 0,
                AlphaCutoff = (flags[0] & 0x40) != 0 ? flags[8] : (byte)0,
                Outline = outline,
                Gloss = (flags[10] & 1) != 0,
                SphericalGloss = sphericalGloss,
                ShadowReceiver = surfaceData.Length >= 284 && surfaceData[280] != 0,
                ShadowColor = surfaceData.Length >= 284 ? new Color(
                    Scalar(surfaceData, 256),
                    Scalar(surfaceData, 260),
                    Scalar(surfaceData, 264),
                    Scalar(surfaceData, 268)) : Colors.Transparent,
                ShadowFacing = surfaceData.Length >= 284 ? Scalar(surfaceData, 272) : 0,
            };
        }

        private static float Scalar(ReadOnlySpan<byte> data, int offset)
        {
            float value = BinaryPrimitives.ReadSingleLittleEndian(data[offset..]);

            return float.IsFinite(value) ? value : 0;
        }

        private XxMaterial ReadMaterial()
        {
            string name = ReadName();
            // AA2 writes the diffuse color as negative RGBA components.
            var color = ReadColor();
            var ambient = ReadColor();
            var specular = ReadColor();
            var emissive = ReadColor();
            float power = ReadFloat();
            var textures = new string[4];
            for (int i = 0; i < textures.Length; i++)
            {
                textures[i] = ReadName();
                Skip(16);
            }
            var slots = Take(88);

            return new XxMaterial(
                name,
                color,
                Slot(slots[0]) ?? "",
                ambient,
                emissive,
                specular,
                power,
                Slot(slots[3]));

            string? Slot(int index)
            {
                return index < textures.Length ? textures[index] : null;
            }
        }

        private Color ReadColor()
        {
            return new(
                MathF.Abs(ReadFloat()),
                MathF.Abs(ReadFloat()),
                MathF.Abs(ReadFloat()),
                MathF.Abs(ReadFloat()));
        }

        private static void ValidateMaterialIndices(XxFrame frame, int materialCount)
        {
            foreach (var surface in frame.Surfaces)
            {
                if (surface.MaterialIndex < -1 || surface.MaterialIndex >= materialCount)
                {
                    throw new InvalidDataException("An AA2 model surface references a missing material.");
                }
            }

            foreach (var child in frame.Children)
            {
                ValidateMaterialIndices(child, materialCount);
            }
        }

        private Transform3D ReadTransform()
        {
            // Native matrices use row vectors. Godot takes the rows as basis columns and origin.
            var x = ReadVector3();
            Skip(4);
            var y = ReadVector3();
            Skip(4);
            var z = ReadVector3();
            Skip(4);
            var origin = ReadVector3();
            Skip(4);

            return new Transform3D(
                x,
                y,
                z,
                origin);
        }

        private Vector3 ReadVector3()
        {
            return new(ReadFloat(), ReadFloat(), ReadFloat());
        }

        private string ReadName()
        {
            var decoded = Take(ReadNameLength()).ToArray();
            for (int i = 0; i < decoded.Length; i++)
            {
                decoded[i] = (byte)~decoded[i];
            }

            return ShiftJis.GetString(decoded).TrimEnd('\0');
        }

        private void SkipName()
        {
            Skip(ReadNameLength());
        }

        private int ReadNameLength()
        {
            int length = ReadCount("name bytes", 1);
            if (length > MaximumNameBytes)
            {
                throw new InvalidDataException("An AA2 model name exceeds the supported length.");
            }

            return length;
        }

        private int ReadCount(string field, int recordSize)
        {
            int count = ReadInt32();
            if (count < 0 || count > (bytes.Length - _offset) / recordSize)
            {
                throw new InvalidDataException($"Invalid AA2 model count for {field}.");
            }

            return count;
        }

        private float ReadFloat()
        {
            float value = BinaryPrimitives.ReadSingleLittleEndian(Take(4));
            if (!float.IsFinite(value))
            {
                throw new InvalidDataException("The AA2 model contains a non-finite number.");
            }

            return value;
        }

        private ushort ReadUInt16()
        {
            return BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
        }

        private int ReadInt32()
        {
            return BinaryPrimitives.ReadInt32LittleEndian(Take(4));
        }

        private void Skip(int length)
        {
            Take(length);
        }

        private ReadOnlySpan<byte> Take(int length)
        {
            if ((uint)length > bytes.Length - _offset)
            {
                throw new InvalidDataException("The AA2 model is truncated.");
            }

            var result = bytes.AsSpan(_offset, length);
            _offset += length;

            return result;
        }
    }
}

internal sealed record XxFrame(
    string Name,
    Transform3D Transform,
    XxSurface[] Surfaces,
    XxBone[] Bones,
    XxFrame[] Children)
{
    public bool Toon
    {
        get; init;
    }
    public bool ShadowReceiver
    {
        get; init;
    }
}

internal sealed record XxSurface(
    int MaterialIndex,
    int[] Indices,
    XxVertex[] Vertices,
    byte Flags)
{
    public bool TwoSided
    {
        get; init;
    }
    public bool MorphNormals
    {
        get; init;
    }
    public byte AlphaCutoff
    {
        get; init;
    }
    public XxOutline? Outline
    {
        get; init;
    }
    public bool Gloss
    {
        get; init;
    }
    public XxHairGloss? SphericalGloss
    {
        get; init;
    }
    public bool ShadowReceiver
    {
        get; init;
    }
    public Color ShadowColor
    {
        get; init;
    }
    public float ShadowFacing
    {
        get; init;
    }
}

internal readonly record struct XxVertex(
    Vector3 Position,
    Vector3 Normal,
    Vector2 Uv,
    Vector3 Weights,
    uint BoneIndices);

internal readonly record struct XxBone(string Name, Transform3D Bind)
{
    public int Index
    {
        get; init;
    }
}

internal readonly record struct XxOutline(Color Color, float Rate, Vector2 Limits);
internal readonly record struct XxHairGloss(string ReferenceFrame, Vector3 Offset, float DotLimit);
internal readonly record struct XxMaterial(
    string Name,
    Color Color,
    string Texture,
    Color Ambient,
    Color Emissive,
    Color Specular,
    float Power,
    string? Gloss);
