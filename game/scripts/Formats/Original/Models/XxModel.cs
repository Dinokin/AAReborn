using System.Buffers.Binary;
using Godot;

namespace AAReborn.Formats.Original.Models;

internal sealed partial record XxModel(XxFrame Root, XxMaterial[] Materials, Dictionary<string, byte[]> Textures)
{
    private const int ObjectOverrideFormat = 8;
    private const int MaximumSupportedFormat = 8;

    private const int MaximumBytes = 128 * 1024 * 1024;

    public string Name { get; init; } = "";

    internal bool IsReplacement { get; init; }

    internal bool SupportsObjectOverrides { get; init; }

    internal static int? DetectFormat(ReadOnlySpan<byte> header)
    {
        if (header.Length <= sizeof(int) || header[sizeof(int)] != 0)
            return null;

        int format = BinaryPrimitives.ReadInt32LittleEndian(header);

        return format is 1 or >= 5 and <= MaximumSupportedFormat ? format : null;
    }

    internal static XxModel DecodeNative(byte[] bytes, string modelName, Func<string, byte[]?>? readGlobalTexture = null, bool skipTextures = false)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        if (bytes.Length > MaximumBytes)
            throw new InvalidDataException("The AA2 model exceeds the supported size.");

        return new Reader(bytes).ReadModel(modelName, readGlobalTexture, skipTextures);
    }

    internal static XxFrame DecodeReplacementFrame(byte[] bytes, string name) => Reader.ReadReplacementFrame(bytes, name);

    internal void ValidateMaterialIndices()
    {
        Reader.ValidateMaterialIndices(Root, Materials.Length);
    }
}

internal sealed record XxFrame(string Name, Transform3D Transform, XxSurface[] Surfaces, XxBone[] Bones, XxFrame[] Children)
{
    internal bool IsObjectReplacement { get; init; }

    internal XxSortedDraw? SortedDraw { get; init; }

    public bool Hidden { get; init; }

    public bool Toon { get; init; }

    public bool ShadowReceiver { get; init; }

    internal bool CastsShadow { get; init; }

    public bool AauTransformParent { get; init; }
}

internal sealed record XxSurface(int MaterialIndex, int[] Indices, XxVertex[] Vertices, byte Flags)
{
    private const byte DisabledFlag = 1;

    internal bool Disabled => (Flags & DisabledFlag) != 0;

    internal bool IsRenderable => !Disabled && MaterialIndex >= 0 && Indices.Length != 0 && Vertices.Length != 0;

    internal byte DrawPriority { get; init; }

    internal XxMeshStencil Stencil { get; init; }

    public bool TwoSided { get; init; }

    public bool MorphNormals { get; init; }

    public byte AlphaCutoff { get; init; }

    public XxOutline? Outline { get; init; }

    public bool Gloss { get; init; }

    public XxHairGloss? SphericalGloss { get; init; }

    public bool ShadowReceiver { get; init; }

    public Color ShadowColor { get; init; }

    public float ShadowFacing { get; init; }

    public float ShadowBlur { get; init; }

    public bool HasShadowOverride { get; init; }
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

    private enum Mode : byte
    {
        Unmarked = 0,
        Write = 1,
        WriteAlternate = 2,
        Read = 3
    }
}

internal readonly record struct XxVertex(Vector3 Position, Vector3 Normal, Vector2 Uv, Vector3 Weights, uint BoneIndices);

internal readonly record struct XxBone(string Name, Transform3D Bind)
{
    public int VertexBoneIndex { get; init; }
}

internal readonly record struct XxOutline(Color Color, float Rate, Vector2 Limits);
internal readonly record struct XxHairGloss(string ReferenceFrame, Vector3 LocalOffset, float DotLimit);

internal enum XxTextureCoordinates
{
    Uv = 0,
    CameraNormal = 1,
    CameraPosition = 2,
    CameraReflection = 3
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
    Disabled = 255
}

internal sealed record XxTextureLayer(string Name, XxTextureBlend Blend, XxTextureCoordinates Coordinates);

internal readonly record struct XxMaterial(string Name, Color Color, string Texture, Color Ambient, Color Emissive, Color Specular, float Power, string? Gloss)
{
    internal XxTextureLayer? SecondaryLayer { get; init; }

    internal string? ToonRamp { get; init; }
}