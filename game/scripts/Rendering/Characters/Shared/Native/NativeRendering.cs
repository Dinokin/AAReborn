using System.Runtime.InteropServices;
using AAReborn.Formats.Original.Models;
using Godot;

namespace AAReborn.Rendering.Characters.Shared.Native;

internal static unsafe class NativeRendering
{
    internal static readonly Api* Runtime = (Api*)NativeApi.Rendering;

    internal static void CopyGeometry(XxVertex[] vertices, Vector3[] positions, Vector3[] normals)
    {
        if (vertices.Length < positions.Length || normals.Length != positions.Length)
            throw new InvalidDataException("Mismatched vertex channels.");

        fixed (XxVertex* source = vertices)
        {
            fixed (Vector3* points = positions, directions = normals)
            {
                var geometry = new Geometry
                {
                    Vertices = source,
                    Positions = points,
                    Normals = directions
                };

                Runtime->CopyGeometry(geometry, positions.Length);
            }
        }
    }

    internal static void UpdateTransforms(Span<DrawTransform> transforms, Span<DrawBounds> bounds, ulong camera, Vector3 eye)
    {
        fixed (DrawTransform* start = transforms)
        {
            fixed (DrawBounds* entries = bounds)
            {
                int failed = Runtime->UpdateTransforms(start, transforms.Length, entries, new DrawView(camera, eye, bounds.Length));

                if (failed >= 0)
                    throw new InvalidOperationException($"Failed to resolve draw bounds for character joint {bounds[failed].Bone}.");
            }
        }
    }

    internal static void SyncCasters(ShadowPair[] pairs)
    {
        fixed (ShadowPair* first = pairs)
        {
            Runtime->SyncCasters(first, pairs.Length);
        }
    }

