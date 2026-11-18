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
    internal bool IsReplacement
    {
        get; init;
    }
    private const int MaximumBytes = 128 * 1024 * 1024;

    public static XxModel Read(byte[] bytes, CardModelOverrides? overrides = null, string modelName = "")
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length > MaximumBytes)
        {
            throw new InvalidDataException("The AA2 model exceeds the supported size.");
        }

        return new Reader(bytes).ReadModel(overrides, modelName);
    }

    private sealed class Reader(byte[] bytes)
    {
        private const int MaximumFrameDepth = 128;
        private const int ObjectOverrideFormat = 8;
        private const int MaximumNameBytes = 4096;
        private const int ShiftJisCodePage = 932;
        private const int HeaderBytes = 26;
        private const int MinimumMaterialBytes = 240;
        private const int MinimumTextureBytes = 41;
        private const int TextureMetadataBytes = 33;
        private const int FooterBytes = 10;
        private const int BoundsBytes = 24;
        private const int MinimumBoneBytes = 72;
        private const int TriangleIndices = 3;
        private const int VertexExtraBytes = 20;
        private const int SurfaceExtraBytes = 100;
        private const int ShadowSurfaceBytes = 284;
        private const int MaterialTextureCount = 4;
        private const int MaterialSlotBytes = 88;
        private const int SecondaryTextureSlot = 1;
        private const int TextureCoordinateFlagOffset = 3;
        private const float OutlineRateScale = 0.5f;
        private const int NoMaterial = -1;
        private static readonly Encoding ShiftJis = CodePagesEncodingProvider.Instance.GetEncoding(ShiftJisCodePage)!;

        private int _offset;
        private int _format;
        private int VertexBytes
        {
            get
            {
                return _format == 1 ? 52 : 70;
            }
        }

        public XxModel ReadModel(CardModelOverrides? overrides, string modelName)
        {
            var header = Take(HeaderBytes);
            _format = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (_format is not (1 or >= 5 and <= 8) || header[4] != 0)
            {
                throw new InvalidDataException("Unsupported AA2 model format.");
            }

            var root = ReadFrame(1);
            Skip(sizeof(uint)); // Material section metadata.
            var materials = new XxMaterial[ReadCount("materials", MinimumMaterialBytes)];
            for (int i = 0; i < materials.Length; i++)
            {
                materials[i] = ReadMaterial();
            }

            var textures = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            int textureCount = ReadCount("textures", MinimumTextureBytes);
            for (int i = 0; i < textureCount; i++)
            {
                string name = ReadName();
                Skip(TextureMetadataBytes); // Texture metadata and checksum.
                int computedLength = ReadCount("image bytes", 1);
                var image = Take(computedLength);
                // Some modded models repeat a texture name. Keep the first embedded image.
                if (!textures.ContainsKey(name))
                {
                    global::System.Collections.Generic.Dictionary<string, byte[]> receiverTextures = textures;
                    string computedKey = name;
                    byte[] computedValue = image.ToArray();
                    receiverTextures.Add(computedKey, computedValue);
                }
            }

            if (_format != 1)
            {
                Skip(FooterBytes); // Footer.
            }

            if (_offset != bytes.Length)
            {
                throw new InvalidDataException("Unexpected data after the AA2 model footer.");
            }

            if (_format == ObjectOverrideFormat && overrides is { HasObjectOverrides: true })
            {
                root = ApplyObjectOverrides(root, overrides);
            }
            ValidateMaterialIndices(root, materials.Length);
            root = overrides?.ApplyTransforms(root, modelName) ?? root;
            var model = new XxModel(root, materials, textures)
            {
                Name = modelName
            };

            return overrides?.ApplySubmeshRules(model) ?? model;
        }

        private static XxFrame ApplyObjectOverrides(XxFrame frame, CardModelOverrides overrides)
        {
            if (overrides.FindObject(frame.Name) is { } replacement)
            {
                var reader = new Reader(replacement.Bytes)
                {
                    _format = ObjectOverrideFormat
                };
                var parsed = reader.ReadFrame(1);
                if (reader._offset != replacement.Bytes.Length)
                {
                    throw new InvalidDataException($"Unexpected data after AA2U object '{replacement.Name}'.");
                }

                return MarkObjectReplacement(parsed);
            }
            if (frame.Children.Length == 0)
            {
                return frame;
            }

            var children = frame.Children.Select(
                child => ApplyObjectOverrides(child, overrides)).ToArray();

            return frame with
            {
                Children = children
            };
        }

        private static XxFrame MarkObjectReplacement(XxFrame frame)
        {
            return frame with
            {
                IsObjectReplacement = true,
                Children = Array.ConvertAll(
                    frame.Children,
                    MarkObjectReplacement)
            };
        }

        private XxFrame ReadFrame(int depth)
        {
            if (depth > MaximumFrameDepth)
            {
                throw new InvalidDataException("The AA2 model frame hierarchy is too deep.");
            }

            string name = ReadName();
            int computedRecordSize = _format >= 7 ? 200 : _format == 6 ? 136 : 132;
            int childCount = ReadCount("child frames", computedRecordSize);
            var transform = ReadTransform();
            int computedLength2 = _format >= 7 ? 32 : 16;
            Skip(computedLength2);
            int minimumSurfaceBytes = _format switch
            {
                1 => 28,
                5 => 212,
                6 => 240,
                7 => 480,
                8 => 501,
                _ => throw new InvalidDataException("Unsupported AA2 model format.")
            };
            int surfaceCount = ReadCount("surfaces", minimumSurfaceBytes);
            Skip(BoundsBytes); // Bounds.
            int computedLength3 = _format >= 7 ? 64 : 16;
            var meshFlags = Take(computedLength3);
            bool hidden = meshFlags[0] != 0;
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
                int computedLength4 = duplicateVertexCount * VertexBytes;
                Skip(computedLength4);
                bones = new XxBone[ReadCount("bones", MinimumBoneBytes)];
                for (int i = 0; i < bones.Length; i++)
                {
                    string boneName = ReadName();
                    int index = ReadInt32();
                    var bind = ReadTransform();
                    bones[i] = new XxBone(boneName, bind)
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
                    Hidden = hidden,
                    Toon = toon,
                    ShadowReceiver = shadowReceiver
                };
            }

            // Grow as frames are consumed so nested counts cannot repeatedly reserve the same input bytes.
            var children = new List<XxFrame>();
            for (int i = 0; i < childCount; i++)
            {
                global::System.Collections.Generic.List<global::XxFrame> receiverChildren = children;
                int computedDepth = depth + 1;
                global::XxFrame computedItem = ReadFrame(computedDepth);
                receiverChildren.Add(computedItem);
            }

            string computedName = name;
            global::Godot.Transform3D computedTransform = transform;
            global::XxSurface[] computedSurfaces = surfaces;
            global::XxBone[] computedBones = bones;
            global::XxFrame[] computedChildren = children.ToArray();

            return new XxFrame(
                computedName,
                computedTransform,
                computedSurfaces,
                computedBones,
                computedChildren)
            {
                Hidden = hidden,
                Toon = toon,
                ShadowReceiver = shadowReceiver
            };
        }

        private XxSurface ReadSurface(int extraUvCount)
        {
            int computedLength5 = _format >= 7 ? 64 : 16;
            var flags = Take(computedLength5);
            int materialIndex = ReadInt32();
            int indexCount = ReadCount("triangle indices", sizeof(ushort));
            if (indexCount % TriangleIndices != 0)
            {
                throw new InvalidDataException("An AA2 model surface has an incomplete triangle.");
            }

            int computedLength6 = indexCount * sizeof(ushort);
            var encodedIndices = Take(computedLength6);
            var vertices = new XxVertex[ReadCount("vertices", VertexBytes)];
            for (int i = 0; i < vertices.Length; i++)
            {
                int computedLength7 = _format == 1 ? 4 : 2;
                Skip(computedLength7); // Native vertex ID.
                var position = ReadVector3();
                var weights = ReadVector3();
                var boneIndexField = Take(sizeof(uint));
                uint boneIndices = BinaryPrimitives.ReadUInt32LittleEndian(boneIndexField);
                var normal = ReadVector3();
                float computedX = ReadFloat();
                float computedY = ReadFloat();
                var uv = new Vector2(computedX, computedY);
                if (_format != 1)
                {
                    Skip(VertexExtraBytes);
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
                var indexField = encodedIndices[(i * sizeof(ushort))..];
                int index = BinaryPrimitives.ReadUInt16LittleEndian(indexField);
                if (index >= vertices.Length)
                {
                    throw new InvalidDataException("An AA2 model triangle references a missing vertex.");
                }

                indices[i] = index;
            }

            var edge = _format >= 7 ? Take(VertexExtraBytes) : default;
            int uvBytesPerVertex = extraUvCount * 2 * sizeof(float);
            if ((long)vertices.Length * uvBytesPerVertex > bytes.Length - _offset)
            {
                throw new InvalidDataException("The AA2 model's extra UV data is truncated.");
            }

            int computedLength8 = vertices.Length * uvBytesPerVertex;
            Skip(computedLength8);

            if (_format != 1)
            {
                Skip(SurfaceExtraBytes);
            }

            int surfaceDataBytes = _format switch
            {
                1 => 0,
                5 => 84,
                6 => 112,
                7 or 8 => ShadowSurfaceBytes,
                _ => throw new InvalidDataException("Unsupported AA2 model format.")
            };
            var surfaceData = Take(surfaceDataBytes);
            XxHairGloss? sphericalGloss = null;
            if (_format >= 8)
            {
                bool spherical = Take(1)[0] != 0;
                string reference = ReadName();
                var gloss = Take(16);
                if (spherical)
                {
                    string computedReferenceFrame = reference;
                    float computedX13 = Scalar(gloss, 0);
                    float computedY11 = Scalar(gloss, 4);
                    float computedZ5 = Scalar(gloss, 8);
                    global::Godot.Vector3 computedOffset15 = new Vector3(computedX13, computedY11,
                        computedZ5);
                    float computedDotLimit = Scalar(gloss, 12);
                    sphericalGloss = new XxHairGloss(computedReferenceFrame, computedOffset15, computedDotLimit);
                }
            }

            XxOutline? outline = null;
            if (_format >= 7 && (flags[3] & 1) != 0)
            {
                float computedR = Scalar(edge, 0);
                float computedG = Scalar(edge, 4);
                float computedB = Scalar(edge, 8);
                var color = new Color(computedR, computedG, computedB);
                float computedValue2 = Scalar(surfaceData, 28);
                float max = Mathf.Clamp(computedValue2, 0, 1);
                float computedValue3 = Scalar(surfaceData, 52);
                float min = Mathf.Clamp(computedValue3, 0, max);
                global::Godot.Color computedColor4 = color;
                float computedRate = Scalar(edge, 16) * OutlineRateScale;
                var limits = new Vector2(min, max);
                outline = new XxOutline(computedColor4, computedRate, limits);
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
                ShadowReceiver = surfaceData.Length >= ShadowSurfaceBytes && surfaceData[280] != 0,
                ShadowColor = surfaceData.Length >= ShadowSurfaceBytes ? ReadShadowColor(surfaceData) : Colors.Transparent,
                ShadowFacing = surfaceData.Length >= ShadowSurfaceBytes ? Scalar(surfaceData, 272) : 0,
                ShadowBlur = surfaceData.Length >= ShadowSurfaceBytes ? Scalar(surfaceData, 276) : 0,
            };
        }

        private static float Scalar(ReadOnlySpan<byte> data, int offset)
        {
            var field = data[offset..];
            float value = BinaryPrimitives.ReadSingleLittleEndian(field);

            return float.IsFinite(value) ? value : 0;
        }

        private static Color ReadShadowColor(ReadOnlySpan<byte> data)
        {
            float red = Scalar(data, 256);
            float green = Scalar(data, 260);
            float blue = Scalar(data, 264);
            float alpha = Scalar(data, 268);

            return new Color(
                red,
                green,
                blue,
                alpha);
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
            var textures = new string[MaterialTextureCount];
            var textureBlends = new byte[MaterialTextureCount];
            var textureCoordinates = new XxTextureCoordinates[MaterialTextureCount];
            for (int i = 0; i < textures.Length; i++)
            {
                textures[i] = ReadName();
                var flags = Take(16);
                textureBlends[i] = flags[0];
                textureCoordinates[i] = (XxTextureCoordinates)flags[TextureCoordinateFlagOffset];
            }
            var slots = Take(MaterialSlotBytes);
            int secondaryTextureIndex = slots[SecondaryTextureSlot];

            string computedName2 = name;
            global::Godot.Color computedColor = color;
            string computedTexture = Slot(slots[0]) ?? "";
            global::Godot.Color computedAmbient = ambient;
            global::Godot.Color computedEmissive = emissive;
            global::Godot.Color computedSpecular = specular;
            float computedPower = power;
            string? computedGloss = Slot(slots[3]);

            return new XxMaterial(
                computedName2,
                computedColor,
                computedTexture,
                computedAmbient,
                computedEmissive,
                computedSpecular,
                computedPower,
                computedGloss)
            {
                SecondaryLayer = ReadSecondaryLayer()
            };

            XxTextureLayer? ReadSecondaryLayer()
            {
                int index = secondaryTextureIndex;
                string? texture = Slot(index);
                if (string.IsNullOrEmpty(texture))
                {
                    return null;
                }

                var blend = textureBlends[index] switch
                {
                    0 or 1 or 6 or 8 or 9 => XxTextureBlend.Multiply,
                    2 => XxTextureBlend.AddSigned,
                    3 => XxTextureBlend.MultiplyTwice,
                    4 => XxTextureBlend.LitMultiplyTwice,
                    5 => XxTextureBlend.Screen,
                    7 or 10 => XxTextureBlend.Add,
                    11 => XxTextureBlend.Subtract,
                    12 => XxTextureBlend.ReverseSubtract,
                    _ => XxTextureBlend.Disabled,
                };

                return new XxTextureLayer(texture, blend, textureCoordinates[index]);
            }

            string? Slot(int index)
            {
                return index < textures.Length ? textures[index] : null;
            }
        }

        private Color ReadColor()
        {
            float computedX4 = ReadFloat();
            float computedR2 = MathF.Abs(computedX4);
            float computedX5 = ReadFloat();
            float computedG2 = MathF.Abs(computedX5);
            float computedX6 = ReadFloat();
            float computedB2 = MathF.Abs(computedX6);
            float computedX7 = ReadFloat();
            float computedA = MathF.Abs(computedX7);

            return new(
                computedR2,
                computedG2,
                computedB2,
                computedA);
        }

        private static void ValidateMaterialIndices(XxFrame frame, int materialCount)
        {
            foreach (var surface in frame.Surfaces)
            {
                if (surface.MaterialIndex < NoMaterial || surface.MaterialIndex >= materialCount)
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
            Skip(sizeof(float));
            var y = ReadVector3();
            Skip(sizeof(float));
            var z = ReadVector3();
            Skip(sizeof(float));
            var origin = ReadVector3();
            Skip(sizeof(float));

            return new Transform3D(
                x,
                y,
                z,
                origin);
        }

        private Vector3 ReadVector3()
        {
            float computedX2 = ReadFloat();
            float computedY2 = ReadFloat();
            float computedZ = ReadFloat();

            return new(computedX2, computedY2, computedZ);
        }

        private string ReadName()
        {
            int length = ReadNameLength();
            var decoded = Take(length).ToArray();
            for (int i = 0; i < decoded.Length; i++)
            {
                decoded[i] = (byte)~decoded[i];
            }

            return ShiftJis.GetString(decoded).TrimEnd('\0');
        }

        private void SkipName()
        {
            int computedLength9 = ReadNameLength();
            Skip(computedLength9);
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
                string computedMessage4 = $"Invalid AA2 model count for {field}.";
                throw new InvalidDataException(computedMessage4);
            }

            return count;
        }

        private float ReadFloat()
        {
            var field = Take(sizeof(float));
            float value = BinaryPrimitives.ReadSingleLittleEndian(field);
            if (!float.IsFinite(value))
            {
                throw new InvalidDataException("The AA2 model contains a non-finite number.");
            }

            return value;
        }

        private ushort ReadUInt16()
        {
            var field = Take(sizeof(ushort));

            return BinaryPrimitives.ReadUInt16LittleEndian(field);
        }

        private int ReadInt32()
        {
            var field = Take(sizeof(int));

            return BinaryPrimitives.ReadInt32LittleEndian(field);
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
    internal bool IsObjectReplacement
    {
        get; init;
    }
    public bool Hidden
    {
        get; init;
    }
    public bool Toon
    {
        get; init;
    }
    public bool ShadowReceiver
    {
        get; init;
    }
    public bool AauTransformParent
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
    public float ShadowBlur
    {
        get; init;
    }
    public bool HasShadowOverride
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
internal enum XxTextureCoordinates
{
    Uv = 0,
    CameraNormal = 1,
    CameraPosition = 2,
    CameraReflection = 3,
}

internal enum XxTextureBlend
{
    Multiply = 0,
    AddSigned = 1,
    MultiplyTwice = 2,
    LitMultiplyTwice = 3,
    Screen = 4,
    Add = 5,
    Subtract = 6,
    ReverseSubtract = 7,
    Disabled = 255,
}

internal sealed record XxTextureLayer(string Name, XxTextureBlend Blend, XxTextureCoordinates Coordinates);
internal readonly record struct XxMaterial(
    string Name,
    Color Color,
    string Texture,
    Color Ambient,
    Color Emissive,
    Color Specular,
    float Power,
    string? Gloss)
{
    internal XxTextureLayer? SecondaryLayer
    {
        get; init;
    }
}
