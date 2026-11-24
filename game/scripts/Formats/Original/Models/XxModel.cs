using System.Buffers.Binary;
using System.Text;
using Godot;

namespace AAReborn.Formats.Original.Models;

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
    private const int ObjectOverrideFormat = 8;
    internal bool SupportsObjectOverrides
    {
        get; private init;
    }

    private const int MaximumBytes = 128 * 1024 * 1024;

    internal static XxModel DecodeNative(byte[] bytes, string modelName)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length > MaximumBytes)
        {
            throw new InvalidDataException("The AA2 model exceeds the supported size.");
        }

        return new Reader(bytes).ReadModel(modelName);
    }

    internal static XxFrame DecodeReplacementFrame(byte[] bytes, string name)
    {
        return Reader.ReadReplacementFrame(bytes, name);
    }

    internal void ValidateMaterialIndices()
    {
        Reader.ValidateMaterialIndices(Root, Materials.Length);
    }

    private sealed class Reader(byte[] bytes)
    {
        private const int MaximumFrameDepth = 128;

        private const int MaximumNameBytes = 4096;
        private const int ShiftJisCodePage = 932;
        private const int HeaderBytes = 26;
        private const int MinimumMaterialBytes = 240;
        private const int MinimumTextureBytes = 41;
        private const int TextureMetadataBytes = 33;
        private const int FooterBytes = 10;
        private const int MinimumBoneBytes = 72;
        private const int TriangleIndices = 3;
        private const int VertexExtraBytes = 20;
        private const int SurfaceExtraBytes = 100;
        private const int ShadowSurfaceBytes = 284;
        private const int MaterialTextureCount = 4;
        private const int MaterialSlotBytes = 88;
        private const int SecondaryTextureSlot = 1;
        private const int ToonRampTextureSlot = 2;
        private const int TextureCoordinateFlagOffset = 3;
        private const int MeshStencilOffset = 14;
        private const int FrameSortedDrawOffset = 1;
        private const int FrameDrawPriorityOffset = 4;
        private const int MeshDisableSortedDepthTestOffset = 3;
        private const int MeshShadowFlagsOffset = 9;
        private const byte MeshCastsShadow = 2;
        private const byte MeshReceivesShadow = 4;
        private const int SurfaceDrawPriorityOffset = 1;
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

        public XxModel ReadModel(string modelName)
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
                int imageByteCount = ReadCount("image bytes", 1);
                var image = Take(imageByteCount);
                // Some modded models repeat a texture name. Keep the first embedded image.
                if (!textures.ContainsKey(name))
                {
                    global::System.Collections.Generic.Dictionary<string, byte[]> textureDictionary = textures;
                    string textureName = name;
                    byte[] imageBytes = image.ToArray();
                    textureDictionary.Add(textureName, imageBytes);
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

            return new(root, materials, textures)
            {
                Name = modelName,
                SupportsObjectOverrides = _format == ObjectOverrideFormat
            };
        }

        internal static XxFrame ReadReplacementFrame(byte[] bytes, string name)
        {
            var reader = new Reader(bytes) { _format = ObjectOverrideFormat };
            var frame = reader.ReadFrame(1);
            if (reader._offset != bytes.Length)
                throw new InvalidDataException($"Unexpected data after AA2U object '{name}'.");

            return MarkObjectReplacement(frame);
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
            int minimumChildFrameBytes = _format >= 7 ? 200 : _format == 6 ? 136 : 132;
            int childCount = ReadCount("child frames", minimumChildFrameBytes);
            var transform = ReadTransform();
            int postTransformByteCount = _format >= 7 ? 32 : 16;
            var frameFlags = Take(postTransformByteCount);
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
            var boundsMin = ReadVector3();
            var boundsMax = ReadVector3();
            int meshFlagByteCount = _format >= 7 ? 64 : 16;
            var meshFlags = Take(meshFlagByteCount);
            XxSortedDraw? sortedDraw = frameFlags[FrameSortedDrawOffset] == 0 ? null : new(
                frameFlags[FrameDrawPriorityOffset],
                boundsMin,
                boundsMax,
                meshFlags[MeshDisableSortedDepthTestOffset] == 1);
            bool hidden = meshFlags[0] != 0;
            bool toon = meshFlags[4] == 1;
            bool castsShadow = (meshFlags[MeshShadowFlagsOffset] & MeshCastsShadow) != 0;
            bool shadowReceiver = (meshFlags[MeshShadowFlagsOffset] & MeshReceivesShadow) != 0;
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
                    surfaces[i] = ReadSurface(extraUvCount, new(meshFlags[MeshStencilOffset]));
                }

                int duplicateVertexCount = ReadUInt16();
                Skip(8);
                int duplicateVertexByteCount = duplicateVertexCount * VertexBytes;
                Skip(duplicateVertexByteCount);
                bones = new XxBone[ReadCount("bones", MinimumBoneBytes)];
                for (int i = 0; i < bones.Length; i++)
                {
                    string boneName = ReadName();
                    int vertexBoneIndex = ReadInt32();
                    var bind = ReadTransform();
                    bones[i] = new XxBone(boneName, bind)
                    {
                        VertexBoneIndex = vertexBoneIndex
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
                    CastsShadow = castsShadow,
                    ShadowReceiver = shadowReceiver,
                    SortedDraw = sortedDraw
                };
            }

            // Grow as frames are consumed so nested counts cannot repeatedly reserve the same input bytes.
            var children = new List<XxFrame>();
            for (int i = 0; i < childCount; i++)
            {
                global::System.Collections.Generic.List<global::AAReborn.Formats.Original.Models.XxFrame> childFrames = children;
                int childDepth = depth + 1;
                global::AAReborn.Formats.Original.Models.XxFrame childFrame = ReadFrame(childDepth);
                childFrames.Add(childFrame);
            }

            string frameName = name;
            global::Godot.Transform3D frameTransform = transform;
            global::AAReborn.Formats.Original.Models.XxSurface[] frameSurfaces = surfaces;
            global::AAReborn.Formats.Original.Models.XxBone[] frameBones = bones;
            global::AAReborn.Formats.Original.Models.XxFrame[] childArray = children.ToArray();

            return new XxFrame(
                frameName,
                frameTransform,
                frameSurfaces,
                frameBones,
                childArray)
            {
                Hidden = hidden,
                Toon = toon,
                CastsShadow = castsShadow,
                ShadowReceiver = shadowReceiver,
                SortedDraw = sortedDraw
            };
        }

        private XxSurface ReadSurface(int extraUvCount, XxMeshStencil stencil)
        {
            int surfaceFlagByteCount = _format >= 7 ? 64 : 16;
            var flags = Take(surfaceFlagByteCount);
            int materialIndex = ReadInt32();
            int indexCount = ReadCount("triangle indices", sizeof(ushort));
            if (indexCount % TriangleIndices != 0)
            {
                throw new InvalidDataException("An AA2 model surface has an incomplete triangle.");
            }

            int indexByteCount = indexCount * sizeof(ushort);
            var encodedIndices = Take(indexByteCount);
            var vertices = new XxVertex[ReadCount("vertices", VertexBytes)];
            for (int i = 0; i < vertices.Length; i++)
            {
                int vertexIdByteCount = _format == 1 ? 4 : 2;
                Skip(vertexIdByteCount); // Native vertex ID.
                var position = ReadVector3();
                var weights = ReadVector3();
                var boneIndexField = Take(sizeof(uint));
                uint boneIndices = BinaryPrimitives.ReadUInt32LittleEndian(boneIndexField);
                var normal = ReadVector3();
                float u = ReadFloat();
                float v = ReadFloat();
                var uv = new Vector2(u, v);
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
                int vertexIndex = BinaryPrimitives.ReadUInt16LittleEndian(indexField);
                if (vertexIndex >= vertices.Length)
                {
                    throw new InvalidDataException("An AA2 model triangle references a missing vertex.");
                }

                indices[i] = vertexIndex;
            }

            var edge = _format >= 7 ? Take(VertexExtraBytes) : default;
            int uvBytesPerVertex = extraUvCount * 2 * sizeof(float);
            if ((long)vertices.Length * uvBytesPerVertex > bytes.Length - _offset)
            {
                throw new InvalidDataException("The AA2 model's extra UV data is truncated.");
            }

            int extraUvByteCount = vertices.Length * uvBytesPerVertex;
            Skip(extraUvByteCount);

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
                    string glossReferenceFrame = reference;
                    float glossOffsetX = Scalar(gloss, 0);
                    float glossOffsetY = Scalar(gloss, 4);
                    float glossOffsetZ = Scalar(gloss, 8);
                    global::Godot.Vector3 glossLocalOffset = new Vector3(glossOffsetX, glossOffsetY,
                        glossOffsetZ);
                    float glossDotLimit = Scalar(gloss, 12);
                    sphericalGloss = new XxHairGloss(glossReferenceFrame, glossLocalOffset, glossDotLimit);
                }
            }

            XxOutline? outline = null;
            if (_format >= 7 && (flags[3] & 1) != 0)
            {
                float outlineRed = Scalar(edge, 0);
                float outlineGreen = Scalar(edge, 4);
                float outlineBlue = Scalar(edge, 8);
                var color = new Color(outlineRed, outlineGreen, outlineBlue);
                float storedOutlineMaximum = Scalar(surfaceData, 28);
                float max = Mathf.Clamp(storedOutlineMaximum, 0, 1);
                float storedOutlineMinimum = Scalar(surfaceData, 52);
                float min = Mathf.Clamp(storedOutlineMinimum, 0, max);
                global::Godot.Color outlineColor = color;
                float outlineRate = Scalar(edge, 16) * OutlineRateScale;
                var limits = new Vector2(min, max);
                outline = new XxOutline(outlineColor, outlineRate, limits);
            }

            return new XxSurface(
                materialIndex,
                indices,
                vertices,
                flags[0])
            {
                Stencil = stencil,
                TwoSided = flags[2] != 0,
                MorphNormals = (flags[11] & 0x10) == 0,
                AlphaCutoff = (flags[0] & 0x40) != 0 ? flags[8] : (byte)0,
                Outline = outline,
                DrawPriority = flags[SurfaceDrawPriorityOffset],
                Gloss = (flags[10] & 1) != 0,
                SphericalGloss = sphericalGloss,
                ShadowReceiver = surfaceData.Length >= ShadowSurfaceBytes && surfaceData[280] != 0,
                ShadowColor = surfaceData.Length >= ShadowSurfaceBytes ? ReadShadowColor(surfaceData) : Colors.Transparent,
                ShadowFacing = surfaceData.Length >= ShadowSurfaceBytes ? Scalar(surfaceData, 272) : 0,
                ShadowBlur = surfaceData.Length >= ShadowSurfaceBytes ? Scalar(surfaceData, 276) : 0,
            };
        }

        private static float Scalar(ReadOnlySpan<byte> fieldBlockSpan, int offset)
        {
            var field = fieldBlockSpan[offset..];
            float decodedSurfaceScalar = BinaryPrimitives.ReadSingleLittleEndian(field);

            return float.IsFinite(decodedSurfaceScalar) ? decodedSurfaceScalar : 0;
        }

        private static Color ReadShadowColor(ReadOnlySpan<byte> surfaceFieldSpan)
        {
            float red = Scalar(surfaceFieldSpan, 256);
            float green = Scalar(surfaceFieldSpan, 260);
            float blue = Scalar(surfaceFieldSpan, 264);
            float alpha = Scalar(surfaceFieldSpan, 268);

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

            string materialName = name;
            global::Godot.Color diffuseColor = color;
            string diffuseTextureName = Slot(slots[0]) ?? "";
            global::Godot.Color ambientColor = ambient;
            global::Godot.Color emissiveColor = emissive;
            global::Godot.Color specularColor = specular;
            float specularPower = power;
            string? glossTextureName = Slot(slots[3]);

            return new XxMaterial(
                materialName,
                diffuseColor,
                diffuseTextureName,
                ambientColor,
                emissiveColor,
                specularColor,
                specularPower,
                glossTextureName)
            {
                SecondaryLayer = ReadSecondaryLayer(),
                ToonRamp = Slot(slots[ToonRampTextureSlot])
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
            float storedRed = ReadFloat();
            float red = MathF.Abs(storedRed);
            float storedGreen = ReadFloat();
            float green = MathF.Abs(storedGreen);
            float storedBlue = ReadFloat();
            float blue = MathF.Abs(storedBlue);
            float storedAlpha = ReadFloat();
            float alpha = MathF.Abs(storedAlpha);

            return new(
                red,
                green,
                blue,
                alpha);
        }

        internal static void ValidateMaterialIndices(XxFrame frame, int materialCount)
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
            float x = ReadFloat();
            float y = ReadFloat();
            float z = ReadFloat();

            return new(x, y, z);
        }

        private string ReadName()
        {
            int nameByteCount = ReadNameLength();
            var decoded = Take(nameByteCount).ToArray();
            for (int i = 0; i < decoded.Length; i++)
            {
                decoded[i] = (byte)~decoded[i];
            }

            return ShiftJis.GetString(decoded).TrimEnd('\0');
        }

        private void SkipName()
        {
            int nameByteCount = ReadNameLength();
            Skip(nameByteCount);
        }

        private int ReadNameLength()
        {
            int nameByteCount = ReadCount("name bytes", 1);
            if (nameByteCount > MaximumNameBytes)
            {
                throw new InvalidDataException("An AA2 model name exceeds the supported length.");
            }

            return nameByteCount;
        }

        private int ReadCount(string fieldName, int recordSize)
        {
            int count = ReadInt32();
            if (count < 0 || count > (bytes.Length - _offset) / recordSize)
            {
                string invalidCountMessage = $"Invalid AA2 model count for {fieldName}.";
                throw new InvalidDataException(invalidCountMessage);
            }

            return count;
        }

        private float ReadFloat()
        {
            var field = Take(sizeof(float));
            float decodedModelScalar = BinaryPrimitives.ReadSingleLittleEndian(field);
            if (!float.IsFinite(decodedModelScalar))
            {
                throw new InvalidDataException("The AA2 model contains a non-finite number.");
            }

            return decodedModelScalar;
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

        private void Skip(int byteCount)
        {
            Take(byteCount);
        }

        private ReadOnlySpan<byte> Take(int byteCount)
        {
            if ((uint)byteCount > bytes.Length - _offset)
            {
                throw new InvalidDataException("The AA2 model is truncated.");
            }

            var takenBytes = bytes.AsSpan(_offset, byteCount);
            _offset += byteCount;

            return takenBytes;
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
    internal XxSortedDraw? SortedDraw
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
    internal bool CastsShadow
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
    private const byte DisabledFlag = 1;

    internal bool Disabled => (Flags & DisabledFlag) != 0;

    internal byte DrawPriority
    {
        get; init;
    }
    internal XxMeshStencil Stencil
    {
        get; init;
    }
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

internal readonly record struct XxSortedDraw(byte Priority, Vector3 BoundsMin, Vector3 BoundsMax, bool DisableDepthTest);

internal enum XxStencilOperation
{
    None,
    Write,
    Read
}

internal readonly record struct XxMeshStencil(byte Flags)
{
    private enum Mode : byte
    {
        Unmarked = 0,
        Write = 1,
        WriteAlternate = 2,
        Read = 3
    }

    private const byte ModeMask = 3;
    private const byte OutlineWriteFlag = 4;
    private const int ReferenceShift = 3;

    internal int Reference => (Flags >> ReferenceShift) + 1;

    internal XxStencilOperation Operation(bool outline)
    {
        // AA2Play 0x5dd890 and 0x5f5430 use mesh byte 14 for the stencil test and outline pass.
        return (Mode)(Flags & ModeMask) switch
        {
            Mode.Write or Mode.WriteAlternate when outline || (Flags & OutlineWriteFlag) == 0 => XxStencilOperation.Write,
            Mode.Read => XxStencilOperation.Read,
            _ => XxStencilOperation.None
        };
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
    public int VertexBoneIndex
    {
        get; init;
    }
}

internal readonly record struct XxOutline(Color Color, float Rate, Vector2 Limits);
internal readonly record struct XxHairGloss(string ReferenceFrame, Vector3 LocalOffset, float DotLimit);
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
    internal string? ToonRamp
    {
        get; init;
    }
}