    internal static void CopyWeights(MeshInstance3D source, MeshInstance3D destination)
    {
        Runtime->CopyWeights(source.GetInstanceId(), destination.GetInstanceId());
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Api
    {
        internal delegate* unmanaged[Cdecl]<ulong, ulong, void> CopyWeights;
        internal delegate* unmanaged[Cdecl]<in Geometry, int, void> CopyGeometry;
        internal delegate* unmanaged[Cdecl]<in SurfaceInput, void> PrepareSurface;
        internal delegate* unmanaged[Cdecl]<XxVertex*, FigureSection*, int, int, void> FitSection;
        internal delegate* unmanaged[Cdecl]<MaterialUpdate*, int, in MaterialParameters, void> SubmitMaterials;
        internal delegate* unmanaged[Cdecl]<ShadowPair*, int, void> SyncCasters;
        internal delegate* unmanaged[Cdecl]<DrawBatch*, DrawCursor, DrawCursor> SubmitDraws;
        internal delegate* unmanaged[Cdecl]<DrawTransform*, int, DrawBounds*, in DrawView, int> UpdateTransforms;
        internal delegate* unmanaged[Cdecl]<ulong, ulong, ImageBuffer> GetImageBuffer;
        internal delegate* unmanaged[Cdecl]<in SurfaceInput, in MeshTarget, void> AddSurface;
        internal delegate* unmanaged[Cdecl]<ShapeUpdate*, int, void> AdjustShapes;
        internal delegate* unmanaged[Cdecl]<ProjectionTarget*, int, in ProjectionParameters, Transform3D*, int> SubmitProjections;
        internal delegate* unmanaged[Cdecl]<in SkinRequest, nint> BindSkinning;
        internal delegate* unmanaged[Cdecl]<nint, void> ReleaseSkinning;
        internal delegate* unmanaged[Cdecl]<nint*, int, ulong, int> DispatchSkinning;
        internal delegate* unmanaged[Cdecl]<void> OrderGarmentUploads;
        internal delegate* unmanaged[Cdecl]<int> SupportsPipelinePreparation;
        internal delegate* unmanaged[Cdecl]<DrawSurface*, int, ulong, void> PreparePipelines;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct ImageBuffer
    {
        internal readonly byte* Pixels;
        internal readonly byte* Mask;
        internal readonly long Size;
    }

    // Godot owns these buffers. Keep the images alive and do not resize or convert them while mapped.
    internal readonly ref struct ImagePixels
    {
        private readonly Image _image;
        private readonly Image? _mask;
        internal readonly Span<byte> Pixels;
        internal readonly ReadOnlySpan<byte> Mask;

        internal ImagePixels(Image image, Image? mask = null)
        {
            _image = image;
            _mask = mask;
            ImageBuffer buffer = Runtime->GetImageBuffer(image.GetInstanceId(), mask?.GetInstanceId() ?? 0);

            if (buffer.Pixels == null)
                throw new InvalidDataException("Character palette requires an uncompressed RGBA8 texture and matching mask.");

            var length = checked((int)buffer.Size);
            Pixels = new Span<byte>(buffer.Pixels, length);
            Mask = buffer.Mask == null ? [] : new ReadOnlySpan<byte>(buffer.Mask, length);
        }

        public void Dispose()
        {
            GC.KeepAlive(_image);
            GC.KeepAlive(_mask);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ProjectionTarget(ulong Material, ulong Rig, int Bone, Vector3 Offset);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ProjectionParameters(nint Mode, nint Reference, nint Center, nint Up, float MinimumDeterminant, int Fallback, int Projected);

    internal readonly record struct MorphVertex(Vector3 Position, Vector3 Normal);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ShapeUpdate(ulong Instance, int FromEnd, float Weight);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Geometry
    {
        internal XxVertex* Vertices;
        internal Vector3* Positions, Normals;
        internal Transform3D Frame;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SurfaceInput
    {
        internal Geometry Open, Closed;
        internal Vector2* Uvs;
        internal int* Joints;
        internal float* Weights;
        internal int* Slots;
        internal Transform3D* Bones, Blink;
        internal int Count, Fallback;
        internal MorphVertex* Sampled;
    }

    internal enum Skinning
    {
        None = 0,
        Skeleton = 1,
        Shared = 2,
        SharedHair = 3
    }

    internal readonly record struct MeshTarget(ulong Mesh, nint Indices, int Count, Skinning Skin);

    internal readonly record struct FigureSection(nint Indices, nint Normals, nint Uvs);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct ShadowPair(ulong Source, ulong Caster);

    internal enum MaterialWrite
    {
        Visibility = 0,
        Scalar = 1,
        Vector = 2,
        AlbedoAlpha = 3
    }

    internal readonly record struct MaterialParameters(nint Scalar, nint Vector, nint Secondary);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct MaterialUpdate
    {
        internal ulong Instance { get; }
        internal ulong Material { get; init; }
        internal ulong Secondary { get; init; }
        internal int Visible { get; }
        internal MaterialWrite Write { get; init; }
        internal Vector4 Color { get; init; }

        internal MaterialUpdate(ulong instance, bool visible)
        {
            Instance = instance;
            Visible = visible ? 1 : 0;
        }
    }

    internal readonly record struct DrawSurface(ulong FirstPass, ulong SecondPass, ulong Material);
    internal readonly record struct SkinRequest(ulong Rig, ulong Mesh, nint Surfaces, int Count);
    internal readonly record struct DrawSource(ulong Instance, ulong Mesh, ulong Skin, ulong ShapeTarget);
    internal readonly record struct DrawCommand(DrawSource Source, int First, int Count, float Depth, int Shapes, int Offset);
    internal readonly record struct DrawCursor(int Frame, int Offset);

    internal readonly record struct DrawView(ulong Camera, Vector3 Eye, int Count);

    [StructLayout(LayoutKind.Sequential)]
    internal struct DrawBounds
    {
        internal ulong Rig;
        internal int Branch, Bone;
        internal float Distance;
        internal Transform3D World;
        internal Vector3 Minimum, Maximum;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DrawTransform
    {
        internal ulong Instance;
        internal int Parent, Visible, Drawable;
        internal float Depth;
        internal Transform3D World;
    }

    internal struct DrawBatch
    {
        internal DrawCommand* Commands;
        internal DrawSurface* Surfaces;
        internal int* Order;
        internal int Count;
    }
}